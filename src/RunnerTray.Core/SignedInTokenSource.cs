using System.Text.Json;

namespace RunnerTray;

/// <summary>
/// Tokens from "Sign in with GitHub". Refreshes them before they expire (8 hours) and after a 401.
/// Refresh tokens work only once, so refreshing is one at a time and the new pair is saved first.
/// Also keeps a token the user pasted (<see cref="TokenKind.Pasted"/>), which is never refreshed.
/// Each account has its own place in the store (<see cref="AccountSecrets.Key"/>).
/// </summary>
public sealed class SignedInTokenSource : ITokenSource, IDisposable
{
    private static readonly TimeSpan RefreshMargin = TimeSpan.FromMinutes(10);

    private readonly ISecretStore _store;
    private readonly Func<string, CancellationToken, Task<TokenSet>> _refresh;
    private readonly Func<DateTimeOffset> _now;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly string _key;
    private readonly string _host;
    private TokenKind _kind = TokenKind.SignedIn;

    /// <param name="store">Where the tokens are kept.</param>
    /// <param name="refresh">Gets a new token pair from a refresh token.</param>
    /// <param name="now">For tests: the clock.</param>
    /// <param name="key">The account's place in the store. Default: "github", the place used before 1.3.</param>
    public SignedInTokenSource(
        ISecretStore store, Func<string, CancellationToken, Task<TokenSet>> refresh, Func<DateTimeOffset>? now = null, string key = AccountSecrets.DefaultKey,
        string? host = null)
    {
        _store = store;
        _refresh = refresh;
        _now = now ?? (() => DateTimeOffset.UtcNow);
        _key = key;
        _host = GitHubHosts.IsDotCom(host) ? GitHubHosts.DotCom : host!;
    }

    /// <summary>SignedIn, or Pasted when the saved token is one the user pasted.</summary>
    public TokenKind Kind => _kind;

    /// <summary>The account's place in the store.</summary>
    public string Key => _key;

    /// <summary>Raised after sign-in, sign-out, or when the sign-in expired and was removed.</summary>
    public event EventHandler? Changed;

    public bool IsSignedIn => Load() is not null;

    /// <summary>The server the account uses. A saved token is used only on the server it was saved for.</summary>
    public string Host => _host;

    public void Save(TokenSet tokens)
    {
        tokens = tokens with { Host = _host }; // the token is bound to this server
        _store.Write(_key, JsonSerializer.Serialize(tokens));
        _kind = tokens.Pasted ? TokenKind.Pasted : TokenKind.SignedIn;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Saves a token the user pasted. It is used as it is: never refreshed.</summary>
    public void SavePasted(string token) => Save(new TokenSet(token.Trim(), null, null, null) { Pasted = true });

    public void SignOut()
    {
        _store.Delete(_key);
        _kind = TokenKind.SignedIn;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task<string?> GetTokenAsync(CancellationToken ct)
    {
        var set = Load();
        if (set is null)
        {
            return null;
        }

        if (!set.Pasted && set.AccessExpires is { } expires && expires - _now() < RefreshMargin)
        {
            set = await RefreshAsync(force: false, ct);
        }

        return set?.AccessToken;
    }

    public async Task<bool> TryRefreshAsync(CancellationToken ct) => await RefreshAsync(force: true, ct) is not null;

    private async Task<TokenSet?> RefreshAsync(bool force, CancellationToken ct)
    {
        await _lock.WaitAsync(ct);
        try
        {
            // Another caller may have refreshed while we waited.
            var set = Load();
            if (set is null)
            {
                return null;
            }

            if (!force && set.AccessExpires is { } exp && exp - _now() >= RefreshMargin)
            {
                return set;
            }

            if (set.Pasted)
            {
                return null; // a pasted token cannot be refreshed; the user pastes a new one
            }

            if (set.RefreshToken is null || (set.RefreshExpires is { } rexp && rexp <= _now()))
            {
                Log.Info("Sign-in expired and cannot be refreshed; signing out.");
                SignOut();
                return null;
            }

            try
            {
                var fresh = await _refresh(set.RefreshToken, ct);
                Save(fresh);
                Log.Info("Sign-in refreshed.");
                return fresh;
            }
            catch (DeviceFlowException ex) when (ex.Error == DeviceFlowError.BadRefreshToken)
            {
                Log.Warn("Refresh token rejected; signing out.");
                SignOut();
                return null;
            }
            catch (DeviceFlowException ex) when (ex.Error == DeviceFlowError.Network)
            {
                // Offline: keep the old token; the request will report the network problem.
                return set;
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    private TokenSet? Load()
    {
        var json = _store.Read(_key);
        if (json is null)
        {
            return null;
        }

        try
        {
            var set = JsonSerializer.Deserialize<TokenSet>(json);
            if (set is not null && !SameHost(set.Host, _host))
            {
                // config.json now gives this account another server (edited by hand, a backup, a preset): the token
                // was made for another server and is never sent there. Signed out until the user signs in again.
                Log.Warn($"The saved sign-in {_key} is for {set.Host ?? GitHubHosts.DotCom}, not {_host}; it is not used.");
                return null;
            }

            if (set is not null) _kind = set.Pasted ? TokenKind.Pasted : TokenKind.SignedIn;
            return set;
        }
        catch (JsonException)
        {
            Log.Warn("Saved sign-in is damaged; removing it.");
            _store.Delete(_key);
            return null;
        }
    }

    /// <summary>A token saved before 1.3 has no server: it was made for github.com.</summary>
    internal static bool SameHost(string? saved, string host) =>
        GitHubHosts.IsDotCom(saved) ? GitHubHosts.IsDotCom(host) : string.Equals(saved, host, StringComparison.OrdinalIgnoreCase);

    public void Dispose() => _lock.Dispose();
}

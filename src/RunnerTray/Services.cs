namespace RunnerTray;

/// <summary>
/// The GitHub services of one account: sign-in, tokens, API client and data source. Each account has its own
/// server, sign-in place in Credential Manager, ETag cache and rate-limit state.
/// </summary>
internal sealed class AccountServices : IDisposable
{
    private AccountServices(AccountConfig account, AppConfig config, ISecretStore store, LocalDockerReader docker)
    {
        Account = account;
        Flow = FlowFor(account);
        SignedIn = new SignedInTokenSource(store, RefreshAsync, key: account.SecretKey, host: account.Host);
        var sources = new List<ITokenSource>();
        foreach (var kind in AccountTokens.Plan(account, config.Accounts))
        {
            sources.Add(kind switch
            {
                TokenKind.Environment => new EnvironmentTokenSource(),
                TokenKind.GitHubCli => new GitHubCliTokenSource(host: account.IsDotCom ? null : account.Host),
                _ => SignedIn,
            });
        }

        Tokens = new TokenChain(sources.ToArray());
        Api = new ApiClient(Tokens, new ResponseCache(AccountPaths.CacheDir(account.Id)), host: account.Host);
        Source = new GitHubSource(config.ForAccount(account), Api, docker: docker);
    }

    public AccountConfig Account { get; private set; }

    /// <summary>"Sign in with GitHub" for this account's server, or null when the server has no app for it.</summary>
    public DeviceFlowClient? Flow { get; }

    public SignedInTokenSource SignedIn { get; }

    public TokenChain Tokens { get; }

    public ApiClient Api { get; }

    public GitHubSource Source { get; }

    /// <summary>
    /// The device flow: the RunnerTray GitHub App on github.com, or the app an administrator registered on a
    /// GitHub Enterprise Server (its client ID is in the account). Null when there is none.
    /// </summary>
    public static DeviceFlowClient? FlowFor(AccountConfig account)
    {
        if (account.IsDotCom)
        {
            return new DeviceFlowClient(GitHubAppInfo.ClientId);
        }

        return account.ClientId.Length > 0 ? new DeviceFlowClient(account.ClientId, host: account.Host) : null;
    }

    /// <summary>True when these services still fit the account: same ID, server, app and token sources.</summary>
    public bool Fits(AccountConfig account, AppConfig config) =>
        account.Id == Account.Id
        && account.Host.Equals(Account.Host, StringComparison.OrdinalIgnoreCase)
        && account.ClientId == Account.ClientId
        && AccountTokens.Plan(account, config.Accounts).SequenceEqual(AccountTokens.Plan(Account, Accounts));

    private IReadOnlyList<AccountConfig> Accounts { get; set; } = Array.Empty<AccountConfig>();

    /// <summary>Use new settings from the next refresh on.</summary>
    public void Update(AccountConfig account, AppConfig config)
    {
        Account = account;
        Accounts = config.Accounts.ToList();
        Source.UpdateConfig(config.ForAccount(account));
    }

    public static AccountServices Create(AccountConfig account, AppConfig config, ISecretStore store, LocalDockerReader docker) =>
        new(account, config, store, docker) { Accounts = config.Accounts.ToList() };

    private Task<TokenSet> RefreshAsync(string refreshToken, CancellationToken ct) => Flow is { } flow
        ? flow.RefreshAsync(refreshToken, ct)
        : Task.FromException<TokenSet>(new DeviceFlowException(DeviceFlowError.BadRefreshToken, Strings.SignInAgainSentence));

    public void Dispose()
    {
        Api.Dispose();
        Flow?.Dispose();
        SignedIn.Dispose();
    }
}

/// <summary>Creates and owns the GitHub services of every account, and the Docker reader of this PC.</summary>
internal sealed class Services : IDisposable
{
    private readonly List<AccountServices> _accounts = new();

    private Services(AppConfig config)
    {
        Store = new CredentialManagerStore();
        Docker = new LocalDockerReader();
        Sync(config);
    }

    public ISecretStore Store { get; }

    public LocalDockerReader Docker { get; }

    /// <summary>One entry per account, in the order of the settings.</summary>
    public IReadOnlyList<AccountServices> Accounts => _accounts;

    /// <summary>The first account that may be used. Null when the AllowedHosts policy allows none of them.</summary>
    public AccountServices? First => _accounts.FirstOrDefault();

    /// <summary>Raised after an account signed in or out. The argument is the account.</summary>
    public event EventHandler<AccountServices>? SignInChanged;

    public static Services Create(AppConfig config) => new(config);

    public AccountServices? Find(string accountId) => _accounts.FirstOrDefault(a => a.Account.Id == accountId);

    /// <summary>
    /// Matches the services to the accounts in the settings: keeps the ones that still fit (their cache and
    /// sign-in stay), creates new ones, and disposes the removed ones. Returns true when the list changed.
    /// An account on a server the AllowedHosts policy does not allow gets no services: nothing is sent there.
    /// </summary>
    public bool Sync(AppConfig config)
    {
        var changed = false;
        var next = new List<AccountServices>();
        foreach (var account in config.Accounts.Where(a => config.Policy.IsHostAllowed(a.Host)))
        {
            var kept = _accounts.FirstOrDefault(s => s.Fits(account, config));
            if (kept is not null)
            {
                _accounts.Remove(kept);
                kept.Update(account, config);
                next.Add(kept);
            }
            else
            {
                var created = AccountServices.Create(account, config, Store, Docker);
                created.SignedIn.Changed += (_, _) => SignInChanged?.Invoke(this, created);
                next.Add(created);
                changed = true;
            }
        }

        changed |= _accounts.Count > 0;
        foreach (var removed in _accounts) removed.Dispose();
        _accounts.Clear();
        _accounts.AddRange(next);
        return changed;
    }

    public void Dispose()
    {
        foreach (var account in _accounts) account.Dispose();
        _accounts.Clear();
    }
}

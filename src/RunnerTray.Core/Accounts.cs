using System.Text.Json.Serialization;

namespace RunnerTray;

/// <summary>
/// One GitHub account RunnerTray watches: a server (github.com or a GitHub Enterprise Server), an owner and
/// the filters for its runs. The sign-in of each account is kept in Windows Credential Manager, never here.
/// </summary>
public sealed class AccountConfig
{
    /// <summary>The account made from the settings of RunnerTray 1.2 and older. Its sign-in keeps the old place.</summary>
    public const string DefaultId = "github";

    /// <summary>Most characters in <see cref="Name"/>.</summary>
    public const int MaxName = 40;

    /// <summary>Short unique text that names the sign-in, the cache and the saved data of this account.</summary>
    public string Id { get; set; } = "";

    /// <summary>Shown in the panel and in notifications, for example "Work". Empty: the owner or the server.</summary>
    public string Name { get; set; } = "";

    /// <summary>"github.com", or the address of a GitHub Enterprise Server, for example "github.example.com".</summary>
    public string Host { get; set; } = GitHubHosts.DotCom;

    /// <summary>GitHub user or organization to watch. Empty: the signed-in user.</summary>
    public string Owner { get; set; } = "";

    /// <summary>Repositories to watch. Empty: every repository pushed in the last LookbackDays.</summary>
    public List<string> Repos { get; set; } = new();

    /// <summary>Only show runs on these branches, for example "main" and "release/*". Empty: all branches.</summary>
    public List<string> BranchFilter { get; set; } = new();

    /// <summary>Only show runs started by the signed-in user.</summary>
    public bool OnlyMyRuns { get; set; }

    /// <summary>Repositories whose runs come first in the list. Nothing is hidden.</summary>
    public List<string> PinnedRepos { get; set; } = new();

    /// <summary>
    /// GitHub Enterprise Server only: the client ID of a GitHub App or OAuth app that an administrator registered
    /// on the server, for "Sign in with GitHub" (device flow). Empty: sign in with the GitHub CLI or a token.
    /// </summary>
    public string ClientId { get; set; } = "";

    /// <summary>True for github.com; false for a GitHub Enterprise Server.</summary>
    [JsonIgnore]
    public bool IsDotCom => GitHubHosts.IsDotCom(Host);

    /// <summary>The name to show: <see cref="Name"/>, else the owner, else the server.</summary>
    [JsonIgnore]
    public string DisplayName => Name.Length > 0 ? Name : Owner.Length > 0 ? Owner : IsDotCom ? "GitHub" : Host;

    /// <summary>Where this account's sign-in is kept. The first account keeps "github", the place used before 1.3.</summary>
    [JsonIgnore]
    public string SecretKey => AccountSecrets.Key(Id);

    /// <summary>A new account on the given server with a new <see cref="Id"/>.</summary>
    public static AccountConfig Create(string host = GitHubHosts.DotCom) => new() { Id = NewId(), Host = host };

    /// <summary>Eight random hexadecimal characters.</summary>
    public static string NewId() => Guid.NewGuid().ToString("N")[..8];

    /// <summary>"Work: contoso on ghes.example.com" or "acme on github.com", for lists and change summaries.</summary>
    public string Describe()
    {
        var owner = Owner.Length > 0 ? Owner : Strings.YourAccount;
        return Name.Length > 0 && !Name.Equals(Owner, StringComparison.OrdinalIgnoreCase)
            ? Lang.Format(Strings.AccountNamedOnHost, Name, owner, Host)
            : Lang.Format(Strings.AccountOnHost, owner, Host);
    }

    /// <summary>Keeps every value in a safe range. An unknown server becomes github.com.</summary>
    public void Normalize()
    {
        Id = CleanId(Id);
        Name = (Name ?? "").Trim();
        if (Name.Length > MaxName) Name = Name[..MaxName].TrimEnd();
        var host = GitHubHosts.Normalize(Host);
        Host = host.Length == 0 ? GitHubHosts.DotCom : host;
        Owner = (Owner ?? "").Trim();
        Repos = AppConfig.CleanList(Repos, AppConfig.MaxRepos);
        BranchFilter = AppConfig.CleanList(BranchFilter, AppConfig.MaxListItems);
        PinnedRepos = AppConfig.CleanList(PinnedRepos, AppConfig.MaxListItems);
        ClientId = (ClientId ?? "").Trim();
    }

    /// <summary>A copy that does not share lists with this account.</summary>
    public AccountConfig Clone() => new()
    {
        Id = Id, Name = Name, Host = Host, Owner = Owner, Repos = Repos.ToList(), BranchFilter = BranchFilter.ToList(),
        OnlyMyRuns = OnlyMyRuns, PinnedRepos = PinnedRepos.ToList(), ClientId = ClientId,
    };

    /// <summary>Letters, digits and "-" only, at most 32 characters, so the ID is safe in file names.</summary>
    private static string CleanId(string? id)
    {
        var clean = new string((id ?? "").Trim().ToLowerInvariant().Where(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-').ToArray());
        return clean.Length > 32 ? clean[..32] : clean;
    }
}

/// <summary>Where each account's sign-in is kept in Windows Credential Manager.</summary>
public static class AccountSecrets
{
    /// <summary>The key of the first account, the same as in RunnerTray 1.2, so people stay signed in after the update.</summary>
    public const string DefaultKey = "github";

    private const string Prefix = "account-";

    /// <summary>"github" for <see cref="AccountConfig.DefaultId"/>, else "account-ID".</summary>
    public static string Key(string accountId) =>
        accountId == AccountConfig.DefaultId || string.IsNullOrEmpty(accountId) ? DefaultKey : Prefix + accountId;

    /// <summary>True for a key RunnerTray uses for a sign-in.</summary>
    public static bool IsAccountKey(string key) =>
        key == DefaultKey || key.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>
    /// The accounts whose sign-in must go after the settings changed: removed accounts, and accounts that now use
    /// another server. A token is never sent to a server it was not made for.
    /// </summary>
    /// <param name="before">The accounts before the change.</param>
    /// <param name="after">The accounts after the change.</param>
    /// <param name="unsaved">IDs that were only made up when loading and never saved (<see cref="AppConfig.UnsavedIds"/>): kept.</param>
    public static IReadOnlyList<string> Obsolete(IEnumerable<AccountConfig> before, IReadOnlyList<AccountConfig> after, IEnumerable<string>? unsaved = null) => before
        .Where(old => !after.Any(now => now.Id == old.Id && now.Host.Equals(old.Host, StringComparison.OrdinalIgnoreCase)))
        .Select(old => old.Id)
        .Except(unsaved ?? Array.Empty<string>(), StringComparer.Ordinal)
        .Distinct(StringComparer.Ordinal)
        .ToList();

    /// <summary>
    /// Removes what RunnerTray kept on this PC for an account: its sign-in, its cache folder and its last data.
    /// <paramref name="dataRoot"/> is for tests; default: the data folder.
    /// </summary>
    public static void Forget(string accountId, ISecretStore store, string? dataRoot = null)
    {
        store.Delete(Key(accountId));
        SnapshotStore.Delete(AccountPaths.SnapshotPath(accountId, dataRoot));
        try
        {
            var cache = AccountPaths.CacheDir(accountId, dataRoot);
            if (Directory.Exists(cache)) Directory.Delete(cache, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Could not remove the cache of a removed account: {ex.Message}");
        }
    }

    /// <summary>Removes every account's sign-in, also of accounts no longer in the settings. Returns how many were removed.</summary>
    public static int DeleteAll(ISecretStore store)
    {
        var keys = store.Keys().Where(IsAccountKey).Append(DefaultKey).Distinct(StringComparer.Ordinal).ToList();
        foreach (var key in keys)
        {
            store.Delete(key);
        }

        return keys.Count;
    }
}

/// <summary>Addresses of github.com and GitHub Enterprise Server: the web pages, the REST API and which pages may be opened.</summary>
public static class GitHubHosts
{
    public const string DotCom = "github.com";

    /// <summary>
    /// The server name from what a person typed, for example "https://GHES.example.com/login" gives "ghes.example.com".
    /// A port other than 443 is kept ("ghes.example.com:8443"). Empty when the text is not a server address.
    /// </summary>
    public static string Normalize(string? text)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0)
        {
            return "";
        }

        if (!t.Contains("://", StringComparison.Ordinal))
        {
            t = "https://" + t;
        }

        if (!Uri.TryCreate(t, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
            || uri.UserInfo.Length > 0
            || uri.HostNameType is not (UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6)
            || uri.Host.Length == 0)
        {
            return "";
        }

        var host = uri.Host.ToLowerInvariant();
        if (host is "api.github.com" or "www.github.com")
        {
            host = DotCom;
        }

        return uri.IsDefaultPort || host == DotCom ? host : $"{host}:{uri.Port}";
    }

    /// <summary>True for github.com.</summary>
    public static bool IsDotCom(string? host) => string.IsNullOrEmpty(host) || host.Equals(DotCom, StringComparison.OrdinalIgnoreCase);

    /// <summary>The REST API: https://api.github.com/ for github.com, https://HOST/api/v3/ for GitHub Enterprise Server.</summary>
    public static Uri ApiBase(string? host) => IsDotCom(host) ? new Uri("https://api.github.com/") : new Uri($"https://{host}/api/v3/");

    /// <summary>The web pages: https://github.com/ or https://HOST/.</summary>
    public static string Web(string? host) => IsDotCom(host) ? "https://github.com/" : $"https://{host}/";

    /// <summary>The self-hosted runners page of an organization.</summary>
    public static string RunnersPage(string? host, string org) => $"{Web(host)}organizations/{Uri.EscapeDataString(org)}/settings/actions/runners";

    /// <summary>The page of a user or organization.</summary>
    public static string OwnerPage(string? host, string owner) => $"{Web(host)}{Uri.EscapeDataString(owner)}";

    /// <summary>Where the user sees and revokes the apps they signed in to.</summary>
    public static string AuthorizationsPage(string? host) => IsDotCom(host) ? "https://github.com/settings/apps/authorizations" : $"{Web(host)}settings/applications";

    /// <summary>Where the user makes a personal access token.</summary>
    public static string NewTokenPage(string? host) => $"{Web(host)}settings/tokens/new?description=RunnerTray&scopes=repo,read:org";

    /// <summary>The servers of the GitHub Enterprise Server accounts in the settings that the AllowedHosts policy allows.</summary>
    public static IReadOnlyList<string> Enterprise(AppConfig config) =>
        config.Accounts.Where(a => !a.IsDotCom && config.Policy.IsHostAllowed(a.Host)).Select(a => a.Host).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>
    /// True for an https page on github.com or on one of <paramref name="hosts"/> (the configured GitHub Enterprise
    /// Servers). Anything else (a file, another site, another program) is never opened from GitHub's answers or a toast.
    /// </summary>
    public static bool IsPage(string? url, IEnumerable<string>? hosts = null)
    {
        if (url is null || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length > 0)
        {
            return false;
        }

        var authority = uri.IsDefaultPort ? uri.Host : $"{uri.Host}:{uri.Port}";
        if (uri.IsDefaultPort && uri.Host.Equals(DotCom, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return (hosts ?? Array.Empty<string>()).Any(h => !IsDotCom(h) && h.Equals(authority, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>Where each account keeps its data on this PC: the ETag cache and the last data shown.</summary>
public static class AccountPaths
{
    /// <summary>The cache folder. The first account keeps the folder used before 1.3. <paramref name="root"/>: for tests.</summary>
    public static string CacheDir(string accountId, string? root = null) => accountId == AccountConfig.DefaultId
        ? Path.Combine(root ?? DataFolder.Path, "cache")
        : Path.Combine(root ?? DataFolder.Path, "accounts", accountId, "cache");

    /// <summary>The saved data of the last refresh. The first account keeps the file used before 1.3. <paramref name="root"/>: for tests.</summary>
    public static string SnapshotPath(string accountId, string? root = null) => accountId == AccountConfig.DefaultId
        ? Path.Combine(root ?? DataFolder.Path, "last.json")
        : Path.Combine(root ?? DataFolder.Path, "accounts", accountId, "last.json");
}

/// <summary>Which token sources an account uses, in order: the first that has a token is used.</summary>
public static class AccountTokens
{
    /// <summary>
    /// Every account: its own sign-in (device flow or a pasted token) first.
    /// The first github.com account also uses GITHUB_TOKEN and the GitHub CLI, as before 1.3.
    /// A GitHub Enterprise Server account also uses the GitHub CLI sign-in of that server.
    /// Other github.com accounts use only their own sign-in, so they never show the first account's data.
    /// </summary>
    public static IReadOnlyList<TokenKind> Plan(AccountConfig account, IReadOnlyList<AccountConfig> accounts)
    {
        if (!account.IsDotCom)
        {
            return new[] { TokenKind.SignedIn, TokenKind.GitHubCli };
        }

        var firstDotCom = accounts.FirstOrDefault(a => a.IsDotCom);
        return firstDotCom is null || firstDotCom.Id == account.Id
            ? new[] { TokenKind.SignedIn, TokenKind.Environment, TokenKind.GitHubCli }
            : new[] { TokenKind.SignedIn };
    }

    /// <summary>"Signed in with GitHub", "GitHub CLI", and so on, for Settings and diagnostics.</summary>
    public static string Describe(TokenKind kind) => kind switch
    {
        TokenKind.SignedIn => Strings.TokenSignedIn,
        TokenKind.Pasted => Strings.TokenPasted,
        TokenKind.Environment => Strings.TokenEnvironment,
        TokenKind.GitHubCli => Strings.TokenGitHubCli,
        _ => Strings.TokenNone,
    };
}

/// <summary>
/// An account whose server the organization does not allow (AllowedHosts policy). It is never used: no sign-in,
/// no request. The panel shows why, in its section.
/// </summary>
public sealed class BlockedSource : IDataSource
{
    private readonly AccountConfig _account;
    private readonly string _reason;

    /// <param name="account">The account.</param>
    /// <param name="reason">Why, for example "Set by your organization: only these servers are allowed: github.com."</param>
    public BlockedSource(AccountConfig account, string reason)
    {
        _account = account;
        _reason = reason;
    }

    public Task<Snapshot> FetchAsync(CancellationToken ct) => Task.FromResult(Snapshot.Empty(_account.Owner) with
    {
        Failure = FailureKind.Forbidden,
        Error = _reason,
        Host = _account.Host,
        Blocked = true,
    });

    public Task<IReadOnlyList<LocalJob>> FetchLocalAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<LocalJob>>(Array.Empty<LocalJob>());

    public Task<JobsResult> FetchJobsAsync(RunInfo run, CancellationToken ct) => Task.FromResult(JobsResult.Failed(_reason));
}

/// <summary>Every account's data in one snapshot, for the team screen and the CCTray feed.</summary>
public static class AccountSnapshots
{
    /// <summary>
    /// One account: its snapshot as it is. Several: all runs and runners together. Each run's repository then starts
    /// with the account name and owner ("Work/contoso/billing-core"), so the feed's project names and the team screen's
    /// tiles say which account they are from, and the same repository name in two accounts stays two projects.
    /// The data is as old as the oldest account's; a problem of any account shows.
    /// </summary>
    public static Snapshot? Combine(IReadOnlyList<(string Name, Snapshot Snapshot)> accounts)
    {
        if (accounts.Count == 0)
        {
            return null;
        }

        if (accounts.Count == 1)
        {
            return accounts[0].Snapshot;
        }

        var runs = accounts
            .SelectMany(a => a.Snapshot.Runs.Select(r => r with { Repo = $"{a.Name}/{a.Snapshot.Owner}/{r.Repo}" }))
            .OrderByDescending(r => r.Created)
            .ToList();
        var problem = accounts.Select(a => a.Snapshot).FirstOrDefault(s => s.Stale);
        return new Snapshot("", false, runs, accounts.SelectMany(a => a.Snapshot.Runners).ToList(), problem?.Error, accounts.Max(a => a.Snapshot.At))
        {
            Failure = problem?.Failure ?? FailureKind.None,
            DataAt = accounts.Select(a => a.Snapshot.DataAt).Min(),
        };
    }
}

/// <summary>Words for accounts in the panel and in notifications.</summary>
public static class AccountLabels
{
    /// <summary>"Work: Build failed" when there is more than one account, else the title as it is.</summary>
    public static string Prefix(string title, string accountName, int accountCount) =>
        accountCount > 1 && accountName.Length > 0 ? $"{accountName}: {title}" : title;

    /// <summary>The section header for an account in the panel, for example "Work  ·  contoso  ·  ghes.example.com".</summary>
    public static string Section(AccountConfig account, string owner)
    {
        var parts = new List<string> { account.DisplayName };
        if (owner.Length > 0 && !owner.Equals(account.DisplayName, StringComparison.OrdinalIgnoreCase)) parts.Add(owner);
        if (!account.IsDotCom) parts.Add(account.Host);
        return string.Join("  ·  ", parts);
    }
}

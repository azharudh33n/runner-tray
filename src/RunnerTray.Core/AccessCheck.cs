namespace RunnerTray;

/// <summary>Why RunnerTray cannot see some or all of an owner's repositories. Each kind has its own fix.</summary>
public enum AccessProblemKind
{
    /// <summary>The organization uses SAML single sign-on and RunnerTray is not authorized for it.</summary>
    SingleSignOn,

    /// <summary>The GitHub App is installed on selected repositories only.</summary>
    SomeRepositories,

    /// <summary>The token has no permission to read Actions (fine-grained token, GITHUB_TOKEN).</summary>
    MissingPermission,
}

/// <summary>An access problem with a sentence for the panel banner and the page that fixes it.</summary>
public sealed record AccessProblem(AccessProblemKind Kind, string Message, string Url);

/// <summary>What RunnerTray knows about its access to the watched owner, for the diagnostics report.</summary>
/// <param name="Login">The signed-in user, or null when not known yet.</param>
/// <param name="Owner">The watched user or organization.</param>
/// <param name="InstallationFound">True or false when signed in with GitHub; null when not checked.</param>
/// <param name="SsoRequired">True when GitHub asked for single sign-on in the last refresh.</param>
public sealed record AccessState(string? Login, string Owner, bool? InstallationFound, bool SsoRequired)
{
    /// <summary>One line, for example "signed in as me; acme: installation found yes, SSO needed no".</summary>
    public string Describe()
    {
        var who = Login is null ? "signed-in user not known yet" : $"signed in as {Login}";
        var owner = Owner.Length == 0 ? "your account" : Owner;
        var installation = InstallationFound switch
        {
            true => "yes",
            false => "no",
            null => "not checked",
        };
        return $"{who}; {owner}: installation found {installation}, SSO needed {(SsoRequired ? "yes" : "no")}";
    }
}

/// <summary>Turns GitHub's answers (status, headers, message) into access problems with a clear fix.</summary>
public static class AccessCheck
{
    /// <summary>Shown instead of an error when the runner list is not available to the user.</summary>
    public const string RunnersNeedOwner = "Only organization owners can see self-hosted runners.";

    private const string GitHub = "https://github.com/";

    /// <summary>The access problem behind a failed request, or null when the failure is something else.</summary>
    /// <param name="error">The failed request.</param>
    /// <param name="owner">The watched user or organization.</param>
    /// <param name="tokens">Where the token came from: each kind has another fix.</param>
    /// <param name="host">"github.com" (null) or the account's GitHub Enterprise Server: its pages are the fix.</param>
    public static AccessProblem? FromError(GitHubException? error, string owner, TokenKind tokens, string? host = null)
    {
        if (error is null || error.Status != 403)
        {
            return null;
        }

        if (error.Headers.TryGetValue("X-GitHub-SSO", out var sso) && sso.StartsWith("required", StringComparison.OrdinalIgnoreCase))
        {
            return SingleSignOn(owner, sso, host);
        }

        if (error.ApiMessage.Contains("Resource not accessible", StringComparison.OrdinalIgnoreCase))
        {
            error.Headers.TryGetValue("X-Accepted-GitHub-Permissions", out var accepted);
            return MissingPermission(owner, PermissionName(accepted), tokens, host);
        }

        return null;
    }

    /// <summary>"Your organization X uses single sign-on." with the authorization page from the X-GitHub-SSO header.</summary>
    public static AccessProblem SingleSignOn(string owner, string? header, string? host = null) => new(
        AccessProblemKind.SingleSignOn,
        $"Your organization {owner} uses single sign-on. Authorize RunnerTray for {owner}.",
        SsoUrl(header, host) ?? $"{GitHubHosts.Web(host)}orgs/{Uri.EscapeDataString(owner)}/sso");

    /// <summary>"RunnerTray can see N of M repositories in X." M is left out when it is not known.</summary>
    public static AccessProblem SomeRepositories(string owner, int seen, int? total, string settingsUrl)
    {
        var known = total is { } m && m > seen;
        var count = known ? $"{seen} of {total}" : $"only {seen}";
        var noun = (known ? total : seen) == 1 ? "repository" : "repositories";
        return new(
            AccessProblemKind.SomeRepositories,
            $"RunnerTray can see {count} {noun} in {owner}. Choose more.",
            IsGitHubPage(settingsUrl) ? settingsUrl : GitHubAppInfo.InstallUrl);
    }

    /// <summary>Names the missing permission, and where to give it, for each kind of token.</summary>
    public static AccessProblem MissingPermission(string owner, string permission, TokenKind tokens, string? host = null)
    {
        if (!GitHubHosts.IsDotCom(host))
        {
            // GitHub Enterprise Server: no RunnerTray app there. The token pages are on the server.
            var server = GitHubHosts.Web(host);
            return tokens == TokenKind.SignedIn
                ? new(
                    AccessProblemKind.MissingPermission,
                    $"The sign-in app cannot read {owner} (\"{permission}\"). Ask the administrator of {host} to give the app this permission.",
                    $"{server}settings/applications")
                : new(
                    AccessProblemKind.MissingPermission,
                    $"Your token cannot read {owner} on {host}. Give it the \"{permission}\" permission or the repo scope.",
                    $"{server}settings/tokens");
        }

        return tokens switch
        {
            TokenKind.Environment => new(
                AccessProblemKind.MissingPermission,
                $"The GITHUB_TOKEN cannot read {owner}. Give it the \"{permission}\" permission, or sign in with GitHub.",
                $"{GitHub}settings/personal-access-tokens"),
            TokenKind.SignedIn => new(
                AccessProblemKind.MissingPermission,
                $"RunnerTray does not have the \"{permission}\" permission on {owner}. An owner of {owner} must approve it.",
                GitHubAppInfo.InstallUrl),
            _ => new(
                AccessProblemKind.MissingPermission,
                $"Your token cannot read {owner}. Give it the \"{permission}\" permission, or sign in with GitHub.",
                $"{GitHub}settings/personal-access-tokens"),
        };
    }

    /// <summary>
    /// "My pull requests" cannot be read: names the missing permission (for example "Pull requests: read") and
    /// where to give it, for each kind of token. Shown once; pull request polling then stops until the settings change.
    /// </summary>
    public static AccessProblem PullRequestsPermission(string permission, TokenKind tokens, string? host = null) => tokens switch
    {
        _ when !GitHubHosts.IsDotCom(host) => new(
            AccessProblemKind.MissingPermission,
            $"Pull requests on {host} need the \"{permission}\" permission. Give it to your sign-in, or turn off My pull requests in Settings.",
            tokens == TokenKind.SignedIn ? $"{GitHubHosts.Web(host)}settings/applications" : $"{GitHubHosts.Web(host)}settings/tokens"),
        TokenKind.SignedIn => new(
            AccessProblemKind.MissingPermission,
            $"Pull requests need the \"{permission}\" permission. The RunnerTray app does not have it on this account.",
            GitHubAppInfo.InstallUrl),
        TokenKind.Environment => new(
            AccessProblemKind.MissingPermission,
            $"Pull requests need the \"{permission}\" permission. Give it to the GITHUB_TOKEN, or turn off My pull requests in Settings.",
            $"{GitHub}settings/personal-access-tokens"),
        _ => new(
            AccessProblemKind.MissingPermission,
            $"Pull requests need the \"{permission}\" permission. Give it to your token, or turn off My pull requests in Settings.",
            $"{GitHub}settings/personal-access-tokens"),
    };

    /// <summary>
    /// The authorization page from an X-GitHub-SSO header such as "required; url=https://github.com/orgs/acme/sso?…".
    /// Only pages on github.com, or on <paramref name="host"/> when it is a GitHub Enterprise Server, are accepted.
    /// </summary>
    public static string? SsoUrl(string? header, string? host = null)
    {
        if (string.IsNullOrEmpty(header))
        {
            return null;
        }

        foreach (var part in header.Split(';', StringSplitOptions.TrimEntries))
        {
            if (part.StartsWith("url=", StringComparison.OrdinalIgnoreCase))
            {
                var url = part[4..].Trim();
                return GitHubHosts.IsPage(url, GitHubHosts.IsDotCom(host) ? null : new[] { host! }) ? url : null;
            }
        }

        return null;
    }

    /// <summary>
    /// A readable name from an X-Accepted-GitHub-Permissions header: "actions=read" gives "Actions: read".
    /// GitHub lists alternatives separated by ";"; the first one is named. Without a header: "Actions: read".
    /// </summary>
    public static string PermissionName(string? header)
    {
        var first = (header ?? "").Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (first is null)
        {
            return "Actions: read";
        }

        var names = first.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2))
            .Where(p => p[0].Length > 0)
            .Select(p => $"{Words(p[0])}: {(p.Length > 1 ? p[1] : "read")}")
            .ToList();
        return names.Count == 0 ? "Actions: read" : string.Join(", ", names);
    }

    private static string Words(string name)
    {
        var text = name.Replace('_', ' ');
        return string.Concat(char.ToUpperInvariant(text[0]).ToString(), text[1..]);
    }

    private static bool IsGitHubPage(string? url) =>
        url is not null && url.StartsWith(GitHub, StringComparison.OrdinalIgnoreCase) && Uri.IsWellFormedUriString(url, UriKind.Absolute);
}

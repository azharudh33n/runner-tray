using System.Net;
using Xunit;

namespace RunnerTray.Tests;

/// <summary>Organization access problems: GitHub's answers (status, headers, message) become a banner with a fix.</summary>
public class AccessCheckTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 13, 12, 0, 0, TimeSpan.Zero);
    private const string SsoHeader = "required; url=https://github.com/orgs/acme/sso?authorization_request=A1B2";

    private static string Repo(string name) => $$"""{"name":"{{name}}","pushed_at":"{{Now:O}}","archived":false}""";

    /// <summary>Organization "acme" with repositories web and api, seen by user "me".</summary>
    private static FakeHandler GitHub(Func<string, HttpResponseMessage?>? overrides = null) => new((req, _) =>
    {
        var path = req.RequestUri!.PathAndQuery;
        return overrides?.Invoke(path) ?? path switch
        {
            "/user" => FakeHandler.Json("""{"login":"me"}"""),
            "/users/acme" => FakeHandler.Json("""{"login":"acme","type":"Organization","public_repos":10,"total_private_repos":5}"""),
            var p when p.StartsWith("/orgs/acme/repos", StringComparison.Ordinal) => FakeHandler.Json($"[{Repo("web")},{Repo("api")}]"),
            var p when p.StartsWith("/repos/acme/", StringComparison.Ordinal) => FakeHandler.Json("""{"workflow_runs":[]}"""),
            var p when p.StartsWith("/orgs/acme/actions/runners", StringComparison.Ordinal) => FakeHandler.Json("""{"runners":[]}"""),
            _ => FakeHandler.Status(HttpStatusCode.NotFound),
        };
    });

    private static Dictionary<string, string> Headers(string name, string value) => new() { [name] = value };

    private static (GitHubSource Source, FakeClock Clock) Source(FakeHandler handler, TokenKind kind = TokenKind.GitHubCli, AppConfig? config = null)
    {
        var clock = new FakeClock { Now = Now };
        var api = new ApiClient(new FakeTokens("t") { Kind = kind }, new ResponseCache(null), handler, clock.Delay, () => clock.Now);
        return (new GitHubSource(config ?? new AppConfig { Owner = "acme" }, api, () => clock.Now), clock);
    }

    [Fact]
    public async Task Single_sign_on_on_the_runs_gives_an_authorize_banner_with_the_page_from_the_header()
    {
        var (source, _) = Source(GitHub(p => p.StartsWith("/repos/acme/", StringComparison.Ordinal)
            ? FakeHandler.Status(HttpStatusCode.Forbidden, "Resource protected by organization SAML enforcement.", Headers("X-GitHub-SSO", SsoHeader))
            : null));

        var s = await source.FetchAsync(default);

        Assert.NotNull(s.Access);
        Assert.Equal(AccessProblemKind.SingleSignOn, s.Access.Kind);
        Assert.Equal("Your organization acme uses single sign-on. Authorize RunnerTray for acme.", s.Access.Message);
        Assert.Equal("https://github.com/orgs/acme/sso?authorization_request=A1B2", s.Access.Url);
        Assert.True(source.Access.SsoRequired);
    }

    [Fact]
    public async Task Single_sign_on_on_the_repository_list_explains_the_failed_refresh()
    {
        var (source, _) = Source(GitHub(p => p.StartsWith("/orgs/acme/repos", StringComparison.Ordinal)
            ? FakeHandler.Status(HttpStatusCode.Forbidden, "Resource protected by organization SAML enforcement.", Headers("x-github-sso", SsoHeader))
            : null));

        var s = await source.FetchAsync(default);

        Assert.Equal(FailureKind.Forbidden, s.Failure);
        Assert.Equal(AccessProblemKind.SingleSignOn, s.Access?.Kind);
    }

    [Fact]
    public async Task A_refresh_without_the_problem_clears_the_banner()
    {
        var sso = true;
        var (source, _) = Source(GitHub(p => sso && p.StartsWith("/repos/acme/", StringComparison.Ordinal)
            ? FakeHandler.Status(HttpStatusCode.Forbidden, "SAML", Headers("X-GitHub-SSO", SsoHeader))
            : null));
        await source.FetchAsync(default);

        sso = false;
        var s = await source.FetchAsync(default);

        Assert.Null(s.Access);
        Assert.False(source.Access.SsoRequired);
    }

    [Fact]
    public async Task Fine_grained_token_without_actions_read_names_the_missing_permission()
    {
        var (source, _) = Source(GitHub(p => p.StartsWith("/repos/acme/", StringComparison.Ordinal)
            ? FakeHandler.Status(HttpStatusCode.Forbidden, "Resource not accessible by personal access token", Headers("X-Accepted-GitHub-Permissions", "actions=read"))
            : null));

        var s = await source.FetchAsync(default);

        Assert.Equal(AccessProblemKind.MissingPermission, s.Access?.Kind);
        Assert.Contains("\"Actions: read\"", s.Access!.Message, StringComparison.Ordinal);
        Assert.StartsWith("https://github.com/settings/personal-access-tokens", s.Access.Url, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Github_token_variable_without_permission_says_github_token()
    {
        var (source, _) = Source(GitHub(p => p.StartsWith("/repos/acme/", StringComparison.Ordinal)
            ? FakeHandler.Status(HttpStatusCode.Forbidden, "Resource not accessible by integration")
            : null), TokenKind.Environment);

        var s = await source.FetchAsync(default);

        Assert.Equal(AccessProblemKind.MissingPermission, s.Access?.Kind);
        Assert.StartsWith("The GITHUB_TOKEN cannot read acme.", s.Access!.Message, StringComparison.Ordinal);
        Assert.Contains("\"Actions: read\"", s.Access.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Other_forbidden_answers_give_no_access_banner()
    {
        var (source, _) = Source(GitHub(p => p.StartsWith("/repos/acme/api/", StringComparison.Ordinal)
            ? FakeHandler.Status(HttpStatusCode.Forbidden, "Actions is disabled for this repository.")
            : null));

        var s = await source.FetchAsync(default);

        Assert.Equal(FailureKind.None, s.Failure);
        Assert.Null(s.Access);
        Assert.Contains(s.Notices, n => n.Contains("skipped", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Organization_runners_without_owner_rights_say_only_owners_can_see_them()
    {
        var (source, _) = Source(GitHub(p => p.StartsWith("/orgs/acme/actions/runners", StringComparison.Ordinal)
            ? FakeHandler.Status(HttpStatusCode.Forbidden, "Must have admin rights to Repository.")
            : null));

        var s = await source.FetchAsync(default);

        Assert.Equal(FailureKind.None, s.Failure);
        Assert.Null(s.Access);
        Assert.Contains("Only organization owners can see self-hosted runners.", s.Notices);
    }

    private static FakeHandler Installed(string selection, Func<string, HttpResponseMessage?>? more = null) => GitHub(p => more?.Invoke(p) ?? p switch
    {
        "/user/installations?per_page=100" => FakeHandler.Json($$"""
            {"total_count":1,"installations":[{"id":7,"account":{"login":"acme"},"repository_selection":"{{selection}}",
             "html_url":"https://github.com/organizations/acme/settings/installations/7"}]}
            """),
        "/user/installations/7/repositories?per_page=100" => FakeHandler.Json($$"""{"repositories":[{{Repo("api")}},{{Repo("web")}}]}"""),
        _ => null,
    });

    [Fact]
    public async Task App_on_selected_repositories_says_how_many_it_sees_and_links_to_the_installation()
    {
        var (source, _) = Source(Installed("selected"), TokenKind.SignedIn);

        var s = await source.FetchAsync(default);

        Assert.Equal(AccessProblemKind.SomeRepositories, s.Access?.Kind);
        Assert.Equal("RunnerTray can see 2 of 15 repositories in acme. Choose more.", s.Access!.Message);
        Assert.Equal("https://github.com/organizations/acme/settings/installations/7", s.Access.Url);
        Assert.Equal(true, source.Access.InstallationFound);
    }

    [Fact]
    public async Task App_on_all_repositories_gives_no_banner()
    {
        var (source, _) = Source(Installed("all"), TokenKind.SignedIn);

        var s = await source.FetchAsync(default);

        Assert.Null(s.Access);
        Assert.Null(s.InstallUrl);
    }

    [Fact]
    public async Task Installation_problems_stay_on_refreshes_that_reuse_the_repository_list()
    {
        var handler = GitHub(p => p.StartsWith("/user/installations", StringComparison.Ordinal)
            ? FakeHandler.Json("""{"total_count":0,"installations":[]}""")
            : null);
        var (source, clock) = Source(handler, TokenKind.SignedIn);
        await source.FetchAsync(default);

        clock.Now = Now.AddMinutes(2); // the repository list is read again only after 10 minutes
        var s = await source.FetchAsync(default);

        Assert.Equal(GitHubAppInfo.InstallUrl, s.InstallUrl);
        Assert.Equal(false, source.Access.InstallationFound);
    }

    [Fact]
    public async Task Api_errors_carry_status_message_and_headers()
    {
        var handler = new FakeHandler((_, _) => FakeHandler.Status(HttpStatusCode.Forbidden, "SAML", Headers("X-GitHub-SSO", SsoHeader)));
        using var api = new ApiClient(new FakeTokens("t"), new ResponseCache(null), handler, new FakeClock().Delay);

        var ex = await Assert.ThrowsAsync<GitHubException>(() => api.GetAsync("orgs/acme/repos", default));

        Assert.Equal(403, ex.Status);
        Assert.Equal("SAML", ex.ApiMessage);
        Assert.Equal(SsoHeader, ex.Headers["x-github-sso"]);
    }

    [Theory]
    [InlineData(SsoHeader, "https://github.com/orgs/acme/sso?authorization_request=A1B2")]
    [InlineData("required; url=https://evil.example/orgs/acme/sso", null)]
    [InlineData("partial-results; organizations=21955855,20582480", null)]
    [InlineData("", null)]
    public void Sso_page_is_read_from_the_header_and_must_be_on_github(string header, string? expected) =>
        Assert.Equal(expected, AccessCheck.SsoUrl(header));

    [Fact]
    public void Sso_banner_falls_back_to_the_organization_sso_page()
    {
        var problem = AccessCheck.SingleSignOn("acme", "required; url=https://evil.example/x");

        Assert.Equal("https://github.com/orgs/acme/sso", problem.Url);
    }

    [Theory]
    [InlineData("actions=read", "Actions: read")]
    [InlineData("actions=read,metadata=read", "Actions: read, Metadata: read")]
    [InlineData("organization_self_hosted_runners=read; administration=write", "Organization self hosted runners: read")]
    [InlineData(null, "Actions: read")]
    [InlineData("", "Actions: read")]
    public void Permission_names_are_readable(string? header, string expected) =>
        Assert.Equal(expected, AccessCheck.PermissionName(header));

    [Theory]
    [InlineData(3, 40, "RunnerTray can see 3 of 40 repositories in acme. Choose more.")]
    [InlineData(1, null, "RunnerTray can see only 1 repository in acme. Choose more.")]
    [InlineData(4, 4, "RunnerTray can see only 4 repositories in acme. Choose more.")]
    public void Some_repositories_message_counts(int seen, int? total, string expected) =>
        Assert.Equal(expected, AccessCheck.SomeRepositories("acme", seen, total, "https://github.com/settings/installations/1").Message);

    [Fact]
    public void Diagnostics_line_names_login_installation_and_sso()
    {
        Assert.Equal("signed in as me; acme: installation found yes, SSO needed no", new AccessState("me", "acme", true, false).Describe());
        Assert.Equal("signed-in user not known yet; your account: installation found not checked, SSO needed yes", new AccessState(null, "", null, true).Describe());
    }
}

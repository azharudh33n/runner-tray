using System.Net;
using Xunit;

namespace RunnerTray.Tests;

/// <summary>The owners offered in the welcome window: the user, their organizations and the app's installations.</summary>
public class OwnerChoicesTests
{
    private static ApiClient Api(FakeHandler handler, TokenKind kind) =>
        new(new FakeTokens("t") { Kind = kind }, new ResponseCache(null), handler, new FakeClock().Delay);

    [Fact]
    public async Task Signed_in_lists_the_user_then_organizations_with_their_installation_state()
    {
        var handler = new FakeHandler((req, _) => req.RequestUri!.PathAndQuery switch
        {
            "/user" => FakeHandler.Json("""{"login":"me"}"""),
            "/user/orgs?per_page=100" => FakeHandler.Json("""[{"login":"zeta"},{"login":"acme"}]"""),
            "/user/installations?per_page=100" => FakeHandler.Json("""
                {"total_count":2,"installations":[
                  {"id":1,"account":{"login":"acme","type":"Organization"}},
                  {"id":2,"account":{"login":"beta","type":"Organization"}},
                  {"id":3,"account":{"login":"me","type":"User"}}]}
                """),
            _ => FakeHandler.Status(HttpStatusCode.NotFound),
        });
        using var api = Api(handler, TokenKind.SignedIn);

        var list = await OwnerChoices.LoadAsync(api, default);

        Assert.Equal("me", list.Login);
        Assert.Equal(new[] { "me", "acme", "beta", "zeta" }, list.Owners.Select(o => o.Login));
        Assert.Equal(new bool?[] { true, true, true, false }, list.Owners.Select(o => o.Installed));
        Assert.Equal("Your account (me, RunnerTray installed)", list.Owners[0].Label(yourAccount: true));
        Assert.Equal("zeta (organization, RunnerTray not installed)", list.Owners[3].Label(yourAccount: false));
        Assert.Equal(3, handler.Requests.Count); // one request each
        Assert.Equal(1, handler.MaxConcurrent);
    }

    [Fact]
    public async Task Cli_token_skips_installations_and_survives_an_organization_list_it_cannot_read()
    {
        var handler = new FakeHandler((req, _) => req.RequestUri!.PathAndQuery switch
        {
            "/user" => FakeHandler.Json("""{"login":"me"}"""),
            "/user/orgs?per_page=100" => FakeHandler.Status(HttpStatusCode.Forbidden, "Resource not accessible by personal access token"),
            _ => FakeHandler.Status(HttpStatusCode.NotFound),
        });
        using var api = Api(handler, TokenKind.GitHubCli);

        var list = await OwnerChoices.LoadAsync(api, default);

        var only = Assert.Single(list.Owners);
        Assert.Equal("me", only.Login);
        Assert.Null(only.Installed);
        Assert.Equal("Your account (me)", only.Label(yourAccount: true));
        Assert.DoesNotContain(handler.Requests, r => r.RequestUri!.AbsolutePath.StartsWith("/user/installations", StringComparison.Ordinal));
    }
}

using System.Net;
using Xunit;

namespace RunnerTray.Tests;

/// <summary>Scope filters with the GitHub source: query parameters, and filtering before the list is cut.</summary>
public class GitHubSourceFilterTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);

    private static string Run(long id, string branch, string actor, int minutesAgo) =>
        $$"""
        {"id":{{id}},"name":"CI","head_branch":"{{branch}}","event":"push","actor":{"login":"{{actor}}"},
         "status":"completed","conclusion":"success",
         "created_at":"{{Now.AddMinutes(-minutesAgo):O}}","updated_at":"{{Now.AddMinutes(-minutesAgo + 2):O}}",
         "html_url":"https://github.com/acme/r/actions/runs/{{id}}"}
        """;

    private static string Runs(params string[] runs) => $$"""{"workflow_runs":[{{string.Join(",", runs)}}]}""";

    /// <summary>Organization "acme" with repositories web and api, seen by user "me".</summary>
    private static FakeHandler GitHub(string webRuns, string apiRuns) => new((req, n) =>
    {
        var path = req.RequestUri!.PathAndQuery;
        return path switch
        {
            "/user" => FakeHandler.Json("""{"login":"me"}"""),
            "/users/acme" => FakeHandler.Json("""{"login":"acme","type":"Organization"}"""),
            var p when p.StartsWith("/repos/acme/web/actions/runs?", StringComparison.Ordinal) => FakeHandler.Json(webRuns),
            var p when p.StartsWith("/repos/acme/api/actions/runs?", StringComparison.Ordinal) => FakeHandler.Json(apiRuns),
            var p when p.StartsWith("/orgs/acme/actions/runners", StringComparison.Ordinal) => FakeHandler.Json("""{"runners":[]}"""),
            _ => FakeHandler.Status(HttpStatusCode.NotFound),
        };
    });

    private static GitHubSource Source(FakeHandler handler, AppConfig config)
    {
        config.Owner = "acme";
        config.Repos = new() { "web", "api" };
        config.Normalize();
        var clock = new FakeClock { Now = Now };
        var api = new ApiClient(new FakeTokens("t"), new ResponseCache(null), handler, clock.Delay, () => clock.Now);
        return new GitHubSource(config, api, () => Now);
    }

    private static List<string> RunQueries(FakeHandler handler) => handler.Requests
        .Select(r => r.RequestUri!.PathAndQuery)
        .Where(p => p.Contains("/actions/runs?", StringComparison.Ordinal))
        .ToList();

    [Fact]
    public async Task Only_my_runs_and_one_exact_branch_are_asked_from_GitHub()
    {
        var handler = GitHub(Runs(), Runs());
        var source = Source(handler, new AppConfig { OnlyMyRuns = true, BranchFilter = new() { "release/2.0" } });

        await source.FetchAsync(default);

        Assert.Equal(
            new[] { "/repos/acme/web/actions/runs?per_page=5&actor=me&branch=release%2F2.0", "/repos/acme/api/actions/runs?per_page=5&actor=me&branch=release%2F2.0" },
            RunQueries(handler));
    }

    [Fact]
    public async Task Wildcard_branches_and_no_filters_add_no_parameters()
    {
        var handler = GitHub(Runs(), Runs());
        var source = Source(handler, new AppConfig { BranchFilter = new() { "release/*" } });

        await source.FetchAsync(default);

        Assert.All(RunQueries(handler), q => Assert.EndsWith("?per_page=5", q, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Matching_runs_are_found_when_the_newest_runs_do_not_match()
    {
        // web has the newest runs, all on pull request branches; api has older runs on main.
        var handler = GitHub(
            Runs(Run(1, "feat/a", "ana", 1), Run(2, "feat/b", "ana", 2), Run(3, "feat/c", "bo", 3), Run(4, "feat/d", "bo", 4), Run(5, "feat/e", "bo", 5)),
            Runs(Run(6, "main", "me", 30), Run(7, "Main", "bo", 40), Run(8, "dev", "me", 50)));
        var config = new AppConfig { RunCount = 5, BranchFilter = new() { "main", "release/*" } };
        var source = Source(handler, config);

        var fetched = await source.FetchAsync(default);
        var shown = RunFilter.Apply(fetched, config, source.Login);

        Assert.Equal(8, fetched.Runs.Count); // the source keeps every run it read
        Assert.Equal(new long[] { 6, 7 }, shown.Runs.Select(r => r.Id));
    }
}

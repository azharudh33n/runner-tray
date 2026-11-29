using System.Net;
using System.Text.Json;
using Xunit;

namespace RunnerTray.Tests;

public class PullRequestTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 13, 12, 0, 0, TimeSpan.Zero);

    private static string Item(string repo, int number, string title, int minutesAgo, bool draft = false, string author = "me") =>
        $$"""
        {"number":{{number}},"title":"{{title}}","html_url":"https://github.com/{{repo}}/pull/{{number}}",
         "repository_url":"https://api.github.com/repos/{{repo}}","user":{"login":"{{author}}"},"draft":{{(draft ? "true" : "false")}},
         "updated_at":"{{Now.AddMinutes(-minutesAgo):O}}","pull_request":{"url":"https://api.github.com/repos/{{repo}}/pulls/{{number}}"} }
        """;

    private static string Search(params string[] items) => $$"""{"total_count":{{items.Length}},"items":[{{string.Join(",", items)}}]}""";

    private static string Check(string name, string status, string? conclusion) =>
        $$"""{"name":"{{name}}","status":"{{status}}","conclusion":{{(conclusion is null ? "null" : $"\"{conclusion}\"")}},"html_url":"https://github.com/acme/web/runs/{{name.Length}}"}""";

    private static string Checks(params string[] runs) => $$"""{"total_count":{{runs.Length}},"check_runs":[{{string.Join(",", runs)}}]}""";

    private const string MinePath = "/search/issues?q=is:pr+is:open+author:me+archived:false&per_page=20";
    private const string ReviewPath = "/search/issues?q=is:pr+is:open+review-requested:me+archived:false&per_page=20";

    /// <summary>A scripted GitHub. Answers from the dictionary by path and query; anything else is 404.</summary>
    private sealed class Script
    {
        public Dictionary<string, Func<HttpResponseMessage>> Answers { get; } = new(StringComparer.Ordinal);

        public FakeHandler Handler { get; }

        public FakeClock Clock { get; } = new() { Now = Now };

        public Script()
        {
            Handler = new FakeHandler((req, _) =>
            {
                var path = Uri.UnescapeDataString(req.RequestUri!.PathAndQuery);
                return Answers.TryGetValue(path, out var answer) ? answer() : FakeHandler.Status(HttpStatusCode.NotFound, "Not Found");
            });
        }

        public PullRequestSource Source(TokenKind kind = TokenKind.SignedIn)
        {
            var api = new ApiClient(new FakeTokens("t") { Kind = kind }, new ResponseCache(null), Handler, Clock.Delay, () => Clock.Now);
            return new PullRequestSource(api, "me", () => Clock.Now);
        }

        public List<string> Paths => Handler.Requests.Select(r => Uri.UnescapeDataString(r.RequestUri!.PathAndQuery)).ToList();

        public void Mine(params string[] items) => Answers[MinePath] = () => FakeHandler.Json(Search(items));

        public void Review(params string[] items) => Answers[ReviewPath] = () => FakeHandler.Json(Search(items));

        public void Head(string repo, int number, string sha) =>
            Answers[$"/repos/{repo}/pulls/{number}"] = () => FakeHandler.Json($$"""{"number":{{number}},"head":{"sha":"{{sha}}"} }""");

        public void ChecksOf(string repo, string sha, string json) =>
            Answers[$"/repos/{repo}/commits/{sha}/check-runs?per_page=50"] = () => FakeHandler.Json(json);
    }

    [Fact]
    public void Search_answer_is_read_into_pull_requests()
    {
        using var doc = JsonDocument.Parse(Search(
            Item("acme/web", 12, "Add login\\nwith details", 5, draft: true),
            """{"number":3,"title":"An issue","repository_url":"https://api.github.com/repos/acme/web","updated_at":"2026-11-13T11:00:00Z"}""",
            Item("acme/api", 7, "Fix rounding", 1, author: "jlee")));

        var items = PullRequestSource.ParseSearch(doc.RootElement);

        Assert.Equal(2, items.Count); // the issue has no pull_request field
        Assert.Equal("acme/web", items[0].Repo);
        Assert.Equal(12, items[0].Number);
        Assert.Equal("Add login", items[0].Title);
        Assert.True(items[0].Draft);
        Assert.Equal("https://github.com/acme/web/pull/12", items[0].Url);
        Assert.Equal(Now.AddMinutes(-5), items[0].Updated);
        Assert.Equal("jlee", items[1].Author);
    }

    [Theory]
    [InlineData("https://api.github.com/repos/acme/web", "acme/web")]
    [InlineData("https://ghe.example.com/api/v3/repos/acme/web", "acme/web")]
    [InlineData("https://api.github.com/users/acme", "")]
    [InlineData("", "")]
    public void Repository_name_comes_from_the_repository_url(string url, string expected) =>
        Assert.Equal(expected, PullRequestSource.RepoName(url));

    [Fact]
    public void Checks_combine_into_one_state_and_name_the_failing_check()
    {
        static (ChecksState, string, string) Of(string json)
        {
            using var doc = JsonDocument.Parse(json);
            return PullRequestSource.Combine(doc.RootElement);
        }

        Assert.Equal(ChecksState.None, Of(Checks()).Item1);
        Assert.Equal(ChecksState.Passing, Of(Checks(Check("build", "completed", "success"), Check("lint", "completed", "skipped"))).Item1);
        Assert.Equal(ChecksState.Running, Of(Checks(Check("build", "completed", "success"), Check("test", "in_progress", null))).Item1);
        var failing = Of(Checks(Check("build", "in_progress", null), Check("unit tests", "completed", "failure")));
        Assert.Equal(ChecksState.Failing, failing.Item1);
        Assert.Equal("unit tests", failing.Item2);
        Assert.Equal("https://github.com/acme/web/runs/10", failing.Item3);
        Assert.Equal(ChecksState.Failing, Of(Checks(Check("deploy", "completed", "timed_out"))).Item1);
    }

    [Fact]
    public async Task Fetch_reads_my_pull_requests_with_checks_and_review_requests()
    {
        var gh = new Script();
        gh.Mine(Item("acme/web", 12, "Add login", 5), Item("acme/api", 7, "Fix rounding", 30, draft: true));
        gh.Review(Item("acme/docs", 3, "Update guide", 10, author: "jlee"));
        gh.Head("acme/web", 12, "aaa");
        gh.Head("acme/api", 7, "bbb");
        gh.ChecksOf("acme/web", "aaa", Checks(Check("build", "completed", "failure")));
        gh.ChecksOf("acme/api", "bbb", Checks(Check("build", "completed", "success")));

        var result = await gh.Source().FetchAsync(CancellationToken.None);

        Assert.Null(result.Error);
        Assert.Equal(3, result.PullRequests.Count);
        var web = result.PullRequests[0]; // failing first
        Assert.Equal(("acme/web", 12), (web.Repo, web.Number));
        Assert.Equal(ChecksState.Failing, web.Checks);
        Assert.Equal("build", web.FailingCheck);
        Assert.True(web.ChecksKnown);
        var api = result.PullRequests.Single(p => p.Repo == "acme/api");
        Assert.Equal(ChecksState.Passing, api.Checks);
        Assert.True(api.IsDraft);
        var docs = result.PullRequests.Single(p => p.Repo == "acme/docs");
        Assert.True(docs.ReviewRequestedFromMe);
        Assert.Equal("jlee", docs.Author);
        Assert.DoesNotContain(gh.Paths, p => p.Contains("acme/docs", StringComparison.Ordinal)); // no checks for other people's pull requests
        Assert.Equal(6, result.Requests);
        Assert.Contains(MinePath, gh.Paths);
        Assert.Contains(ReviewPath, gh.Paths);
    }

    [Fact]
    public async Task Checks_are_not_read_again_while_the_head_commit_is_the_same()
    {
        var gh = new Script();
        gh.Mine(Item("acme/web", 12, "Add login", 5));
        gh.Review();
        gh.Head("acme/web", 12, "aaa");
        gh.ChecksOf("acme/web", "aaa", Checks(Check("build", "completed", "success")));
        var source = gh.Source();
        await source.FetchAsync(CancellationToken.None);
        var before = gh.Paths.Count;

        gh.Clock.Now += PullRequestSource.MinInterval;
        var second = await source.FetchAsync(CancellationToken.None);

        var newPaths = gh.Paths.Skip(before).ToList();
        Assert.Equal(new[] { MinePath, ReviewPath }, newPaths); // the pull request did not change: no pulls or check-runs read
        Assert.Equal(ChecksState.Passing, second.PullRequests[0].Checks);
    }

    [Fact]
    public async Task A_new_head_commit_reads_its_checks()
    {
        var gh = new Script();
        gh.Mine(Item("acme/web", 12, "Add login", 5));
        gh.Review();
        gh.Head("acme/web", 12, "aaa");
        gh.ChecksOf("acme/web", "aaa", Checks(Check("build", "completed", "success")));
        var source = gh.Source();
        await source.FetchAsync(CancellationToken.None);

        gh.Mine(Item("acme/web", 12, "Add login", 1)); // a push updates the pull request
        gh.Head("acme/web", 12, "ccc");
        gh.ChecksOf("acme/web", "ccc", Checks(Check("build", "in_progress", null)));
        gh.Clock.Now += PullRequestSource.MinInterval;
        var second = await source.FetchAsync(CancellationToken.None);

        Assert.Contains("/repos/acme/web/commits/ccc/check-runs?per_page=50", gh.Paths);
        Assert.Equal(ChecksState.Running, second.PullRequests[0].Checks);
    }

    [Fact]
    public async Task Running_checks_are_read_again_until_they_finish()
    {
        var gh = new Script();
        gh.Mine(Item("acme/web", 12, "Add login", 5));
        gh.Review();
        gh.Head("acme/web", 12, "aaa");
        gh.ChecksOf("acme/web", "aaa", Checks(Check("build", "in_progress", null)));
        var source = gh.Source();
        await source.FetchAsync(CancellationToken.None);

        gh.ChecksOf("acme/web", "aaa", Checks(Check("build", "completed", "failure")));
        gh.Clock.Now += PullRequestSource.MinInterval;
        var second = await source.FetchAsync(CancellationToken.None);

        Assert.Equal(ChecksState.Failing, second.PullRequests[0].Checks);
        Assert.Equal(1, gh.Paths.Count(p => p == "/repos/acme/web/pulls/12")); // the head commit is not read again
    }

    [Fact]
    public async Task A_refresh_within_two_minutes_sends_no_request()
    {
        var gh = new Script();
        gh.Mine(Item("acme/web", 12, "Add login", 5));
        gh.Review();
        gh.Head("acme/web", 12, "aaa");
        gh.ChecksOf("acme/web", "aaa", Checks());
        var source = gh.Source();
        await source.FetchAsync(CancellationToken.None);
        var before = gh.Paths.Count;

        gh.Clock.Now += TimeSpan.FromSeconds(119);
        Assert.False(source.Due);
        var again = await source.FetchAsync(CancellationToken.None);

        Assert.Equal(before, gh.Paths.Count);
        Assert.Equal(0, again.Requests);
        Assert.Single(again.PullRequests);
    }

    [Fact]
    public async Task One_refresh_sends_at_most_25_requests_and_the_rest_follow_later()
    {
        var gh = new Script();
        var items = Enumerable.Range(1, 20).Select(n => Item("acme/web", n, $"Change {n}", n)).ToArray();
        gh.Mine(items);
        gh.Review();
        for (var n = 1; n <= 20; n++)
        {
            gh.Head("acme/web", n, $"sha{n}");
            gh.ChecksOf("acme/web", $"sha{n}", Checks(Check("build", "completed", "success")));
        }

        var source = gh.Source();
        var first = await source.FetchAsync(CancellationToken.None);

        Assert.Equal(PullRequestSource.MaxRequests, gh.Paths.Count);
        Assert.Equal(PullRequestSource.MaxRequests, first.Requests);
        Assert.Equal(20, first.PullRequests.Count);
        var known = first.PullRequests.Count(p => p.ChecksKnown);
        Assert.InRange(known, 10, 12);

        // The next refresh reads the pull requests that were left out first.
        gh.Clock.Now += PullRequestSource.MinInterval;
        var second = await source.FetchAsync(CancellationToken.None);
        Assert.True(second.Requests <= PullRequestSource.MaxRequests);
        Assert.Equal(20, second.PullRequests.Count(p => p.ChecksKnown));
    }

    [Fact]
    public async Task Missing_permission_gives_one_hint_and_stops_polling()
    {
        var gh = new Script();
        gh.Mine(Item("acme/web", 12, "Add login", 5));
        gh.Review(Item("acme/docs", 3, "Update guide", 10, author: "jlee"));
        gh.Answers["/repos/acme/web/pulls/12"] = () => FakeHandler.Status(HttpStatusCode.Forbidden, "Resource not accessible by integration",
            new Dictionary<string, string> { ["X-Accepted-GitHub-Permissions"] = "pull_requests=read" });
        var source = gh.Source();

        var first = await source.FetchAsync(CancellationToken.None);

        Assert.NotNull(first.PermissionProblem);
        Assert.Equal(AccessProblemKind.MissingPermission, first.PermissionProblem!.Kind);
        Assert.Contains("\"Pull requests: read\"", first.PermissionProblem.Message, StringComparison.Ordinal);
        Assert.True(source.Stopped);
        Assert.Equal(2, first.PullRequests.Count); // what the searches found still shows
        var sent = gh.Paths.Count;

        gh.Clock.Now += TimeSpan.FromHours(1);
        var second = await source.FetchAsync(CancellationToken.None);
        Assert.Null(second.PermissionProblem); // the hint comes once
        Assert.Equal(sent, gh.Paths.Count); // and nothing more is read
        Assert.False(source.Due);
    }

    [Fact]
    public async Task Missing_check_permission_is_named_when_github_gives_no_header()
    {
        var gh = new Script();
        gh.Mine(Item("acme/web", 12, "Add login", 5));
        gh.Review();
        gh.Head("acme/web", 12, "aaa");
        gh.Answers["/repos/acme/web/commits/aaa/check-runs?per_page=50"] = () => FakeHandler.Status(HttpStatusCode.Forbidden, "Resource not accessible by integration");

        var result = await gh.Source(TokenKind.GitHubCli).FetchAsync(CancellationToken.None);

        Assert.Contains("\"Checks: read\"", result.PermissionProblem!.Message, StringComparison.Ordinal);
        Assert.StartsWith("https://github.com/", result.PermissionProblem.Url, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Single_sign_on_on_one_repository_skips_its_checks_but_keeps_polling()
    {
        var gh = new Script();
        gh.Mine(Item("acme/web", 12, "Add login", 5));
        gh.Review();
        gh.Answers["/repos/acme/web/pulls/12"] = () => FakeHandler.Status(HttpStatusCode.Forbidden, "SSO",
            new Dictionary<string, string> { ["X-GitHub-SSO"] = "required; url=https://github.com/orgs/acme/sso?x=1" });
        var source = gh.Source();

        var result = await source.FetchAsync(CancellationToken.None);

        Assert.Null(result.PermissionProblem);
        Assert.False(source.Stopped);
        Assert.False(result.PullRequests[0].ChecksKnown);
    }

    [Fact]
    public async Task A_pull_request_that_is_gone_skips_its_checks_but_keeps_polling()
    {
        var gh = new Script();
        gh.Mine(Item("acme/web", 12, "Add login", 5), Item("acme/web", 13, "Fix logout", 6));
        gh.Review();
        gh.Head("acme/web", 13, "bbb");
        gh.ChecksOf("acme/web", "bbb", Checks(Check("build", "completed", "success"))); // pull request 12 answers 404

        var source = gh.Source();
        var result = await source.FetchAsync(CancellationToken.None);

        Assert.Null(result.PermissionProblem);
        Assert.False(source.Stopped);
        Assert.False(result.PullRequests.Single(p => p.Number == 12).ChecksKnown);
        Assert.Equal(ChecksState.Passing, result.PullRequests.Single(p => p.Number == 13).Checks);
    }

    [Fact]
    public async Task Not_found_on_one_pull_request_skips_it_even_when_github_names_a_permission()
    {
        var gh = new Script();
        gh.Mine(Item("acme/web", 12, "Add login", 5));
        gh.Review();
        gh.Answers["/repos/acme/web/pulls/12"] = () => FakeHandler.Status(HttpStatusCode.NotFound, "Not Found",
            new Dictionary<string, string> { ["X-Accepted-GitHub-Permissions"] = "pull_requests=read" });

        var source = gh.Source();
        var result = await source.FetchAsync(CancellationToken.None);

        Assert.Null(result.PermissionProblem);
        Assert.False(source.Stopped);
    }

    private const string IpAllowList =
        "Although you appear to have the correct authorization credentials, the `acme` organization has an IP allow list enabled.";

    [Fact]
    public async Task A_403_on_one_pull_request_skips_it_and_the_others_keep_their_checks()
    {
        var gh = new Script();
        gh.Mine(Item("acme/web", 12, "Add login", 5), Item("other/app", 13, "Fix logout", 6), Item("third/api", 14, "Add cache", 7));
        gh.Review();
        gh.Answers["/repos/acme/web/pulls/12"] = () => FakeHandler.Status(HttpStatusCode.Forbidden, IpAllowList);
        gh.Head("other/app", 13, "bbb");
        gh.ChecksOf("other/app", "bbb", Checks(Check("build", "completed", "success")));
        gh.Head("third/api", 14, "ccc");
        gh.Answers["/repos/third/api/commits/ccc/check-runs?per_page=50"] = () => FakeHandler.Status(HttpStatusCode.Forbidden,
            "The `third` organization forbids access via a fine-grained personal access tokens if the token's lifetime is greater than 366 days.");
        var source = gh.Source();

        var result = await source.FetchAsync(CancellationToken.None);

        Assert.Null(result.PermissionProblem);
        Assert.False(source.Stopped);
        Assert.False(result.PullRequests.Single(p => p.Number == 12).ChecksKnown);
        Assert.False(result.PullRequests.Single(p => p.Number == 14).ChecksKnown);
        Assert.Equal(ChecksState.Passing, result.PullRequests.Single(p => p.Number == 13).Checks);

        // The refused pull requests are not asked again until they change.
        var before = gh.Paths.Count;
        gh.Clock.Now += PullRequestSource.MinInterval;
        await source.FetchAsync(CancellationToken.None);
        var again = gh.Paths.Skip(before).ToList();
        Assert.DoesNotContain("/repos/acme/web/pulls/12", again);
        Assert.DoesNotContain(again, p => p.StartsWith("/repos/third/api/", StringComparison.Ordinal));
        Assert.False(source.Stopped);
    }

    [Fact]
    public async Task A_missing_permission_on_one_organization_skips_only_its_pull_requests()
    {
        var gh = new Script();
        gh.Mine(Item("acme/web", 12, "Add login", 5), Item("other/app", 13, "Fix logout", 6));
        gh.Review();
        gh.Answers["/repos/acme/web/pulls/12"] = () => FakeHandler.Status(HttpStatusCode.Forbidden, "Resource not accessible by integration",
            new Dictionary<string, string> { ["X-Accepted-GitHub-Permissions"] = "pull_requests=read" });
        gh.Head("other/app", 13, "bbb");
        gh.ChecksOf("other/app", "bbb", Checks(Check("build", "completed", "success")));
        var source = gh.Source();

        var result = await source.FetchAsync(CancellationToken.None);

        Assert.Null(result.PermissionProblem); // another organization's installation has the permission
        Assert.False(source.Stopped);
        Assert.Equal(ChecksState.Passing, result.PullRequests.Single(p => p.Number == 13).Checks);
    }

    [Fact]
    public async Task A_403_on_a_search_stops_polling_with_the_hint()
    {
        var gh = new Script();
        gh.Answers[MinePath] = () => FakeHandler.Status(HttpStatusCode.Forbidden, "Resource not accessible by integration");
        var source = gh.Source();

        var result = await source.FetchAsync(CancellationToken.None);

        Assert.NotNull(result.PermissionProblem);
        Assert.True(source.Stopped);
    }

    [Fact]
    public async Task Rate_limit_keeps_the_last_pull_requests_with_an_error()
    {
        var gh = new Script();
        gh.Mine(Item("acme/web", 12, "Add login", 5));
        gh.Review();
        gh.Head("acme/web", 12, "aaa");
        gh.ChecksOf("acme/web", "aaa", Checks());
        var source = gh.Source();
        await source.FetchAsync(CancellationToken.None);

        gh.Answers[MinePath] = () => FakeHandler.Status(HttpStatusCode.TooManyRequests, "rate limit", new Dictionary<string, string> { ["retry-after"] = "600" });
        gh.Clock.Now += PullRequestSource.MinInterval;
        var second = await source.FetchAsync(CancellationToken.None);

        Assert.NotNull(second.Error);
        Assert.Single(second.PullRequests);
        Assert.False(source.Stopped);
    }

    // ---------- notifications ----------

    private static PullRequestInfo Pr(int number, ChecksState checks, bool review = false, bool known = true, bool draft = false, string failing = "") =>
        new("acme/web", number, $"Change {number}", $"https://github.com/acme/web/pull/{number}", review ? "jlee" : "me", draft, review, checks,
            failing, failing.Length == 0 ? "" : "https://github.com/acme/web/runs/1", Now)
        {
            ChecksKnown = known && !review,
        };

    private static (PullRequestMemory, IReadOnlyList<PullRequestEvent>) Step(PullRequestMemory memory, AppConfig? config = null, params PullRequestInfo[] prs) =>
        PullRequestNotifications.Evaluate(memory, prs, config ?? new AppConfig { NotifyPullRequests = true }, Now, false);

    [Fact]
    public void First_load_tells_nothing()
    {
        var (memory, events) = Step(PullRequestMemory.Empty, null, Pr(1, ChecksState.Failing), Pr(2, ChecksState.Passing), Pr(3, ChecksState.None, review: true));

        Assert.Empty(events);
        Assert.True(memory.Loaded);
    }

    [Fact]
    public void Checks_turning_failing_or_green_and_new_review_requests_notify_once()
    {
        var (memory, _) = Step(PullRequestMemory.Empty, null, Pr(1, ChecksState.Running), Pr(2, ChecksState.Running, draft: true));

        var (next, events) = Step(memory, null, Pr(1, ChecksState.Failing, failing: "build"), Pr(2, ChecksState.Passing, draft: true), Pr(3, ChecksState.None, review: true));
        Assert.Equal(new[] { PullRequestEventKind.ChecksFailed, PullRequestEventKind.ChecksPassed, PullRequestEventKind.ReviewRequested },
            events.Select(e => e.Kind).ToArray());
        Assert.Equal("Checks passed", PullRequestNotifications.Headline(events[1])); // a draft is not ready to merge

        var (_, again) = Step(next, null, Pr(1, ChecksState.Failing, failing: "build"), Pr(2, ChecksState.Passing, draft: true), Pr(3, ChecksState.None, review: true));
        Assert.Empty(again);
    }

    [Fact]
    public void Green_checks_say_ready_to_merge_and_a_failure_opens_the_failing_check()
    {
        var (memory, _) = Step(PullRequestMemory.Empty, null, Pr(1, ChecksState.Running), Pr(2, ChecksState.Running));

        var (_, passed) = Step(memory, null, Pr(1, ChecksState.Passing), Pr(2, ChecksState.Running));
        var message = PullRequestNotifications.Message(passed)!;
        Assert.Equal("Ready to merge: acme/web #1", message.Title);
        Assert.False(message.IsError);
        Assert.Equal("https://github.com/acme/web/pull/1", message.Url);

        var (_, failed) = Step(memory, null, Pr(1, ChecksState.Running), Pr(2, ChecksState.Failing, failing: "unit tests"));
        var error = PullRequestNotifications.Message(failed)!;
        Assert.Equal("Checks failed: acme/web #2", error.Title);
        Assert.Contains("unit tests failed", error.Text, StringComparison.Ordinal);
        Assert.True(error.IsError);
        Assert.Equal("https://github.com/acme/web/runs/1", error.Url);
    }

    [Fact]
    public void Checks_read_for_the_first_time_are_not_a_change()
    {
        // Pull request 1 was left out of the first refresh (request budget): its checks were not known.
        var (memory, _) = Step(PullRequestMemory.Empty, null, Pr(1, ChecksState.None, known: false));

        var (next, events) = Step(memory, null, Pr(1, ChecksState.Passing));
        Assert.Empty(events);

        // Not read in a refresh: the known state is kept, so the next real change is told.
        var (kept, none) = Step(next, null, Pr(1, ChecksState.None, known: false));
        Assert.Empty(none);
        var (_, failed) = Step(kept, null, Pr(1, ChecksState.Failing));
        Assert.Single(failed);
    }

    [Fact]
    public void Setting_off_pause_or_quiet_windows_keep_memory_but_tell_nothing()
    {
        var (memory, _) = Step(PullRequestMemory.Empty, null, Pr(1, ChecksState.Running));

        var (off, offEvents) = Step(memory, new AppConfig { NotifyPullRequests = false }, Pr(1, ChecksState.Failing));
        Assert.Empty(offEvents);
        var (_, later) = Step(off, null, Pr(1, ChecksState.Failing));
        Assert.Empty(later); // the change was remembered while off: not told afterwards

        var (_, paused) = Step(memory, new AppConfig { NotifyPullRequests = true, NotificationsPausedUntil = Now.AddHours(1) }, Pr(1, ChecksState.Failing));
        Assert.Empty(paused);
        var (_, quiet) = PullRequestNotifications.Evaluate(memory, new[] { Pr(1, ChecksState.Failing) }, new AppConfig { NotifyPullRequests = true }, Now, windowsQuiet: true);
        Assert.Empty(quiet);
    }

    [Fact]
    public void Several_events_make_one_message()
    {
        var events = new[]
        {
            new PullRequestEvent(PullRequestEventKind.ReviewRequested, Pr(3, ChecksState.None, review: true)),
            new PullRequestEvent(PullRequestEventKind.ChecksFailed, Pr(1, ChecksState.Failing, failing: "build")),
        };

        var message = PullRequestNotifications.Message(events)!;

        Assert.Equal("2 pull request updates", message.Title);
        Assert.StartsWith("acme/web #1: checks failed", message.Text, StringComparison.Ordinal);
        Assert.True(message.IsError);
        Assert.Null(PullRequestNotifications.Message(Array.Empty<PullRequestEvent>()));
    }

    // ---------- panel text ----------

    [Fact]
    public void Rows_name_the_failing_check_or_the_review_and_have_a_mark()
    {
        var failing = PullRequestView.Row(Pr(1, ChecksState.Failing, failing: "unit tests"));
        Assert.Equal(PullRequestMark.Failing, failing.Mark);
        Assert.Equal(ColorRole.Red, failing.Color);
        Assert.Equal("acme/web  ·  unit tests failed", failing.Subtitle);

        Assert.Equal("acme/web  ·  waiting for your review", PullRequestView.Row(Pr(2, ChecksState.None, review: true)).Subtitle);
        Assert.Equal("acme/web  ·  ready to merge", PullRequestView.Row(Pr(3, ChecksState.Passing)).Subtitle);
        Assert.Equal("acme/web  ·  draft, checks passed", PullRequestView.Row(Pr(4, ChecksState.Passing, draft: true)).Subtitle);
        Assert.Equal("acme/web  ·  checks running", PullRequestView.Row(Pr(5, ChecksState.Running)).Subtitle);
        Assert.Equal(PullRequestMark.Unknown, PullRequestView.Row(Pr(6, ChecksState.None, known: false)).Mark);
        Assert.Equal(PullRequestMark.NoChecks, PullRequestView.Row(Pr(7, ChecksState.None)).Mark);
    }

    [Fact]
    public void Section_header_counts_by_state_with_the_most_urgent_mark()
    {
        var all = PullRequestView.Summary(new[] { Pr(1, ChecksState.Failing), Pr(2, ChecksState.Running), Pr(3, ChecksState.None, review: true) });
        Assert.Equal("1 failing  ·  1 running  ·  1 waits for your review", all.Subtitle);
        Assert.Equal(PullRequestMark.Failing, all.Mark);

        var review = PullRequestView.Summary(new[] { Pr(2, ChecksState.Running), Pr(3, ChecksState.None, review: true), Pr(4, ChecksState.None, review: true) });
        Assert.Equal(PullRequestMark.Review, review.Mark);
        Assert.EndsWith("2 wait for your review", review.Subtitle, StringComparison.Ordinal);

        Assert.Equal("1 open", PullRequestView.Summary(new[] { Pr(5, ChecksState.None) }).Subtitle);
    }

    // ---------- settings and demo ----------

    [Fact]
    public void Pull_request_settings_default_off_and_old_files_load()
    {
        var path = Path.Combine(Path.GetTempPath(), $"runnertray-pr-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, """{"owner":"acme"}""");
            var config = AppConfig.Load(path);
            Assert.False(config.ShowPullRequests); // off until the GitHub App has the permissions it needs
            Assert.False(config.NotifyPullRequests);
            Assert.False(config.PullRequestsCollapsed);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Pull_request_switches_are_shared_but_the_open_section_stays_on_this_pc()
    {
        var json = SettingsTransfer.Export(new AppConfig { ShowPullRequests = true, PullRequestsCollapsed = true }, false, Now);

        Assert.Contains("\"showPullRequests\": true", json, StringComparison.Ordinal);
        Assert.Contains("\"notifyPullRequests\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("pullRequestsCollapsed", json, StringComparison.Ordinal);
        var import = SettingsTransfer.Read(json, new AppConfig());
        Assert.Contains("Show my pull requests: off → on", import.Changes);
    }

    [Fact]
    public void Demo_has_a_failing_a_running_and_a_review_requested_pull_request()
    {
        var prs = new DemoSource().PullRequests().PullRequests;

        Assert.Equal(3, prs.Count);
        Assert.Equal(ChecksState.Failing, prs[0].Checks);
        Assert.NotEmpty(prs[0].FailingCheck);
        Assert.Contains(prs, p => p.Checks == ChecksState.Running);
        Assert.Contains(prs, p => p.ReviewRequestedFromMe);
    }
}

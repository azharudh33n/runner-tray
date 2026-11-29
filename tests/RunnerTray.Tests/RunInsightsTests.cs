using System.Net;
using System.Text.Json;
using Xunit;

namespace RunnerTray.Tests;

public class RunInsightsTests
{
    private static readonly DateTimeOffset T = new(2026, 11, 13, 12, 0, 0, TimeSpan.Zero);

    /// <summary>A run created <paramref name="at"/> minutes after T that took <paramref name="minutes"/> minutes.</summary>
    private static RunInfo R(long id, RunState state, int at, int minutes = 5, string wf = "CI", string branch = "main", string actor = "dev", string message = "") =>
        new(id, "web", wf, branch, "push", actor, state, T.AddMinutes(at), T.AddMinutes(at + minutes), $"https://github.com/acme/web/actions/runs/{id}")
        {
            Message = message,
        };

    [Fact]
    public void Typical_is_the_median_of_successful_runs()
    {
        var insights = RunInsights.Empty.Learn(new[]
        {
            R(1, RunState.Success, 0, 6), R(2, RunState.Success, 10, 10), R(3, RunState.Success, 20, 7),
            R(4, RunState.Failure, 30, 1), R(5, RunState.Running, 40, 1), R(6, RunState.Cancelled, 50, 1),
        });

        Assert.Equal(TimeSpan.FromMinutes(7), insights.Typical("web", "CI"));
    }

    [Fact]
    public void Typical_with_an_even_count_is_the_mean_of_the_middle_two()
    {
        var insights = RunInsights.Empty.Learn(new[] { R(1, RunState.Success, 0, 4), R(2, RunState.Success, 10, 7) });
        Assert.Equal(TimeSpan.FromMinutes(5.5), insights.Typical("web", "CI"));
    }

    [Fact]
    public void One_run_is_not_enough_for_an_estimate()
    {
        var insights = RunInsights.Empty.Learn(new[] { R(1, RunState.Success, 0, 4) });

        Assert.Null(insights.Typical("web", "CI"));
        Assert.Null(insights.Estimate(R(2, RunState.Running, 10), T.AddMinutes(12)));
    }

    [Fact]
    public void Runs_seen_again_are_counted_once_and_only_the_newest_are_kept()
    {
        var insights = RunInsights.Empty;
        for (var i = 1; i <= 15; i++)
        {
            insights = insights.Learn(new[] { R(i, RunState.Success, i * 10, i) });
            insights = insights.Learn(new[] { R(i, RunState.Success, i * 10, i) });
        }

        var samples = insights.Durations["web/CI"];
        Assert.Equal(RunInsights.SamplesPerWorkflow, samples.Count);
        Assert.Equal(Enumerable.Range(6, 10).Select(i => (long)i), samples.Select(s => s.Id));
    }

    [Fact]
    public void Durations_are_kept_per_workflow_and_use_the_start_of_the_latest_attempt()
    {
        var rerun = R(3, RunState.Success, 0, 120) with { Started = T.AddMinutes(118) };
        var insights = RunInsights.Empty.Learn(new[]
        {
            R(1, RunState.Success, 0, 2, wf: "Lint"), R(2, RunState.Success, 10, 2, wf: "Lint"),
            rerun, R(4, RunState.Success, 20, 2),
        });

        Assert.Equal(TimeSpan.FromMinutes(2), insights.Typical("web", "Lint"));
        Assert.Equal(TimeSpan.FromMinutes(2), insights.Typical("web", "CI"));
        Assert.Null(insights.Typical("api", "CI"));
    }

    [Theory]
    [InlineData(3, "about 4 min left", "about 4 minutes left")]
    [InlineData(6, "almost done", "almost done")]
    [InlineData(8, "almost done", "almost done")]
    [InlineData(10, "taking longer than usual", "taking longer than usual")]
    public void Estimate_text(int elapsedMinutes, string text, string words)
    {
        var insights = RunInsights.Empty.Learn(new[] { R(1, RunState.Success, 0, 7), R(2, RunState.Success, 20, 7) });

        var estimate = insights.Estimate(R(3, RunState.Running, 60), T.AddMinutes(60 + elapsedMinutes));

        Assert.NotNull(estimate);
        Assert.Equal(text, estimate.Text);
        Assert.Equal(words, estimate.Words);
    }

    [Fact]
    public void Long_runs_are_estimated_in_hours()
    {
        var estimate = new RunEstimate(TimeSpan.FromHours(3), TimeSpan.FromMinutes(30));
        Assert.Equal("about 3 h left", estimate.Text);
        Assert.Equal("about 3 hours left", estimate.Words);
    }

    [Fact]
    public void Only_running_runs_get_an_estimate()
    {
        var insights = RunInsights.Empty.Learn(new[] { R(1, RunState.Success, 0, 7), R(2, RunState.Success, 20, 7) });
        Assert.Null(insights.Estimate(R(3, RunState.Queued, 60), T.AddMinutes(61)));
    }

    [Fact]
    public void Who_broke_it_is_the_first_failure_after_the_last_success()
    {
        var runs = new[]
        {
            R(1, RunState.Failure, 0, actor: "old"),
            R(2, RunState.Success, 10, actor: "fixer"),
            R(3, RunState.Failure, 20, actor: "jlee", message: "Bump Gradle to 8.11"),
            R(4, RunState.Cancelled, 30, actor: "other"),
            R(5, RunState.Failure, 40, actor: "priya"),
            R(6, RunState.Running, 50, actor: "priya"),
        };

        var insights = RunInsights.Empty.Learn(runs);

        var broke = Assert.Single(insights.Breaks);
        Assert.Equal(3, broke.FirstFailure.Id);
        Assert.True(broke.AfterSuccess);
        Assert.Same(broke, insights.BrokenBy(runs[4]));
        Assert.Equal("Failing since a run by jlee: Bump Gradle to 8.11", broke.Describe());
    }

    [Fact]
    public void A_workflow_that_passes_again_has_no_culprit()
    {
        var insights = RunInsights.Empty.Learn(new[] { R(1, RunState.Failure, 0), R(2, RunState.Success, 10) });

        Assert.Empty(insights.Breaks);
        Assert.Null(insights.BrokenBy(R(1, RunState.Failure, 0)));
    }

    [Fact]
    public void Branches_are_separate()
    {
        var insights = RunInsights.Empty.Learn(new[]
        {
            R(1, RunState.Success, 0), R(2, RunState.Failure, 10, branch: "feat", actor: "a"), R(3, RunState.Failure, 20, actor: "b"),
        });

        Assert.Equal(2, insights.Breaks.Count);
        Assert.Equal("a", insights.BrokenBy(R(9, RunState.Failure, 30, branch: "feat"))!.FirstFailure.Actor);
        Assert.Equal("b", insights.BrokenBy(R(9, RunState.Failure, 30))!.FirstFailure.Actor);
    }

    [Fact]
    public void Without_a_known_success_it_says_failing_since()
    {
        var insights = RunInsights.Empty.Learn(new[] { R(1, RunState.Failure, 0, actor: "a"), R(2, RunState.Failure, 10, actor: "b") });

        var broke = Assert.Single(insights.Breaks);
        Assert.Equal(1, broke.FirstFailure.Id);
        Assert.False(broke.AfterSuccess);
        Assert.Equal("Failing since a run by a", broke.Describe());
    }

    [Fact]
    public void The_culprit_is_remembered_when_the_success_scrolls_out_of_the_runs()
    {
        var first = RunInsights.Empty.Learn(new[] { R(1, RunState.Success, 0), R(2, RunState.Failure, 10, actor: "jlee") });

        // Later only failures are listed: the success and the first failure are gone.
        var later = first.Learn(new[] { R(3, RunState.Failure, 20, actor: "b"), R(4, RunState.Failure, 30, actor: "c") });

        var broke = Assert.Single(later.Breaks);
        Assert.Equal("jlee", broke.FirstFailure.Actor);
        Assert.True(broke.AfterSuccess);

        // A success forgets it.
        Assert.Empty(later.Learn(new[] { R(5, RunState.Success, 40) }).Breaks);
    }

    [Fact]
    public void Culprits_for_the_summary_line()
    {
        RunBreak B(string actor, bool afterSuccess = true) => new(R(1, RunState.Failure, 0, actor: actor), afterSuccess);

        Assert.Null(RunInsights.Culprits(Array.Empty<RunBreak>()));
        Assert.Null(RunInsights.Culprits(new[] { B("a", afterSuccess: false) }));
        Assert.Equal("since a run by a", RunInsights.Culprits(new[] { B("a"), B("A") }));
        Assert.Equal("since runs by a and b", RunInsights.Culprits(new[] { B("a"), B("b") }));
        Assert.Equal("since runs by a and 2 others", RunInsights.Culprits(new[] { B("a"), B("b"), B("c") }));
    }

    [Fact]
    public void Insights_are_saved_with_the_last_snapshot()
    {
        var dir = Path.Combine(Path.GetTempPath(), "RunnerTrayTests-" + Guid.NewGuid().ToString("N"));
        try
        {
            var path = Path.Combine(dir, "last.json");
            var runs = new[] { R(1, RunState.Success, 0, 7), R(2, RunState.Success, 20, 7), R(3, RunState.Failure, 40, actor: "jlee") };
            var insights = RunInsights.Empty.Learn(runs);
            SnapshotStore.Save(new Snapshot("o", true, runs, Array.Empty<RunnerInfo>(), null, T) { DataAt = T, Insights = insights }, path);

            var loaded = SnapshotStore.Load(path)!.Insights;

            Assert.Equal(TimeSpan.FromMinutes(7), loaded.Typical("web", "CI"));
            Assert.Equal("jlee", Assert.Single(loaded.Breaks).FirstFailure.Actor);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task Demo_data_shows_an_estimate_and_who_broke_it()
    {
        var demo = new DemoSource();
        var s = await demo.FetchAsync(default);

        var running = s.Runs.First(r => r.State == RunState.Running);
        Assert.Equal("about 4 min left", s.Insights.Estimate(running, running.Created.AddMinutes(3).AddSeconds(20))!.Text);

        var failed = Assert.Single(RunLogic.Failing(s.Runs));
        Assert.Equal("Failing since a run by m-santos: Bump Android Gradle plugin to 8.8", s.Insights.BrokenBy(failed)!.Describe());

        var jobs = await demo.FetchJobsAsync(failed, default);
        Assert.Null(jobs.Error);
        Assert.Contains(jobs.Jobs, j => j.State == RunState.Failure && j.FailedStep.Length > 0 && j.Url.Length > 0);
    }
}

public class JobTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 13, 12, 0, 0, TimeSpan.Zero);

    private const string JobsJson = """
        {"total_count":3,"jobs":[
          {"id":11,"name":"Build","status":"completed","conclusion":"success","html_url":"https://github.com/acme/web/actions/runs/1/job/11",
           "steps":[{"name":"Checkout","status":"completed","conclusion":"success","number":1}]},
          {"id":12,"name":"Test","status":"completed","conclusion":"failure","html_url":"https://github.com/acme/web/actions/runs/1/job/12",
           "steps":[{"name":"Set up","status":"completed","conclusion":"success","number":1},
                    {"name":"Run tests","status":"completed","conclusion":"failure","number":2},
                    {"name":"Upload","status":"completed","conclusion":"skipped","number":3}]},
          {"id":13,"name":"Deploy","status":"completed","conclusion":"skipped","html_url":"https://github.com/acme/web/actions/runs/1/job/13"}
        ]}
        """;

    private static JobInfo J(long id, RunState state, string name = "job") => new(id, name, state, false, "", "");

    [Fact]
    public void Jobs_are_parsed_with_the_failed_step()
    {
        using var doc = JsonDocument.Parse(JobsJson);

        var jobs = GitHubSource.ParseJobs(doc.RootElement);

        Assert.Equal(new[] { "Build", "Test", "Deploy" }, jobs.Select(j => j.Name));
        Assert.Equal(RunState.Success, jobs[0].State);
        Assert.Equal("", jobs[0].FailedStep);
        Assert.Equal(RunState.Failure, jobs[1].State);
        Assert.Equal("Run tests", jobs[1].FailedStep);
        Assert.Equal("https://github.com/acme/web/actions/runs/1/job/12", jobs[1].Url);
        Assert.True(jobs[2].Skipped);
        Assert.Equal("Skipped", JobLogic.Words(jobs[2]));
    }

    [Fact]
    public void Summary_counts_jobs_and_names_the_failed_step()
    {
        using var doc = JsonDocument.Parse(JobsJson);
        var jobs = GitHubSource.ParseJobs(doc.RootElement);

        Assert.Equal("3 jobs: 1 passed, 1 failed, 1 skipped. Test failed at step Run tests.", JobLogic.Summary(jobs));
        Assert.Equal("No jobs yet.", JobLogic.Summary(Array.Empty<JobInfo>()));
    }

    [Fact]
    public void More_jobs_count_uses_the_total_from_GitHub()
    {
        // A matrix run with 250 jobs: GitHub returns the first 100 and total_count 250.
        var page = string.Join(",", Enumerable.Range(1, 100).Select(i =>
            $$"""{"id":{{i}},"name":"test ({{i}})","status":"completed","conclusion":"success","html_url":"u"}"""));
        using var doc = JsonDocument.Parse($$"""{"total_count":250,"jobs":[{{page}}]}""");
        var jobs = GitHubSource.ParseJobs(doc.RootElement);
        var total = GitHubSource.TotalCount(doc.RootElement);

        var (shown, more) = JobLogic.ForDisplay(jobs, 10, total);

        Assert.Equal(250, total);
        Assert.Equal(10, shown.Count);
        Assert.Equal(240, more);
        Assert.EndsWith("150 more jobs on GitHub.", JobLogic.Summary(jobs, total), StringComparison.Ordinal);

        // Few jobs read but more on GitHub; and an unknown total falls back to the jobs read.
        Assert.Equal(98, JobLogic.ForDisplay(jobs.Take(2).ToList(), 10, 100).More);
        Assert.Equal(0, JobLogic.ForDisplay(jobs.Take(2).ToList(), 10).More);
    }

    [Fact]
    public void Jobs_are_outdated_when_the_run_changes()
    {
        var running = new RunInfo(1, "web", "CI", "main", "push", "dev", RunState.Running, Now, Now, "u");

        Assert.False(JobLogic.Outdated(running, running with { }));
        Assert.True(JobLogic.Outdated(running, running with { State = RunState.Failure }));
        Assert.True(JobLogic.Outdated(running, running with { Updated = Now.AddMinutes(1) }));
        Assert.True(JobLogic.Outdated(running, running with { Id = 2 }));
    }

    [Fact]
    public void Long_job_lists_keep_failed_and_running_jobs_in_order()
    {
        var jobs = Enumerable.Range(1, 12).Select(i => J(i, RunState.Success)).ToList();
        jobs[10] = J(11, RunState.Failure);
        jobs[11] = J(12, RunState.Running);

        var (shown, more) = JobLogic.ForDisplay(jobs, 4);

        Assert.Equal(new long[] { 1, 2, 11, 12 }, shown.Select(j => j.Id));
        Assert.Equal(8, more);
        Assert.Equal(3, JobLogic.ForDisplay(jobs.Take(3).ToList(), 4).Shown.Count);
    }

    [Fact]
    public async Task Jobs_are_read_only_on_request_with_one_call()
    {
        var handler = new FakeHandler((req, _) => req.RequestUri!.PathAndQuery switch
        {
            "/user" => FakeHandler.Json("""{"login":"me"}"""),
            "/users/acme" => FakeHandler.Json("""{"login":"acme","type":"Organization"}"""),
            "/repos/acme/web/actions/runs?per_page=5" => FakeHandler.Json($$"""
                {"workflow_runs":[{"id":1,"name":"CI","head_branch":"main","event":"push","actor":{"login":"dev"},
                 "status":"completed","conclusion":"failure","created_at":"{{Now.AddMinutes(-9):O}}","updated_at":"{{Now.AddMinutes(-5):O}}",
                 "run_started_at":"{{Now.AddMinutes(-8):O}}","html_url":"https://github.com/acme/web/actions/runs/1"}]}
                """),
            "/repos/acme/web/actions/runs/1/jobs?per_page=100" => FakeHandler.Json(JobsJson),
            var p when p.StartsWith("/orgs/acme/actions/runners", StringComparison.Ordinal) => FakeHandler.Json("""{"runners":[]}"""),
            _ => FakeHandler.Status(HttpStatusCode.NotFound),
        });
        var clock = new FakeClock { Now = Now };
        var api = new ApiClient(new FakeTokens("t"), new ResponseCache(null), handler, clock.Delay, () => clock.Now);
        var source = new GitHubSource(new AppConfig { Owner = "acme", Repos = new() { "web" } }, api, () => Now);

        var s = await source.FetchAsync(default);
        Assert.DoesNotContain(handler.Requests, r => r.RequestUri!.AbsolutePath.EndsWith("/jobs", StringComparison.Ordinal));
        var run = Assert.Single(s.Runs);
        Assert.Equal(Now.AddMinutes(-8), run.Started);
        Assert.Equal("dev", s.Insights.BrokenBy(run)!.FirstFailure.Actor);

        var before = handler.Requests.Count;
        var result = await source.FetchJobsAsync(run, default);

        Assert.Null(result.Error);
        Assert.Equal(3, result.Jobs.Count);
        Assert.Equal(3, result.Total);
        Assert.Equal(before + 1, handler.Requests.Count);
        Assert.Equal(1, handler.MaxConcurrent);
    }

    [Fact]
    public async Task A_failed_jobs_request_gives_a_message_and_does_not_throw()
    {
        var handler = new FakeHandler((req, _) => req.RequestUri!.PathAndQuery switch
        {
            "/user" => FakeHandler.Json("""{"login":"me"}"""),
            "/users/acme" => FakeHandler.Json("""{"login":"acme","type":"Organization"}"""),
            "/repos/acme/web/actions/runs?per_page=5" => FakeHandler.Json("""{"workflow_runs":[]}"""),
            var p when p.StartsWith("/orgs/acme/actions/runners", StringComparison.Ordinal) => FakeHandler.Json("""{"runners":[]}"""),
            _ => FakeHandler.Status(HttpStatusCode.NotFound),
        });
        var clock = new FakeClock { Now = Now };
        var api = new ApiClient(new FakeTokens("t"), new ResponseCache(null), handler, clock.Delay, () => clock.Now);
        var source = new GitHubSource(new AppConfig { Owner = "acme", Repos = new() { "web" } }, api, () => Now);
        var run = new RunInfo(1, "web", "CI", "main", "push", "dev", RunState.Failure, Now, Now, "u");

        Assert.NotNull((await source.FetchJobsAsync(run, default)).Error); // before the first refresh
        await source.FetchAsync(default);
        var result = await source.FetchJobsAsync(run, default);

        Assert.Equal("GitHub did not show the jobs of this run.", result.Error);
        Assert.Empty(result.Jobs);
    }
}

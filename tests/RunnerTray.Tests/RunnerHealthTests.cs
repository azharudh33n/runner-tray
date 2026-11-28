using System.Text.Json;
using Xunit;

namespace RunnerTray.Tests;

public class RunnerHealthTests
{
    private static readonly DateTimeOffset T = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);

    private static RunnerInfo Runner(string name, bool online, bool busy = false, params string[] labels) => new(name, online, busy, labels);

    private static RunInfo Queued(long id, int minutesAgo, string status = "queued", string repo = "api") =>
        new(id, repo, "CI", "main", "push", "jlee", RunState.Queued, T.AddMinutes(-minutesAgo), T, $"https://github.com/acme/{repo}/actions/runs/{id}")
        {
            Status = status,
        };

    private static Snapshot S(IEnumerable<RunnerInfo>? runners = null, IEnumerable<RunInfo>? runs = null) =>
        new("acme", true, (runs ?? Array.Empty<RunInfo>()).ToList(), (runners ?? Array.Empty<RunnerInfo>()).ToList(), null, T);

    private static AppConfig Config(Action<AppConfig>? change = null)
    {
        var config = new AppConfig();
        change?.Invoke(config);
        return config;
    }

    /// <summary>Evaluates the steps in order, each at its time; returns the alerts of every step.</summary>
    private static List<IReadOnlyList<RunnerAlert>> Steps(AppConfig config, params (int Minute, Snapshot Snapshot, IReadOnlyList<LocalJob>? Local, bool Quiet)[] steps)
    {
        var memory = RunnerHealthMemory.Empty;
        var all = new List<IReadOnlyList<RunnerAlert>>();
        foreach (var (minute, snapshot, local, quiet) in steps)
        {
            var result = RunnerHealth.Evaluate(memory, snapshot, local, config, T.AddMinutes(minute), quiet);
            memory = result.Memory;
            all.Add(result.Alerts);
        }

        return all;
    }

    private static (int, Snapshot, IReadOnlyList<LocalJob>?, bool) At(int minute, Snapshot snapshot, IReadOnlyList<LocalJob>? local = null, bool quiet = false) =>
        (minute, snapshot, local, quiet);

    [Fact]
    public void First_load_gives_no_alerts()
    {
        var local = new[] { new LocalJob("build-01", "api", "Build", T.AddMinutes(-3)) };
        var result = RunnerHealth.Evaluate(RunnerHealthMemory.Empty,
            S(new[] { Runner("r1", false) }, new[] { Queued(1, 60) }), local, Config(), T, false);

        Assert.Empty(result.Alerts);
        Assert.True(result.Memory.Loaded);
    }

    [Fact]
    public void Runner_offline_longer_than_the_limit_alerts_once()
    {
        var online = S(new[] { Runner("r1", true, false, "linux-x64") });
        var offline = S(new[] { Runner("r1", false, false, "linux-x64") });

        var alerts = Steps(Config(), At(0, online), At(1, offline), At(4, offline), At(7, offline), At(8, offline), At(30, offline));

        Assert.Empty(alerts[1]);
        Assert.Empty(alerts[2]); // 3 minutes: under the 5-minute limit
        var alert = Assert.Single(alerts[3]);
        Assert.Equal(RunnerAlertKind.Offline, alert.Kind);
        Assert.Equal("r1", alert.Name);
        Assert.Equal(TimeSpan.FromMinutes(6), alert.For);
        Assert.Equal(new[] { "linux-x64" }, alert.Labels);
        Assert.Empty(alerts[4]);
        Assert.Empty(alerts[5]);
    }

    [Fact]
    public void Runner_offline_since_start_was_not_online_before_and_never_alerts()
    {
        var offline = S(new[] { Runner("r1", false) });

        var alerts = Steps(Config(), At(0, offline), At(10, offline), At(60, offline));

        Assert.All(alerts, Assert.Empty);
    }

    [Fact]
    public void Back_online_is_told_once_after_an_offline_alert()
    {
        var online = S(new[] { Runner("r1", true) });
        var offline = S(new[] { Runner("r1", false) });

        var alerts = Steps(Config(), At(0, online), At(1, offline), At(7, offline), At(9, online), At(10, online));

        Assert.Equal(RunnerAlertKind.Offline, Assert.Single(alerts[2]).Kind);
        var back = Assert.Single(alerts[3]);
        Assert.Equal(RunnerAlertKind.BackOnline, back.Kind);
        Assert.Equal("r1 is back online.", RunnerHealth.Line(back));
        Assert.Empty(alerts[4]);
    }

    [Fact]
    public void Short_offline_without_an_alert_gives_no_back_online()
    {
        var online = S(new[] { Runner("r1", true) });
        var offline = S(new[] { Runner("r1", false) });

        var alerts = Steps(Config(), At(0, online), At(1, offline), At(3, online));

        Assert.All(alerts, Assert.Empty);
    }

    [Fact]
    public void A_new_offline_incident_alerts_again()
    {
        var online = S(new[] { Runner("r1", true) });
        var offline = S(new[] { Runner("r1", false) });

        var alerts = Steps(Config(), At(0, online), At(1, offline), At(7, offline), At(8, online), At(9, offline), At(20, offline));

        Assert.Equal(RunnerAlertKind.Offline, Assert.Single(alerts[2]).Kind);
        Assert.Equal(RunnerAlertKind.Offline, Assert.Single(alerts[5]).Kind);
    }

    [Fact]
    public void Paused_or_quiet_alerts_are_not_shown_later()
    {
        var online = S(new[] { Runner("r1", true) });
        var offline = S(new[] { Runner("r1", false) });
        var paused = Config(c => c.NotificationsPausedUntil = T.AddMinutes(8));

        var alerts = Steps(paused, At(0, online), At(1, offline), At(7, offline), At(9, offline), At(10, online));

        Assert.All(alerts, Assert.Empty); // no burst when the pause ends, and no "back online" for an alert never shown

        var quiet = Steps(Config(), At(0, online), At(1, offline), At(7, offline, quiet: true), At(9, offline));
        Assert.All(quiet, Assert.Empty);
    }

    [Fact]
    public void Offline_alert_can_be_turned_off_and_uses_the_limit_from_the_settings()
    {
        var online = S(new[] { Runner("r1", true) });
        var offline = S(new[] { Runner("r1", false) });

        var off = Steps(Config(c => c.AlertRunnerOffline = false), At(0, online), At(1, offline), At(30, offline));
        Assert.All(off, Assert.Empty);

        var longer = Steps(Config(c => c.RunnerOfflineMinutes = 20), At(0, online), At(1, offline), At(10, offline), At(21, offline));
        Assert.Empty(longer[2]);
        Assert.Single(longer[3]);
    }

    [Fact]
    public void Runner_removed_from_the_list_is_forgotten_without_an_alert()
    {
        var online = S(new[] { Runner("r1", true) });

        var alerts = Steps(Config(), At(0, online), At(1, S()), At(10, S()));

        Assert.All(alerts, Assert.Empty);
    }

    [Fact]
    public void Run_waiting_longer_than_the_limit_alerts_once()
    {
        var alerts = Steps(Config(),
            At(0, S(runs: new[] { Queued(1, 2) })),
            At(5, S(runs: new[] { Queued(1, 2) })),
            At(9, S(runs: new[] { Queued(1, 2) })),
            At(10, S(runs: new[] { Queued(1, 2) })));

        Assert.Empty(alerts[1]); // waited 7 minutes
        var alert = Assert.Single(alerts[2]);
        Assert.Equal(RunnerAlertKind.JobWaiting, alert.Kind);
        Assert.Equal(1, alert.Run!.Id);
        Assert.Equal(TimeSpan.FromMinutes(11), alert.For);
        Assert.Empty(alerts[3]);
    }

    [Fact]
    public void Run_already_waiting_too_long_at_the_first_load_does_not_alert()
    {
        var alerts = Steps(Config(), At(0, S(runs: new[] { Queued(1, 60) })), At(1, S(runs: new[] { Queued(1, 60) })));

        Assert.All(alerts, Assert.Empty);
    }

    [Fact]
    public void Runs_waiting_for_approval_or_concurrency_are_not_waiting_for_a_runner()
    {
        var runs = new[] { Queued(1, 2, "waiting"), Queued(2, 2, "pending"), Queued(3, 2, "requested") };

        var alerts = Steps(Config(), At(0, S(runs: runs)), At(20, S(runs: runs)));

        Assert.Equal(3, Assert.Single(alerts[1]).Run!.Id);
        Assert.Equal(new long[] { 3 }, RunnerHealth.WaitingTooLong(runs, 10, T.AddMinutes(20)).Select(r => r.Id));
    }

    [Fact]
    public void Waiting_alert_can_be_turned_off()
    {
        var runs = new[] { Queued(1, 2) };

        var alerts = Steps(Config(c => c.AlertJobWaiting = false), At(0, S(runs: runs)), At(20, S(runs: runs)));

        Assert.All(alerts, Assert.Empty);
    }

    [Fact]
    public void Container_that_stops_during_a_job_alerts_once()
    {
        IReadOnlyList<LocalJob> busy = new[] { new LocalJob("build-01", "api", "Build", T.AddMinutes(-2)), new LocalJob("build-02", null, null, null) };
        IReadOnlyList<LocalJob> gone = Array.Empty<LocalJob>();

        var alerts = Steps(Config(), At(0, S(), busy), At(1, S(), gone), At(2, S(), gone));

        var alert = Assert.Single(alerts[1]); // build-02 was idle: no alert for it
        Assert.Equal(RunnerAlertKind.ContainerStopped, alert.Kind);
        Assert.Equal("build-01 on this PC stopped while running api: Build.", RunnerHealth.Line(alert));
        Assert.Empty(alerts[2]);
    }

    [Fact]
    public void Container_that_finishes_its_job_or_cannot_be_read_does_not_alert()
    {
        IReadOnlyList<LocalJob> busy = new[] { new LocalJob("build-01", "api", "Build", T) };
        IReadOnlyList<LocalJob> idle = new[] { new LocalJob("build-01", null, null, null) };

        Assert.All(Steps(Config(), At(0, S(), busy), At(1, S(), idle)), Assert.Empty);

        // Unknown (Docker not reachable), then gone: still told, because it was busy when last seen.
        var unknown = Steps(Config(), At(0, S(), busy), At(1, S(), null), At(2, S(), Array.Empty<LocalJob>()));
        Assert.Empty(unknown[1]);
        Assert.Single(unknown[2]);

        Assert.All(Steps(Config(c => c.AlertContainerStopped = false), At(0, S(), busy), At(1, S(), Array.Empty<LocalJob>())), Assert.Empty);
    }

    [Fact]
    public void Summary_counts_runners_per_label_with_offline_groups_first()
    {
        var runners = new[]
        {
            Runner("a", true, true, "linux-x64"),
            Runner("b", true, true, "linux-x64"),
            Runner("c", true, false, "linux-x64"),
            Runner("d", false, false, "linux-x64"),
            Runner("e", true, false, "gpu", "cuda-12"),
            Runner("f", true, false),
        };

        var groups = RunnerHealth.Summarize(runners);

        Assert.Equal(new[] { "linux-x64: 2 busy, 1 idle, 1 offline", "gpu, cuda-12: 1 idle", "self-hosted: 1 idle" }, groups.Select(g => g.Text));
        Assert.Empty(RunnerHealth.Summarize(Array.Empty<RunnerInfo>()));
    }

    [Fact]
    public void One_alert_gives_one_balloon_with_a_link()
    {
        var waiting = new RunnerAlert(RunnerAlertKind.JobWaiting, "api", TimeSpan.FromMinutes(12)) { Run = Queued(7, 12), Labels = new[] { "gpu" } };
        var offline = new RunnerAlert(RunnerAlertKind.Offline, "r1", TimeSpan.FromMinutes(65));

        var one = RunnerHealth.Message(new[] { waiting }, S())!;
        Assert.Equal("Job waiting for a runner", one.Title);
        Assert.Equal("api · CI has waited 12 minutes for a runner. Labels: gpu.", one.Text);
        Assert.Equal("https://github.com/acme/api/actions/runs/7", one.Url);
        Assert.True(one.Warning);

        var runnerPage = RunnerHealth.Message(new[] { offline }, S())!;
        Assert.Equal("r1 has been offline for 1 hour 5 minutes.", runnerPage.Text);
        Assert.Equal("https://github.com/organizations/acme/settings/actions/runners", runnerPage.Url);

        Assert.Null(RunnerHealth.Message(Array.Empty<RunnerAlert>(), S()));
    }

    [Fact]
    public void Several_alerts_come_as_one_balloon()
    {
        var alerts = Enumerable.Range(1, 5).Select(i => new RunnerAlert(RunnerAlertKind.Offline, $"r{i}", TimeSpan.FromMinutes(6))).ToList();

        var message = RunnerHealth.Message(alerts, S())!;

        Assert.Equal("5 runner alerts", message.Title);
        Assert.Equal(4, message.Text.Split('\n').Length);
        Assert.EndsWith("And 2 more.", message.Text, StringComparison.Ordinal);

        var good = RunnerHealth.Message(new[] { new RunnerAlert(RunnerAlertKind.BackOnline, "r1", TimeSpan.Zero) }, S())!;
        Assert.False(good.Warning);
    }

    [Fact]
    public void Minutes_are_said_in_words()
    {
        Assert.Equal("1 minute", RunnerHealth.Minutes(TimeSpan.FromSeconds(20)));
        Assert.Equal("12 minutes", RunnerHealth.Minutes(TimeSpan.FromMinutes(12.7)));
        Assert.Equal("2 hours", RunnerHealth.Minutes(TimeSpan.FromHours(2)));
        Assert.Equal("1 hour 1 minute", RunnerHealth.Minutes(TimeSpan.FromMinutes(61)));
    }

    [Fact]
    public void Waiting_labels_come_from_queued_jobs_without_default_labels()
    {
        using var doc = JsonDocument.Parse("""
            {"total_count":2,"jobs":[
              {"id":1,"name":"Build","status":"completed","conclusion":"success","html_url":"u","labels":["ubuntu-latest"]},
              {"id":2,"name":"Test","status":"queued","conclusion":null,"html_url":"u","labels":["self-hosted","linux","x64","gpu"]}]}
            """);
        var jobs = GitHubSource.ParseJobs(doc.RootElement);

        Assert.Equal(new[] { "ubuntu-latest" }, jobs[0].Labels);
        Assert.Equal(new[] { "gpu" }, RunnerHealth.WaitingLabels(new JobsResult(jobs, null)));

        var onlyDefault = new[] { new JobInfo(3, "x", RunState.Queued, false, "", "") { Labels = new[] { "self-hosted" } } };
        Assert.Equal(new[] { "self-hosted" }, RunnerHealth.WaitingLabels(new JobsResult(onlyDefault, null)));
        Assert.Empty(RunnerHealth.WaitingLabels(JobsResult.Failed("no access")));
    }

    [Fact]
    public void Run_status_word_is_read_from_GitHub()
    {
        using var doc = JsonDocument.Parse("""
            {"id":1,"name":"Deploy","head_branch":"main","event":"push","status":"waiting","conclusion":null,
             "created_at":"2026-11-28T11:00:00Z","updated_at":"2026-11-28T11:00:00Z","html_url":"u"}
            """);

        var run = GitHubSource.ParseRun("api", doc.RootElement);

        Assert.Equal(RunState.Queued, run.State);
        Assert.Equal("waiting", run.Status);
        Assert.False(RunnerHealth.WaitsForRunner(run));
    }

    [Fact]
    public void Alert_settings_have_safe_defaults_and_ranges()
    {
        var config = new AppConfig();
        Assert.True(config.AlertRunnerOffline);
        Assert.Equal(5, config.RunnerOfflineMinutes);
        Assert.True(config.AlertJobWaiting);
        Assert.Equal(10, config.JobWaitingMinutes);
        Assert.True(config.AlertContainerStopped);

        config.RunnerOfflineMinutes = 0;
        config.JobWaitingMinutes = 100_000;
        config.Normalize();
        Assert.Equal(1, config.RunnerOfflineMinutes);
        Assert.Equal(AppConfig.MaxAlertMinutes, config.JobWaitingMinutes);
    }

    [Fact]
    public void Old_config_files_load_with_runner_alerts_on()
    {
        var path = Path.Combine(Path.GetTempPath(), $"runnertray-test-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, """{ "dockerWorkDir": "/w", "jobWaitingMinutes": 30 }""");
            var config = AppConfig.Load(path);
            Assert.Null(config.LoadError);
            Assert.True(config.AlertRunnerOffline);
            Assert.Equal(5, config.RunnerOfflineMinutes);
            Assert.Equal(30, config.JobWaitingMinutes);
            Assert.True(config.AlertContainerStopped);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Demo_data_has_an_offline_runner_and_a_run_waiting_too_long()
    {
        var demo = new DemoSource();
        var snapshot = await demo.FetchAsync(default);

        Assert.Contains(RunnerHealth.Summarize(snapshot.Runners), g => g.Offline > 0);
        var waiting = Assert.Single(RunnerHealth.WaitingTooLong(snapshot.Runs, 10, DateTimeOffset.Now));
        var jobs = await demo.FetchJobsAsync(waiting, default);
        Assert.Equal(new[] { "linux-arm64" }, RunnerHealth.WaitingLabels(jobs));
    }
}

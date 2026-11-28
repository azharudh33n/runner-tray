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

    /// <summary>Runs the steps as TrayApp does: evaluate, take the stopped containers that are due, check them on GitHub.</summary>
    private sealed class ContainerSim
    {
        public RunnerHealthMemory Memory { get; private set; } = RunnerHealthMemory.Empty;

        public AppConfig Config { get; set; } = new();

        public int Reads { get; private set; }

        /// <summary>The jobs GitHub returns for a run now.</summary>
        public JobInfo[] Jobs { get; set; } = Array.Empty<JobInfo>();

        public async Task<List<RunnerAlert>> StepAsync(int minute, IReadOnlyList<LocalJob>? local, params RunInfo[] runs)
        {
            var now = T.AddMinutes(minute);
            var result = RunnerHealth.Evaluate(Memory, S(runs: runs), local, Config, now, false);
            var (memory, due) = RunnerHealth.TakeStopped(result.Memory, now);
            Memory = memory;
            var alerts = result.Alerts.ToList();
            alerts.AddRange(await RunnerHealth.ResolveStoppedAsync(due, runs, _ =>
            {
                Reads++;
                return Task.FromResult(new JobsResult(Jobs, null));
            }, now));
            return alerts;
        }
    }

    private static readonly LocalJob Busy = new("ci-job-1", "api", "Build", T.AddMinutes(-2)) { Id = "aaa" };

    /// <summary>The same container name, a new container (ephemeral runner), waiting for a job.</summary>
    private static readonly LocalJob Replaced = new("ci-job-1", null, null, null) { Id = "bbb" };

    private static RunInfo Run(RunState state, int updated = 0) =>
        new(5, "api", "CI", "main", "push", "jlee", state, T.AddMinutes(-3), T.AddMinutes(updated), "https://github.com/acme/api/actions/runs/5");

    private static JobInfo Job(RunState state, string failedStep = "", string name = "Build") => new(51, name, state, false, failedStep, "u");

    [Fact]
    public async Task Ephemeral_container_that_exits_after_its_job_finished_does_not_alert()
    {
        // Single-job run: the run's state is enough, no request.
        var sim = new ContainerSim();
        Assert.Empty(await sim.StepAsync(0, new[] { Busy }, Run(RunState.Running)));
        Assert.Empty(await sim.StepAsync(1, new[] { Replaced }, Run(RunState.Success, 1)));
        Assert.Empty(await sim.StepAsync(2, new[] { Replaced }, Run(RunState.Success, 1)));
        Assert.Empty(await sim.StepAsync(3, Array.Empty<LocalJob>(), Run(RunState.Success, 1)));
        Assert.Equal(0, sim.Reads);
        Assert.Empty(sim.Memory.Stopped);

        // Run with more jobs, still running: one jobs request says the container's job passed.
        var multi = new ContainerSim { Jobs = new[] { Job(RunState.Success), Job(RunState.Running, name: "Deploy") } };
        await multi.StepAsync(0, new[] { Busy }, Run(RunState.Running));
        await multi.StepAsync(1, Array.Empty<LocalJob>(), Run(RunState.Running));
        Assert.Empty(await multi.StepAsync(2, Array.Empty<LocalJob>(), Run(RunState.Running)));
        Assert.Equal(1, multi.Reads);

        // A job that failed at a step is a normal end too.
        var failed = new ContainerSim { Jobs = new[] { Job(RunState.Failure, "Run tests") } };
        await failed.StepAsync(0, new[] { Busy }, Run(RunState.Running));
        await failed.StepAsync(1, new[] { Replaced }, Run(RunState.Failure, 1));
        Assert.Empty(await failed.StepAsync(2, new[] { Replaced }, Run(RunState.Failure, 1)));
    }

    [Fact]
    public async Task Container_that_exits_while_its_job_runs_alerts_once()
    {
        var sim = new ContainerSim { Jobs = new[] { Job(RunState.Running) } };

        Assert.Empty(await sim.StepAsync(0, new[] { Busy }, Run(RunState.Running)));
        Assert.Empty(await sim.StepAsync(1, Array.Empty<LocalJob>(), Run(RunState.Running))); // not checked before StopGrace
        Assert.Equal(0, sim.Reads);
        var alert = Assert.Single(await sim.StepAsync(2, Array.Empty<LocalJob>(), Run(RunState.Running)));
        Assert.Equal(RunnerAlertKind.ContainerStopped, alert.Kind);
        Assert.Equal("ci-job-1 on this PC stopped before its job finished: api: Build.", RunnerHealth.Line(alert));
        Assert.Equal("https://github.com/acme/api/actions/runs/5", RunnerHealth.Message(new[] { alert }, S())!.Url);

        // GitHub later fails the job (runner lost): no second alert, no more requests.
        sim.Jobs = new[] { Job(RunState.Failure) };
        Assert.Empty(await sim.StepAsync(3, Array.Empty<LocalJob>(), Run(RunState.Failure, 3)));
        Assert.Empty(await sim.StepAsync(15, Array.Empty<LocalJob>(), Run(RunState.Failure, 3)));
        Assert.Equal(1, sim.Reads);
    }

    [Fact]
    public async Task Container_whose_job_ends_as_failed_without_a_failed_step_alerts_once()
    {
        // Replaced by a new container with the same name, and GitHub already failed the job: the runner was lost.
        var sim = new ContainerSim { Jobs = new[] { Job(RunState.Failure) } };

        await sim.StepAsync(0, new[] { Busy }, Run(RunState.Running));
        Assert.Empty(await sim.StepAsync(1, new[] { Replaced }, Run(RunState.Running)));
        Assert.Single(await sim.StepAsync(2, new[] { Replaced }, Run(RunState.Failure, 2)));
        Assert.Empty(await sim.StepAsync(3, new[] { Replaced }, Run(RunState.Failure, 2)));
        Assert.Equal(1, sim.Reads);
    }

    [Fact]
    public async Task Container_whose_job_cannot_be_matched_stays_silent()
    {
        // No run of the repository.
        var noRun = new ContainerSim { Jobs = new[] { Job(RunState.Running) } };
        await noRun.StepAsync(0, new[] { Busy });
        await noRun.StepAsync(1, Array.Empty<LocalJob>());
        Assert.Empty(await noRun.StepAsync(2, Array.Empty<LocalJob>()));
        Assert.Equal(0, noRun.Reads);

        // The run has no job with that name.
        var noJob = new ContainerSim { Jobs = new[] { Job(RunState.Running, name: "Lint") } };
        await noJob.StepAsync(0, new[] { Busy }, Run(RunState.Running));
        await noJob.StepAsync(1, Array.Empty<LocalJob>(), Run(RunState.Running));
        Assert.Empty(await noJob.StepAsync(2, Array.Empty<LocalJob>(), Run(RunState.Running)));
        Assert.Equal(1, noJob.Reads);
    }

    [Fact]
    public async Task Container_that_stays_and_goes_idle_is_not_stopped()
    {
        var sim = new ContainerSim { Jobs = new[] { Job(RunState.Running) } };
        var idle = new LocalJob("ci-job-1", null, null, null) { Id = "aaa" }; // the same container: a long-lived runner

        await sim.StepAsync(0, new[] { Busy }, Run(RunState.Running));
        await sim.StepAsync(1, new[] { idle }, Run(RunState.Running));
        Assert.Empty(await sim.StepAsync(5, new[] { idle }, Run(RunState.Running)));
        Assert.Empty(sim.Memory.Stopped);
        Assert.Equal(0, sim.Reads);
    }

    [Fact]
    public async Task Container_check_waits_while_docker_cannot_be_read_and_can_be_turned_off()
    {
        var sim = new ContainerSim { Jobs = new[] { Job(RunState.Running) } };
        await sim.StepAsync(0, new[] { Busy }, Run(RunState.Running));
        Assert.Empty(await sim.StepAsync(1, null, Run(RunState.Running))); // unknown: not stopped
        Assert.Empty(await sim.StepAsync(2, Array.Empty<LocalJob>(), Run(RunState.Running)));
        Assert.Single(await sim.StepAsync(3, Array.Empty<LocalJob>(), Run(RunState.Running)));

        var off = new ContainerSim { Config = Config(c => c.AlertContainerStopped = false), Jobs = new[] { Job(RunState.Running) } };
        await off.StepAsync(0, new[] { Busy }, Run(RunState.Running));
        await off.StepAsync(1, Array.Empty<LocalJob>(), Run(RunState.Running));
        Assert.Empty(await off.StepAsync(2, Array.Empty<LocalJob>(), Run(RunState.Running)));
        Assert.Equal(0, off.Reads);
    }

    [Fact]
    public void Owner_change_is_a_first_load()
    {
        var config = Config();
        var acme = RunnerHealth.Evaluate(RunnerHealthMemory.Empty, S(new[] { Runner("r1", true) }), null, config, T, false);
        var globex = new Snapshot("globex", true, new[] { Queued(1, 60) }, new[] { Runner("r1", false) }, null, T);

        var first = RunnerHealth.Evaluate(acme.Memory, globex, null, config, T.AddMinutes(10), false);
        var next = RunnerHealth.Evaluate(first.Memory, globex, null, config, T.AddMinutes(20), false);

        Assert.Empty(first.Alerts); // the run already waits 70 minutes, and globex's r1 was never seen online
        Assert.Empty(next.Alerts);
        Assert.Contains(1L, first.Memory.WaitingAlerted);
    }

    [Fact]
    public void Unrelated_setting_change_keeps_the_memory_and_an_offline_runner_still_alerts()
    {
        var online = S(new[] { Runner("r1", true) });
        var offline = S(new[] { Runner("r1", false) });
        var before = Config();
        var after = Config(c =>
        {
            c.Theme = ThemeModes.Light;
            c.Hotkey = "Ctrl+Alt+R";
            c.NotifyOnSuccess = true;
            c.HidePassingRuns = true;
            c.RefreshSeconds = 120;
        });

        var first = RunnerHealth.Evaluate(RunnerHealthMemory.Empty, online, null, before, T, false);
        var gone = RunnerHealth.Evaluate(first.Memory, offline, null, before, T.AddMinutes(1), false);
        var alert = RunnerHealth.Evaluate(gone.Memory, offline, null, after, T.AddMinutes(7), false);

        Assert.Equal(RunnerHealth.Scope(online, before), RunnerHealth.Scope(online, after));
        Assert.Equal(RunnerAlertKind.Offline, Assert.Single(alert.Alerts).Kind);
    }

    [Fact]
    public void Runner_alert_setting_change_is_a_first_load()
    {
        var runs = new[] { Queued(1, 2) };
        var before = RunnerHealth.Evaluate(RunnerHealthMemory.Empty, S(runs: runs), null, Config(), T, false);

        // The limit goes from 10 to 5 minutes: the run waits 8 minutes, but it was already waiting when the setting changed.
        var after = RunnerHealth.Evaluate(before.Memory, S(runs: runs), null, Config(c => c.JobWaitingMinutes = 5), T.AddMinutes(6), false);

        Assert.Empty(after.Alerts);
    }

    [Fact]
    public async Task Turning_off_the_container_alert_drops_containers_waiting_for_their_check()
    {
        var sim = new ContainerSim { Jobs = new[] { Job(RunState.Running) } };
        await sim.StepAsync(0, new[] { Busy }, Run(RunState.Running));
        await sim.StepAsync(1, Array.Empty<LocalJob>(), Run(RunState.Running));
        Assert.Single(sim.Memory.Stopped);

        sim.Config = Config(c => c.AlertContainerStopped = false);
        Assert.Empty(await sim.StepAsync(2, Array.Empty<LocalJob>(), Run(RunState.Running)));
        Assert.Empty(sim.Memory.Stopped);
        Assert.Equal(0, sim.Reads);
    }

    [Fact]
    public async Task Docker_label_change_does_not_alert()
    {
        var sim = new ContainerSim { Config = Config(c => c.DockerJobLabel = "ci=old"), Jobs = new[] { Job(RunState.Running) } };
        await sim.StepAsync(0, new[] { Busy }, Run(RunState.Running));

        // The new label shows other containers; the old busy ones are not "stopped", their jobs still run.
        sim.Config = Config(c => c.DockerJobLabel = "ci=new");
        var other = new LocalJob("box-1", null, null, null) { Id = "ccc" };
        Assert.Empty(await sim.StepAsync(1, new[] { other }, Run(RunState.Running)));
        Assert.Empty(await sim.StepAsync(2, new[] { other }, Run(RunState.Running)));
        Assert.Empty(await sim.StepAsync(5, new[] { other }, Run(RunState.Running)));
        Assert.Equal(0, sim.Reads);
    }

    [Fact]
    public void Container_job_is_matched_to_the_run_that_was_active_when_it_started()
    {
        var job = new LocalJob("c", "api", "Build", T);
        var old = new RunInfo(1, "api", "CI", "main", "push", "x", RunState.Success, T.AddMinutes(-30), T.AddMinutes(-20), "u1");
        var current = new RunInfo(2, "api", "CI", "main", "push", "x", RunState.Running, T.AddMinutes(-1), T, "u2");
        var later = new RunInfo(3, "api", "CI", "main", "push", "x", RunState.Queued, T.AddMinutes(10), T.AddMinutes(10), "u3");
        var other = new RunInfo(4, "web", "CI", "main", "push", "x", RunState.Running, T.AddMinutes(-1), T, "u4");

        Assert.Equal(2, RunnerHealth.MatchRun(job, new[] { old, current, later, other })!.Id);
        Assert.Null(RunnerHealth.MatchRun(job, new[] { old, later, other }));
        Assert.Null(RunnerHealth.MatchRun(new LocalJob("c", null, "Build", T), new[] { current }));
    }

    [Fact]
    public void Queued_run_says_how_long_it_has_waited()
    {
        Assert.Equal("waiting 14 min", RunnerHealth.WaitingText(Queued(1, 14), T));
        Assert.Equal("waiting 2 h 5 min", RunnerHealth.WaitingText(Queued(1, 125), T));
        Assert.Equal("", RunnerHealth.WaitingText(Run(RunState.Running), T));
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

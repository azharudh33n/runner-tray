using Xunit;

namespace RunnerTray.Tests;

/// <summary>Noise control (mute people, bots and events), "is a notification allowed now", and the toast buttons.</summary>
public class NotificationNoiseTests
{
    private static readonly DateTimeOffset T = new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);

    private static RunInfo R(long id, RunState state, int minutes = 0, string repo = "api", string wf = "CI", string actor = "jlee", string ev = "push") =>
        new(id, repo, wf, "main", ev, actor, state, T.AddMinutes(minutes), T.AddMinutes(minutes + 1), $"https://github.com/acme/{repo}/actions/runs/{id}");

    private static Snapshot S(params RunInfo[] runs) => new("acme", true, runs, Array.Empty<RunnerInfo>(), null, T);

    private static AppConfig Config(Action<AppConfig>? change = null)
    {
        var config = new AppConfig();
        change?.Invoke(config);
        return config;
    }

    /// <summary>A run that was running and failed in the next refresh: one "failed" event unless muted.</summary>
    private static IReadOnlyList<RunNotification> FailOnce(AppConfig config, string actor = "jlee", string ev = "push")
    {
        var loaded = NotificationPolicy.Evaluate(NotificationMemory.Empty, S(R(1, RunState.Running, actor: actor, ev: ev)), config, T, false);
        return NotificationPolicy.Evaluate(loaded.Memory, S(R(1, RunState.Failure, actor: actor, ev: ev)), config, T, false).Notifications;
    }

    [Fact]
    public void Old_config_files_load_with_noise_defaults()
    {
        var path = Path.Combine(Path.GetTempPath(), $"runnertray-test-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, """{ "notifyOnFailure": true, "mutedWorkflows": ["api"] }""");
            var config = AppConfig.Load(path);
            Assert.Null(config.LoadError);
            Assert.Empty(config.MutedActors);
            Assert.False(config.MuteBots);
            Assert.False(config.PlaySound);
            Assert.Equal(NotificationPolicy.EventGroups, config.NotifyEvents);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Noise_settings_survive_save_and_load()
    {
        var path = Path.Combine(Path.GetTempPath(), $"runnertray-test-{Guid.NewGuid():N}.json");
        try
        {
            Config(c =>
            {
                c.MutedActors = new() { "renovate[bot]" };
                c.MuteBots = true;
                c.PlaySound = true;
                c.NotifyEvents = new() { "push" };
            }).Save(path);
            var config = AppConfig.Load(path);
            Assert.Equal(new[] { "renovate[bot]" }, config.MutedActors);
            Assert.True(config.MuteBots);
            Assert.True(config.PlaySound);
            Assert.Equal(new[] { "push" }, config.NotifyEvents);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Shared_settings_bring_the_mute_rules_but_not_the_sound()
    {
        var team = Config(c =>
        {
            c.MutedActors = new() { "renovate[bot]" };
            c.MuteBots = true;
            c.NotifyEvents = new() { "push", "schedule" };
            c.PlaySound = true;
        });
        var import = SettingsTransfer.Read(SettingsTransfer.Export(team, includeDocker: false, T), new AppConfig());

        Assert.Null(import.Error);
        Assert.Equal(new[] { "renovate[bot]" }, import.Config!.MutedActors);
        Assert.True(import.Config.MuteBots);
        Assert.Equal(new[] { "push", "schedule" }, import.Config.NotifyEvents);
        Assert.False(import.Config.PlaySound); // a personal choice stays on this PC
        Assert.Contains(import.Changes, c => c.StartsWith("Mute people", StringComparison.Ordinal));
    }

    [Fact]
    public void Normalize_cleans_muted_people_and_events()
    {
        var config = Config(c =>
        {
            c.MutedActors = new() { " @jlee ", "", "JLEE", "dependabot[bot]" };
            c.NotifyEvents = new() { "SCHEDULE", "nonsense", " push ", "push" };
        });
        config.Normalize();
        Assert.Equal(new[] { "jlee", "dependabot[bot]" }, config.MutedActors);
        Assert.Equal(new[] { "push", "schedule" }, config.NotifyEvents); // known events only, in the standard order

        config.NotifyEvents = null!;
        config.Normalize();
        Assert.Equal(NotificationPolicy.EventGroups, config.NotifyEvents);

        config.NotifyEvents = new();
        config.Normalize();
        Assert.Empty(config.NotifyEvents); // the user turned every event off
    }

    [Fact]
    public void Muted_people_do_not_notify_whatever_the_case()
    {
        Assert.Single(FailOnce(Config(), actor: "jlee"));
        Assert.Empty(FailOnce(Config(c => c.MutedActors = new() { "JLee" }), actor: "jlee"));
        Assert.Single(FailOnce(Config(c => c.MutedActors = new() { "someone-else" }), actor: "jlee"));
    }

    [Fact]
    public void Mute_bots_is_off_by_default_and_mutes_logins_ending_in_bot()
    {
        Assert.Single(FailOnce(Config(), actor: "dependabot[bot]"));
        Assert.Empty(FailOnce(Config(c => c.MuteBots = true), actor: "dependabot[bot]"));
        Assert.Empty(FailOnce(Config(c => c.MuteBots = true), actor: "Renovate[BOT]"));
        Assert.Single(FailOnce(Config(c => c.MuteBots = true), actor: "robot")); // not a bot account
    }

    [Fact]
    public void Muted_people_still_show_in_the_panel()
    {
        var config = Config(c =>
        {
            c.MutedActors = new() { "jlee" };
            c.MuteBots = true;
        });
        var filtered = RunFilter.Apply(S(R(1, RunState.Failure), R(2, RunState.Success, actor: "dependabot[bot]")), config, "me");
        Assert.Equal(2, filtered.Runs.Count);
    }

    [Fact]
    public void Only_chosen_events_notify()
    {
        Assert.Single(FailOnce(Config(), ev: "schedule"));
        Assert.Empty(FailOnce(Config(c => c.NotifyEvents = new() { "push" }), ev: "schedule"));
        Assert.Single(FailOnce(Config(c => c.NotifyEvents = new() { "pull_request" }), ev: "pull_request_target"));
        Assert.Empty(FailOnce(Config(c => c.NotifyEvents = new() { "push", "pull_request", "schedule", "workflow_dispatch" }), ev: "release"));
        Assert.Single(FailOnce(Config(c => c.NotifyEvents = new() { "other" }), ev: "release"));
        Assert.Empty(FailOnce(Config(c => c.NotifyEvents = new()), ev: "push"));
    }

    [Theory]
    [InlineData("push", "push")]
    [InlineData("pull_request", "pull_request")]
    [InlineData("pull_request_target", "pull_request")]
    [InlineData("schedule", "schedule")]
    [InlineData("Workflow_Dispatch", "workflow_dispatch")]
    [InlineData("merge_group", "other")]
    [InlineData("", "other")]
    public void Events_fall_into_groups(string runEvent, string group) =>
        Assert.Equal(group, NotificationPolicy.EventGroup(runEvent));

    [Fact]
    public void Muted_runs_keep_the_fixed_memory()
    {
        // A muted failure is still remembered, so the next pass by someone else is told as "fixed".
        var config = Config(c => c.MutedActors = new() { "bot-user" });
        var first = NotificationPolicy.Evaluate(NotificationMemory.Empty, S(R(1, RunState.Running, actor: "bot-user")), config, T, false);
        var failed = NotificationPolicy.Evaluate(first.Memory, S(R(1, RunState.Failure, actor: "bot-user")), config, T, false);
        Assert.Empty(failed.Notifications);
        var fixedRun = NotificationPolicy.Evaluate(failed.Memory, S(R(1, RunState.Failure, actor: "bot-user"), R(2, RunState.Success, 5)), config, T, false);
        Assert.Equal(NotificationKind.Fixed, Assert.Single(fixedRun.Notifications).Kind);
    }

    [Fact]
    public void Can_notify_now_follows_the_pause_and_quiet()
    {
        var config = Config();
        Assert.True(NotificationPolicy.CanNotifyNow(config, T, windowsQuiet: false));
        Assert.False(NotificationPolicy.CanNotifyNow(config, T, windowsQuiet: true));

        config.NotificationsPausedUntil = T.AddHours(1);
        Assert.False(NotificationPolicy.CanNotifyNow(config, T, windowsQuiet: false));
        Assert.True(NotificationPolicy.CanNotifyNow(config, T.AddHours(2), windowsQuiet: false));
    }

    [Fact]
    public void A_message_about_one_run_carries_the_run_and_its_mute_pattern()
    {
        var run = R(7, RunState.Failure);
        var message = NotificationPolicy.Message(new[] { new RunNotification(NotificationKind.Failed, run) }, "acme")!;
        Assert.Same(run, message.Run);
        Assert.Equal("acme/api/CI", message.MutePattern);
        Assert.True(NotificationPolicy.IsMuted(run, "acme", new[] { message.MutePattern! }));

        var noOwner = NotificationPolicy.Message(new[] { new RunNotification(NotificationKind.Failed, run) })!;
        Assert.Equal("api/CI", noOwner.MutePattern);
    }

    [Fact]
    public void A_combined_message_offers_mute_only_for_one_workflow()
    {
        var sameWorkflow = NotificationPolicy.Message(new[]
        {
            new RunNotification(NotificationKind.Failed, R(1, RunState.Failure)),
            new RunNotification(NotificationKind.Failed, R(2, RunState.Failure, 5)),
        }, "acme")!;
        Assert.Equal(2L, sameWorkflow.Run!.Id); // the latest run
        Assert.Equal("acme/api/CI", sameWorkflow.MutePattern);

        var twoWorkflows = NotificationPolicy.Message(new[]
        {
            new RunNotification(NotificationKind.Failed, R(1, RunState.Failure)),
            new RunNotification(NotificationKind.Failed, R(2, RunState.Failure, 5, wf: "Nightly")),
        }, "acme")!;
        Assert.NotNull(twoWorkflows.Run);
        Assert.Null(twoWorkflows.MutePattern);
    }

    [Fact]
    public void Add_mute_adds_a_pattern_once()
    {
        var config = Config(c => c.MutedWorkflows = new() { "web" });
        Assert.True(NotificationPolicy.AddMute(config, "acme/api/CI"));
        Assert.False(NotificationPolicy.AddMute(config, "ACME/api/ci"));
        Assert.False(NotificationPolicy.AddMute(config, "  "));
        Assert.Equal(new[] { "web", "acme/api/CI" }, config.MutedWorkflows);
    }

    [Fact]
    public void Open_logs_goes_to_the_failed_job_or_the_run()
    {
        var run = R(9, RunState.Failure);
        var jobs = new JobsResult(new[]
        {
            new JobInfo(1, "Build", RunState.Success, false, "", "https://github.com/acme/api/actions/runs/9/job/1"),
            new JobInfo(2, "Lint", RunState.Failure, true, "", "https://github.com/acme/api/actions/runs/9/job/2"),
            new JobInfo(3, "Test", RunState.Failure, false, "Run tests", "https://github.com/acme/api/actions/runs/9/job/3"),
        }, null);
        Assert.Equal("https://github.com/acme/api/actions/runs/9/job/3", NotificationPolicy.LogsUrl(run, jobs));
        Assert.Equal(run.Url, NotificationPolicy.LogsUrl(run, null));
        Assert.Equal(run.Url, NotificationPolicy.LogsUrl(run, JobsResult.Failed("offline")));
    }
}

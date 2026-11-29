using Xunit;

namespace RunnerTray.Tests;

public class NotificationPolicyTests
{
    private static readonly DateTimeOffset T = new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);

    private static RunInfo R(long id, RunState state, int minutes = 0, string repo = "api", string wf = "CI", string branch = "main") =>
        new(id, repo, wf, branch, "push", "jlee", state, T.AddMinutes(minutes), T.AddMinutes(minutes + 1), $"https://github.com/acme/{repo}/actions/runs/{id}");

    private static Snapshot S(params RunInfo[] runs) => new("acme", true, runs, Array.Empty<RunnerInfo>(), null, T);

    private static AppConfig Config(Action<AppConfig>? change = null)
    {
        var config = new AppConfig();
        change?.Invoke(config);
        return config;
    }

    /// <summary>Loads the first snapshot (no notifications), then evaluates the second one.</summary>
    private static IReadOnlyList<RunNotification> Step(Snapshot first, Snapshot second, AppConfig? config = null, bool quiet = false, DateTimeOffset? now = null)
    {
        config ??= Config();
        var loaded = NotificationPolicy.Evaluate(NotificationMemory.Empty, first, config, T, false);
        Assert.Empty(loaded.Notifications);
        return NotificationPolicy.Evaluate(loaded.Memory, second, config, now ?? T, quiet).Notifications;
    }

    [Fact]
    public void First_load_shows_nothing()
    {
        var result = NotificationPolicy.Evaluate(NotificationMemory.Empty, S(R(1, RunState.Failure), R(2, RunState.Running, 1)), Config(c => c.NotifyOnStart = true), T, false);
        Assert.Empty(result.Notifications);
        Assert.True(result.Memory.Loaded);
    }

    [Fact]
    public void Old_config_files_load_with_safe_defaults()
    {
        var path = Path.Combine(Path.GetTempPath(), $"runnertray-test-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, """{ "notifyOnFailure": false, "notifyOnSuccess": true }""");
            var config = AppConfig.Load(path);
            Assert.Null(config.LoadError);
            Assert.False(config.NotifyOnFailure);
            Assert.True(config.NotifyOnSuccess);
            Assert.False(config.NotifyOnStart);
            Assert.True(config.NotifyOnFixed);
            Assert.True(config.NotifyStillFailing);
            Assert.Empty(config.MutedWorkflows);
            Assert.Null(config.NotificationsPausedUntil);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Normalize_cleans_the_mute_list_and_limits_the_pause()
    {
        var config = Config(c =>
        {
            c.MutedWorkflows = new() { " api ", "", "API", "/web/Nightly/", "  " };
            c.NotificationsPausedUntil = DateTimeOffset.Now.AddYears(1);
        });
        config.Normalize();
        Assert.Equal(new[] { "api", "web/Nightly" }, config.MutedWorkflows);
        Assert.True(config.NotificationsPausedUntil <= DateTimeOffset.Now.AddDays(7));
    }

    [Fact]
    public void Started_is_off_by_default_and_shown_when_on()
    {
        Assert.Empty(Step(S(R(1, RunState.Success)), S(R(1, RunState.Success), R(2, RunState.Running, 5))));

        var shown = Step(S(R(1, RunState.Success), R(2, RunState.Queued, 5)), S(R(1, RunState.Success), R(2, RunState.Running, 5)), Config(c => c.NotifyOnStart = true));
        Assert.Equal(NotificationKind.Started, Assert.Single(shown).Kind);
    }

    [Fact]
    public void A_run_that_keeps_running_is_announced_once()
    {
        var config = Config(c => c.NotifyOnStart = true);
        Assert.Empty(Step(S(R(2, RunState.Running)), S(R(2, RunState.Running)), config));
    }

    [Fact]
    public void Failure_after_success_is_failed()
    {
        var shown = Step(S(R(1, RunState.Success)), S(R(1, RunState.Success), R(2, RunState.Failure, 5)));
        var n = Assert.Single(shown);
        Assert.Equal(NotificationKind.Failed, n.Kind);
        Assert.Equal(2, n.Run.Id);
    }

    [Fact]
    public void Success_after_failure_is_fixed()
    {
        var shown = Step(S(R(1, RunState.Failure), R(2, RunState.Running, 5)), S(R(1, RunState.Failure), R(2, RunState.Success, 5)));
        Assert.Equal(NotificationKind.Fixed, Assert.Single(shown).Kind);
    }

    [Fact]
    public void Fixed_off_falls_back_to_passed_setting()
    {
        var first = S(R(1, RunState.Failure));
        var second = S(R(1, RunState.Failure), R(2, RunState.Success, 5));
        Assert.Empty(Step(first, second, Config(c => c.NotifyOnFixed = false)));
        Assert.Equal(NotificationKind.Passed, Assert.Single(Step(first, second, Config(c => { c.NotifyOnFixed = false; c.NotifyOnSuccess = true; }))).Kind);
    }

    [Fact]
    public void Fixed_needs_the_same_workflow_and_branch()
    {
        var config = Config(c => c.NotifyOnSuccess = true);
        var first = S(R(1, RunState.Failure, 0, branch: "feature"));
        var second = S(R(1, RunState.Failure, 0, branch: "feature"), R(2, RunState.Success, 5));
        Assert.Equal(NotificationKind.Passed, Assert.Single(Step(first, second, config)).Kind);
    }

    [Fact]
    public void Fixed_is_found_after_the_failed_run_left_the_list()
    {
        var config = Config();
        var memory = NotificationPolicy.Evaluate(NotificationMemory.Empty, S(R(1, RunState.Failure)), config, T, false).Memory;
        memory = NotificationPolicy.Evaluate(memory, S(R(9, RunState.Success, 1, repo: "web")), config, T, false).Memory;
        var shown = NotificationPolicy.Evaluate(memory, S(R(2, RunState.Success, 5)), config, T, false).Notifications;
        Assert.Equal(NotificationKind.Fixed, Assert.Single(shown).Kind);
    }

    [Fact]
    public void Failure_after_failure_is_still_failing()
    {
        var shown = Step(S(R(1, RunState.Failure)), S(R(1, RunState.Failure), R(2, RunState.Failure, 5)));
        Assert.Equal(NotificationKind.StillFailing, Assert.Single(shown).Kind);
    }

    [Fact]
    public void Still_failing_can_be_turned_off_and_needs_failure_notifications()
    {
        var first = S(R(1, RunState.Failure));
        var second = S(R(1, RunState.Failure), R(2, RunState.Failure, 5));
        Assert.Empty(Step(first, second, Config(c => c.NotifyStillFailing = false)));
        Assert.Empty(Step(first, second, Config(c => c.NotifyOnFailure = false)));
    }

    [Fact]
    public void Rerun_of_a_failed_run_that_passes_is_fixed()
    {
        var shown = Step(S(R(1, RunState.Failure)), S(R(1, RunState.Success)));
        Assert.Equal(NotificationKind.Fixed, Assert.Single(shown).Kind);
    }

    [Fact]
    public void Cancelled_runs_are_silent_and_do_not_change_the_result()
    {
        var config = Config();
        var memory = NotificationPolicy.Evaluate(NotificationMemory.Empty, S(R(1, RunState.Failure)), config, T, false).Memory;
        var cancelled = NotificationPolicy.Evaluate(memory, S(R(1, RunState.Failure), R(2, RunState.Cancelled, 5)), config, T, false);
        Assert.Empty(cancelled.Notifications);
        var shown = NotificationPolicy.Evaluate(cancelled.Memory, S(R(1, RunState.Failure), R(2, RunState.Cancelled, 5), R(3, RunState.Success, 9)), config, T, false).Notifications;
        Assert.Equal(NotificationKind.Fixed, Assert.Single(shown).Kind);
    }

    [Fact]
    public void An_older_run_is_told_as_plain_failed_and_does_not_hide_a_newer_result()
    {
        // Push A at 10:00 and B at 10:01. B passes first, then A fails.
        var config = Config();
        var memory = NotificationPolicy.Evaluate(NotificationMemory.Empty, S(R(1, RunState.Running, 0), R(2, RunState.Running, 1)), config, T, false).Memory;
        memory = NotificationPolicy.Evaluate(memory, S(R(1, RunState.Running, 0), R(2, RunState.Success, 1)), config, T, false).Memory;
        var late = NotificationPolicy.Evaluate(memory, S(R(1, RunState.Failure, 0), R(2, RunState.Success, 1)), config, T, false);
        var failed = Assert.Single(late.Notifications);
        Assert.Equal(NotificationKind.Failed, failed.Kind);
        Assert.Equal(1, failed.Run.Id);

        // The newer pass stays the result: the next failure is "failed", not "still failing".
        var next = NotificationPolicy.Evaluate(late.Memory, S(R(1, RunState.Failure, 0), R(2, RunState.Success, 1), R(3, RunState.Failure, 5)), config, T, false);
        Assert.Equal(NotificationKind.Failed, Assert.Single(next.Notifications).Kind);
    }

    [Fact]
    public void An_older_run_that_passes_is_plain_passed_not_fixed()
    {
        var first = S(R(1, RunState.Running, 0), R(2, RunState.Failure, 1));
        var second = S(R(1, RunState.Success, 0), R(2, RunState.Failure, 1));
        Assert.Empty(Step(first, second));
        Assert.Equal(NotificationKind.Passed, Assert.Single(Step(first, second, Config(c => c.NotifyOnSuccess = true))).Kind);
    }

    [Fact]
    public void Rerun_of_an_old_failed_run_that_fails_again_is_told()
    {
        var first = S(R(1, RunState.Failure, 0), R(5, RunState.Success, 10));
        var memory = NotificationPolicy.Evaluate(NotificationMemory.Empty, first, Config(), T, false).Memory;
        memory = NotificationPolicy.Evaluate(memory, S(R(1, RunState.Running, 0), R(5, RunState.Success, 10)), Config(), T, false).Memory;
        var shown = NotificationPolicy.Evaluate(memory, first, Config(), T, false).Notifications;
        Assert.Equal(NotificationKind.Failed, Assert.Single(shown).Kind);
    }

    [Fact]
    public void An_older_failure_respects_mute_and_pause()
    {
        var first = S(R(1, RunState.Running, 0), R(2, RunState.Success, 1));
        var second = S(R(1, RunState.Failure, 0), R(2, RunState.Success, 1));
        Assert.Empty(Step(first, second, Config(c => c.MutedWorkflows = new() { "api/CI" })));
        Assert.Empty(Step(first, second, Config(c => c.NotificationsPausedUntil = T.AddHours(1))));
        Assert.Empty(Step(first, second, quiet: true));
    }

    [Theory]
    [InlineData("api")]
    [InlineData("ACME/api")]
    [InlineData("api/ci")]
    [InlineData("acme/api/CI")]
    public void Muted_patterns_match(string pattern)
    {
        var shown = Step(S(R(1, RunState.Success)), S(R(1, RunState.Success), R(2, RunState.Failure, 5)), Config(c => c.MutedWorkflows = new() { pattern }));
        Assert.Empty(shown);
    }

    [Theory]
    [InlineData("web")]
    [InlineData("other/api")]
    [InlineData("api/Deploy")]
    public void Other_patterns_do_not_mute(string pattern)
    {
        var shown = Step(S(R(1, RunState.Success)), S(R(1, RunState.Success), R(2, RunState.Failure, 5)), Config(c => c.MutedWorkflows = new() { pattern }));
        Assert.Single(shown);
    }

    [Fact]
    public void Muted_workflow_still_updates_the_result()
    {
        var muted = Config(c => c.MutedWorkflows = new() { "api" });
        var memory = NotificationPolicy.Evaluate(NotificationMemory.Empty, S(R(1, RunState.Success)), muted, T, false).Memory;
        memory = NotificationPolicy.Evaluate(memory, S(R(2, RunState.Failure, 5)), muted, T, false).Memory;
        var shown = NotificationPolicy.Evaluate(memory, S(R(3, RunState.Success, 9)), Config(), T, false).Notifications;
        Assert.Equal(NotificationKind.Fixed, Assert.Single(shown).Kind);
    }

    [Fact]
    public void Paused_shows_nothing_until_the_pause_ends()
    {
        var config = Config(c => c.NotificationsPausedUntil = T.AddHours(1));
        var first = S(R(1, RunState.Success));
        var second = S(R(1, RunState.Success), R(2, RunState.Failure, 5));
        Assert.Empty(Step(first, second, config));
        Assert.Single(Step(first, second, config, now: T.AddHours(2)));
        Assert.True(NotificationPolicy.IsPaused(config, T));
        Assert.False(NotificationPolicy.IsPaused(config, T.AddHours(1)));
    }

    [Fact]
    public void Paused_events_are_not_shown_later()
    {
        var config = Config(c => c.NotificationsPausedUntil = T.AddHours(1));
        var memory = NotificationPolicy.Evaluate(NotificationMemory.Empty, S(R(1, RunState.Success)), config, T, false).Memory;
        memory = NotificationPolicy.Evaluate(memory, S(R(2, RunState.Failure, 5)), config, T, false).Memory;
        Assert.Empty(NotificationPolicy.Evaluate(memory, S(R(2, RunState.Failure, 5)), config, T.AddHours(2), false).Notifications);
    }

    [Fact]
    public void Windows_do_not_disturb_shows_nothing()
    {
        Assert.Empty(Step(S(R(1, RunState.Success)), S(R(1, RunState.Success), R(2, RunState.Failure, 5)), quiet: true));
    }

    [Theory]
    [InlineData(5, false)] // QUNS_ACCEPTS_NOTIFICATIONS
    [InlineData(1, false)] // QUNS_NOT_PRESENT: locked or screen saver; Windows queues the balloon
    [InlineData(2, true)] // QUNS_BUSY (full screen)
    [InlineData(3, true)] // QUNS_RUNNING_D3D_FULL_SCREEN
    [InlineData(4, true)] // QUNS_PRESENTATION_MODE
    [InlineData(6, false)] // QUNS_QUIET_TIME: first hour after a new install; Windows decides
    [InlineData(7, false)] // QUNS_APP: Windows decides
    [InlineData(null, false)] // the query failed
    public void Windows_state_decides_quiet(int? state, bool quiet) =>
        Assert.Equal(quiet, NotificationPolicy.WindowsIsQuiet(state));

    [Fact]
    public void Several_events_make_one_combined_message_that_opens_the_latest_run()
    {
        var first = S(R(1, RunState.Success, 0, "api"), R(2, RunState.Success, 0, "web"), R(3, RunState.Success, 0, "docs"));
        var second = S(R(1, RunState.Success, 0, "api"), R(2, RunState.Success, 0, "web"), R(3, RunState.Success, 0, "docs"),
            R(11, RunState.Failure, 5, "api"), R(12, RunState.Failure, 9, "web"), R(13, RunState.Failure, 7, "docs"));
        var shown = Step(first, second);
        Assert.Equal(3, shown.Count);

        var message = NotificationPolicy.Message(shown)!;
        Assert.Equal("3 runs failed", message.Title);
        Assert.True(message.IsError);
        Assert.EndsWith("/web/actions/runs/12", message.Url, StringComparison.Ordinal);
        Assert.Contains("web: CI on main", message.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Mixed_events_are_counted_by_kind()
    {
        var runs = new[] { R(1, RunState.Failure, 0, "api"), R(2, RunState.Success, 1, "web"), R(3, RunState.Failure, 2, "docs"), R(4, RunState.Running, 3, "app"), R(5, RunState.Failure, 4, "cli") };
        var notifications = new List<RunNotification>
        {
            new(NotificationKind.Fixed, runs[1]),
            new(NotificationKind.Failed, runs[0]),
            new(NotificationKind.Failed, runs[2]),
            new(NotificationKind.Started, runs[3]),
            new(NotificationKind.StillFailing, runs[4]),
        };
        var message = NotificationPolicy.Message(notifications)!;
        Assert.Equal("2 failed, 1 still failing, 1 fixed, 1 started", message.Title);
        Assert.EndsWith("and 2 more", message.Text, StringComparison.Ordinal);
        Assert.True(message.IsError);
        Assert.EndsWith("/cli/actions/runs/5", message.Url, StringComparison.Ordinal);
    }

    [Fact]
    public void One_event_makes_a_single_message()
    {
        Assert.Null(NotificationPolicy.Message(Array.Empty<RunNotification>()));

        var failed = NotificationPolicy.Message(new[] { new RunNotification(NotificationKind.Failed, R(1, RunState.Failure)) })!;
        Assert.Equal("api failed", failed.Title);
        Assert.Equal("CI on main, by jlee", failed.Text);
        Assert.True(failed.IsError);

        var fixedRun = NotificationPolicy.Message(new[] { new RunNotification(NotificationKind.Fixed, R(1, RunState.Success)) })!;
        Assert.Equal("api fixed", fixedRun.Title);
        Assert.False(fixedRun.IsError);
    }

    [Fact]
    public void Combined_scenario_respects_every_setting()
    {
        var config = Config(c =>
        {
            c.NotifyOnStart = true;
            c.MutedWorkflows = new() { "docs" };
        });
        var first = S(R(1, RunState.Failure, 0, "api"), R(2, RunState.Success, 0, "web"), R(3, RunState.Success, 0, "docs"), R(4, RunState.Queued, 1, "cli"));
        var second = S(
            R(1, RunState.Failure, 0, "api"), R(2, RunState.Success, 0, "web"), R(3, RunState.Success, 0, "docs"),
            R(4, RunState.Running, 1, "cli"), // started
            R(11, RunState.Success, 5, "api"), // fixed
            R(12, RunState.Failure, 5, "web"), // failed
            R(13, RunState.Failure, 5, "docs")); // muted
        var shown = Step(first, second, config);
        Assert.Equal(
            new[] { NotificationKind.Started, NotificationKind.Fixed, NotificationKind.Failed }.Order(),
            shown.Select(n => n.Kind).Order());
        Assert.Equal("1 failed, 1 fixed, 1 started", NotificationPolicy.Message(shown)!.Title);

        Assert.Empty(Step(first, second, config, quiet: true));
        config.NotificationsPausedUntil = T.AddMinutes(30);
        Assert.Empty(Step(first, second, config));
    }

    [Fact]
    public void Next_morning_is_today_before_eight_and_tomorrow_after()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("Test+5:30", TimeSpan.FromMinutes(330), "Test", "Test");
        var early = new DateTimeOffset(2026, 11, 27, 6, 0, 0, TimeSpan.FromMinutes(330));
        var late = new DateTimeOffset(2026, 11, 27, 9, 0, 0, TimeSpan.FromMinutes(330));
        Assert.Equal(new DateTimeOffset(2026, 11, 27, 8, 0, 0, TimeSpan.FromMinutes(330)), NotificationPolicy.NextMorning(early, zone));
        Assert.Equal(new DateTimeOffset(2026, 11, 28, 8, 0, 0, TimeSpan.FromMinutes(330)), NotificationPolicy.NextMorning(late, zone));
    }

    [Fact]
    public void Pause_text_names_the_end()
    {
        var zone = TimeZoneInfo.Utc;
        Assert.Null(NotificationPolicy.PauseText(Config(), T, zone));
        var today = NotificationPolicy.PauseText(Config(c => c.NotificationsPausedUntil = T.AddHours(1)), T, zone)!;
        Assert.StartsWith("paused until ", today, StringComparison.Ordinal);
        Assert.DoesNotContain("tomorrow", today, StringComparison.Ordinal);
        var tomorrow = NotificationPolicy.PauseText(Config(c => c.NotificationsPausedUntil = NotificationPolicy.NextMorning(T, zone)), T, zone)!;
        Assert.StartsWith("paused until tomorrow ", tomorrow, StringComparison.Ordinal);
    }
}

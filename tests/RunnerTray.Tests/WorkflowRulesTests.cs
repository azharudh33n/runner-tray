using Xunit;

namespace RunnerTray.Tests;

/// <summary>Rules per workflow: matching, precedence, mutes, and how they work with the other notification settings.</summary>
public class WorkflowRulesTests
{
    private static readonly DateTimeOffset T = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);

    private static RunInfo R(long id, RunState state, int minutes = 0, string repo = "web", string wf = "Deploy", string ev = "push", string actor = "jlee") =>
        new(id, repo, wf, "main", ev, actor, state, T.AddMinutes(minutes), T.AddMinutes(minutes + 1), $"https://github.com/acme/{repo}/actions/runs/{id}");

    private static Snapshot S(params RunInfo[] runs) => new("acme", true, runs, Array.Empty<RunnerInfo>(), null, T);

    private static AppConfig Config(params (string Pattern, string Notify)[] rules)
    {
        var config = new AppConfig { WorkflowRules = rules.Select(r => new WorkflowRule(r.Pattern, r.Notify)).ToList() };
        config.Normalize();
        return config;
    }

    private static IReadOnlyList<RunNotification> Step(Snapshot first, Snapshot second, AppConfig config, bool quiet = false)
    {
        var loaded = NotificationPolicy.Evaluate(NotificationMemory.Empty, first, config, T, false);
        return NotificationPolicy.Evaluate(loaded.Memory, second, config, T, quiet).Notifications;
    }

    [Theory]
    [InlineData("acme/web/Deploy", 5)]
    [InlineData("web/Deploy", 4)]
    [InlineData("acme/web", 3)]
    [InlineData("web", 2)]
    [InlineData("*/Deploy", 1)]
    [InlineData("  /WEB/deploy/ ", 4)]
    [InlineData("*/Build", null)]
    [InlineData("api", null)]
    [InlineData("other/web/Deploy", null)]
    [InlineData("*", null)]
    [InlineData("", null)]
    public void Specificity_ranks_the_pattern_forms(string pattern, int? expected) =>
        Assert.Equal(expected, WorkflowRules.Specificity(pattern, R(1, RunState.Success), "acme"));

    [Fact]
    public void Without_an_owner_owner_patterns_do_not_match()
    {
        Assert.Null(WorkflowRules.Specificity("acme/web/Deploy", R(1, RunState.Success), ""));
        Assert.Equal(4, WorkflowRules.Specificity("web/Deploy", R(1, RunState.Success), ""));
    }

    [Fact]
    public void Most_specific_rule_wins_whatever_its_place_in_the_list()
    {
        var run = R(1, RunState.Success);
        Assert.Equal(WorkflowNotify.All, WorkflowRules.For(run, "acme", Config(("web", "off"), ("web/Deploy", "all")).WorkflowRules, Array.Empty<string>()));
        Assert.Equal(WorkflowNotify.All, WorkflowRules.For(run, "acme", Config(("web/Deploy", "all"), ("web", "off")).WorkflowRules, Array.Empty<string>()));
        Assert.Equal(WorkflowNotify.Off, WorkflowRules.For(run, "acme", Config(("*/Deploy", "all"), ("web", "off")).WorkflowRules, Array.Empty<string>()));
    }

    [Fact]
    public void Equally_specific_rules_first_in_the_list_wins()
    {
        // Only the same pattern twice can tie (Normalize also keeps the first of them).
        var rules = new List<WorkflowRule> { new("web/Deploy", "failures"), new("WEB/deploy", "all") };
        Assert.Equal(WorkflowNotify.Failures, WorkflowRules.For(R(1, RunState.Success), "acme", rules, Array.Empty<string>()));
    }

    [Fact]
    public void No_matching_rule_gives_default()
    {
        Assert.Equal(WorkflowNotify.Default, WorkflowRules.For(R(1, RunState.Success), "acme", Config(("api", "off"), ("*/Build", "all")).WorkflowRules, Array.Empty<string>()));
    }

    [Fact]
    public void Muted_workflows_are_off_rules_and_win_a_tie()
    {
        var run = R(1, RunState.Success);
        Assert.Equal(WorkflowNotify.Off, WorkflowRules.For(run, "acme", Config(("web", "all")).WorkflowRules, new[] { "web" }));
        // A more specific rule still wins over a mute.
        Assert.Equal(WorkflowNotify.All, WorkflowRules.For(run, "acme", Config(("acme/web/Deploy", "all")).WorkflowRules, new[] { "web" }));
        // The pattern "Mute workflow" on a toast adds (owner/repo/Workflow) wins over every rule.
        Assert.Equal(WorkflowNotify.Off, WorkflowRules.For(run, "acme", Config(("acme/web/Deploy", "all")).WorkflowRules, new[] { "acme/web/Deploy" }));
    }

    [Fact]
    public void All_notifies_every_result_even_when_the_check_boxes_are_off()
    {
        var config = Config(("web/Deploy", "all"));
        config.NotifyOnFailure = false;
        config.NotifyOnSuccess = false;
        config.NotifyOnStart = false;
        config.NotifyOnFixed = false;

        Assert.Single(Step(S(R(1, RunState.Queued)), S(R(1, RunState.Running)), config), n => n.Kind == NotificationKind.Started);
        Assert.Single(Step(S(R(1, RunState.Running)), S(R(1, RunState.Success)), config), n => n.Kind == NotificationKind.Passed);
        Assert.Single(Step(S(R(1, RunState.Running)), S(R(1, RunState.Failure)), config), n => n.Kind == NotificationKind.Failed);
        Assert.Single(Step(S(R(1, RunState.Failure), R(2, RunState.Running, 5)), S(R(1, RunState.Failure), R(2, RunState.Failure, 5)), config), n => n.Kind == NotificationKind.StillFailing);
        Assert.Single(Step(S(R(1, RunState.Failure), R(2, RunState.Running, 5)), S(R(1, RunState.Failure), R(2, RunState.Success, 5)), config), n => n.Kind == NotificationKind.Fixed);
    }

    [Fact]
    public void Failures_notifies_failed_still_failing_and_fixed_only()
    {
        var config = Config(("web", "failures"));
        config.NotifyOnSuccess = true;
        config.NotifyOnStart = true;
        config.NotifyOnFailure = false;

        Assert.Empty(Step(S(R(1, RunState.Queued)), S(R(1, RunState.Running)), config));
        Assert.Empty(Step(S(R(1, RunState.Running)), S(R(1, RunState.Success)), config));
        Assert.Single(Step(S(R(1, RunState.Running)), S(R(1, RunState.Failure)), config), n => n.Kind == NotificationKind.Failed);
        Assert.Single(Step(S(R(1, RunState.Failure), R(2, RunState.Running, 5)), S(R(1, RunState.Failure), R(2, RunState.Failure, 5)), config), n => n.Kind == NotificationKind.StillFailing);
        Assert.Single(Step(S(R(1, RunState.Failure), R(2, RunState.Running, 5)), S(R(1, RunState.Failure), R(2, RunState.Success, 5)), config), n => n.Kind == NotificationKind.Fixed);
    }

    [Fact]
    public void Off_silences_one_workflow_and_others_keep_the_defaults()
    {
        var config = Config(("*/Deploy", "off"));
        var notes = Step(
            S(R(1, RunState.Running), R(2, RunState.Running, wf: "Build")),
            S(R(1, RunState.Failure), R(2, RunState.Failure, wf: "Build")),
            config);
        Assert.Equal("Build", Assert.Single(notes).Run.Workflow);
    }

    [Fact]
    public void Default_follows_the_check_boxes()
    {
        var config = Config(("web/Deploy", "default"));
        Assert.Empty(Step(S(R(1, RunState.Running)), S(R(1, RunState.Success)), config)); // passing is off by default
        Assert.Single(Step(S(R(1, RunState.Running)), S(R(1, RunState.Failure)), config));
    }

    [Fact]
    public void A_rule_never_turns_on_muted_people_bots_or_run_events()
    {
        var people = Config(("web", "all"));
        people.MutedActors = new() { "jlee" };
        Assert.Empty(Step(S(R(1, RunState.Running)), S(R(1, RunState.Failure)), people));

        var bots = Config(("web", "all"));
        bots.MuteBots = true;
        Assert.Empty(Step(S(R(1, RunState.Running, actor: "renovate[bot]")), S(R(1, RunState.Failure, actor: "renovate[bot]")), bots));

        var events = Config(("web", "all"));
        events.NotifyEvents = new() { "push" };
        Assert.Empty(Step(S(R(1, RunState.Running, ev: "schedule")), S(R(1, RunState.Failure, ev: "schedule")), events));
        Assert.Single(Step(S(R(1, RunState.Running, ev: "push")), S(R(1, RunState.Failure, ev: "push")), events));
    }

    [Fact]
    public void Pause_and_quiet_still_silence_all_rules()
    {
        var config = Config(("web", "all"));
        Assert.Empty(Step(S(R(1, RunState.Running)), S(R(1, RunState.Failure)), config, quiet: true));

        config.NotificationsPausedUntil = T.AddHours(1);
        Assert.Empty(Step(S(R(1, RunState.Running)), S(R(1, RunState.Failure)), config));
    }

    [Fact]
    public void Allows_uses_rules_and_mutes()
    {
        var run = R(1, RunState.Failure);
        Assert.False(NotificationPolicy.Allows(run, "acme", Config(("web", "off"))));
        Assert.True(NotificationPolicy.Allows(run, "acme", Config(("web", "off"), ("web/Deploy", "failures"))));
        var muted = Config();
        muted.MutedWorkflows = new() { "web/Deploy" };
        Assert.False(NotificationPolicy.Allows(run, "acme", muted));
    }

    [Fact]
    public void Normalize_cleans_rules()
    {
        var config = new AppConfig
        {
            WorkflowRules = new()
            {
                new(" /web/Deploy/ ", "ALL"),
                new("", "off"),
                null!,
                new("WEB/deploy", "off"),
                new("api", "loud"),
            },
        };
        config.Normalize();

        Assert.Collection(config.WorkflowRules,
            r => Assert.Equal(("web/Deploy", "all"), (r.Pattern, r.Notify)),
            r => Assert.Equal(("api", "default"), (r.Pattern, r.Notify)));
    }

    [Fact]
    public void Normalize_keeps_at_most_100_rules()
    {
        var config = new AppConfig { WorkflowRules = Enumerable.Range(0, 150).Select(i => new WorkflowRule($"repo{i}", "off")).ToList() };
        config.Normalize();
        Assert.Equal(WorkflowRules.Max, config.WorkflowRules.Count);
    }

    [Fact]
    public void Old_config_files_without_rules_load_with_none()
    {
        var path = Path.Combine(Path.GetTempPath(), $"runnertray-test-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, """{ "mutedWorkflows": ["web"] }""");
            var config = AppConfig.Load(path);
            Assert.Empty(config.WorkflowRules);
            Assert.Equal(new[] { "web" }, config.MutedWorkflows);

            File.WriteAllText(path, """{ "workflowRules": [ { "pattern": "web/Deploy", "notify": "failures" } ] }""");
            var rules = AppConfig.Load(path).WorkflowRules;
            Assert.Equal(("web/Deploy", "failures"), (rules[0].Pattern, rules[0].Notify));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Adding_mutes_as_rules_keeps_notifications_the_same()
    {
        var rules = new List<WorkflowRule> { new("web", "all"), new("*/Deploy", "all"), new("api/Build", "failures") };
        var mutes = new[] { "web", "api", " docs/ " };

        var converted = WorkflowRules.AddMutes(rules, mutes);

        Assert.Equal(new[] { "web: off", "api: off", "docs: off", "*/Deploy: all", "api/Build: failures" }, converted.Select(WorkflowRules.Describe));
        foreach (var run in new[] { R(1, RunState.Failure), R(2, RunState.Failure, repo: "api", wf: "Build"), R(3, RunState.Failure, repo: "api"), R(4, RunState.Failure, repo: "docs"), R(5, RunState.Failure, repo: "site") })
        {
            Assert.Equal(WorkflowRules.For(run, "acme", rules, mutes), WorkflowRules.For(run, "acme", converted, Array.Empty<string>()));
        }
    }

    [Fact]
    public void Mute_workflow_on_a_toast_still_adds_to_the_mute_list()
    {
        var config = Config(("web", "all"));
        Assert.True(NotificationPolicy.AddMute(config, "acme/web/Deploy"));
        Assert.Equal(new[] { "acme/web/Deploy" }, config.MutedWorkflows);
        Assert.Single(config.WorkflowRules);
        Assert.False(NotificationPolicy.Allows(R(1, RunState.Failure), "acme", config));
    }

    [Fact]
    public void Rules_are_shared_in_exported_settings_and_the_import_summary_names_them()
    {
        var config = Config(("web/Deploy", "all"), ("*/Nightly", "off"));
        var file = SettingsTransfer.Export(config, includeDocker: false, T);
        Assert.Contains("\"workflowRules\"", file, StringComparison.Ordinal);

        var import = SettingsTransfer.Read(file, new AppConfig());
        Assert.NotNull(import.Config);
        Assert.Equal(new[] { "web/Deploy: all", "*/Nightly: off" }, import.Config.WorkflowRules.Select(WorkflowRules.Describe));
        Assert.Contains("Rules per workflow: none → web/Deploy: all, */Nightly: off", import.Changes);
    }
}

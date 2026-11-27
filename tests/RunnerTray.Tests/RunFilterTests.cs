using Xunit;

namespace RunnerTray.Tests;

public class RunFilterTests
{
    private static readonly DateTimeOffset T = new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);

    private static RunInfo R(long id, string repo = "web", string branch = "main", string actor = "alice", RunState state = RunState.Success) =>
        new(id, repo, "CI", branch, "push", actor, state, T.AddMinutes(-id), T, "u");

    private static Snapshot S(params RunInfo[] runs) =>
        new("acme", true, runs, new[] { new RunnerInfo("build-01", true, false, Array.Empty<string>()) }, null, T);

    private static AppConfig C(string[]? branches = null, bool mine = false, string[]? pinned = null)
    {
        var config = new AppConfig { BranchFilter = branches?.ToList() ?? new(), OnlyMyRuns = mine, PinnedRepos = pinned?.ToList() ?? new() };
        config.Normalize();
        return config;
    }

    private static long[] Ids(Snapshot s) => s.Runs.Select(r => r.Id).ToArray();

    [Theory]
    [InlineData("main", "main", true)]
    [InlineData("Main", "MAIN", true)]
    [InlineData("main", "mai", false)]
    [InlineData("release/1.1", "release/*", true)]
    [InlineData("release", "release/*", false)]
    [InlineData("release/", "release/*", true)]
    [InlineData("feat/a/b", "feat/*", true)]
    [InlineData("feat/login-fix", "*fix", true)]
    [InlineData("hotfix/x", "*fix", false)]
    [InlineData("a-b-c", "a*b*c", true)]
    [InlineData("a-c-b", "a*b*c", false)]
    [InlineData("anything", "*", true)]
    [InlineData("", "*", true)]
    [InlineData("", "main", false)]
    [InlineData("aab", "*ab", true)]
    public void Wildcards_match_ignoring_case(string text, string pattern, bool expected) =>
        Assert.Equal(expected, RunFilter.Matches(text, pattern));

    [Fact]
    public void Empty_filters_keep_every_run_and_the_runners()
    {
        var snapshot = S(R(1), R(2, branch: "dev"), R(3, actor: "bob"));
        var filtered = RunFilter.Apply(snapshot, C(), "alice");

        Assert.Equal(new long[] { 1, 2, 3 }, Ids(filtered));
        Assert.Same(snapshot.Runners, filtered.Runners);
        Assert.Null(RunFilter.Note(C(), "alice"));
    }

    [Fact]
    public void Branch_filter_keeps_matching_branches_only()
    {
        var snapshot = S(R(1, branch: "main"), R(2, branch: "dev"), R(3, branch: "release/2.0"), R(4, branch: "Release/2.1"));
        var config = C(new[] { "main", "release/*" });

        var filtered = RunFilter.Apply(snapshot, config, null);

        Assert.Equal(new long[] { 1, 3, 4 }, Ids(filtered));
        Assert.Single(filtered.Runners);
        Assert.Equal("Filtered: branch main or release/*", RunFilter.Note(config, null));
    }

    [Fact]
    public void Only_my_runs_keeps_the_viewers_runs_ignoring_case()
    {
        var snapshot = S(R(1, actor: "Alice"), R(2, actor: "bob"), R(3, actor: "alice"));
        var config = C(mine: true);

        var filtered = RunFilter.Apply(snapshot, config, "alice");

        Assert.Equal(new long[] { 1, 3 }, Ids(filtered));
        Assert.Equal("Filtered: my runs", RunFilter.Note(config, "alice"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Only_my_runs_with_an_unknown_login_does_not_filter(string? login)
    {
        var snapshot = S(R(1, actor: "alice"), R(2, actor: "bob"));
        var config = C(mine: true);

        var filtered = RunFilter.Apply(snapshot, config, login);

        Assert.Equal(new long[] { 1, 2 }, Ids(filtered));
        Assert.Null(RunFilter.Note(config, login));
    }

    [Fact]
    public void Both_filters_combine_and_the_note_names_both()
    {
        var snapshot = S(R(1, branch: "main", actor: "alice"), R(2, branch: "dev", actor: "alice"), R(3, branch: "main", actor: "bob"));
        var config = C(new[] { "main" }, mine: true);

        var filtered = RunFilter.Apply(snapshot, config, "alice");

        Assert.Equal(new long[] { 1 }, Ids(filtered));
        Assert.Equal("Filtered: branch main, my runs", RunFilter.Note(config, "alice"));
    }

    [Fact]
    public void Note_shows_while_a_filter_is_on_even_if_no_listed_run_was_hidden()
    {
        // GitHub may already have left out the other runs (actor and branch query parameters).
        var snapshot = S(R(1, branch: "main"));
        var config = C(new[] { "main" });
        Assert.Single(RunFilter.Apply(snapshot, config, null).Runs);
        Assert.Equal("Filtered: branch main", RunFilter.Note(config, null));
    }

    [Fact]
    public void Filters_run_before_the_list_is_cut_to_runs_shown()
    {
        // A busy organization: the 15 newest runs are on pull request branches, older ones on main.
        var runs = Enumerable.Range(1, 15).Select(i => R(i, branch: $"feat/{i}"))
            .Concat(Enumerable.Range(16, 20).Select(i => R(i, branch: "main")))
            .Reverse() // the order from the source does not matter
            .ToArray();
        var config = C(new[] { "main" });
        config.RunCount = 15;

        var filtered = RunFilter.Apply(S(runs), config, null);

        Assert.Equal(Enumerable.Range(16, 15).Select(i => (long)i), Ids(filtered));
    }

    [Fact]
    public void Without_filters_the_newest_runs_shown_are_kept()
    {
        var config = C();
        config.RunCount = 5;
        var filtered = RunFilter.Apply(S(Enumerable.Range(1, 8).Select(i => R(i)).Reverse().ToArray()), config, null);
        Assert.Equal(new long[] { 1, 2, 3, 4, 5 }, Ids(filtered));
    }

    [Theory]
    [InlineData("main", "main")]
    [InlineData("release/*", null)]
    [InlineData("main,dev", null)]
    [InlineData("", null)]
    public void Exact_branch_is_one_name_without_a_wildcard(string patterns, string? expected) =>
        Assert.Equal(expected, RunFilter.ExactBranch(patterns.Split(',', StringSplitOptions.RemoveEmptyEntries)));

    [Fact]
    public void Pinned_repositories_come_first_and_the_order_is_stable()
    {
        var snapshot = S(R(1, repo: "web"), R(2, repo: "api"), R(3, repo: "docs"), R(4, repo: "API"), R(5, repo: "web"));
        var config = C(pinned: new[] { "acme/api", "docs" });

        var filtered = RunFilter.Apply(snapshot, config, null);

        Assert.Equal(new long[] { 2, 3, 4, 1, 5 }, Ids(filtered));
        Assert.Null(RunFilter.Note(config, null));
    }

    [Fact]
    public void Pins_that_match_nothing_keep_the_order()
    {
        var snapshot = S(R(1, repo: "web"), R(2, repo: "api"));
        Assert.Equal(new long[] { 1, 2 }, Ids(RunFilter.Apply(snapshot, C(pinned: new[] { "mobile" }), null)));
    }

    [Fact]
    public void Filter_lists_are_trimmed_and_deduplicated()
    {
        var config = new AppConfig
        {
            BranchFilter = new() { " main ", "", "MAIN", "release/*" },
            PinnedRepos = null!,
        };
        config.Normalize();

        Assert.Equal(new[] { "main", "release/*" }, config.BranchFilter);
        Assert.Empty(config.PinnedRepos);
    }

    [Fact]
    public void Saved_unfiltered_runs_allow_a_wider_filter_after_a_restart()
    {
        // TrayApp saves the source's unfiltered snapshot and filters when it shows it.
        var path = Path.Combine(Path.GetTempPath(), $"rt-last-{Guid.NewGuid():N}.json");
        try
        {
            var fetched = S(R(1, branch: "main"), R(2, branch: "dev"), R(3, branch: "feat/x")) with { DataAt = T };
            SnapshotStore.Save(fetched, path);
            var saved = SnapshotStore.Load(path)!;

            Assert.Equal(new long[] { 1 }, Ids(RunFilter.Apply(saved, C(new[] { "main" }), null)));
            Assert.Equal(new long[] { 1, 2 }, Ids(RunFilter.Apply(saved, C(new[] { "main", "dev" }), null)));
            Assert.Equal(new long[] { 1, 2, 3 }, Ids(RunFilter.Apply(saved, C(), null)));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Filter_settings_have_safe_defaults_and_round_trip()
    {
        var defaults = new AppConfig();
        Assert.Empty(defaults.BranchFilter);
        Assert.False(defaults.OnlyMyRuns);
        Assert.Empty(defaults.PinnedRepos);

        var path = Path.Combine(Path.GetTempPath(), $"rt-filter-{Guid.NewGuid():N}.json");
        try
        {
            new AppConfig { BranchFilter = new() { "main" }, OnlyMyRuns = true, PinnedRepos = new() { "api" } }.Save(path);
            var config = AppConfig.Load(path);

            Assert.Equal(new[] { "main" }, config.BranchFilter);
            Assert.True(config.OnlyMyRuns);
            Assert.Equal(new[] { "api" }, config.PinnedRepos);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

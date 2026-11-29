using Xunit;

namespace RunnerTray.Tests;

/// <summary>The team screen's tiles: one per workflow and branch, their order, what fits, and the header.</summary>
public class TeamScreenTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 14, 0, 0, TimeSpan.Zero);

    private static RunInfo Run(long id, string repo, RunState state, int minutesAgo = 10, string workflow = "CI", string branch = "main", string actor = "octo") =>
        new(id, repo, workflow, branch, "push", actor, state, Now.AddMinutes(-minutesAgo), Now.AddMinutes(-minutesAgo + 3), $"https://github.com/acme/{repo}/actions/runs/{id}");

    private static Snapshot Snap(IReadOnlyList<RunInfo> runs, IReadOnlyList<RunnerInfo>? runners = null) =>
        new("acme", true, runs, runners ?? Array.Empty<RunnerInfo>(), null, Now) { DataAt = Now };

    [Fact]
    public void One_tile_per_workflow_and_branch_from_its_newest_run()
    {
        var runs = new[]
        {
            Run(1, "web", RunState.Failure, minutesAgo: 60),
            Run(2, "web", RunState.Success, minutesAgo: 5),
            Run(3, "web", RunState.Success, minutesAgo: 30, branch: "feature/x"),
            Run(4, "web", RunState.Success, minutesAgo: 20, workflow: "Deploy"),
        };

        var tiles = TeamScreenView.Tiles(Snap(runs), Now);

        Assert.Equal(3, tiles.Count);
        Assert.Contains(tiles, t => t.Run.Id == 2);
        Assert.DoesNotContain(tiles, t => t.Run.Id == 1);
    }

    [Fact]
    public void Failing_tiles_come_first_then_running_then_passing_then_the_rest()
    {
        var runs = new[]
        {
            Run(1, "alpha", RunState.Success),
            Run(2, "bravo", RunState.Cancelled),
            Run(3, "charlie", RunState.Running),
            Run(4, "delta", RunState.Failure),
            Run(5, "echo", RunState.Queued),
        };

        var order = TeamScreenView.Tiles(Snap(runs), Now).Select(t => t.Run.Repo).ToList();

        Assert.Equal(new[] { "delta", "charlie", "echo", "alpha", "bravo" }, order);
    }

    [Fact]
    public void The_default_branch_stands_for_the_workflow_even_when_another_branch_is_newer()
    {
        var runs = new[]
        {
            Run(1, "web", RunState.Success, minutesAgo: 50, branch: "main"),
            Run(2, "web", RunState.Success, minutesAgo: 5, branch: "feature/x"),
        };

        var latest = TeamScreenView.Latest(runs);

        Assert.True(latest.Single(w => w.Branch == "main").Primary);
        Assert.False(latest.Single(w => w.Branch == "feature/x").Primary);
        var tiles = TeamScreenView.Tiles(Snap(runs), Now);
        Assert.Equal("main", tiles[0].Run.Branch); // the primary branch first inside its group
    }

    [Fact]
    public void Without_a_default_branch_the_newest_branch_stands_for_the_workflow()
    {
        var runs = new[]
        {
            Run(1, "web", RunState.Success, minutesAgo: 50, branch: "develop"),
            Run(2, "web", RunState.Success, minutesAgo: 5, branch: "release/2"),
        };

        Assert.Equal("release/2", TeamScreenView.Latest(runs).Single(w => w.Primary).Branch);
    }

    [Fact]
    public void When_not_all_fit_the_primary_branches_stay_and_other_branches_go()
    {
        var runs = new[]
        {
            Run(1, "web", RunState.Success, branch: "main"),
            Run(2, "web", RunState.Failure, branch: "feature/a"),
            Run(3, "api", RunState.Success, branch: "main"),
        };
        var tiles = TeamScreenView.Tiles(Snap(runs), Now);

        var shown = TeamScreenView.Fit(tiles, 2);

        Assert.Equal(new[] { "api", "web" }, shown.Select(t => t.Run.Repo));
        Assert.All(shown, t => Assert.True(t.Primary));
        Assert.Equal(3, TeamScreenView.Fit(tiles, 10).Count);
    }

    [Fact]
    public void Layout_shows_every_tile_when_they_fit_and_fewer_when_they_would_be_too_small()
    {
        var all = TeamScreenView.Layout(1600, 900, 6, minTileHeight: 100, gap: 10);
        Assert.Equal(6, all.Shown);
        Assert.True(all.Columns * all.Rows >= 6);

        var some = TeamScreenView.Layout(400, 300, 50, minTileHeight: 100, gap: 10);
        Assert.InRange(some.Shown, 1, 49);
        Assert.True(some.Columns * some.Rows >= some.Shown);

        Assert.Equal(0, TeamScreenView.Layout(1600, 900, 0, 100, 10).Shown);
    }

    [Fact]
    public void A_failing_tile_says_who_broke_it_in_words()
    {
        var runs = new[]
        {
            Run(1, "web", RunState.Success, minutesAgo: 60, actor: "alice"),
            Run(2, "web", RunState.Failure, minutesAgo: 20, actor: "jlee"),
        };
        var snapshot = Snap(runs) with { Insights = RunInsights.Empty.Learn(runs) };

        var tile = Assert.Single(TeamScreenView.Tiles(snapshot, Now));

        Assert.Equal(TileCategory.Failing, tile.Category);
        Assert.Equal("Failed", tile.Status);
        Assert.Equal("Failing since a run by jlee", tile.Detail);
        Assert.Equal("CI · main", tile.Subtitle);
        Assert.Equal("17 min ago", tile.Time);
        Assert.StartsWith("Failed. web, CI, branch main. Failing since a run by jlee.", tile.Spoken, StringComparison.Ordinal);
    }

    [Fact]
    public void A_running_tile_shows_the_elapsed_time_and_keeps_saying_the_last_run_failed()
    {
        var runs = new[]
        {
            Run(1, "web", RunState.Failure, minutesAgo: 30, actor: "jlee"),
            Run(2, "web", RunState.Running, minutesAgo: 4) with { Started = Now.AddMinutes(-3).AddSeconds(-7) },
        };

        var tile = Assert.Single(TeamScreenView.Tiles(Snap(runs), Now));

        Assert.Equal(TileCategory.Running, tile.Category);
        Assert.Equal("Running", tile.Status);
        Assert.StartsWith("3:07", tile.Time, StringComparison.Ordinal);
        Assert.StartsWith("Last run failed", tile.Detail, StringComparison.Ordinal);
        Assert.Contains("Running for 3 minutes", tile.Spoken, StringComparison.Ordinal);
    }

    [Fact]
    public void Header_counts_every_tile_and_sums_up_runner_health()
    {
        var runs = new[] { Run(1, "a", RunState.Failure), Run(2, "b", RunState.Running), Run(3, "c", RunState.Success), Run(4, "d", RunState.Success) };
        var runners = new[]
        {
            new RunnerInfo("r1", Online: true, Busy: true, Array.Empty<string>()),
            new RunnerInfo("r2", Online: true, Busy: false, Array.Empty<string>()),
            new RunnerInfo("r3", Online: false, Busy: false, Array.Empty<string>()),
        };
        var snapshot = Snap(runs, runners);
        var tiles = TeamScreenView.Tiles(snapshot, Now);

        var header = TeamScreenView.Header(tiles, runners, snapshot, hidden: 1);

        Assert.Equal("1 failing · 1 running · 2 passing", header.Counts);
        Assert.Equal("Runners: 1 busy, 1 idle, 1 offline", header.Runners);
        Assert.True(header.RunnersOffline);
        Assert.Equal("1 more not shown", header.Hidden);
        Assert.Contains("1 failing, 1 running, 2 passing", header.Spoken, StringComparison.Ordinal);
    }

    [Fact]
    public void Header_says_when_the_data_is_old()
    {
        var snapshot = Snap(Array.Empty<RunInfo>()) with { Failure = FailureKind.Offline, DataAt = Now.AddMinutes(-15) };

        var header = TeamScreenView.Header(Array.Empty<TeamTile>(), Array.Empty<RunnerInfo>(), snapshot, 0);

        Assert.StartsWith("Showing data from ", header.Updated, StringComparison.Ordinal);
        Assert.Equal("", header.Runners);
    }

    [Theory]
    [InlineData(0, "just now")]
    [InlineData(5, "5 min ago")]
    [InlineData(180, "3 h ago")]
    [InlineData(60 * 30, "1 day ago")]
    [InlineData(60 * 24 * 3, "3 days ago")]
    public void Age_in_words(int minutes, string expected) => Assert.Equal(expected, TeamScreenView.Ago(Now.AddMinutes(-minutes), Now));

    [Fact]
    public void Clock_never_goes_below_zero()
    {
        Assert.Equal("0:00", TeamScreenView.Clock(TimeSpan.FromSeconds(-5)));
        Assert.Equal("1:02:03", TeamScreenView.Clock(new TimeSpan(1, 2, 3)));
    }
}

using Xunit;

namespace RunnerTray.Tests;

public class PaletteTests
{
    [Theory]
    [InlineData("#000000", "#FFFFFF", 21.0)]
    [InlineData("#FFFFFF", "#FFFFFF", 1.0)]
    [InlineData("#767676", "#FFFFFF", 4.54)] // the classic lightest grey that passes AA on white
    [InlineData("#0D1117", "#E6EDF3", 16.02)]
    public void Contrast_ratio_follows_wcag(string a, string b, double expected)
    {
        var ratio = Rgb.Contrast(Rgb.Parse(a), Rgb.Parse(b));

        Assert.Equal(expected, ratio, 2);
        Assert.Equal(ratio, Rgb.Contrast(Rgb.Parse(b), Rgb.Parse(a))); // order does not matter
    }

    [Fact]
    public void Parse_reads_hex_and_rejects_other_text()
    {
        Assert.Equal(new Rgb(9, 105, 218), Rgb.Parse("#0969DA"));
        Assert.Equal("#0969DA", Rgb.Parse("0969da").ToString());
        Assert.Throws<FormatException>(() => Rgb.Parse("#FFF"));
    }

    [Theory]
    [InlineData("light")]
    [InlineData("dark")]
    public void Every_colour_pair_meets_wcag_aa(string name)
    {
        var palette = name == "light" ? Palette.Light : Palette.Dark;

        var failures = palette.Checks().Where(c => !c.Passes)
            .Select(c => $"{c.What}: {c.Front} on {c.Back} is {c.Ratio:F2}:1, needs {c.Minimum}:1").ToList();

        Assert.True(palette.Checks().Count() >= 25, "Expected every text, badge and focus pair to be checked.");
        Assert.Empty(failures);
    }

    [Fact]
    public void Checks_catch_a_colour_that_is_too_light()
    {
        var weak = Palette.Light with { Muted = Rgb.Parse("#AAAAAA") };

        Assert.Contains(weak.Checks(), c => !c.Passes && c.What.StartsWith("Muted text", StringComparison.Ordinal));
    }

    [Fact]
    public void Light_and_dark_palettes_differ()
    {
        Assert.Same(Palette.Light, Palette.For(light: true));
        Assert.Same(Palette.Dark, Palette.For(light: false));
        Assert.True(Palette.Light.Bg.Luminance > 0.9);
        Assert.True(Palette.Dark.Bg.Luminance < 0.05);
    }
}

public class ThemeModeTests
{
    [Theory]
    [InlineData("system", true, true)]
    [InlineData("system", false, false)]
    [InlineData("system", null, false)] // Windows does not say: dark, as before
    [InlineData("light", false, true)]
    [InlineData("dark", true, false)]
    [InlineData(" LIGHT ", null, true)]
    [InlineData("purple", true, true)] // unknown: follows Windows
    [InlineData(null, false, false)]
    public void Theme_setting_picks_light_or_dark(string? mode, bool? windowsLight, bool expected)
    {
        Assert.Equal(expected, ThemeModes.UseLight(mode, windowsLight));
    }

    [Theory]
    [InlineData("Dark", "dark")]
    [InlineData("", "system")]
    [InlineData("blue", "system")]
    [InlineData(null, "system")]
    public void Theme_is_normalized(string? written, string expected)
    {
        Assert.Equal(expected, ThemeModes.Normalize(written));
    }

    [Theory]
    [InlineData("Repository", "repository")]
    [InlineData("status", "status")]
    [InlineData("owner", "none")]
    [InlineData(null, "none")]
    public void Grouping_is_normalized(string? written, string expected)
    {
        Assert.Equal(expected, RunGroupings.Normalize(written));
    }
}

public class AppearanceConfigTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "runnertray-tests-" + Guid.NewGuid().ToString("N"));

    public AppearanceConfigTests()
    {
        Directory.CreateDirectory(_dir);
        Log.Enabled = false;
    }

    [Fact]
    public void Appearance_defaults_follow_windows_without_groups_or_compact_rows()
    {
        var config = new AppConfig();

        Assert.Equal("system", config.Theme);
        Assert.Equal("none", config.GroupRunsBy);
        Assert.False(config.CompactRows);
    }

    [Fact]
    public void Old_config_without_appearance_loads_with_defaults()
    {
        var path = Path.Combine(_dir, "config.json");
        File.WriteAllText(path, """{"owner": "acme", "hidePassingRuns": true}""");

        var config = AppConfig.Load(path);

        Assert.Null(config.LoadError);
        Assert.Equal("system", config.Theme);
        Assert.Equal("none", config.GroupRunsBy);
        Assert.False(config.CompactRows);
    }

    [Fact]
    public void Appearance_round_trips_and_unknown_values_are_cleaned()
    {
        var path = Path.Combine(_dir, "config.json");
        new AppConfig { Theme = "Light", GroupRunsBy = "STATUS", CompactRows = true }.Save(path);
        var saved = AppConfig.Load(path);

        File.WriteAllText(path, """{"theme": "neon", "groupRunsBy": "colour"}""");
        var cleaned = AppConfig.Load(path);

        Assert.Equal("light", saved.Theme);
        Assert.Equal("status", saved.GroupRunsBy);
        Assert.True(saved.CompactRows);
        Assert.Equal("system", cleaned.Theme);
        Assert.Equal("none", cleaned.GroupRunsBy);
    }

    [Fact]
    public void Appearance_stays_on_this_pc_when_settings_are_shared()
    {
        var team = new AppConfig { Owner = "acme", Theme = "light", GroupRunsBy = "status", CompactRows = true };
        var file = SettingsTransfer.Export(team, includeDocker: false, DateTimeOffset.Now);
        var mine = new AppConfig { Theme = "dark", GroupRunsBy = "repository" };

        var import = SettingsTransfer.Read(file, mine).Config!;

        Assert.DoesNotContain("\"theme\"", file, StringComparison.Ordinal);
        Assert.DoesNotContain("\"groupRunsBy\"", file, StringComparison.Ordinal);
        Assert.DoesNotContain("\"compactRows\"", file, StringComparison.Ordinal);
        Assert.Equal("acme", import.Owner);
        Assert.Equal("dark", import.Theme);
        Assert.Equal("repository", import.GroupRunsBy);
        Assert.False(import.CompactRows);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
        }

        GC.SuppressFinalize(this);
    }
}

public class RunViewTests
{
    private static readonly DateTimeOffset T = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);

    private static RunInfo Run(long id, string repo, RunState state, string workflow = "CI", string branch = "main", string actor = "octo", string message = "") =>
        new(id, repo, workflow, branch, "push", actor, state, T, T, $"https://github.com/o/{repo}/actions/runs/{id}") { Message = message };

    private static readonly RunInfo[] Runs =
    {
        Run(1, "atlas-mobile", RunState.Failure, "Android release", "release/3.2", "jlee", "Bump Gradle to 8.10"),
        Run(2, "web", RunState.Running, "Deploy", "main", "m-santos", "Fix login redirect"),
        Run(3, "atlas-mobile", RunState.Success, "Unit tests", "main", "dependabot[bot]"),
        Run(4, "api", RunState.Queued, "CI", "feature/rate-limit", "jlee"),
        Run(5, "web", RunState.Success, "CI", "main", "octo"),
        Run(6, "api", RunState.Cancelled, "Nightly", "main", "octo"),
    };

    [Theory]
    [InlineData("", 6)]
    [InlineData("   ", 6)]
    [InlineData("atlas", 2)]          // repository
    [InlineData("DEPLOY", 1)]         // workflow, any case
    [InlineData("release/3", 1)]      // branch
    [InlineData("jlee", 2)]           // actor
    [InlineData("gradle", 1)]         // commit message
    [InlineData("web ci", 1)]         // every word must match somewhere
    [InlineData("nothing-like-this", 0)]
    public void Search_matches_repo_workflow_branch_actor_or_commit(string query, int expected)
    {
        Assert.Equal(expected, RunView.Search(Runs, query).Count);
    }

    [Fact]
    public void Search_keeps_the_order()
    {
        Assert.Equal(new long[] { 2, 3, 5, 6 }, RunView.Search(Runs, "main").Select(r => r.Id));
    }

    [Theory]
    [InlineData(0, "No runs match")]
    [InlineData(1, "1 run matches")]
    [InlineData(7, "7 runs match")]
    public void Match_count_is_said_in_words(int count, string expected)
    {
        Assert.Equal(expected, RunView.MatchWords(count));
    }

    [Fact]
    public void No_grouping_gives_one_group_without_a_header()
    {
        var groups = RunView.Group(Runs, "none");

        var only = Assert.Single(groups);
        Assert.Equal("", only.Title);
        Assert.Equal(Runs.Select(r => r.Id), only.Runs.Select(r => r.Id));
    }

    [Fact]
    public void Grouping_by_repository_keeps_first_appearance_order()
    {
        var groups = RunView.Group(Runs, "repository");

        Assert.Equal(new[] { "atlas-mobile", "web", "api" }, groups.Select(g => g.Title));
        Assert.Equal(new long[] { 1, 3 }, groups[0].Runs.Select(r => r.Id));
        Assert.Equal("Repository atlas-mobile, 2 runs", groups[0].Spoken);
    }

    [Fact]
    public void Grouping_by_status_puts_failures_first()
    {
        var groups = RunView.Group(Runs, "status");

        Assert.Equal(new[] { "Failed", "Running", "Queued", "Passed", "Cancelled" }, groups.Select(g => g.Title));
        Assert.Equal(new long[] { 3, 5 }, groups[3].Runs.Select(r => r.Id));
        Assert.Equal("Failed, 1 run", groups[0].Spoken);
    }

    [Fact]
    public void Grouping_nothing_gives_no_groups()
    {
        Assert.Empty(RunView.Group(Array.Empty<RunInfo>(), "status"));
        Assert.Empty(RunView.Group(Array.Empty<RunInfo>(), "repository"));
    }
}

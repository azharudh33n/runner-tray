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

public class ColorRoleTests
{
    // A high contrast theme: black window, white text, cyan highlight.
    private static Rgb HighContrast(ColorRole role) => ColorRoles.HighContrast(role) switch
    {
        SystemColorRole.Window => Rgb.Parse("#000000"),
        SystemColorRole.Highlight => Rgb.Parse("#1AEBFF"),
        _ => Rgb.Parse("#FFFFFF"),
    };

    private sealed class Element
    {
        public Dictionary<ColorPart, Rgb> Colors { get; } = new();
    }

    // The panel's long-lived parts: background, muted status text, surface buttons with borders, the search border, the error banner.
    private static (Element Element, ColorPart Part, ColorRole Role)[] Parts()
    {
        var form = new Element();
        var status = new Element();
        var button = new Element();
        var search = new Element();
        var banner = new Element();
        return new[]
        {
            (form, ColorPart.Back, ColorRole.Bg), (form, ColorPart.Fore, ColorRole.Fg),
            (status, ColorPart.Fore, ColorRole.Muted),
            (button, ColorPart.Back, ColorRole.Surface), (button, ColorPart.Fore, ColorRole.Fg),
            (button, ColorPart.Border, ColorRole.Border), (button, ColorPart.HoverBack, ColorRole.Hover),
            (search, ColorPart.Back, ColorRole.Focus),
            (banner, ColorPart.Back, ColorRole.ErrorBg),
        };
    }

    [Theory]
    [InlineData(ColorRole.Bg, SystemColorRole.Window)]
    [InlineData(ColorRole.Surface, SystemColorRole.Window)]
    [InlineData(ColorRole.ErrorBg, SystemColorRole.Window)]
    [InlineData(ColorRole.OnBadge, SystemColorRole.Window)]
    [InlineData(ColorRole.Hover, SystemColorRole.Highlight)]
    [InlineData(ColorRole.Focus, SystemColorRole.Highlight)]
    [InlineData(ColorRole.Fg, SystemColorRole.WindowText)]
    [InlineData(ColorRole.Muted, SystemColorRole.WindowText)]
    [InlineData(ColorRole.Border, SystemColorRole.WindowText)]
    [InlineData(ColorRole.Red, SystemColorRole.WindowText)]
    public void High_contrast_uses_system_colours_by_role(ColorRole role, SystemColorRole expected)
    {
        Assert.Equal(expected, ColorRoles.HighContrast(role));
    }

    [Fact]
    public void Every_role_has_a_colour_in_both_palettes()
    {
        foreach (var role in Enum.GetValues<ColorRole>())
        {
            _ = Palette.Light.Get(role); // throws for a role without a colour
            _ = Palette.Dark.Get(role);
        }

        Assert.Equal(Palette.Dark.Muted, Palette.Dark.Get(ColorRole.Muted));
        Assert.Equal(Palette.Light.ErrorBg, Palette.Light.Get(ColorRole.ErrorBg));
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void Colours_by_role_come_back_exactly_after_high_contrast(string name)
    {
        var palette = name == "light" ? Palette.Light : Palette.Dark;
        var roles = new ColorRoleMap<Element>();
        var parts = Parts();
        foreach (var (element, part, role) in parts) roles.Set(element, part, role);

        void Paint(Func<ColorRole, Rgb> colour)
        {
            foreach (var element in parts.Select(p => p.Element).Distinct())
            {
                foreach (var (part, role) in roles.Get(element)) element.Colors[part] = colour(role);
            }
        }

        Paint(palette.Get);
        var before = parts.Select(p => p.Element.Colors[p.Part]).ToList();
        Paint(HighContrast);
        Paint(palette.Get);

        Assert.Equal(before, parts.Select(p => p.Element.Colors[p.Part]).ToList());
        Assert.Equal(palette.Muted, parts.Single(p => p.Role == ColorRole.Muted).Element.Colors[ColorPart.Fore]);
    }

    [Fact]
    public void Matching_colours_cannot_restore_roles_after_high_contrast()
    {
        // The old way: find the high contrast colour in the old swatch list (this order) and take the first role with it.
        var all = new[]
        {
            ColorRole.Bg, ColorRole.Fg, ColorRole.Surface, ColorRole.Muted, ColorRole.Hover, ColorRole.Border, ColorRole.Focus,
            ColorRole.Blue, ColorRole.Green, ColorRole.Red, ColorRole.Yellow, ColorRole.Gray, ColorRole.ErrorBg, ColorRole.OnBadge,
        };
        ColorRole Guess(Rgb c) => all.First(r => HighContrast(r) == c);

        Assert.Equal(ColorRole.Fg, Guess(HighContrast(ColorRole.Muted)));       // muted text would come back as text colour
        Assert.Equal(ColorRole.Bg, Guess(HighContrast(ColorRole.ErrorBg)));     // the error banner would lose its colour
        Assert.Equal(ColorRole.Hover, Guess(HighContrast(ColorRole.Focus)));    // the focus border would become hover
    }

    [Fact]
    public void Role_map_keeps_the_latest_role_and_is_empty_for_unknown_elements()
    {
        var roles = new ColorRoleMap<Element>();
        var search = new Element();

        roles.Set(search, ColorPart.Back, ColorRole.Muted);
        roles.Set(search, ColorPart.Back, ColorRole.Focus);

        Assert.Equal(ColorRole.Focus, roles.Get(search)[ColorPart.Back]);
        Assert.Empty(roles.Get(new Element()));
    }
}

public class StatusLineTests
{
    private static readonly DateTimeOffset At = new(2026, 11, 28, 13, 40, 5, TimeSpan.Zero);

    [Fact]
    public void Status_line_is_short_and_screen_readers_hear_every_key()
    {
        var status = RunView.Status(At, null, 10);

        Assert.Equal("Updated 13:40:05  ·  10 recent runs  ·  Ctrl+F search", status.Text);
        Assert.Equal("Updated 13:40:05, 10 recent runs. Keys: Ctrl+F search, F5 refresh, Esc close.", status.Spoken);
    }

    [Fact]
    public void Status_line_says_when_the_data_is_old()
    {
        var status = RunView.Status(At, At.AddMinutes(-20), 1);

        Assert.Equal("Showing data from 13:20  ·  1 recent run  ·  Ctrl+F search", status.Text);
        Assert.StartsWith("Showing data from 13:20, 1 recent run. Keys:", status.Spoken, StringComparison.Ordinal);
    }

    [Fact]
    public void Status_line_stays_shorter_than_the_line_that_wrapped()
    {
        // "Updated 13:40:05   ·   10 recent runs   ·   F5 refresh, Ctrl+F search, Esc close" (82 characters) wrapped
        // in the 480-pixel panel; "...F5 refresh, Esc close" (68 characters) fitted.
        Assert.True(RunView.Status(At, null, 50).Text.Length <= 62);
        Assert.True(RunView.Status(At, At, 50).Text.Length <= 62);
    }
}

public class NoRunsLineTests
{
    private static Snapshot Empty => Snapshot.Empty("octo");

    [Fact]
    public void No_runs_yet_only_after_a_refresh_that_worked() =>
        Assert.Equal(NoRunsLine.NoRunsYet, RunView.NoRuns(Empty));

    [Fact]
    public void An_account_without_data_yet_is_loading()
    {
        var placeholder = Snapshot.Placeholder("contoso", "ghes.example.com");

        Assert.True(placeholder.Loading);
        Assert.Equal("contoso", placeholder.Owner);
        Assert.Equal("ghes.example.com", placeholder.Host);
        Assert.Empty(placeholder.Runs);
        Assert.False(Empty.Loading);
        Assert.Equal(NoRunsLine.Loading, RunView.NoRuns(placeholder));
    }

    [Fact]
    public void Not_signed_in_says_runs_show_after_sign_in() =>
        Assert.Equal(NoRunsLine.SignIn, RunView.NoRuns(Empty with { Failure = FailureKind.SignInRequired }));

    [Theory]
    [InlineData(FailureKind.Offline)]
    [InlineData(FailureKind.RateLimited)]
    [InlineData(FailureKind.ServerError)]
    [InlineData(FailureKind.Forbidden)]
    [InlineData(FailureKind.NotFound)]
    public void A_failed_refresh_says_nothing_about_runs(FailureKind failure) =>
        Assert.Equal(NoRunsLine.None, RunView.NoRuns(Empty with { Failure = failure }));

    [Fact]
    public void Missing_access_says_nothing_about_runs()
    {
        Assert.Equal(NoRunsLine.None, RunView.NoRuns(Empty with { InstallUrl = "https://github.com/apps/runnertray/installations/new" }));
        Assert.Equal(NoRunsLine.None, RunView.NoRuns(Empty with { Access = new AccessProblem(AccessProblemKind.SingleSignOn, "SSO", "https://github.com") }));
        Assert.Equal(NoRunsLine.None, RunView.NoRuns(Empty with { Blocked = true }));
        // Some repositories are visible: their runs were read, so "No runs yet" is true.
        Assert.Equal(NoRunsLine.NoRunsYet, RunView.NoRuns(Empty with { Access = new AccessProblem(AccessProblemKind.SomeRepositories, "Some", "https://github.com") }));
    }
}

public class WelcomeStepsTests
{
    [Theory]
    [InlineData(TokenKind.None, false, false)]
    [InlineData(TokenKind.GitHubCli, false, false)] // found, but the user did not choose it yet
    [InlineData(TokenKind.GitHubCli, true, true)]
    [InlineData(TokenKind.SignedIn, false, true)]
    [InlineData(TokenKind.Environment, false, true)]
    [InlineData(TokenKind.Pasted, false, true)]
    public void Done_and_step_2_wait_for_a_sign_in(TokenKind kind, bool cliChosen, bool expected)
    {
        Assert.Equal(expected, WelcomeSteps.CanFinish(kind, cliChosen));
        Assert.Equal(expected, WelcomeSteps.CanChooseWatch(kind, cliChosen));
    }

    [Fact]
    public void An_added_enterprise_account_allows_done_without_a_github_com_sign_in()
    {
        Assert.True(WelcomeSteps.CanFinish(TokenKind.None, cliChosen: false, enterpriseAdded: true));
        Assert.False(WelcomeSteps.CanChooseWatch(TokenKind.None, cliChosen: false));
    }
}

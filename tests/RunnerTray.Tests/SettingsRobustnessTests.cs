using Xunit;

namespace RunnerTray.Tests;

/// <summary>Bad values in config.json or in a shared settings file never stop RunnerTray, and long lists are cut.</summary>
public class SettingsRobustnessTests
{
    private const string Header = """{"format":"runnertray-settings","version":1,"settings":""";

    private static string File(string settings) => Header + settings + "}";

    private static string Names(int count, string prefix) =>
        "[" + string.Join(",", Enumerable.Range(1, count).Select(i => $"\"{prefix}{i}\"")) + "]";

    [Fact]
    public void Config_file_with_null_list_entries_loads_without_an_error()
    {
        var path = Path.Combine(Path.GetTempPath(), $"runnertray-null-{Guid.NewGuid():N}.json");
        System.IO.File.WriteAllText(path, """
            {"owner":null,"repos":[null," web ",""],"branchFilter":[null],"pinnedRepos":[null,"api"],
             "mutedWorkflows":[null],"mutedActors":[null,"@bot"],"notifyEvents":[null,"push"],"runnerNameFilter":null}
            """);
        try
        {
            var config = AppConfig.Load(path);

            Assert.Null(config.LoadError);
            Assert.Equal(new[] { "web" }, config.Repos);
            Assert.Empty(config.BranchFilter);
            Assert.Equal(new[] { "api" }, config.PinnedRepos);
            Assert.Empty(config.MutedWorkflows);
            Assert.Equal(new[] { "bot" }, config.MutedActors);
            Assert.Equal("", config.Owner);
        }
        finally
        {
            System.IO.File.Delete(path);
        }
    }

    [Fact]
    public void Lists_are_cut_to_their_limits()
    {
        var config = new AppConfig
        {
            Repos = Enumerable.Range(1, 500).Select(i => $"repo{i}").ToList(),
            MutedWorkflows = Enumerable.Range(1, 150).Select(i => $"repo{i}/CI").ToList(),
            MutedActors = Enumerable.Range(1, 80).Select(i => $"user{i}").ToList(),
            BranchFilter = Enumerable.Range(1, 80).Select(i => $"b{i}").ToList(),
            PinnedRepos = Enumerable.Range(1, 80).Select(i => $"p{i}").ToList(),
        };

        config.Normalize();

        Assert.Equal(AppConfig.MaxRepos, config.Repos.Count);
        Assert.Equal("repo1", config.Repos[0]);
        Assert.Equal(AppConfig.MaxMutedWorkflows, config.MutedWorkflows.Count);
        Assert.Equal(AppConfig.MaxListItems, config.MutedActors.Count);
        Assert.Equal(AppConfig.MaxListItems, config.BranchFilter.Count);
        Assert.Equal(AppConfig.MaxListItems, config.PinnedRepos.Count);
    }

    [Fact]
    public void Import_with_null_entries_drops_them()
    {
        var import = SettingsTransfer.Read(File("""{"repos":[null,"web"],"mutedWorkflows":[null],"branchFilter":[null]}"""), new AppConfig());

        Assert.Null(import.Error);
        Assert.Equal(new[] { "web" }, import.Config!.Repos);
    }

    [Theory]
    [InlineData("""{"format":"runnertray-settings","format":"runnertray-settings","settings":{}}""")]
    [InlineData("""{"format":"runnertray-settings","settings":{"owner":"a","owner":"b"}}""")]
    public void Import_with_a_setting_written_twice_says_so(string file)
    {
        var import = SettingsTransfer.Read(file, new AppConfig());

        Assert.Null(import.Config);
        Assert.Contains("same setting twice", import.Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"lookbackDays":"many"}""")]
    [InlineData("""{"repos":{"web":1}}""")]
    [InlineData("""{"notifyOnFailure":3}""")]
    [InlineData("""{"repos":[1,2]}""")]
    [InlineData("""{"runCount":1e300}""")]
    [InlineData("""{"lookbackDays":99999999999999999999}""")]
    [InlineData("""{"runnerOfflineMinutes":-99999999999}""")]
    public void Import_with_wrong_types_or_huge_numbers_gives_a_message(string settings)
    {
        var import = SettingsTransfer.Read(File(settings), new AppConfig());

        Assert.Null(import.Config);
        Assert.False(string.IsNullOrEmpty(import.Error));
    }

    [Fact]
    public void Import_of_a_long_repository_list_keeps_100_and_says_how_many_were_in_the_file()
    {
        var import = SettingsTransfer.Read(File($$"""{"repos":{{Names(500, "repo")}},"mutedActors":{{Names(60, "u")}}}"""), new AppConfig());

        Assert.Null(import.Error);
        Assert.Equal(100, import.Config!.Repos.Count);
        Assert.Contains("500 repositories; only the first 100 are kept.", import.Warnings);
        Assert.Contains("60 muted people; only the first 50 are kept.", import.Warnings);
    }

    [Fact]
    public void Import_within_limits_has_no_warnings()
    {
        var import = SettingsTransfer.Read(File($$"""{"repos":{{Names(100, "repo")}}}"""), new AppConfig());

        Assert.Empty(import.Warnings);
    }

    [Theory]
    [InlineData(false, false, false, true)]  // portable zip, first start: no settings file, no Velopack first run
    [InlineData(false, false, true, false)]  // portable zip, next start: the file was created at the first start
    [InlineData(false, true, false, true)]   // Setup.exe first run
    [InlineData(false, true, true, true)]    // Setup.exe first run over kept settings (reinstall)
    [InlineData(true, false, false, false)]  // demo mode and UI tests
    [InlineData(true, true, false, false)]
    public void Welcome_shows_on_the_first_start_only(bool demo, bool velopackFirstRun, bool fileExists, bool expected) =>
        Assert.Equal(expected, FirstStart.ShowWelcome(demo, velopackFirstRun, fileExists));
}

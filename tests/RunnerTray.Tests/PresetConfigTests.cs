using Xunit;

namespace RunnerTray.Tests;

/// <summary>The IT preset file: used on a user's first start only, in config.json or export shape.</summary>
public sealed class PresetConfigTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"runnertray-preset-{Guid.NewGuid():N}");

    public PresetConfigTests() => Directory.CreateDirectory(_dir);

    private string Preset => Path.Combine(_dir, "preset.json");

    private string Config => Path.Combine(_dir, "user", "config.json");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void First_start_copies_the_preset_into_the_settings_file()
    {
        File.WriteAllText(Preset, """{ "owner": "acme", "repos": ["web", "api"], "autoUpdate": false, "workflowRules": [ { "pattern": "*/Deploy", "notify": "all" } ] }""");

        Assert.True(PresetConfig.CopyOnFirstStart(Preset, Config, FakePathSecurity.Protected));

        var config = AppConfig.Load(Config);
        Assert.Equal("acme", config.Owner);
        Assert.Equal(new[] { "web", "api" }, config.Repos);
        Assert.False(config.AutoUpdate);
        Assert.Equal("*/Deploy", Assert.Single(config.WorkflowRules).Pattern);
        Assert.Equal(15, config.RunCount); // values not in the preset are the defaults
    }

    [Fact]
    public void Later_starts_never_use_the_preset()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Config)!);
        File.WriteAllText(Config, """{ "owner": "me" }""");
        File.WriteAllText(Preset, """{ "owner": "acme" }""");

        Assert.False(PresetConfig.CopyOnFirstStart(Preset, Config, FakePathSecurity.Protected));
        Assert.Equal("me", AppConfig.Load(Config).Owner);
    }

    [Fact]
    public void No_preset_changes_nothing()
    {
        Assert.False(PresetConfig.CopyOnFirstStart(Preset, Config, FakePathSecurity.Protected));
        Assert.False(File.Exists(Config));
    }

    [Fact]
    public void A_broken_preset_is_not_used()
    {
        File.WriteAllText(Preset, """{ "owner": "acme", """);
        Assert.False(PresetConfig.CopyOnFirstStart(Preset, Config, FakePathSecurity.Protected));
        Assert.False(File.Exists(Config));

        File.WriteAllText(Preset, """{ "runCount": "many" }""");
        Assert.False(PresetConfig.CopyOnFirstStart(Preset, Config, FakePathSecurity.Protected));
        Assert.False(File.Exists(Config));
    }

    [Fact]
    public void An_exported_settings_file_works_as_a_preset()
    {
        var team = new AppConfig { Owner = "acme", MutedWorkflows = new() { "web/Nightly" } };
        File.WriteAllText(Preset, SettingsTransfer.Export(team, includeDocker: false, DateTimeOffset.Now));

        Assert.True(PresetConfig.CopyOnFirstStart(Preset, Config, FakePathSecurity.Protected));
        var config = AppConfig.Load(Config);
        Assert.Equal("acme", config.Owner);
        Assert.Equal(new[] { "web/Nightly" }, config.MutedWorkflows);
    }

    [Fact]
    public void Names_match_without_case_and_values_are_kept_in_safe_ranges()
    {
        var config = PresetConfig.Parse("""{ "Owner": "acme", "RUNCOUNT": 500, "unknown": 1, /* comment */ }""", out var error);
        Assert.Null(error);
        Assert.NotNull(config);
        Assert.Equal("acme", config.Owner);
        Assert.Equal(50, config.RunCount);
    }

    [Fact]
    public void Text_that_is_not_an_object_gives_an_error()
    {
        Assert.Null(PresetConfig.Parse("[1, 2]", out var error));
        Assert.NotNull(error);
    }
}

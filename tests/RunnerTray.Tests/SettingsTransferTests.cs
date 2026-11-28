using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace RunnerTray.Tests;

/// <summary>Export and import of shared settings: round trip, unknown fields, no secrets, clear errors.</summary>
public class SettingsTransferTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 9, 0, 0, TimeSpan.Zero);

    private static AppConfig Team() => new()
    {
        Owner = "acme",
        Repos = new() { "web", "api" },
        LookbackDays = 5,
        RunCount = 20,
        HidePassingRuns = true,
        BranchFilter = new() { "main", "release/*" },
        OnlyMyRuns = true,
        PinnedRepos = new() { "api" },
        ShowSelfHostedRunners = false,
        RunnerNameFilter = "build",
        NotifyOnSuccess = true,
        NotifyOnFixed = false,
        MutedWorkflows = new() { "web/Nightly" },
        DockerJobLabel = "ci-job=build-box",
        DockerWorkDir = "/work",
        Hotkey = "Ctrl+Alt+R",
        RefreshSeconds = 120,
        AutoUpdate = false,
        UpdateChannel = UpdateChannels.Beta,
        NotificationsPausedUntil = Now.AddHours(1),
    };

    private static JsonObject SettingsIn(string file) => JsonNode.Parse(file)!["settings"]!.AsObject();

    [Fact]
    public void Round_trip_brings_the_watch_list_filters_and_notification_rules()
    {
        var file = SettingsTransfer.Export(Team(), includeDocker: false, Now);
        var mine = new AppConfig { Hotkey = "", RefreshSeconds = 300 };

        var import = SettingsTransfer.Read(file, mine);

        Assert.Null(import.Error);
        var c = import.Config!;
        Assert.Equal("acme", c.Owner);
        Assert.Equal(new[] { "web", "api" }, c.Repos);
        Assert.Equal(5, c.LookbackDays);
        Assert.Equal(20, c.RunCount);
        Assert.True(c.HidePassingRuns);
        Assert.Equal(new[] { "main", "release/*" }, c.BranchFilter);
        Assert.True(c.OnlyMyRuns);
        Assert.Equal(new[] { "api" }, c.PinnedRepos);
        Assert.False(c.ShowSelfHostedRunners);
        Assert.Equal("build", c.RunnerNameFilter);
        Assert.True(c.NotifyOnSuccess);
        Assert.False(c.NotifyOnFixed);
        Assert.Equal(new[] { "web/Nightly" }, c.MutedWorkflows);

        // Personal and machine settings stay as they were on this PC.
        Assert.Equal("", c.Hotkey);
        Assert.Equal(300, c.RefreshSeconds);
        Assert.True(c.AutoUpdate);
        Assert.Equal(UpdateChannels.Stable, c.UpdateChannel);
        Assert.Null(c.NotificationsPausedUntil);
        Assert.Equal("", c.DockerJobLabel);
    }

    [Fact]
    public void Export_leaves_out_personal_and_machine_settings()
    {
        var settings = SettingsIn(SettingsTransfer.Export(Team(), includeDocker: false, Now));

        foreach (var local in new[] { "hotkey", "refreshSeconds", "autoUpdate", "updateChannel", "notificationsPausedUntil", "dockerJobLabel", "dockerWorkDir", "loadError" })
        {
            Assert.False(settings.ContainsKey(local), $"{local} must not be exported.");
        }

        Assert.True(settings.ContainsKey("owner"));
        Assert.True(settings.ContainsKey("mutedWorkflows"));
    }

    [Fact]
    public void Docker_settings_are_exported_only_when_asked()
    {
        var file = SettingsTransfer.Export(Team(), includeDocker: true, Now);

        Assert.Equal("ci-job=build-box", SettingsIn(file)["dockerJobLabel"]!.GetValue<string>());
        Assert.Equal("ci-job=build-box", SettingsTransfer.Read(file, new AppConfig()).Config!.DockerJobLabel);
    }

    [Fact]
    public void Export_has_no_secrets()
    {
        var file = SettingsTransfer.Export(Team(), includeDocker: true, Now);
        var root = JsonNode.Parse(file)!.AsObject();

        Assert.Equal(SettingsTransfer.Format, root["format"]!.GetValue<string>());
        Assert.Equal(SettingsTransfer.Version, root["version"]!.GetValue<int>());
        foreach (var (key, _) in SettingsIn(file))
        {
            foreach (var secret in new[] { "token", "secret", "password", "credential" })
            {
                Assert.DoesNotContain(secret, key, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    [Fact]
    public void Unknown_and_local_fields_in_a_file_are_ignored()
    {
        var file = """
            {
              "format": "runnertray-settings",
              "version": 9,
              "comesFromTheFuture": { "x": 1 },
              "settings": {
                "owner": "acme",
                "settingFromANewerVersion": true,
                "hotkey": "Ctrl+Alt+X",
                "updateChannel": "beta",
              }
            }
            """;

        var import = SettingsTransfer.Read(file, new AppConfig());

        Assert.Null(import.Error);
        Assert.Equal("acme", import.Config!.Owner);
        Assert.Equal(GlobalHotkey.Default, import.Config.Hotkey);
        Assert.Equal(UpdateChannels.Stable, import.Config.UpdateChannel);
        Assert.Equal(new[] { "Owner: your account → acme" }, import.Changes);
    }

    [Fact]
    public void Summary_says_what_changes_in_words()
    {
        var file = SettingsTransfer.Export(new AppConfig { Owner = "acme", NotifyOnSuccess = true, BranchFilter = new() { "main" } }, false, Now);

        var import = SettingsTransfer.Read(file, new AppConfig());

        Assert.Contains("Owner: your account → acme", import.Changes);
        Assert.Contains("Notify when a run passes: off → on", import.Changes);
        Assert.Contains("Branches: none → main", import.Changes);
        Assert.Equal(3, import.Changes.Count);
    }

    [Fact]
    public void Same_settings_give_no_changes()
    {
        var config = Team();

        var import = SettingsTransfer.Read(SettingsTransfer.Export(config, true, Now), config);

        Assert.Null(import.Error);
        Assert.Empty(import.Changes);
    }

    [Fact]
    public void Imported_values_are_kept_in_safe_ranges()
    {
        var file = """{"format":"runnertray-settings","version":1,"settings":{"runCount":999,"lookbackDays":0}}""";

        var c = SettingsTransfer.Read(file, new AppConfig()).Config!;

        Assert.Equal(50, c.RunCount);
        Assert.Equal(1, c.LookbackDays);
    }

    [Theory]
    [InlineData("this is not json", "error on line 1")]
    [InlineData("""{"owner":"acme"}""", "not a RunnerTray settings file")]
    [InlineData("""{"format":"something-else","settings":{}}""", "not a RunnerTray settings file")]
    [InlineData("""{"format":"runnertray-settings","settings":{"repos":5}}""", "cannot read (repos)")]
    [InlineData("", "error")]
    public void Invalid_files_give_a_clear_message_and_change_nothing(string file, string expected)
    {
        var import = SettingsTransfer.Read(file, new AppConfig());

        Assert.Null(import.Config);
        Assert.Empty(import.Changes);
        Assert.Contains(expected, import.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Exported_file_is_readable_json_with_camel_case_names()
    {
        var file = SettingsTransfer.Export(new AppConfig(), false, Now);

        using var doc = JsonDocument.Parse(file);
        Assert.True(doc.RootElement.GetProperty("settings").TryGetProperty("lookbackDays", out _));
        Assert.Equal(Now.ToString("O"), doc.RootElement.GetProperty("exported").GetString());
    }
}

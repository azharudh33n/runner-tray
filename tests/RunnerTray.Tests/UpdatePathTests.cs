using System.Text.Json;
using Microsoft.Win32;
using Xunit;

namespace RunnerTray.Tests;

/// <summary>
/// The update from RunnerTray 0.9.9 to 1.3: settings files and sign-ins in the exact 0.9.9 shape keep working, and the
/// update does not switch on what the user turned off or never chose.
/// </summary>
public sealed class UpdatePathTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"RunnerTray-Tests-{Guid.NewGuid():N}");

    public UpdatePathTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    /// <summary>A config.json as RunnerTray 0.9.9 writes it: every setting of 0.9.9, camelCase, no accounts.</summary>
    private static string Config099(bool notifyOnFailure, bool notifyOnSuccess, string repos = """["web","api"]""", string extra = "") => $$"""
        {
          "owner": "acme",
          "repos": {{repos}},
          "lookbackDays": 2,
          "runCount": 15,
          "refreshSeconds": 60,
          "showSelfHostedRunners": true,
          "runnerNameFilter": "",
          "dockerJobLabel": "",
          "dockerWorkDir": "/actions-runner/_work",
          "notifyOnFailure": {{(notifyOnFailure ? "true" : "false")}},
          "notifyOnSuccess": {{(notifyOnSuccess ? "true" : "false")}},
          {{extra}}"autoUpdate": true
        }
        """;

    private AppConfig Load(string json)
    {
        var path = Path.Combine(_dir, $"config-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, json);
        return AppConfig.Load(path);
    }

    private static void AssertNewNotificationsOff(AppConfig config)
    {
        Assert.False(config.NotifyOnFixed);
        Assert.False(config.NotifyStillFailing);
        Assert.False(config.NotifyOnStart);
        Assert.False(config.AlertRunnerOffline);
        Assert.False(config.AlertJobWaiting);
        Assert.False(config.AlertContainerStopped);
        Assert.False(config.NotifyPullRequests);
    }

    // ---------- notifications ----------

    [Fact]
    public void Old_file_with_both_notifications_off_gets_the_new_kinds_off()
    {
        var config = Load(Config099(notifyOnFailure: false, notifyOnSuccess: false));

        Assert.Null(config.LoadError);
        Assert.False(config.NotifyOnFailure);
        Assert.False(config.NotifyOnSuccess);
        AssertNewNotificationsOff(config);
        Assert.Equal("acme", config.Accounts[0].Owner); // the watch settings move into the first account as before
        Assert.Equal(new[] { "web", "api" }, config.Accounts[0].Repos);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Old_file_with_a_notification_on_gets_the_new_defaults(bool failure, bool success)
    {
        var config = Load(Config099(failure, success));

        Assert.True(config.NotifyOnFixed);
        Assert.True(config.NotifyStillFailing);
        Assert.True(config.AlertRunnerOffline);
        Assert.True(config.AlertJobWaiting);
        Assert.True(config.AlertContainerStopped);
    }

    [Fact]
    public void Old_file_with_notifications_off_keeps_a_new_setting_it_sets()
    {
        var config = Load(Config099(false, false, extra: "\"alertRunnerOffline\": true, \"notifyOnFixed\": true,\n"));

        Assert.True(config.AlertRunnerOffline);
        Assert.True(config.NotifyOnFixed);
        Assert.False(config.AlertJobWaiting);
    }

    [Fact]
    public void File_of_version_13_with_both_off_keeps_its_other_notifications()
    {
        var config = Load("""
            {"accounts":[{"id":"github","host":"github.com","owner":"acme"}],
             "notifyOnFailure":false,"notifyOnSuccess":false,"notifyOnFixed":true,"alertRunnerOffline":true}
            """);

        Assert.True(config.NotifyOnFixed);
        Assert.True(config.AlertRunnerOffline);
        Assert.True(config.AlertJobWaiting); // not in the file: the default
    }

    [Fact]
    public void New_settings_keep_the_new_defaults()
    {
        var path = Path.Combine(_dir, "new.json");
        var config = AppConfig.Load(path); // no file: created with defaults

        Assert.True(config.NotifyOnFailure);
        Assert.True(config.NotifyOnFixed);
        Assert.True(config.AlertRunnerOffline);
    }

    [Fact]
    public void Top_level_names_ignore_names_inside_accounts_and_lists()
    {
        var names = AppConfig.TopLevelNames("""
            // comment
            {"accounts":[{"hotkey":"x","owner":"a"}],"repos":["notifyOnFixed"],"nested":{"alertJobWaiting":1},"hotkey":"",}
            """);

        Assert.Equal(new[] { "accounts", "hotkey", "nested", "repos" }, names.Order(StringComparer.Ordinal));
    }

    // ---------- pull requests ----------

    [Fact]
    public void Pull_requests_are_off_for_new_and_migrated_settings()
    {
        var created = AppConfig.Load(Path.Combine(_dir, "created.json"));
        var migrated = Load(Config099(true, false));

        Assert.False(created.ShowPullRequests);
        Assert.False(created.NotifyPullRequests);
        Assert.False(migrated.ShowPullRequests);
        Assert.False(migrated.NotifyPullRequests);
    }

    [Fact]
    public void A_13_beta_file_keeps_its_pull_request_settings()
    {
        var config = Load("""{"accounts":[{"id":"github","owner":"acme"}],"showPullRequests":true,"notifyPullRequests":true}""");

        Assert.True(config.ShowPullRequests);
        Assert.True(config.NotifyPullRequests);
    }

    // ---------- shortcut ----------

    [Fact]
    public void Default_shortcut_of_an_old_file_is_not_reported()
    {
        var config = Load(Config099(true, false));

        Assert.Equal(GlobalHotkey.Default, config.Hotkey);
        Assert.False(config.HotkeyInFile);
        Assert.False(config.ReportHotkeyProblems);
    }

    [Fact]
    public void A_shortcut_in_the_file_or_new_settings_is_reported()
    {
        Assert.True(Load(Config099(true, false, extra: $"\"hotkey\": \"{GlobalHotkey.Default}\",\n")).ReportHotkeyProblems);
        Assert.True(Load(Config099(true, false, extra: "\"hotkey\": \"Ctrl+Alt+K\",\n")).ReportHotkeyProblems);
        Assert.True(AppConfig.Load(Path.Combine(_dir, "fresh.json")).ReportHotkeyProblems);
        Assert.True(new AppConfig().ReportHotkeyProblems);
    }

    [Fact]
    public void A_shortcut_set_by_a_policy_is_reported_even_for_an_old_file()
    {
        var path = Path.Combine(_dir, "policy.json");
        File.WriteAllText(path, Config099(true, false));

        var config = AppConfig.Load(path, new PolicySettings { Hotkey = GlobalHotkey.Default });

        Assert.True(config.ReportHotkeyProblems);
    }

    // ---------- repositories over the limit ----------

    [Fact]
    public void Old_file_with_more_than_100_repositories_says_how_many_were_left_out()
    {
        var repos = "[" + string.Join(",", Enumerable.Range(1, 130).Select(i => $"\"repo{i}\"")) + "]";

        var config = Load(Config099(true, false, repos));

        Assert.Equal(AppConfig.MaxRepos, config.Accounts[0].Repos.Count);
        Assert.Equal(30, config.DroppedRepos); // Load logs it, and Diagnostics shows it
    }

    [Fact]
    public void Files_within_the_limit_leave_nothing_out()
    {
        var repos = "[" + string.Join(",", Enumerable.Range(1, 100).Select(i => $"\"repo{i}\"")) + ",\"REPO1\"]"; // a duplicate is not counted

        Assert.Equal(0, Load(Config099(true, false, repos)).DroppedRepos);
    }

    // ---------- first start, updated notice, Start with Windows ----------

    [Theory]
    [InlineData(false, false, true)]  // no settings file: RunnerTray never ran for this user
    [InlineData(false, true, false)]  // update, Setup.exe over an existing copy, or a reinstall that kept the settings
    [InlineData(true, false, false)]  // demo mode and UI tests
    [InlineData(true, true, false)]
    public void Welcome_shows_only_without_a_settings_file(bool demo, bool settingsFileExists, bool expected) =>
        Assert.Equal(expected, FirstStart.ShowWelcome(demo, settingsFileExists));

    [Theory]
    [InlineData(false, false, false)] // first install
    [InlineData(true, false, true)]   // 0.9.9 user who never signed in: settings, no saved data
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public void An_earlier_version_ran_when_it_left_settings_or_data(bool settings, bool data, bool expected) =>
        Assert.Equal(expected, FirstStart.RanBefore(settings, data));

    [Fact]
    public void A_099_user_who_never_signed_in_gets_the_updated_notice()
    {
        var record = Path.Combine(_dir, "last-version.txt");

        Assert.Equal("1.3.0", WhatsNewNotice.Check("1.3.0", FirstStart.RanBefore(settingsFileExisted: true, savedDataExists: false), record));
        Assert.Equal("1.3.0", File.ReadAllText(record));
    }

    [Theory]
    [InlineData(false, false, true)]  // new user
    [InlineData(true, false, false)]  // the entry exists: keep it as it is
    [InlineData(false, true, false)]  // the user turned it off, or reinstalls with kept settings
    [InlineData(true, true, false)]
    public void Install_turns_on_Start_with_Windows_for_a_new_user_only(bool entry, bool settings, bool expected) =>
        Assert.Equal(expected, FirstStart.TurnOnStartupAfterInstall(entry, settings));

    [Fact]
    public void Stable_updates_read_the_newest_release_files_without_the_API() =>
        // Velopack adds releases.CHANNEL.json and the package names to this address, so it must end with "/".
        Assert.Equal("https://github.com/azharudh33n/runner-tray/releases/latest/download/", Releases.LatestDownloadUrl);

    // ---------- sign-in ----------

    [Fact]
    public async Task A_sign_in_saved_by_099_is_used_and_not_changed()
    {
        // TokenSet as 0.9.9 serializes it: default System.Text.Json names, no Host and no Pasted.
        const string saved = """{"AccessToken":"ghu_old","RefreshToken":"ghr_old","AccessExpires":"2026-11-13T20:00:00+00:00","RefreshExpires":"2027-05-12T12:00:00+00:00"}""";
        var store = new MemorySecretStore();
        store.Write(AccountSecrets.DefaultKey, saved);
        var config = Load(Config099(true, false));
        var refreshed = false;
        using var source = new SignedInTokenSource(store, (_, _) => { refreshed = true; throw new InvalidOperationException(); },
            () => new DateTimeOffset(2026, 11, 13, 12, 0, 0, TimeSpan.Zero), config.Accounts[0].SecretKey, config.Accounts[0].Host);

        Assert.True(source.IsSignedIn);
        Assert.Equal("ghu_old", await source.GetTokenAsync(default));
        Assert.False(refreshed);
        Assert.Equal(saved, store.Read(AccountSecrets.DefaultKey));
        Assert.Equal(TokenKind.SignedIn, source.Kind);
        Assert.Null(JsonSerializer.Deserialize<TokenSet>(saved)!.Host);
    }
}

/// <summary>The install hook against a temporary key HKCU\Software\RunnerTray-Tests-{guid} (never the real Run key).</summary>
public sealed class InstallHookTests : IDisposable
{
    private const string AppPath = @"C:\Users\me\AppData\Local\RunnerTray\RunnerTray.exe";
    private static readonly byte[] TurnedOff = { 3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };

    private readonly string _base = $@"Software\RunnerTray-Tests-{Guid.NewGuid():N}";
    private readonly StartupEntry _entry;

    public InstallHookTests() => _entry = new StartupEntry(Registry.CurrentUser, _base + @"\Run", _base + @"\StartupApproved\Run");

    public void Dispose() => Registry.CurrentUser.DeleteSubKeyTree(_base, throwOnMissingSubKey: false);

    private void Write(string path, object value, RegistryValueKind kind)
    {
        using var key = Registry.CurrentUser.CreateSubKey(_base + path);
        key.SetValue(StartupEntry.DefaultValueName, value, kind);
    }

    private object? Approved()
    {
        using var key = Registry.CurrentUser.OpenSubKey(_base + @"\StartupApproved\Run");
        return key?.GetValue(StartupEntry.DefaultValueName);
    }

    [Fact]
    public void New_user_gets_Start_with_Windows_on()
    {
        Assert.True(_entry.TurnOnAfterInstall(AppPath, settingsFileExists: false));
        Assert.Equal(StartupState.On, _entry.State);
        Assert.Equal($"\"{AppPath}\"", _entry.Command);
    }

    [Fact]
    public void Setup_over_an_existing_copy_keeps_the_Task_Manager_mark()
    {
        Write(@"\Run", $"\"{AppPath}\" --team-screen", RegistryValueKind.String);
        Write(@"\StartupApproved\Run", TurnedOff, RegistryValueKind.Binary);

        Assert.False(_entry.TurnOnAfterInstall(AppPath, settingsFileExists: true));
        Assert.False(_entry.TurnOnAfterInstall(AppPath, settingsFileExists: false));

        Assert.Equal(StartupState.DisabledInWindows, _entry.State);
        Assert.Equal($"\"{AppPath}\" --team-screen", _entry.Command);
        Assert.Equal(TurnedOff, Approved());
    }

    [Fact]
    public void A_user_who_turned_it_off_keeps_it_off()
    {
        Assert.False(_entry.TurnOnAfterInstall(AppPath, settingsFileExists: true));
        Assert.Equal(StartupState.Off, _entry.State);
    }

    [Fact]
    public void The_install_hook_never_removes_a_Task_Manager_mark()
    {
        Write(@"\StartupApproved\Run", TurnedOff, RegistryValueKind.Binary); // left from an earlier copy

        Assert.True(_entry.TurnOnAfterInstall(AppPath, settingsFileExists: false));

        Assert.Equal(TurnedOff, Approved());
        Assert.Equal(StartupState.DisabledInWindows, _entry.State);
    }
}

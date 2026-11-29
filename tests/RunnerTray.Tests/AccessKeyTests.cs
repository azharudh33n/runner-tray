using System.Text.RegularExpressions;
using Xunit;

namespace RunnerTray.Tests;

/// <summary>
/// Access keys (the underlined letters) are unique in every window, tab and menu, in every language. Two
/// controls with the same letter make Alt+letter go to the first one only, so the second cannot be reached
/// that way. The groups list the texts that show at the same time; texts in one slot replace each other (for
/// example "Sign in" and "Sign out"), so they only need a letter that no other slot uses.
/// </summary>
public partial class TranslationTests
{
    private static readonly string[] AllLanguages = { "en", "de", "es", "fr", "ja" };

    /// <summary>The access-key texts of the app (Strings.resx in src/RunnerTray), per window, tab or menu.</summary>
    private static readonly Dictionary<string, string[]> AccessKeyGroups = new(StringComparer.Ordinal)
    {
        ["Settings, Accounts tab"] = new[]
        {
            "SettingsAddAccount", "SettingsEditAccount", "SettingsRemoveAccount", "SettingsMoveUp", "SettingsMoveDown", "SettingsSignIn",
            "LabelLookBack", "LabelRunsShown", "SettingsHidePassing", "SettingsShowPrs", "SettingsNotifyPrs", "LabelRefresh",
        },
        ["Settings, Runners tab"] = new[]
        {
            "SettingsShowRunners", "LabelRunnerFilter", "LabelDockerLabel", "LabelDockerDir", "SettingsAlertOffline", "SettingsAlertWaiting",
            "SettingsAlertContainer",
        },
        ["Settings, Notifications tab"] = new[]
        {
            "SettingsNotifyStart", "SettingsNotifyFail", "SettingsNotifyStill", "SettingsNotifyFixed", "SettingsNotifyPass", "EventPush",
            "EventPullRequest", "EventSchedule", "EventManual", "EventOther", "SettingsPlaySound", "RulesButton", "LabelMuteWorkflows",
            "LabelMutePeople", "SettingsMuteBots",
        },
        ["Settings, General tab"] = new[]
        {
            "LabelHotkey", "LabelLanguage", "LabelTheme", "LabelGroupBy", "SettingsCompactRows", "SettingsStartup", "SettingsAutoUpdate",
            "LabelChannel", "ExportButton", "ImportButton", "SettingsExportDocker", "LabelTeamMonitor", "SettingsShareFeed", "LabelPort",
        },
        ["Account"] = new[] { "LabelName", "LabelServer", "LabelOwner", "LabelRepositories", "LabelBranches", "OnlyMyRuns", "LabelPinned", "LabelClientId" },
        ["GitHub Enterprise Server sign-in"] = new[] { "CopyCommand", "LabelToken", "SaveToken", "SignInWithGitHubG" },
        ["Diagnostics"] = new[] { "CopyButton", "RefreshButton", "OpenLogFolder", "ReportIssue" },
        ["Sign in"] = new[] { "CopyCodeOpen", "TryAgain" },
        ["Uninstall"] = new[] { "KeepSettings", "UninstallButton|RemoveButtonUninstall" },
        ["Rules per workflow"] = new[] { "AddButton", "RemoveButton", "MoveUpButton", "MoveDownButton", "LabelPattern", "LabelNotify", "AddMutes" },
        ["Welcome"] = new[]
        {
            "WelcomeSignIn|SignInAgain", "WelcomeUseCli", "WelcomeWatch", "WelcomeRepos", "AddEnterprise|EnterpriseAdded",
            "WelcomeStartupOn|WelcomeStartupOff", "Done", "Skip",
        },
        ["Tray menu"] = new[]
        {
            "MenuOpen", "MenuRefresh", "MenuSignIn|MenuSignOut|MenuAccounts", "MenuOpenInGitHub", "MenuSettings", "MenuDiagnostics",
            "MenuTeamScreen", "MenuNotifications|MenuNotificationsPaused", "SettingsStartup|StartupMenuOn|StartupMenuOff|StartupMenuDisabled",
            "MenuUninstall|MenuRemove", "MenuExit",
        },
        ["Tray menu, Notifications"] = new[] { "MenuPauseHour", "MenuPauseTomorrow", "MenuResume" },
    };

    public static TheoryData<string> Languages()
    {
        var data = new TheoryData<string>();
        foreach (var language in AllLanguages)
        {
            data.Add(language);
        }

        return data;
    }

    /// <summary>The access key of a text in upper case, for example 'F' for "Noti&amp;fy". Null: none.</summary>
    private static char? AccessKey(string text)
    {
        var match = Regex.Match(text.Replace("&&", "", StringComparison.Ordinal), "&([^&])");
        return match.Success ? char.ToUpperInvariant(match.Groups[1].Value[0]) : null;
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void Access_keys_are_unique_in_every_window_tab_and_menu(string language)
    {
        var texts = Texts("RunnerTray", language == "en" ? null : language);
        var problems = new List<string>();
        foreach (var (group, slots) in AccessKeyGroups)
        {
            var keys = slots.Select(s => s.Split('|')).ToList();
            for (var a = 0; a < keys.Count; a++)
            {
                for (var b = a + 1; b < keys.Count; b++)
                {
                    foreach (var x in keys[a])
                    {
                        foreach (var y in keys[b])
                        {
                            if (AccessKey(texts[x]) is { } key && key == AccessKey(texts[y]))
                            {
                                problems.Add($"{group}: {key} in \"{texts[x]}\" ({x}) and \"{texts[y]}\" ({y})");
                            }
                        }
                    }
                }
            }
        }

        Assert.Empty(problems);
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void Every_text_in_an_access_key_group_has_an_access_key(string language)
    {
        var texts = Texts("RunnerTray", language == "en" ? null : language);
        var missing = AccessKeyGroups.Values.SelectMany(s => s).SelectMany(s => s.Split('|'))
            .Where(k => !texts.TryGetValue(k, out var text) || AccessKey(text) is null)
            .ToList();

        Assert.Empty(missing);
    }

    /// <summary>
    /// Only Japanese puts the access key in brackets after the text, as Windows does ("テーマ(&amp;T)"). The other
    /// languages underline a letter of a word, so the text does not end with "(&amp;X)".
    /// </summary>
    [Theory]
    [InlineData("RunnerTray", "de")]
    [InlineData("RunnerTray", "es")]
    [InlineData("RunnerTray", "fr")]
    [InlineData("RunnerTray.Core", "de")]
    [InlineData("RunnerTray.Core", "es")]
    [InlineData("RunnerTray.Core", "fr")]
    public void Access_keys_are_inside_a_word_except_in_japanese(string project, string language)
    {
        var bracketed = Texts(project, language).Where(t => t.Value.Contains("(&", StringComparison.Ordinal)).Select(t => $"{t.Key}: {t.Value}").ToList();
        Assert.Empty(bracketed);
    }
}

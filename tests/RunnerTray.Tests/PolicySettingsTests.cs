using Microsoft.Win32;
using Xunit;

namespace RunnerTray.Tests;

/// <summary>Organization policies: reading through a fake registry, precedence, and how they override config.json.</summary>
public class PolicySettingsTests
{
    private static DictionaryPolicyStore Store(params (string Name, object Value)[] values) =>
        new(values.ToDictionary(v => v.Name, v => v.Value));

    [Fact]
    public void No_values_means_no_policies()
    {
        var policy = PolicySettings.Read(Store(), Store());
        Assert.Equal(0, policy.Count);
        Assert.Equal(PolicySettings.None, policy);
        Assert.True(policy.IsHostAllowed("github.com"));
    }

    [Fact]
    public void Every_value_is_read_with_its_kind()
    {
        var policy = PolicySettings.Read(Store(
            ("AutoUpdate", 0),
            ("UpdateChannel", "Beta"),
            ("ForceStartWithWindows", 1),
            ("Owner", " acme "),
            ("Repos", "web, api;docs"),
            ("AllowedHosts", new[] { "GHE.acme.com", "github.com" }),
            ("FeedAllowed", 0),
            ("Hotkey", "ctrl+alt+r")));

        Assert.False(policy.AutoUpdate);
        Assert.Equal(UpdateChannels.Beta, policy.UpdateChannel);
        Assert.True(policy.StartWithWindows);
        Assert.Equal("acme", policy.Owner);
        Assert.Equal(new[] { "web", "api", "docs" }, policy.Repos);
        Assert.Equal(new[] { "ghe.acme.com", "github.com" }, policy.AllowedHosts);
        Assert.False(policy.FeedAllowed);
        Assert.Equal("Ctrl+Alt+R", policy.Hotkey);
        Assert.Equal(8, policy.Count);
    }

    [Fact]
    public void Machine_policy_wins_over_user_policy_value_by_value()
    {
        var machine = Store(("Owner", "acme"));
        var user = Store(("Owner", "me"), ("AutoUpdate", 1));

        var policy = PolicySettings.Read(machine, user);

        Assert.Equal("acme", policy.Owner);
        Assert.True(policy.AutoUpdate);
    }

    [Fact]
    public void Values_of_the_wrong_kind_are_ignored_and_the_next_store_is_used()
    {
        var policy = PolicySettings.Read(
            Store(("AutoUpdate", "yes"), ("UpdateChannel", "nightly"), ("FeedAllowed", 7), ("Hotkey", "Ctrl+Nope"), ("Owner", 3)),
            Store(("AutoUpdate", 0)));

        Assert.False(policy.AutoUpdate);
        Assert.Null(policy.UpdateChannel);
        Assert.Null(policy.FeedAllowed);
        Assert.Null(policy.Hotkey);
        Assert.Null(policy.Owner);
    }

    [Fact]
    public void Disable_start_with_Windows_wins_over_force()
    {
        Assert.False(PolicySettings.Read(Store(("DisableStartWithWindows", 1), ("ForceStartWithWindows", 1))).StartWithWindows);
        Assert.True(PolicySettings.Read(Store(("DisableStartWithWindows", 0), ("ForceStartWithWindows", 1))).StartWithWindows);
        Assert.Null(PolicySettings.Read(Store(("DisableStartWithWindows", 0), ("ForceStartWithWindows", 0))).StartWithWindows);
    }

    [Fact]
    public void Empty_strings_are_policies_too()
    {
        var policy = PolicySettings.Read(Store(("Owner", ""), ("Repos", ""), ("Hotkey", "")));
        Assert.Equal("", policy.Owner);
        Assert.Empty(policy.Repos!);
        Assert.Equal("", policy.Hotkey);
        Assert.Equal(new[] { "Owner: the signed-in account", "Repositories: all with recent pushes", "Shortcut key: off" }, policy.Lines);
    }

    [Fact]
    public void Allowed_hosts_limit_the_servers()
    {
        var policy = PolicySettings.Read(Store(("AllowedHosts", new[] { "ghe.acme.com" })));
        Assert.True(policy.IsHostAllowed("GHE.acme.com"));
        Assert.False(policy.IsHostAllowed("github.com"));
    }

    [Fact]
    public void Policy_overrides_the_settings_file()
    {
        var path = Path.Combine(Path.GetTempPath(), $"runnertray-test-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, """{ "owner": "me", "repos": ["mine"], "autoUpdate": true, "updateChannel": "beta", "hotkey": "Ctrl+Alt+R", "runCount": 30 }""");
            var policy = PolicySettings.Read(Store(("Owner", "acme"), ("Repos", "web,api"), ("AutoUpdate", 0), ("UpdateChannel", "stable"), ("Hotkey", "")));

            var config = AppConfig.Load(path, policy);

            Assert.Equal("acme", config.Owner);
            Assert.Equal(new[] { "web", "api" }, config.Repos);
            Assert.False(config.AutoUpdate);
            Assert.Equal(UpdateChannels.Stable, config.UpdateChannel);
            Assert.Equal("", config.Hotkey);
            Assert.Equal(30, config.RunCount); // settings without a policy are the user's
            Assert.Same(policy, config.Policy);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Feed_not_allowed_turns_the_feed_off_and_allowed_leaves_the_choice_to_the_user()
    {
        var config = new AppConfig { ShareCcTrayFeed = true };

        config.ApplyPolicy(PolicySettings.Read(Store(("FeedAllowed", 1))));
        Assert.True(config.ShareCcTrayFeed);

        config.ApplyPolicy(PolicySettings.Read(Store(("FeedAllowed", 0))));
        Assert.False(config.ShareCcTrayFeed);

        config.ApplyPolicy(PolicySettings.None);
        Assert.True(config.ShareCcTrayFeed); // the user's own choice comes back
    }

    [Fact]
    public void Saving_keeps_the_users_own_values_so_they_come_back_without_the_policy()
    {
        var path = Path.Combine(Path.GetTempPath(), $"runnertray-test-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, """{ "owner": "me", "autoUpdate": true }""");
            var config = AppConfig.Load(path, PolicySettings.Read(Store(("Owner", "acme"), ("AutoUpdate", 0))));
            config.RunCount = 25;

            var copy = config.Clone(); // like the Settings window
            Assert.Equal("acme", copy.Owner);
            copy.Save(path);

            var file = File.ReadAllText(path);
            Assert.Contains("\"owner\": \"me\"", file, StringComparison.Ordinal);
            Assert.Contains("\"autoUpdate\": true", file, StringComparison.Ordinal);
            var without = AppConfig.Load(path);
            Assert.Equal("me", without.Owner);
            Assert.True(without.AutoUpdate);
            Assert.Equal(25, without.RunCount);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void A_removed_policy_gives_the_users_value_back_at_once()
    {
        var config = new AppConfig { Owner = "me" };
        config.ApplyPolicy(PolicySettings.Read(Store(("Owner", "acme"))));
        Assert.Equal("acme", config.Owner);

        config.ApplyPolicy(PolicySettings.None);
        Assert.Equal("me", config.Owner);
        Assert.Equal(PolicySettings.None, config.Policy);
    }

    [Fact]
    public void Applying_a_policy_twice_keeps_the_first_own_value()
    {
        var config = new AppConfig { Owner = "me" };
        var policy = PolicySettings.Read(Store(("Owner", "acme")));
        config.ApplyPolicy(policy);
        config.ApplyPolicy(policy);
        config.ApplyPolicy(PolicySettings.None);
        Assert.Equal("me", config.Owner);
    }

    [Fact]
    public void Lines_list_the_policies_for_diagnostics()
    {
        var policy = PolicySettings.Read(Store(("AutoUpdate", 1), ("DisableStartWithWindows", 1), ("FeedAllowed", 1)));
        Assert.Equal(new[] { "Install updates automatically: on", "Start with Windows: off", "CCTray feed allowed: yes" }, policy.Lines);
    }

    [Fact]
    public void Test_policy_json_gives_dword_string_and_multi_string_values()
    {
        var store = DictionaryPolicyStore.FromJson("""{ "AutoUpdate": 0, "owner": "acme", "AllowedHosts": ["a.example", "b.example"] }""");
        Assert.Equal(0, store.Read("AutoUpdate"));
        Assert.Equal("acme", store.Read("Owner"));
        Assert.Equal(new[] { "a.example", "b.example" }, store.Read("allowedhosts"));
        Assert.Null(DictionaryPolicyStore.FromJson("not json").Read("Owner"));
        Assert.Null(DictionaryPolicyStore.FromJson(null).Read("Owner"));
    }

    [Fact]
    public void Registry_store_reads_dword_string_and_multi_string_values()
    {
        var keyPath = $@"Software\RunnerTray-tests\{Guid.NewGuid():N}";
        try
        {
            using (var key = Registry.CurrentUser.CreateSubKey(keyPath))
            {
                key.SetValue("AutoUpdate", 0, RegistryValueKind.DWord);
                key.SetValue("Owner", "acme", RegistryValueKind.String);
                key.SetValue("AllowedHosts", new[] { "ghe.acme.com" }, RegistryValueKind.MultiString);
            }

            var policy = PolicySettings.Read(new RegistryPolicyStore(Registry.CurrentUser, keyPath));

            Assert.False(policy.AutoUpdate);
            Assert.Equal("acme", policy.Owner);
            Assert.Equal(new[] { "ghe.acme.com" }, policy.AllowedHosts);
            Assert.Null(new RegistryPolicyStore(Registry.CurrentUser, keyPath + @"\missing").Read("Owner"));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
        }
    }
}

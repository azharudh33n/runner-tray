using System.Text.Json.Nodes;
using Xunit;

namespace RunnerTray.Tests;

/// <summary>The Start with Windows offer after an update, and the check box of the welcome window and Settings.</summary>
public class StartupOfferTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 9, 0, 0, TimeSpan.Zero);

    /// <summary>The case that offers: a real start after an update, Start with Windows off, nothing else in the way.</summary>
    private static bool Offer(
        bool demo = false, bool ranBefore = true, StartupState state = StartupState.Off, bool? policy = null,
        bool offeredBefore = false, bool canSave = true) =>
        StartupOffer.ShouldOffer(demo, ranBefore, state, policy, offeredBefore, canSave);

    [Fact]
    public void Offered_after_an_update_with_start_with_windows_off() => Assert.True(Offer());

    [Fact]
    public void Not_offered_on_a_new_install_the_welcome_window_shows_it() => Assert.False(Offer(ranBefore: false));

    [Fact]
    public void Not_offered_when_it_is_already_on() => Assert.False(Offer(state: StartupState.On));

    [Fact]
    public void Not_offered_when_the_user_turned_it_off_in_task_manager() =>
        Assert.False(Offer(state: StartupState.DisabledInWindows));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Not_offered_when_a_policy_sets_it(bool forced) => Assert.False(Offer(policy: forced));

    [Fact]
    public void Not_offered_in_demo_mode_or_ui_tests() => Assert.False(Offer(demo: true));

    [Fact]
    public void Offered_only_once() => Assert.False(Offer(offeredBefore: true));

    [Fact]
    public void Not_offered_while_the_settings_file_is_broken_and_cannot_remember_it() => Assert.False(Offer(canSave: false));

    [Fact]
    public void Offer_comes_well_after_the_whats_new_notification() =>
        Assert.True(StartupOffer.Delay >= TimeSpan.FromSeconds(5 + 15), "The offer must not show with the \"Updated to\" notification (5 s).");

    [Theory]
    [InlineData(StartupState.Off, null, false)]
    [InlineData(StartupState.On, null, true)]
    [InlineData(StartupState.DisabledInWindows, null, false)]
    [InlineData(StartupState.Off, true, true)]
    [InlineData(StartupState.On, false, false)]
    [InlineData(StartupState.DisabledInWindows, true, true)]
    public void Check_box_shows_the_state_and_a_policy_wins(StartupState state, bool? policy, bool expected) =>
        Assert.Equal(expected, StartupOffer.IsChecked(state, policy));

    [Fact]
    public void Offered_is_saved_in_the_settings_file()
    {
        var path = Path.Combine(Path.GetTempPath(), $"runnertray-offer-{Guid.NewGuid():N}.json");
        try
        {
            var config = AppConfig.Load(path);
            Assert.False(config.StartupOffered); // a settings file of an older version has no value: not offered yet
            config.StartupOffered = true;
            Assert.True(config.TrySave(path));
            Assert.True(AppConfig.Load(path).StartupOffered);
            Assert.True(config.Clone().StartupOffered);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Offered_is_a_setting_of_this_pc_never_exported_or_imported()
    {
        var mine = new AppConfig { StartupOffered = true };
        var file = SettingsTransfer.Export(mine, includeDocker: true, Now);
        Assert.False(JsonNode.Parse(file)!["settings"]!.AsObject().ContainsKey("startupOffered"));

        var other = JsonNode.Parse(SettingsTransfer.Export(new AppConfig(), includeDocker: true, Now))!;
        other["settings"]!["startupOffered"] = false;
        var imported = SettingsTransfer.Read(other.ToJsonString(), mine);
        Assert.Null(imported.Error);
        Assert.True(imported.Config!.StartupOffered);
        Assert.DoesNotContain(imported.Changes, c => c.Contains("ffered", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(ToastAction.TurnOnStartup, "action=startup-on")]
    [InlineData(ToastAction.NotNow, "action=not-now")]
    [InlineData(ToastAction.OpenSettings, "action=settings")]
    public void Offer_buttons_survive_the_trip_through_windows(ToastAction action, string text)
    {
        var command = new ToastCommand(action);
        Assert.Equal(text, command.Format());
        Assert.Equal(command, ToastCommand.Parse(text));
    }
}

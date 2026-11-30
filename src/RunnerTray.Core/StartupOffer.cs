namespace RunnerTray;

/// <summary>
/// Start with Windows for users who did not choose it at install time. A new install turns it on (see
/// <see cref="FirstStart.TurnOnStartupAfterInstall"/>) and the welcome window shows it. An update keeps the user's
/// old choice, so a user who updated from a version with Start with Windows off gets one offer: a notification with
/// "Turn on" and "Not now". RunnerTray remembers the offer in <see cref="AppConfig.StartupOffered"/>.
/// </summary>
public static class StartupOffer
{
    /// <summary>
    /// The wait from start-up to the offer: after the "Updated to …" notification (5 seconds), with time to read it,
    /// so the two never show at the same moment.
    /// </summary>
    public static readonly TimeSpan Delay = TimeSpan.FromSeconds(25);

    /// <summary>
    /// True when RunnerTray offers Start with Windows on this start. All of these must be true:
    /// <list type="bullet">
    /// <item>A real start: not demo mode and not a UI test.</item>
    /// <item>An earlier version ran for this user (<paramref name="ranBefore"/>): the settings file existed before
    /// this start, or the "what's new" check found a new version. A new install shows the welcome window instead.</item>
    /// <item>Start with Windows is <see cref="StartupState.Off"/>. On: nothing to offer. Turned off in Task Manager
    /// (<see cref="StartupState.DisabledInWindows"/>): the user chose that in Windows.</item>
    /// <item>No policy of the organization sets it (<paramref name="policy"/> is null).</item>
    /// <item>Not offered before (<paramref name="offeredBefore"/>), also not in the welcome window.</item>
    /// <item>The settings can be saved (<paramref name="canSave"/>): a broken settings file is kept for the user to fix,
    /// so the offer could not be remembered and would show at every start.</item>
    /// </list>
    /// </summary>
    public static bool ShouldOffer(
        bool demo, bool ranBefore, StartupState state, bool? policy, bool offeredBefore, bool canSave) =>
        !demo && ranBefore && state == StartupState.Off && policy is null && !offeredBefore && canSave;

    /// <summary>
    /// The Start with Windows check box (welcome window and Settings): the organization's value when a policy sets
    /// it, else checked only when Windows starts RunnerTray. Turned off in Task Manager shows as not checked.
    /// </summary>
    public static bool IsChecked(StartupState state, bool? policy) => policy ?? state == StartupState.On;
}

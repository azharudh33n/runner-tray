namespace RunnerTray;

/// <summary>When RunnerTray shows the welcome window.</summary>
public static class FirstStart
{
    /// <summary>
    /// True on the first start after Setup.exe (Velopack's first-run hook), and on any start without a settings
    /// file. The portable zip has the same folder layout as an installed copy but Velopack never reports a first
    /// run for it, so the missing settings file is what finds its first start. RunnerTray creates the file at
    /// start-up, so the window shows once. Demo mode and UI tests never show it on their own.
    /// </summary>
    public static bool ShowWelcome(bool demo, bool velopackFirstRun, bool settingsFileExists) =>
        !demo && (velopackFirstRun || !settingsFileExists);
}

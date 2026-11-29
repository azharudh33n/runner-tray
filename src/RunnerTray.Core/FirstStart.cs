namespace RunnerTray;

/// <summary>What RunnerTray does on its first start, and how it tells a first start from an update.</summary>
public static class FirstStart
{
    /// <summary>
    /// True when there is no settings file: RunnerTray never ran for this Windows user. RunnerTray creates the file at
    /// start-up, so the window shows once. Setup.exe over an existing copy, or a reinstall that kept the settings, does
    /// not show it again. The portable zip works the same way. Demo mode and UI tests never show it on their own.
    /// </summary>
    public static bool ShowWelcome(bool demo, bool settingsFileExists) => !demo && !settingsFileExists;

    /// <summary>
    /// True when an earlier version ran for this user: it left a settings file (every version creates one at its first
    /// start, also when the user never signed in) or saved data. Used for the "updated" notice of versions that kept no
    /// version record. Check the settings file before it is created at start-up.
    /// </summary>
    public static bool RanBefore(bool settingsFileExisted, bool savedDataExists) => settingsFileExisted || savedDataExists;

    /// <summary>
    /// The install hook (Setup.exe) turns Start with Windows on only for a new user: no Start with Windows entry and no
    /// settings file. Setup.exe over an existing copy, or a reinstall that kept the settings, keeps the user's choice.
    /// </summary>
    public static bool TurnOnStartupAfterInstall(bool startupEntryExists, bool settingsFileExists) =>
        !startupEntryExists && !settingsFileExists;
}

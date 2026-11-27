using System.Runtime.InteropServices;

namespace RunnerTray;

/// <summary>Asks Windows if apps may notify now (do not disturb, Focus, full-screen apps, presentations).</summary>
internal static class WindowsQuietState
{
    /// <summary>True when Windows asks apps not to show notifications now.</summary>
    public static bool IsQuiet()
    {
        try
        {
            var hr = SHQueryUserNotificationState(out var state);
            return NotificationPolicy.WindowsIsQuiet(hr == 0 ? state : null);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            Log.Warn($"Cannot read the Windows notification state: {ex.Message}");
            return false;
        }
    }

    [DllImport("shell32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int SHQueryUserNotificationState(out int state);
}

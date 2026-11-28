using System.Runtime.InteropServices;

namespace RunnerTray;

/// <summary>Asks Windows if a full-screen app or a presentation runs. Windows handles Do Not Disturb itself.</summary>
internal static class WindowsQuietState
{
    /// <summary>True while a full-screen app or a presentation runs.</summary>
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

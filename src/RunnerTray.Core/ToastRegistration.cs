using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace RunnerTray;

/// <summary>
/// What the toast library (Microsoft.Toolkit.Uwp.Notifications) writes for an app without MSIX, and how to
/// remove it. For each app identity (AUMID) it writes:
///   HKCU\Software\Classes\AppUserModelId\{aumid}          DisplayName, IconUri, CustomActivator = {clsid}
///   HKCU\Software\Classes\CLSID\{clsid}\LocalServer32     "path\RunnerTray.exe" -ToastActivated
///   %LOCALAPPDATA%\ToastNotificationManagerCompat\Apps\{aumid}\Icon.png
/// The library's own Uninstall removes the identity of the running process. Windows can give RunnerTray a
/// different identity when it starts another way, so <see cref="Remove"/> also finds the others by their
/// program path. Never throws: failures are logged.
/// </summary>
public sealed class ToastRegistration
{
    public const string ClassesPath = @"Software\Classes";
    public const string ActivatedArgument = "-ToastActivated";
    public const string ProgramName = "RunnerTray.exe";

    private readonly RegistryKey _root;
    private readonly string _classesPath;
    private readonly string _appsFolder;

    /// <summary>Tests pass their own key path and folder so they never touch the real ones.</summary>
    public ToastRegistration(RegistryKey root, string classesPath, string appsFolder)
    {
        _root = root;
        _classesPath = classesPath;
        _appsFolder = appsFolder;
    }

    public static ToastRegistration CurrentUser { get; } = new(
        Registry.CurrentUser,
        ClassesPath,
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ToastNotificationManagerCompat", "Apps"));

    /// <summary>The app identities whose click handler is RunnerTray in <paramref name="appFolder"/> (see <see cref="IsOurs"/>).</summary>
    public IReadOnlyList<string> Find(string appFolder)
    {
        var found = new List<string>();
        try
        {
            using var ids = _root.OpenSubKey($@"{_classesPath}\AppUserModelId");
            foreach (var aumid in ids?.GetSubKeyNames() ?? Array.Empty<string>())
            {
                if (Clsid(aumid) is { } clsid && IsOurs(Command(clsid), appFolder))
                {
                    found.Add(aumid);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Log.Warn($"Could not read the notification registration: {ex.Message}");
        }

        return found;
    }

    /// <summary>Removes every registration of a program in <paramref name="appFolder"/>. Returns how many were removed.</summary>
    public int Remove(string appFolder)
    {
        var removed = 0;
        foreach (var aumid in Find(appFolder))
        {
            try
            {
                if (Clsid(aumid) is { } clsid)
                {
                    _root.DeleteSubKeyTree($@"{_classesPath}\CLSID\{clsid}", throwOnMissingSubKey: false);
                }

                _root.DeleteSubKeyTree($@"{_classesPath}\AppUserModelId\{aumid}", throwOnMissingSubKey: false);
                var folder = Path.Combine(_appsFolder, FolderName(aumid));
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
                removed++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                Log.Warn($"Could not remove the notification registration {aumid}: {ex.Message}");
            }
        }

        return removed;
    }

    /// <summary>
    /// True when a LocalServer32 command starts RunnerTray.exe for a toast click, from <paramref name="appFolder"/>
    /// itself or from its "current" subfolder (the installed copy). Case does not matter.
    /// Every app that uses the library has the same argument, so a program in a subfolder, or another
    /// program in the same folder, is never ours (a portable copy can sit in Downloads with other apps).
    /// </summary>
    public static bool IsOurs(string? command, string appFolder)
    {
        if (string.IsNullOrWhiteSpace(command) || string.IsNullOrWhiteSpace(appFolder)
            || !command.Contains(ActivatedArgument, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var text = command.Trim();
        var exe = text.StartsWith('"') && text.IndexOf('"', 1) is var end and > 0
            ? text[1..end]
            : text.Split(' ')[0];
        try
        {
            if (!Path.GetFileName(exe).Equals(ProgramName, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var exeFolder = WithoutEndSlash(Path.GetDirectoryName(Path.GetFullPath(exe)) ?? "");
            var folder = WithoutEndSlash(Path.GetFullPath(appFolder));
            return exeFolder.Equals(folder, StringComparison.OrdinalIgnoreCase)
                || exeFolder.Equals(Path.Combine(folder, "current"), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private static string WithoutEndSlash(string path) => path.TrimEnd('\\', '/');

    /// <summary>
    /// The library's folder name for an identity: the identity itself, or a name made from its SHA-1 hash
    /// when it has a slash (the same rule as the library, so the folder can be found).
    /// </summary>
    public static string FolderName(string aumid)
    {
        if (!aumid.Contains('\\', StringComparison.Ordinal) && !aumid.Contains('/', StringComparison.Ordinal))
        {
            return aumid;
        }

        var bytes = Encoding.UTF8.GetBytes(aumid);
        var guid = new byte[16];
        if (bytes.Length < 16)
        {
            Array.Copy(bytes, guid, bytes.Length);
        }
        else
        {
#pragma warning disable CA5350 // Not for security: the library names the folder this way.
            Array.Copy(SHA1.HashData(bytes), guid, 16);
#pragma warning restore CA5350
        }

        var hex = Convert.ToHexString(guid);
        return $"{hex[..8]}-{hex[8..12]}-{hex[12..16]}-{hex[16..20]}-{hex[20..]}";
    }

    private string? Clsid(string aumid)
    {
        using var key = _root.OpenSubKey($@"{_classesPath}\AppUserModelId\{aumid}");
        return key?.GetValue("CustomActivator") is string { Length: > 2 } clsid ? clsid : null;
    }

    private string? Command(string clsid)
    {
        using var key = _root.OpenSubKey($@"{_classesPath}\CLSID\{clsid}\LocalServer32");
        return key?.GetValue(null) as string;
    }
}

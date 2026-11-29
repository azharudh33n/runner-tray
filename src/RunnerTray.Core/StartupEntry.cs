using Microsoft.Win32;

namespace RunnerTray;

/// <summary>Whether Windows starts RunnerTray when the user signs in.</summary>
public enum StartupState
{
    /// <summary>No Run entry.</summary>
    Off,

    /// <summary>Run entry present and allowed.</summary>
    On,

    /// <summary>Run entry present, but turned off in Task Manager or Settings > Apps > Startup.</summary>
    DisabledInWindows,
}

/// <summary>
/// The Start with Windows entry for the current user. Two registry values decide it:
///   HKCU\Software\Microsoft\Windows\CurrentVersion\Run                         RunnerTray = "path"
///   HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run RunnerTray = flags
/// Windows writes the second value when the user turns an app off or on in Task Manager. An odd first
/// byte means "turned off"; a missing value means "allowed". Never throws: failures are logged.
/// </summary>
public sealed class StartupEntry
{
    public const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string ApprovedKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    public const string DefaultValueName = "RunnerTray";

    private readonly RegistryKey _root;
    private readonly string _runKeyPath;
    private readonly string _approvedKeyPath;
    private readonly string _valueName;

    /// <summary>Tests pass their own key paths so they never touch the real entry.</summary>
    public StartupEntry(RegistryKey root, string runKeyPath, string approvedKeyPath, string valueName = DefaultValueName)
    {
        _root = root;
        _runKeyPath = runKeyPath;
        _approvedKeyPath = approvedKeyPath;
        _valueName = valueName;
    }

    public static StartupEntry CurrentUser { get; } = new(Registry.CurrentUser, RunKeyPath, ApprovedKeyPath);

    /// <summary>The command written to the Run key for <paramref name="launchPath"/>, with optional arguments.</summary>
    public static string CommandFor(string launchPath, string arguments = "") =>
        arguments.Length == 0 ? $"\"{launchPath}\"" : $"\"{launchPath}\" {arguments}";

    /// <summary>
    /// The arguments after the quoted program in a Run key command, for example "--team-screen". Empty when
    /// there are none or the program is not in quotes.
    /// </summary>
    public static string Arguments(string? command)
    {
        if (command is null || !command.StartsWith('"'))
        {
            return "";
        }

        var end = command.IndexOf('"', 1);
        return end < 0 ? "" : command[(end + 1)..].Trim();
    }

    /// <summary>The command in the Run key, or null.</summary>
    public string? Command => Read(() =>
    {
        using var key = _root.OpenSubKey(_runKeyPath);
        return key?.GetValue(_valueName) as string;
    });

    public StartupState State
    {
        get
        {
            if (Command is null)
            {
                return StartupState.Off;
            }

            var flags = Read(() =>
            {
                using var key = _root.OpenSubKey(_approvedKeyPath);
                return key?.GetValue(_valueName) as byte[];
            });
            return IsTurnedOff(flags) ? StartupState.DisabledInWindows : StartupState.On;
        }
    }

    /// <summary>True when Windows will start RunnerTray at sign-in.</summary>
    public bool IsOn => State == StartupState.On;

    /// <summary>Windows marks an entry turned off in Task Manager with an odd first byte (0x03, 0x07…).</summary>
    public static bool IsTurnedOff(byte[]? flags) => flags is { Length: > 0 } && (flags[0] & 1) == 1;

    /// <summary>
    /// Turns the entry on or off. Turning it on also clears a "turned off in Task Manager" mark, because
    /// the user just asked for it. Returns false when the registry could not be changed.
    /// </summary>
    public bool Set(bool enabled, string launchPath)
    {
        try
        {
            if (enabled)
            {
                // The Run key can be missing on new or cleaned-up Windows profiles: create it.
                // Arguments the user added (for example --team-screen) are kept.
                var arguments = Arguments(Command);
                using var key = _root.CreateSubKey(_runKeyPath, writable: true);
                key.SetValue(_valueName, CommandFor(launchPath, arguments));
                DeleteValue(_approvedKeyPath);
            }
            else
            {
                DeleteValue(_runKeyPath);
                DeleteValue(_approvedKeyPath);
            }

            return true;
        }
        catch (Exception ex) when (IsRegistryError(ex))
        {
            Log.Warn($"Could not change Start with Windows: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// The program of a Run key command: the text in quotes, or up to ".exe" when it is not in quotes.
    /// Empty for no command.
    /// </summary>
    public static string Program(string? command)
    {
        command = (command ?? "").Trim();
        if (command.StartsWith('"'))
        {
            var end = command.IndexOf('"', 1);
            return end < 0 ? command[1..] : command[1..end];
        }

        var exe = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return exe < 0 ? command : command[..(exe + 4)];
    }

    /// <summary>
    /// If the entry runs a copy that is gone (moved or deleted folder) or another version of this install (a folder
    /// inside <paramref name="installRoot"/>), points it at <paramref name="launchPath"/>. An entry for another copy
    /// that still exists is left alone, so a portable or development copy never takes over Start with Windows.
    /// Keeps a "turned off in Task Manager" mark and arguments the user added, for example --team-screen.
    /// Returns true when it changed.
    /// </summary>
    /// <param name="installRoot">The install folder of this copy (with Update.exe). Null: portable or development copy.</param>
    /// <param name="fileExists">Tests pass their own; default File.Exists.</param>
    public bool Repair(string launchPath, string? installRoot = null, Func<string, bool>? fileExists = null)
    {
        var command = Command;
        var expected = CommandFor(launchPath, Arguments(command));
        if (command is null || string.Equals(command, expected, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var program = Program(command);
        if ((fileExists ?? File.Exists)(program) && !IsInside(program, installRoot))
        {
            return false; // another copy that still exists owns Start with Windows
        }

        Log.Info($"Start with Windows pointed at {command}; updating it to {expected}.");
        try
        {
            using var key = _root.CreateSubKey(_runKeyPath, writable: true);
            key.SetValue(_valueName, expected);
            return true;
        }
        catch (Exception ex) when (IsRegistryError(ex))
        {
            Log.Warn($"Could not update Start with Windows: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// For the install hook of Setup.exe: adds the entry for a new user only (no entry and no settings file, see
    /// <see cref="FirstStart.TurnOnStartupAfterInstall"/>). Never touches the "turned off in Task Manager" mark: it is the
    /// user's choice. Returns true when it added the entry.
    /// </summary>
    public bool TurnOnAfterInstall(string launchPath, bool settingsFileExists)
    {
        if (!FirstStart.TurnOnStartupAfterInstall(Command is not null, settingsFileExists))
        {
            return false;
        }

        try
        {
            using var key = _root.CreateSubKey(_runKeyPath, writable: true);
            key.SetValue(_valueName, CommandFor(launchPath));
            return true;
        }
        catch (Exception ex) when (IsRegistryError(ex))
        {
            Log.Warn($"Could not turn on Start with Windows after the install: {ex.Message}");
            return false;
        }
    }

    /// <summary>True when <paramref name="path"/> is in <paramref name="folder"/> or a folder below it.</summary>
    private static bool IsInside(string path, string? folder)
    {
        if (string.IsNullOrEmpty(folder))
        {
            return false;
        }

        try
        {
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
            return Path.GetFullPath(path).StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false; // a command that is not a path
        }
    }

    /// <summary>Removes both values. Used when uninstalling.</summary>
    public void Remove() => Set(false, "");

    private void DeleteValue(string keyPath)
    {
        using var key = _root.OpenSubKey(keyPath, writable: true);
        key?.DeleteValue(_valueName, throwOnMissingValue: false);
    }

    private static T? Read<T>(Func<T?> read)
        where T : class
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (IsRegistryError(ex))
        {
            Log.Warn($"Could not read Start with Windows: {ex.Message}");
            return null;
        }
    }

    private static bool IsRegistryError(Exception ex) =>
        ex is UnauthorizedAccessException or System.Security.SecurityException or IOException;
}

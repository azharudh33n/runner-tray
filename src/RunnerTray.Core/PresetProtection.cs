using System.Security.AccessControl;
using System.Security.Principal;

namespace RunnerTray;

/// <summary>One allow or deny entry of a file's or folder's access list.</summary>
/// <param name="Sid">Who the entry is for, as a security identifier, for example S-1-5-32-545 (Users).</param>
/// <param name="Allow">True for an allow entry; false for a deny entry.</param>
/// <param name="Rights">The <see cref="FileSystemRights"/> bits, including generic rights.</param>
/// <param name="InheritOnly">True when the entry applies only to files and folders inside, not to this one.</param>
public sealed record AccessEntry(string Sid, bool Allow, int Rights, bool InheritOnly = false);

/// <summary>The owner and access list of a file or folder.</summary>
public sealed record PathSecurity(string? OwnerSid, IReadOnlyList<AccessEntry> Entries);

/// <summary>Reads owners and access lists. Tests use a fake.</summary>
public interface IPathSecurityReader
{
    /// <summary>The owner and access list, or null when they cannot be read.</summary>
    PathSecurity? Read(string path, bool isFolder);
}

/// <summary>Reads owners and access lists from Windows (NTFS). Never throws.</summary>
public sealed class WindowsPathSecurityReader : IPathSecurityReader
{
    public static WindowsPathSecurityReader Instance { get; } = new();

    public PathSecurity? Read(string path, bool isFolder)
    {
        try
        {
            FileSystemSecurity security = isFolder
                ? new DirectoryInfo(path).GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access)
                : new FileInfo(path).GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access);
            var entries = security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
                .OfType<FileSystemAccessRule>()
                .Select(r => new AccessEntry(
                    r.IdentityReference.Value,
                    r.AccessControlType == AccessControlType.Allow,
                    (int)r.FileSystemRights,
                    r.PropagationFlags.HasFlag(PropagationFlags.InheritOnly)))
                .ToList();
            return new PathSecurity(security.GetOwner(typeof(SecurityIdentifier))?.Value, entries);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or PlatformNotSupportedException)
        {
            Log.Warn($"Could not read the permissions of {path}: {ex.Message}");
            return null;
        }
    }
}

/// <summary>
/// Decides whether the preset file is protected, so that only administrators can have put it there. Any user of
/// a PC can create folders and files in %ProgramData%, so RunnerTray uses the preset only when the file and its
/// folder are owned by Administrators, SYSTEM or TrustedInstaller, and nobody else can change them.
/// </summary>
public static class PresetProtection
{
    /// <summary>BUILTIN\Administrators.</summary>
    public const string Administrators = "S-1-5-32-544";

    /// <summary>NT AUTHORITY\SYSTEM.</summary>
    public const string System = "S-1-5-18";

    /// <summary>NT SERVICE\TrustedInstaller.</summary>
    public const string TrustedInstaller = "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464";

    private static readonly string[] Trusted = { Administrators, System, TrustedInstaller };

    // Rights that let someone change the preset: write or append data (in a folder: add files and folders),
    // delete it or files in the folder, change the permissions or take ownership. Generic write and all too.
    private const int ChangingRights =
        (int)(FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.Delete
            | FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership)
        | 0x40000000 // GENERIC_WRITE
        | 0x10000000; // GENERIC_ALL

    /// <summary>
    /// Null when the preset file and its folder are protected; otherwise the reason it is not, for the log and
    /// Diagnostics. Deny entries are not counted: a later allow entry or group membership can get around them.
    /// </summary>
    public static string? Problem(string presetPath, IPathSecurityReader reader)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(presetPath)) ?? "";
        return Check(reader.Read(folder, isFolder: true), "its folder") ?? Check(reader.Read(presetPath, isFolder: false), "the file");
    }

    private static string? Check(PathSecurity? security, string what)
    {
        if (security is null)
        {
            return $"the permissions of {what} cannot be read";
        }

        if (!IsTrusted(security.OwnerSid))
        {
            return $"{what} is owned by {Name(security.OwnerSid)}, not by Administrators";
        }

        var writer = security.Entries.FirstOrDefault(e => e.Allow && !e.InheritOnly && (e.Rights & ChangingRights) != 0 && !IsTrusted(e.Sid));
        return writer is null ? null : $"{Name(writer.Sid)} can change {what}";
    }

    private static bool IsTrusted(string? sid) => sid is not null && Trusted.Contains(sid, StringComparer.OrdinalIgnoreCase);

    /// <summary>"BUILTIN\Users (S-1-5-32-545)", or only the SID when Windows does not know the name.</summary>
    private static string Name(string? sid)
    {
        if (sid is null)
        {
            return "nobody";
        }

        try
        {
            return $"{new SecurityIdentifier(sid).Translate(typeof(NTAccount)).Value} ({sid})";
        }
        catch (Exception ex) when (ex is ArgumentException or SystemException)
        {
            return sid;
        }
    }
}

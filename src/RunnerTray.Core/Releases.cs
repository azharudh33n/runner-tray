using System.Globalization;

namespace RunnerTray;

/// <summary>Where RunnerTray releases live.</summary>
public static class Releases
{
    public const string RepoUrl = "https://github.com/azharudh33n/runner-tray";

    /// <summary>Release page of a version, for example .../releases/tag/v1.1.0.</summary>
    public static string PageUrl(string version) => $"{RepoUrl}/releases/tag/v{version}";

    /// <summary>
    /// The files of the newest stable release. github.com redirects .../releases/latest/download/FILE to that file of the
    /// newest release that is not a pre-release, without the GitHub API and its limit of 60 requests an hour for each IP
    /// address without a token. The stable update channel reads releases.CHANNEL.json and the packages from here.
    /// </summary>
    public const string LatestDownloadUrl = RepoUrl + "/releases/latest/download/";
}

/// <summary>Update channels in Settings. Beta also installs GitHub pre-releases.</summary>
public static class UpdateChannels
{
    public const string Stable = "stable";
    public const string Beta = "beta";

    /// <summary>A known channel in lower case; anything else is stable.</summary>
    public static string Normalize(string? channel) =>
        string.Equals(channel?.Trim(), Beta, StringComparison.OrdinalIgnoreCase) ? Beta : Stable;

    public static bool AllowsPrerelease(string? channel) => Normalize(channel) == Beta;
}

/// <summary>
/// What the updater knows: its channel, the version waiting to be installed and the version already downloaded.
/// Changing the channel forgets both, so an update found on the old channel is never offered on the new one.
/// </summary>
public sealed class UpdateState
{
    public string Channel { get; private set; } = UpdateChannels.Stable;

    /// <summary>Version waiting to be installed, or null.</summary>
    public string? PendingVersion { get; private set; }

    public string? DownloadedVersion { get; private set; }

    public bool ReadyToRestart => PendingVersion is not null && DownloadedVersion == PendingVersion;

    /// <summary>Uses <paramref name="channel"/> from now on. True when it changed; the pending and downloaded versions are then forgotten.</summary>
    public bool SwitchChannel(string? channel)
    {
        var normalized = UpdateChannels.Normalize(channel);
        if (normalized == Channel)
        {
            return false;
        }

        Channel = normalized;
        PendingVersion = null;
        DownloadedVersion = null;
        return true;
    }

    /// <summary>Result of a check: the newer version, or null when there is nothing to install.</summary>
    public void Found(string? version) => PendingVersion = version;

    public void Downloaded(string? version) => DownloadedVersion = version;

    private string? _announced;

    /// <summary>
    /// True once per pending version: "Update ready" is said when a version is first found, not again at every
    /// check (every 6 hours) while it waits.
    /// </summary>
    public bool Announce()
    {
        if (PendingVersion is null || string.Equals(PendingVersion, _announced, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        _announced = PendingVersion;
        return true;
    }

    /// <summary>
    /// True when a downloaded package must be deleted after a switch to <paramref name="channel"/>: a pre-release
    /// on the stable channel. Velopack would otherwise install it at the next start.
    /// </summary>
    public static bool ShouldDiscardDownload(string? downloadedVersion, string? channel) =>
        !UpdateChannels.AllowsPrerelease(channel) && ReleaseVersion.IsPrerelease(downloadedVersion);
}

/// <summary>
/// Release versions like 1.2.3 or 1.2.3-beta.1 (semantic versioning; build metadata after + is ignored).
/// </summary>
public static class ReleaseVersion
{
    /// <summary>True when <paramref name="candidate"/> is a later version than <paramref name="than"/>. False if either cannot be read.</summary>
    public static bool IsNewer(string candidate, string than) =>
        TryParse(candidate, out var a) && TryParse(than, out var b) && Compare(a, b) > 0;

    /// <summary>True for a readable pre-release version such as 1.2.0-beta.1.</summary>
    public static bool IsPrerelease(string? text) => TryParse(text, out var v) && v.Pre.Length > 0;

    /// <summary>The version without a leading v and without build metadata, or null when it cannot be read.</summary>
    public static string? Clean(string? text) => TryParse(text, out var v) ? v.Text : null;

    private sealed record Parsed(string Text, int[] Numbers, string[] Pre);

    private static bool TryParse(string? text, out Parsed parsed)
    {
        parsed = new Parsed("", Array.Empty<int>(), Array.Empty<string>());
        var s = (text ?? "").Trim();
        if (s.StartsWith('v') || s.StartsWith('V'))
        {
            s = s[1..];
        }

        var plus = s.IndexOf('+', StringComparison.Ordinal);
        if (plus >= 0)
        {
            s = s[..plus];
        }

        var dash = s.IndexOf('-', StringComparison.Ordinal);
        var core = dash >= 0 ? s[..dash] : s;
        var pre = dash >= 0 ? s[(dash + 1)..].Split('.') : Array.Empty<string>();
        if (pre.Any(p => p.Length == 0))
        {
            return false;
        }

        var parts = core.Split('.');
        if (parts.Length is < 1 or > 4)
        {
            return false;
        }

        var numbers = new int[Math.Max(parts.Length, 3)];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i]))
            {
                return false;
            }
        }

        parsed = new Parsed(s, numbers, pre);
        return true;
    }

    private static int Compare(Parsed a, Parsed b)
    {
        for (var i = 0; i < Math.Max(a.Numbers.Length, b.Numbers.Length); i++)
        {
            var x = i < a.Numbers.Length ? a.Numbers[i] : 0;
            var y = i < b.Numbers.Length ? b.Numbers[i] : 0;
            if (x != y)
            {
                return x.CompareTo(y);
            }
        }

        // A release comes after its pre-releases: 1.2.0-beta.1 < 1.2.0.
        if (a.Pre.Length == 0 || b.Pre.Length == 0)
        {
            return b.Pre.Length.CompareTo(a.Pre.Length);
        }

        for (var i = 0; i < Math.Min(a.Pre.Length, b.Pre.Length); i++)
        {
            var result = ComparePart(a.Pre[i], b.Pre[i]);
            if (result != 0)
            {
                return result;
            }
        }

        return a.Pre.Length.CompareTo(b.Pre.Length);
    }

    // Numbers compare as numbers and come before words; words compare as text.
    private static int ComparePart(string x, string y)
    {
        var xNumber = int.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture, out var xn);
        var yNumber = int.TryParse(y, NumberStyles.None, CultureInfo.InvariantCulture, out var yn);
        return (xNumber, yNumber) switch
        {
            (true, true) => xn.CompareTo(yn),
            (true, false) => -1,
            (false, true) => 1,
            _ => string.CompareOrdinal(x, y),
        };
    }
}

/// <summary>
/// "What's new" after an update: remembers the version that ran last (in the data folder) and says
/// when a newer version starts for the first time. Never on a first install.
/// </summary>
public static class WhatsNewNotice
{
    public static string DefaultPath => Path.Combine(DataFolder.Path, "last-version.txt");

    /// <summary>
    /// True when <paramref name="current"/> is newer than the version that ran last. With no record,
    /// <paramref name="ranBefore"/> tells an update from a version without this record (true) from a first install (false).
    /// </summary>
    public static bool ShouldShow(string? lastRun, string current, bool ranBefore) =>
        string.IsNullOrWhiteSpace(lastRun)
            ? ranBefore && ReleaseVersion.Clean(current) is not null
            : ReleaseVersion.IsNewer(current, lastRun);

    /// <summary>
    /// Reads the last-run version, saves <paramref name="current"/> in its place, and returns the version
    /// to announce, or null. Never throws.
    /// </summary>
    public static string? Check(string current, bool ranBefore, string? path = null)
    {
        path ??= DefaultPath;
        string? lastRun = null;
        try
        {
            if (File.Exists(path))
            {
                lastRun = File.ReadAllText(path).Trim();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Could not read the last version: {ex.Message}");
            return null;
        }

        var clean = ReleaseVersion.Clean(current);
        if (clean is null)
        {
            return null;
        }

        if (lastRun != clean)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, clean);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Without the record the balloon could repeat at every start, so stay quiet.
                Log.Warn($"Could not save the last version: {ex.Message}");
                return null;
            }
        }

        return ShouldShow(lastRun, clean, ranBefore) ? clean : null;
    }
}

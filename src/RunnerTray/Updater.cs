using Velopack;
using Velopack.Sources;

namespace RunnerTray;

/// <summary>
/// Updates from GitHub Releases with Velopack. Works only for the installed version
/// (Setup.exe); the portable zip never updates itself. The beta channel also accepts
/// pre-releases. Each build checks its own Velopack channel (win for x64, win-arm64 for ARM64),
/// which the installed package knows.
/// </summary>
internal sealed class Updater
{
    // RUNNERTRAY_UPDATE_DIR: read updates from a local folder instead (for testing the update path).
    private readonly string? _localDir = Environment.GetEnvironmentVariable("RUNNERTRAY_UPDATE_DIR");

    private UpdateManager? _manager;
    private bool _prerelease;
    private UpdateInfo? _pending;
    private string? _downloadedVersion;

    public Updater()
    {
        _manager = Create(prerelease: false);
    }

    public bool Installed => _manager is not null;

    /// <summary>Version waiting to be installed, or null.</summary>
    public string? PendingVersion => _pending?.TargetFullRelease.Version.ToString();

    public bool ReadyToRestart => _pending is not null && _downloadedVersion == PendingVersion;

    /// <summary>
    /// Checks GitHub Releases on <paramref name="channel"/> (a change applies here, at the next check).
    /// Downloads too when <paramref name="download"/> is true. Never throws.
    /// </summary>
    public async Task<bool> CheckAsync(bool download, string channel)
    {
        if (_manager is null)
        {
            return false;
        }

        var prerelease = UpdateChannels.AllowsPrerelease(channel);
        if (prerelease != _prerelease && string.IsNullOrEmpty(_localDir))
        {
            _manager = Create(prerelease) ?? _manager;
            _prerelease = prerelease;
            Log.Info($"Update channel is now {UpdateChannels.Normalize(channel)}.");
        }

        try
        {
            var info = await _manager.CheckForUpdatesAsync();
            if (info is null)
            {
                return false;
            }

            _pending = info;
            if (download && !ReadyToRestart)
            {
                await _manager.DownloadUpdatesAsync(info);
                _downloadedVersion = PendingVersion;
                Log.Info($"Update {PendingVersion} downloaded.");
            }

            return true;
        }
        catch (Exception ex)
        {
            Log.Warn($"Update check failed: {ex.Message}");
            return false;
        }
    }

    /// <summary>Downloads if needed, then restarts into the new version.</summary>
    public async Task ApplyAndRestartAsync()
    {
        if (_manager is null || _pending is null)
        {
            return;
        }

        try
        {
            if (!ReadyToRestart)
            {
                await _manager.DownloadUpdatesAsync(_pending);
                _downloadedVersion = PendingVersion;
            }

            _manager.ApplyUpdatesAndRestart(_pending);
        }
        catch (Exception ex)
        {
            Problems.Report("The update could not be installed", ex);
        }
    }

    /// <summary>An update manager for the installed app, or null for a portable or development copy.</summary>
    private UpdateManager? Create(bool prerelease)
    {
        try
        {
            IUpdateSource source = string.IsNullOrEmpty(_localDir)
                ? new GithubSource(Releases.RepoUrl, null, prerelease)
                : new SimpleFileSource(new DirectoryInfo(_localDir));
            var manager = new UpdateManager(source);
            return manager.IsInstalled ? manager : null;
        }
        catch (Exception ex)
        {
            // Updates are optional; never stop the app for them.
            Log.Warn($"Updates unavailable: {ex.Message}");
            return null;
        }
    }
}

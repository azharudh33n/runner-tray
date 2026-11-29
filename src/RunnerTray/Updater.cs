using Velopack;
using Velopack.Locators;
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
    private readonly UpdateState _state = new();

    private UpdateManager? _manager;
    private UpdateInfo? _pending;

    public Updater()
    {
        _manager = Create(prerelease: false);
    }

    public bool Installed => _manager is not null;

    /// <summary>Version waiting to be installed, or null.</summary>
    public string? PendingVersion => _state.PendingVersion;

    public bool ReadyToRestart => _state.ReadyToRestart;

    /// <summary>True once per pending version, so "Update ready" is not repeated at every check.</summary>
    public bool Announce() => _state.Announce();

    /// <summary>
    /// Uses <paramref name="channel"/> from now on. When it changed, forgets the update found on the old
    /// channel and deletes a downloaded pre-release that the new channel does not accept. True when it changed.
    /// </summary>
    public bool SwitchChannel(string channel)
    {
        if (_manager is null || !_state.SwitchChannel(channel))
        {
            return false;
        }

        _pending = null;
        DiscardDownloadNotFor(_state.Channel);
        if (string.IsNullOrEmpty(_localDir))
        {
            _manager = Create(UpdateChannels.AllowsPrerelease(_state.Channel)) ?? _manager;
        }

        Log.Info($"Update channel is now {_state.Channel}.");
        return true;
    }

    /// <summary>
    /// Checks GitHub Releases on <paramref name="channel"/>. Downloads too when <paramref name="download"/>
    /// is true. Never throws.
    /// </summary>
    public async Task<bool> CheckAsync(bool download, string channel)
    {
        SwitchChannel(channel);
        if (_manager is null)
        {
            return false;
        }

        var checkedChannel = _state.Channel;
        try
        {
            var info = await _manager.CheckForUpdatesAsync();
            if (checkedChannel != _state.Channel)
            {
                return false; // the channel changed during the check; that check owns the state now
            }

            _pending = info;
            _state.Found(info?.TargetFullRelease.Version.ToString());
            if (info is null)
            {
                return false;
            }

            if (download && !ReadyToRestart)
            {
                await _manager.DownloadUpdatesAsync(info);
                if (checkedChannel != _state.Channel)
                {
                    return false;
                }

                _state.Downloaded(PendingVersion);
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

    /// <summary>
    /// Downloads if needed, then restarts into the new version. Velopack ends the process at once, so
    /// <paramref name="beforeRestart"/> hides the tray icon first (no ghost icon is left in the tray), and
    /// <paramref name="restartFailed"/> shows it again when the restart could not start.
    /// </summary>
    public async Task ApplyAndRestartAsync(Action? beforeRestart = null, Action? restartFailed = null)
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
                _state.Downloaded(PendingVersion);
            }

            beforeRestart?.Invoke();
            _manager.ApplyUpdatesAndRestart(_pending);
        }
        catch (Exception ex)
        {
            restartFailed?.Invoke();
            Problems.Report(Strings.UpdateFailed, ex);
        }
    }

    // Velopack installs the newest downloaded package at the next start, so a beta must go when the user picks stable.
    private void DiscardDownloadNotFor(string channel)
    {
        try
        {
            var local = _manager?.UpdatePendingRestart;
            if (local is null || !UpdateState.ShouldDiscardDownload(local.Version.ToString(), channel))
            {
                return;
            }

            var dir = VelopackLocator.Current.PackagesDir;
            if (string.IsNullOrEmpty(dir))
            {
                return;
            }

            File.Delete(Path.Combine(dir, local.FileName));
            Log.Info($"Deleted the downloaded {local.Version}: the {channel} channel does not install pre-releases.");
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not delete the downloaded update: {ex.Message}");
        }
    }

    /// <summary>Velopack's downloader, which also signs in to a proxy that asks for it, as the Windows user.</summary>
    private sealed class ProxySignInDownloader : HttpClientFileDownloader
    {
        protected override HttpClientHandler CreateHttpClientHandler()
        {
            var handler = base.CreateHttpClientHandler();
            handler.DefaultProxyCredentials = System.Net.CredentialCache.DefaultCredentials;
            return handler;
        }
    }

    /// <summary>
    /// An update manager for the installed app, or null for a portable or development copy. Stable reads the newest
    /// release's files from github.com's latest/download address, which does not count against the GitHub API limit
    /// (60 requests an hour for each IP address without a token, shared by everyone behind one company address). Each
    /// release lists only its own packages, so a copy that is more than one version behind downloads the full package.
    /// Beta needs the list of all releases to find pre-releases, so it uses the GitHub API.
    /// </summary>
    private UpdateManager? Create(bool prerelease)
    {
        try
        {
            IUpdateSource source = !string.IsNullOrEmpty(_localDir) ? new SimpleFileSource(new DirectoryInfo(_localDir))
                : prerelease ? new GithubSource(Releases.RepoUrl, null, true, new ProxySignInDownloader())
                : new SimpleWebSource(Releases.LatestDownloadUrl, new ProxySignInDownloader());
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

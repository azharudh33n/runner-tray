using System.Net.NetworkInformation;
using System.Text;
using Microsoft.Win32;

namespace RunnerTray;

/// <summary>
/// Tray icon, refresh scheduling, notifications, sign-in, settings, updates and the right-click menu.
/// Everything runs on the UI thread; background events are posted to it.
/// </summary>
internal sealed class TrayApp : ApplicationContext
{
    private readonly StartOptions _options;
    private readonly SynchronizationContext _ui;
    private readonly Services? _services;
    private readonly Updater _updater = new();
    private readonly NotifyIcon _icon;
    private readonly Toasts? _toasts; // null in demo mode and UI tests, or when Windows has no toasts: balloons then
    private readonly PopupForm _popup;
    private readonly System.Windows.Forms.Timer _pollTimer = new();
    private readonly System.Windows.Forms.Timer _localTimer = new() { Interval = 5000 };
    private readonly System.Windows.Forms.Timer _updateTimer = new() { Interval = 6 * 60 * 60 * 1000 };
    private readonly ToolStripMenuItem _notificationsItem = new(Strings.MenuNotifications);
    private readonly ToolStripMenuItem _resumeItem = new(Strings.MenuResume);
    private readonly IDisposable _showSignal;
    private readonly FileSystemWatcher? _configWatcher;
    private readonly System.Windows.Forms.Timer _configDebounce = new() { Interval = 700 };
    private readonly ToolStripMenuItem _signInItem = new();
    private readonly ToolStripMenuItem _openItem = new(Strings.MenuOpenInGitHub);
    private readonly ToolStripMenuItem _updateItem = new() { Visible = false };
    private readonly ToolStripMenuItem _startupItem = new(Strings.SettingsStartup) { CheckOnClick = true }; // CheckOnClick: screen readers hear "checked" or "not checked"
    private readonly HotkeyWindow _hotkey = new();
    private readonly SingleDialogs _dialogs = new(); // a second Settings (or Diagnostics, Welcome, sign-in) brings the open one forward

    private AppConfig _config;
    private List<Watch> _watches = new(); // one per account, in the order of the settings
    private IReadOnlyList<LocalJob> _local = Array.Empty<LocalJob>();
    private readonly RefreshGate _localGate = new(); // Docker can take longer than the 5-second timer
    private bool _fetching;
    private bool _refreshAgain;
    private bool _locked;
    private string? _balloonUrl;
    private Action? _balloonClick; // instead of a page: what a click on the last balloon does
    private (NotificationMessage Message, ToolTipIcon Icon, DateTime At)? _balloonShown; // to combine balloons of one refresh
    private DateTime _lastProblemBalloon = DateTime.MinValue;
    private DateTime _ignoreConfigUntil = DateTime.MinValue;
    private string? _hotkeyProblemShown;
    private bool _demoStartup; // demo and UI tests never touch the real Start with Windows entry; on, as after a new install

    // Team screen and CCTray feed.
    private readonly FeedServer? _feed; // null in demo mode and UI tests: they never open a network listener
    private readonly IDisposable _teamScreenSignal;
    private TeamScreenForm? _teamScreen;
    private string? _feedProblemShown;

    public TrayApp(StartOptions options)
    {
        _options = options;
        // Checked before Load, which creates the file: no file means RunnerTray never ran for this user.
        var settingsFileExisted = File.Exists(AppConfig.FilePath);
        var showWelcome = FirstStart.ShowWelcome(options.Demo, settingsFileExisted);
        if (!options.Demo)
        {
            PresetConfig.CopyOnFirstStart(PresetConfig.DefaultPath, AppConfig.FilePath); // the IT department's defaults for a new user
        }

        _config = options.Demo ? DemoConfig(ReadPolicy()) : AppConfig.Load(policy: ReadPolicy());
        _demoStartup = options.Demo; // demo mode shows a new install: Setup.exe turned Start with Windows on

        _popup = new PopupForm { AutoHide = options.TestUi is null, ConfigError = _config.LoadError, HidePassingRuns = _config.HidePassingRuns };
        _popup.RefreshRequested += (_, _) => RefreshNow();
        _popup.BannerActionRequested += (_, a) => OnBannerAction(a);
        _popup.JobsLoader = (run, ct) => WatchFor(run).Source.FetchJobsAsync(run, ct);
        ApplyAppearance();
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

        if (!options.Demo)
        {
            _services = Services.Create(_config);
            _services.SignInChanged += (_, account) => Post(() => OnSignInChanged(account.Account.Id));
        }

        BuildWatches(); // shows the data saved in the last session, until the first refresh finishes
        if (!options.Demo)
        {
            _configWatcher = WatchConfig();
            Uninstall.RepairStartup();
        }

        ApplyStartupPolicy();

        _icon = new NotifyIcon
        {
            Icon = Icons.Get(TrayState.Unknown),
            Text = options.Demo ? Strings.TrayDemo : Strings.TrayLoading,
            Visible = true,
            ContextMenuStrip = BuildMenu(),
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) TogglePopup();
        };
        _icon.BalloonTipClicked += (_, _) =>
        {
            if (_balloonClick is not null) _balloonClick();
            else if (_balloonUrl is not null) Proc.OpenPage(_balloonUrl);
        };

        // Toasts register RunnerTray with Windows (registry), so demo mode and UI tests never use them.
        _toasts = options.Demo ? null : Toasts.TryCreate(() => GitHubHosts.Enterprise(_config));
        Proc.PageHosts = () => GitHubHosts.Enterprise(_config); // links open only on github.com and the accounts' servers
        if (_toasts is not null)
        {
            _toasts.OnActivated(command => Post(() => OnToastActivated(command)));
        }
        _hotkey.Pressed += (_, _) => TogglePopup(fromKeyboard: true);
        ApplyHotkey();

        _pollTimer.Tick += (_, _) => RefreshNow();
        SetUpPullRequests();
        _localTimer.Tick += async (_, _) =>
        {
            if (!_localGate.Busy) await RefreshLocalAsync(); // the last read is still running: skip this tick
        };
        _localTimer.Start();
        _updateTimer.Tick += async (_, _) => await CheckUpdatesAsync();
        _updateTimer.Start();

        Problems.Raised += OnProblem;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        NetworkChange.NetworkAvailabilityChanged += OnNetworkChanged;
        _showSignal = SingleInstance.Listen(() => Post(OpenPopup));
        _teamScreenSignal = SingleInstance.Listen(() => Post(OpenTeamScreen), SingleInstance.TeamScreenEventName);
        _feed = options.Demo ? null : new FeedServer();
        ApplyFeed();

        RefreshNow();
        _ = RefreshLocalAsync();
        _ = DelayedUpdateCheckAsync();
        if (!options.Demo) _ = ShowWhatsNewAndStartupOfferAsync(settingsFileExisted);
        if (showWelcome) _ = ShowWelcomeAsync();

        switch (options.TestUi)
        {
            case "settings": Post(() => OpenSettings()); break;
            case "settings-then-panel": Post(() => { OpenSettings(); OpenPopup(); }); break;
            case "signin": Post(() => SignIn(demo: true)); break;
            case "diagnostics": Post(OpenDiagnostics); break;
            case "workflow-rules": Post(() => { using var f = new WorkflowRulesForm(_config.WorkflowRules, new[] { "docs-portal" }); f.ShowDialog(); }); break;
            case "welcome": Post(ShowWelcome); break;
            case "welcome-then-settings": Post(() => { ShowWelcome(); OpenSettings(startWithWindows: true); }); break; // Settings shows what Skip or Done kept
            case "account": Post(() => { using var f = new AccountForm(_config.Accounts[^1], adding: false); f.ShowDialog(); }); break;
            case "enterprise-signin": Post(() => { using var f = new EnterpriseSignInForm(_config.Accounts[^1], canUseApp: false); f.ShowDialog(); }); break;
            case "uninstall": Post(() => { using var f = new UninstallForm(installed: true); f.ShowDialog(); }); break;
            case "menu": Post(ShowMenuForTest); break;
            case "team-screen": Post(OpenTeamScreen); break;
            case not null: Post(() => { OpenPopup(); _ = CheckPanelLayoutAsync(); }); break;
            case null when options.TeamScreen: Post(OpenTeamScreen); break;
        }
    }

    // ---------- panel ----------

    /// <summary>UI tests of longer languages: the panel's text after the demo data is shown (see <see cref="LayoutCheck"/>).</summary>
    private async Task CheckPanelLayoutAsync()
    {
        if (LayoutCheck.ReportPath is null)
        {
            return;
        }

        await Task.Delay(TimeSpan.FromSeconds(2));
        LayoutCheck.Write("Panel", LayoutCheck.Problems("Panel", _popup));
    }

    private void TogglePopup(bool fromKeyboard = false)
    {
        if (_popup.Visible)
        {
            _popup.Hide();
            return;
        }

        // Clicking the tray icon first takes focus from the panel (which hides it); do not reopen at once.
        if ((DateTime.Now - _popup.LastHidden).TotalMilliseconds < 300)
        {
            return;
        }

        OpenPopup(fromKeyboard);
    }

    private void OpenPopup() => OpenPopup(fromKeyboard: false);

    private void OpenPopup(bool fromKeyboard)
    {
        _popup.PlaceNearTray(fromKeyboard);
        _popup.Show();
        _popup.Activate();
        _popup.FocusFirst();
    }

    private void OnBannerAction(BannerAction action)
    {
        // The banner is about one account (the first one with a problem).
        var watch = _watches.FirstOrDefault(w => w.Account.Id == _popup.BannerAccountId) ?? _watches[0];
        switch (action)
        {
            case BannerAction.SignIn: SignIn(accountId: watch.Account.Id); break;
            case BannerAction.Install: Proc.OpenPage(watch.Last?.InstallUrl ?? GitHubAppInfo.InstallUrl); break;
            case BannerAction.Retry: RefreshNow(); break;
            case BannerAction.Status: Proc.OpenPage(watch.Account.IsDotCom ? "https://www.githubstatus.com/" : GitHubHosts.Web(watch.Account.Host)); break;
            case BannerAction.Settings: OpenSettings(); break;
            case BannerAction.Diagnostics: OpenDiagnostics(); break;
            case BannerAction.Authorize or BannerAction.ChooseRepositories or BannerAction.FixPermission:
                // A page on github.com or on the account's server, checked in AccessCheck.
                Proc.OpenPage(watch.Last?.Access?.Url ?? _popup.PullRequestHint?.Url
                    ?? (watch.Account.IsDotCom ? GitHubAppInfo.InstallUrl : GitHubHosts.Web(watch.Account.Host)));
                break;
        }
    }

    // ---------- accounts ----------

    /// <summary>
    /// One watch per account in the settings. A watch whose account is still there keeps its data and memory;
    /// a new one shows the data saved in the last session until its first refresh.
    /// </summary>
    private void BuildWatches()
    {
        var old = _watches;
        var next = new List<Watch>();
        foreach (var account in _config.Accounts)
        {
            var services = _services?.Find(account.Id);
            // A server the organization does not allow (AllowedHosts policy): never used, the section says why.
            var refused = AppConfig.HostRefused(_config.Policy, account.Host);
            var watch = old.FirstOrDefault(w => w.Account.Id == account.Id && ReferenceEquals(w.Services, services) && (w.Source is BlockedSource) == (refused is not null));
            if (watch is null)
            {
                IDataSource source = refused is not null ? new BlockedSource(account, refused)
                    : services?.Source ?? (IDataSource)new DemoSource(enterprise: !account.IsDotCom);
                watch = new Watch(account, source, services);
                if (services is not null && SnapshotStore.Load(AccountPaths.SnapshotPath(account.Id)) is { } saved)
                {
                    services.Source.Seed(saved);
                    watch.Last = RunFilter.Apply(saved, _config.ForAccount(account), null); // the login is known after the first refresh
                }
            }

            watch.Account = account;
            next.Add(watch);
        }

        _watches = next;
        ShowPanel();
    }

    /// <summary>Every account in its own section of the panel. An account without data yet says "Loading…".</summary>
    private void ShowPanel()
    {
        var sections = _watches
            .Select(w => new PanelSection(w.Account, w.Last ?? Snapshot.Placeholder(w.Account.Owner, w.Account.Host),
                RunFilter.Note(_config.ForAccount(w.Account), w.Login)))
            .ToList();
        if (sections.Count > 0) _popup.ShowAccounts(sections);
    }

    /// <summary>The account a run belongs to, for its jobs. The first account when it is not known.</summary>
    private Watch WatchFor(RunInfo run) =>
        _watches.FirstOrDefault(w => w.Last?.Runs.Contains(run) == true) ?? _watches[0];

    /// <summary>A run in any account's last refresh, by its ID (and page, when known: IDs of two servers can be the same).</summary>
    private (Watch? Watch, RunInfo? Run) FindRun(long id, string? url)
    {
        foreach (var exact in new[] { true, false })
        {
            foreach (var watch in _watches)
            {
                var run = watch.Last?.Runs.FirstOrDefault(r => r.Id == id && (!exact || url is null || r.Url == url));
                if (run is not null) return (watch, run);
            }
        }

        return (null, null);
    }

    /// <summary>"Work: Build failed" when there is more than one account.</summary>
    private string Titled(string title, Watch watch) => AccountLabels.Prefix(title, watch.Account.DisplayName, _watches.Count);

    // ---------- refreshing ----------

    /// <summary>Refresh at once. If a refresh is running, one more follows it.</summary>
    private void RefreshNow()
    {
        if (_fetching)
        {
            _refreshAgain = true;
            return;
        }

        _ = RefreshAsync();
    }

    /// <summary>Refreshes every account, one after another (never in parallel), and shows each as soon as it is read.</summary>
    private async Task RefreshAsync()
    {
        _fetching = true;
        _pollTimer.Stop();
        try
        {
            foreach (var watch in _watches.ToList())
            {
                try
                {
                    await RefreshAccountAsync(watch);
                }
                catch (Exception ex)
                {
                    Problems.Report(Strings.ProblemRefreshFailed, ex);
                    watch.FailuresInRow++;
                }

                ShowPanel();
                UpdateIcon();
                ShowOnTeamScreenAndFeed();
            }
        }
        finally
        {
            _fetching = false;
            if (_refreshAgain)
            {
                _refreshAgain = false;
                RefreshNow();
            }
            else
            {
                Schedule();
            }
        }
    }

    private async Task RefreshAccountAsync(Watch watch)
    {
        if (!_watches.Contains(watch))
        {
            return; // removed by an earlier step of this refresh
        }

        var fetched = await watch.Source.FetchAsync(CancellationToken.None);
        if (!_watches.Contains(watch))
        {
            return; // the account was removed or changed while it was read: no notifications, nothing saved
        }

        // Scope filters (branch, only my runs) apply to the icon, notifications and panel alike.
        // The source keeps every run it read, unfiltered; stale snapshots carry that data, so they are filtered too.
        var view = _config.ForAccount(watch.Account);
        var snapshot = RunFilter.Apply(fetched, view, watch.Login);
        watch.FailuresInRow = snapshot.Failure is FailureKind.Offline or FailureKind.ServerError or FailureKind.Unexpected
            ? watch.FailuresInRow + 1
            : 0;

        if (snapshot.Failure == FailureKind.None)
        {
            var signature = string.Join(",", snapshot.Runs.Select(r => $"{r.Id}:{r.State}"));
            if (signature != watch.RunsSignature)
            {
                watch.RunsSignature = signature;
                watch.LastChange = DateTimeOffset.Now;
            }

            Notify(watch, snapshot, view);
            NotifyRunnerHealth(watch, snapshot, fetched.Runs, view);
            if (!_options.Demo)
            {
                // Unfiltered, so a wider filter after a restart still has runs to show.
                SnapshotStore.Save(fetched, AccountPaths.SnapshotPath(watch.Account.Id));
            }

            StartPullRequests(watch);
        }

        watch.Last = snapshot;
    }

    /// <summary>The next refresh: the soonest any account needs (running builds, rate limits, back-off).</summary>
    private void Schedule()
    {
        var known = _watches.Where(w => w.Last is not null).ToList();
        if (_locked || known.Count == 0)
        {
            return;
        }

        var now = DateTimeOffset.Now;
        var next = known.Min(w => PollPolicy.Next(w.Last!, _config.RefreshSeconds, now - w.LastChange, w.FailuresInRow,
            w.Services?.Api.MinPollInterval, now));
        _pollTimer.Interval = (int)Math.Clamp(next.TotalMilliseconds, 5000, int.MaxValue);
        _pollTimer.Start();
    }

    private async Task RefreshLocalAsync()
    {
        var ticket = _localGate.Start();
        var finished = false;
        try
        {
            var local = await _watches[0].Source.FetchLocalAsync(CancellationToken.None); // the Docker settings are the same for every account
            finished = true;
            if (!_localGate.Finish(ticket))
            {
                return; // started before a newer read (for example before a settings change): its result is old
            }

            _local = local;
            _popup.ShowLocal(_local);
            UpdateIcon();
        }
        catch (Exception ex)
        {
            if (!finished) _localGate.Finish(ticket);
            Log.Error("Reading local runners failed", ex);
        }
    }

    // ---------- Windows events: lock, sleep, network ----------

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e) => Post(() =>
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect)
        {
            _locked = true;
            _pollTimer.Stop();
            _localTimer.Stop();
            _prTimer.Stop();
            Log.Info("Screen locked: refresh paused.");
        }
        else if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect)
        {
            _locked = false;
            _localTimer.Start();
            if (_watches.Any(w => w.PrSource is { Stopped: false })) _prTimer.Start();
            Log.Info("Screen unlocked: refreshing.");
            RefreshNow();
        }
    });

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
        {
            // Give the network a few seconds to come back after sleep.
            Post(() => _ = DelayThenRefreshAsync(TimeSpan.FromSeconds(5)));
        }
    }

    // Taskbar theme (dark or light) or display scale changed: redraw the tray icon to match.
    // Also the app mode (light or dark) and high contrast: the panel follows them.
    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e) => Post(() =>
    {
        Icons.Reset();
        UpdateIcon();
        ApplyAppearance();
    });

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) => Post(() =>
    {
        Icons.Reset();
        UpdateIcon();
        _teamScreen?.FitScreen();
    });

    private void OnNetworkChanged(object? sender, NetworkAvailabilityEventArgs e)
    {
        if (e.IsAvailable)
        {
            Post(() => _ = DelayThenRefreshAsync(TimeSpan.FromSeconds(2)));
        }
    }

    private async Task DelayThenRefreshAsync(TimeSpan delay)
    {
        await Task.Delay(delay);
        if (!_locked) RefreshNow();
    }

    private void Post(Action action) => _ui.Post(_ =>
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            Problems.Report(Strings.ProblemUnexpected, ex);
        }
    }, null);

    // ---------- notifications and icon ----------

    private void Notify(Watch watch, Snapshot snapshot, AppConfig view)
    {
        var result = NotificationPolicy.Evaluate(watch.Notified, snapshot, view, DateTimeOffset.Now, WindowsQuietState.IsQuiet());
        watch.Notified = result.Memory;
        if (NotificationPolicy.Message(result.Notifications, snapshot.Owner) is { } message)
        {
            message = message with { Title = Titled(message.Title, watch) };
            Show(message, message.IsError ? ToolTipIcon.Error : ToolTipIcon.Info);
        }
    }

    /// <summary>A click on a toast or one of its buttons. Runs on the UI thread.</summary>
    private void OnToastActivated(ToastCommand command)
    {
        Log.Info($"Toast clicked: {command.Action}.");
        switch (command.Action)
        {
            case ToastAction.Open when command.Url is not null: Proc.OpenPage(command.Url); break;
            case ToastAction.Open: OpenPopup(); break;
            case ToastAction.OpenLogs: _ = OpenLogsAsync(command); break;
            case ToastAction.Mute when command.Mute is not null: MuteWorkflow(command.Mute); break;
            case ToastAction.TurnOnStartup: TurnOnStartupFromOffer(); break;
            case ToastAction.NotNow: break; // the offer is already remembered: nothing changes
            case ToastAction.OpenSettings: OpenSettings(startWithWindows: true); break;
        }
    }

    /// <summary>Opens the failed job's logs. Reads the run's jobs once (one request, on click); else opens the run.</summary>
    private async Task OpenLogsAsync(ToastCommand command)
    {
        var (watch, run) = FindRun(command.RunId, command.Url);
        JobsResult? jobs = null;
        if (watch is not null && run is not null && run.State == RunState.Failure)
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                jobs = await watch.Source.FetchJobsAsync(run, timeout.Token);
            }
            catch (Exception ex)
            {
                Log.Warn($"Could not read the jobs for Open logs: {ex.Message}");
            }
        }

        var url = run is not null ? NotificationPolicy.LogsUrl(run, jobs) : command.Url;
        if (url is not null)
        {
            Proc.OpenPage(url);
        }
        else
        {
            OpenPopup();
        }
    }

    /// <summary>"Mute workflow" on a toast: adds it to the mute list and saves the settings.</summary>
    private void MuteWorkflow(string pattern)
    {
        if (!NotificationPolicy.AddMute(_config, pattern))
        {
            return;
        }

        Log.Info($"Muted from a notification: {pattern}.");
        var saved = TrySaveConfig();
        Balloon(Strings.WorkflowMutedTitle, saved
            ? Lang.Format(Strings.WorkflowMutedSaved, pattern)
            : Lang.Format(Strings.WorkflowMutedNotSaved, pattern), saved ? ToolTipIcon.Info : ToolTipIcon.Warning, null);
    }

    /// <summary>Saves the settings after a change outside the Settings window. False when it failed.</summary>
    private bool TrySaveConfig()
    {
        // Demo mode never writes the settings file. A broken file is kept for the user to fix: nothing is saved.
        if (_options.Demo)
        {
            return true;
        }

        _ignoreConfigUntil = DateTime.Now.AddSeconds(2);
        return _config.TrySave();
    }

    private ToolStripMenuItem BuildNotificationsMenu()
    {
        _notificationsItem.DropDownItems.Add(Strings.MenuPauseHour, null, (_, _) => PauseNotifications(DateTimeOffset.Now.AddHours(1)));
        _notificationsItem.DropDownItems.Add(Strings.MenuPauseTomorrow, null, (_, _) => PauseNotifications(NotificationPolicy.NextMorning(DateTimeOffset.Now, TimeZoneInfo.Local)));
        _resumeItem.Click += (_, _) => PauseNotifications(null);
        _notificationsItem.DropDownItems.Add(_resumeItem);
        SyncNotificationsItem();
        return _notificationsItem;
    }

    /// <summary>Pauses run notifications until the given time, or resumes them (null). Saved, so it survives a restart.</summary>
    private void PauseNotifications(DateTimeOffset? until)
    {
        _config.NotificationsPausedUntil = until;
        if (!TrySaveConfig())
        {
            Balloon("RunnerTray", Strings.PauseNotSaved, ToolTipIcon.Warning, null);
        }

        Log.Info(until is null ? "Notifications resumed." : $"Notifications paused until {until.Value.ToLocalTime():g}.");
        SyncNotificationsItem();
    }

    private void SyncNotificationsItem()
    {
        var paused = NotificationPolicy.PauseText(_config, DateTimeOffset.Now, TimeZoneInfo.Local);
        _notificationsItem.Text = paused is null ? Strings.MenuNotifications : Lang.Format(Strings.MenuNotificationsPaused, paused);
        _resumeItem.Enabled = paused is not null;
    }

    /// <summary>
    /// Shows a notification: a toast when Windows can, otherwise a balloon. Every notification goes
    /// through here. A click opens <paramref name="url"/> when it is set.
    /// </summary>
    private void Balloon(string title, string text, ToolTipIcon icon, string? url) =>
        Show(new NotificationMessage(title, text, icon == ToolTipIcon.Error, url), icon);

    /// <summary>Shows a message as a toast (with buttons when it is about a run), or as a balloon when toasts fail.</summary>
    private void Show(NotificationMessage message, ToolTipIcon icon)
    {
        if (_options.TestUi is not null)
        {
            return; // UI tests start many copies; they must not fill the user's screen with notifications
        }

        if (_toasts?.Show(message, _config.PlaySound, important: icon is ToolTipIcon.Warning or ToolTipIcon.Error) == true)
        {
            return;
        }

        ShowBalloon(message, icon);
    }

    /// <summary>Shows a balloon. A click opens the message's page, or runs <paramref name="click"/> when it is set.</summary>
    private void ShowBalloon(NotificationMessage message, ToolTipIcon icon, Action? click = null)
    {
        // A second balloon within its 8 seconds would hide the first and take its click page: combine them.
        if (_balloonShown is { } shown && DateTime.Now - shown.At < TimeSpan.FromMilliseconds(BalloonMilliseconds))
        {
            message = NotificationPolicy.Combine(shown.Message, message);
            icon = Worst(shown.Icon, icon);
        }

        _balloonShown = (message, icon, DateTime.Now);
        _balloonUrl = message.Url;
        _balloonClick = click;
        _icon.ShowBalloonTip(BalloonMilliseconds, message.Title, message.Text, icon);
    }

    private const int BalloonMilliseconds = 8000;

    private static ToolTipIcon Worst(ToolTipIcon a, ToolTipIcon b)
    {
        static int Rank(ToolTipIcon i) => i switch { ToolTipIcon.Error => 3, ToolTipIcon.Warning => 2, ToolTipIcon.Info => 1, _ => 0 };
        return Rank(a) >= Rank(b) ? a : b;
    }

    private void OnProblem(object? sender, string message) => Post(() =>
    {
        if ((DateTime.Now - _lastProblemBalloon).TotalMinutes < 10)
        {
            return;
        }

        _lastProblemBalloon = DateTime.Now;
        Balloon("RunnerTray", message, ToolTipIcon.Warning, null);
    });

    /// <summary>The worst state of all accounts. Busy runners on this PC count for the first account.</summary>
    private void UpdateIcon()
    {
        var busyHere = _local.Count(j => j.Busy);
        var status = TrayStatus.Worst(_watches
            .Select((w, i) => (w.Account.DisplayName, TrayStatus.For(w.Last, i == 0 ? busyHere : 0)))
            .ToList());
        var tip = status.Tip;
        if (_local.Count > 0 && status.State is TrayState.Idle or TrayState.Busy or TrayState.Failing)
        {
            tip += " · " + Lang.Format(Strings.TipThisPcBusy, busyHere, _local.Count);
        }

        _icon.Icon = Icons.Get(status.State);
        var text = $"RunnerTray: {tip}";
        _icon.Text = text.Length > 63 ? text[..63] : text; // NotifyIcon limit
    }

    // ---------- runner health ----------

    /// <summary>Alerts for runners offline too long, runs waiting too long and stopped containers on this PC.</summary>
    /// <param name="watch">The account. Containers on this PC are checked with the first account only, so each is told once.</param>
    /// <param name="snapshot">The refresh, after the scope filters.</param>
    /// <param name="allRuns">Every run read, unfiltered: a stopped container's job can be in any of them.</param>
    /// <param name="view">The settings as the account sees them.</param>
    private void NotifyRunnerHealth(Watch watch, Snapshot snapshot, IReadOnlyList<RunInfo> allRuns, AppConfig view)
    {
        _popup.RunnerWaitingMinutes = _config.AlertJobWaiting ? _config.JobWaitingMinutes : 0;

        // Null: the containers on this PC are unknown now (not set up, or Docker not reachable), so none "stopped".
        var now = DateTimeOffset.Now;
        var first = ReferenceEquals(watch, _watches.FirstOrDefault());
        var local = first && (_options.Demo || (_config.DockerJobLabel.Length > 0 && _services?.Docker.Available != false)) ? _local : null;
        var result = RunnerHealth.Evaluate(watch.Health, snapshot, local, view, now, WindowsQuietState.IsQuiet());
        var (memory, stopped) = RunnerHealth.TakeStopped(result.Memory, now);
        watch.Health = memory;
        if (!result.Silent && (result.Alerts.Count > 0 || stopped.Count > 0))
        {
            _ = ShowRunnerAlertsAsync(watch, result.Alerts, stopped, allRuns, snapshot);
        }
    }

    /// <summary>
    /// Shows the alerts in one balloon. For a run that waits for a runner, its jobs are read first to name the
    /// labels it waits for. A stopped container is told only when its job did not finish on GitHub. Each is at
    /// most one jobs request per incident, through ApiClient with ETags.
    /// </summary>
    private async Task ShowRunnerAlertsAsync(
        Watch watch, IReadOnlyList<RunnerAlert> alerts, IReadOnlyList<StoppedContainer> stopped, IReadOnlyList<RunInfo> allRuns, Snapshot snapshot)
    {
        try
        {
            alerts = alerts.Concat(await RunnerHealth.ResolveStoppedAsync(
                stopped, allRuns, run => watch.Source.FetchJobsAsync(run, CancellationToken.None), DateTimeOffset.Now)).ToList();
            var withLabels = new List<RunnerAlert>(alerts.Count);
            var reads = 0;
            foreach (var alert in alerts)
            {
                if (alert.Kind == RunnerAlertKind.JobWaiting && alert.Run is { } run && reads++ < RunnerHealth.MaxLines)
                {
                    var jobs = await watch.Source.FetchJobsAsync(run, CancellationToken.None);
                    withLabels.Add(alert with { Labels = RunnerHealth.WaitingLabels(jobs) });
                }
                else
                {
                    withLabels.Add(alert);
                }
            }

            foreach (var alert in withLabels) Log.Info($"Runner alert: {RunnerHealth.Line(alert)}");
            if (RunnerHealth.Message(withLabels, snapshot) is { } message && !_options.Demo) // demo mode shows no real notifications
            {
                Balloon(Titled(message.Title, watch), message.Text, message.Warning ? ToolTipIcon.Warning : ToolTipIcon.Info, message.Url);
            }
        }
        catch (Exception ex)
        {
            // An alert must never break refreshing.
            Log.Error("Showing runner alerts failed", ex);
        }
    }

    // ---------- pull requests ----------

    // A little longer than the source's minimum interval, so each tick finds a refresh due.
    private readonly System.Windows.Forms.Timer _prTimer = new() { Interval = (int)(PullRequestSource.MinInterval + TimeSpan.FromSeconds(5)).TotalMilliseconds };
    private bool _prFetching;

    /// <summary>Wires My pull requests: the panel sections, their open or closed state and one timer for every account.</summary>
    private void SetUpPullRequests()
    {
        _popup.PullRequestsCollapsed = _config.PullRequestsCollapsed;
        _popup.PullRequestsCollapsedChanged += (_, collapsed) =>
        {
            _config.PullRequestsCollapsed = collapsed;
            TrySaveConfig(); // remembered; demo mode saves nothing
        };
        _prTimer.Tick += async (_, _) => await RefreshPullRequestsAsync();
        ShowDemoPullRequests();
    }

    /// <summary>Demo mode: the made-up pull requests, in the first account's section.</summary>
    private void ShowDemoPullRequests()
    {
        if (_options.Demo && _watches.Count > 0 && _watches[0].Source is DemoSource demo)
        {
            _popup.ShowPullRequests(_config.ShowPullRequests ? demo.PullRequests() : null, _watches[0].Account.Id);
        }
    }

    /// <summary>
    /// After a good refresh of an account: starts reading its pull requests once its login is known. Each account
    /// has its own source (its own server and login), read at most every two minutes, one account after another.
    /// </summary>
    private void StartPullRequests(Watch watch)
    {
        if (watch.Services is not { } services || !_config.ShowPullRequests || watch.PrSource is not null || _locked)
        {
            return;
        }

        watch.PrSource = new PullRequestSource(services.Api, watch.Login ?? "");
        _prTimer.Start();
        _ = RefreshPullRequestsAsync();
    }

    /// <summary>Reads pull requests of every account that is due (bounded by each source), updates the panel and notifies.</summary>
    private async Task RefreshPullRequestsAsync()
    {
        if (_prFetching || _locked)
        {
            return;
        }

        _prFetching = true;
        try
        {
            foreach (var watch in _watches.ToList())
            {
                await RefreshPullRequestsAsync(watch);
            }
        }
        finally
        {
            _prFetching = false;
        }
    }

    private async Task RefreshPullRequestsAsync(Watch watch)
    {
        if (watch.PrSource is not { } source || !source.Due)
        {
            return;
        }

        if (watch.Services?.Api is { } api && (api.PausedUntil > DateTimeOffset.UtcNow || api.SearchPausedUntil > DateTimeOffset.UtcNow))
        {
            return; // GitHub asked to wait (core or search limit): try at the next tick
        }

        try
        {
            var result = await source.FetchAsync(CancellationToken.None);
            if (!ReferenceEquals(source, watch.PrSource) || !_watches.Contains(watch))
            {
                return; // signed out or turned off while reading
            }

            if (result.PermissionProblem is { } problem)
            {
                _popup.PullRequestHint = problem; // once; this account's polling stops until the settings change
            }

            if (result.Error is null && result.Requests > 0)
            {
                var (memory, events) = PullRequestNotifications.Evaluate(
                    watch.PrMemory, result.PullRequests, _config, DateTimeOffset.Now, WindowsQuietState.IsQuiet());
                watch.PrMemory = memory;
                if (PullRequestNotifications.Message(events) is { } message)
                {
                    message = message with { Title = Titled(message.Title, watch) };
                    Show(message, message.IsError ? ToolTipIcon.Error : ToolTipIcon.Info);
                }
            }

            _popup.ShowPullRequests(result, watch.Account.Id);
        }
        catch (Exception ex)
        {
            // Pull requests must never break the run refresh.
            Log.Error("Reading pull requests failed", ex);
        }
    }

    /// <summary>
    /// Settings changed: hides or shows the sections, and starts over after a missing permission stopped polling.
    /// The SHA cache is kept otherwise, so a theme change costs no requests.
    /// </summary>
    private void ApplyPullRequestConfig()
    {
        _popup.PullRequestsCollapsed = _config.PullRequestsCollapsed;
        if (_options.Demo)
        {
            ShowDemoPullRequests();
            return;
        }

        foreach (var watch in _watches)
        {
            if (!_config.ShowPullRequests || watch.PrSource?.Stopped == true)
            {
                StopPullRequests(watch, forget: !_config.ShowPullRequests);
            }

            StartPullRequests(watch);
        }
    }

    /// <summary>Stops reading an account's pull requests and hides them. <paramref name="forget"/>: its notifications start over too.</summary>
    private void StopPullRequests(Watch watch, bool forget)
    {
        watch.PrSource = null;
        if (!_watches.Any(w => w.PrSource is not null)) _prTimer.Stop();
        _popup.PullRequestHint = null;
        _popup.ShowPullRequests(null, watch.Account.Id);
        if (forget) watch.PrMemory = PullRequestMemory.Empty;
    }

    // ---------- sign-in ----------

    /// <summary>Sign in to one account (the first when not given), with the way its server offers.</summary>
    private void SignIn(bool demo = false, string? accountId = null)
    {
        if (_services is null && !demo)
        {
            MessageBox.Show(Strings.SignInDemo, "RunnerTray", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        _popup.Hide();
        var account = accountId is null ? null : _services?.Find(accountId);
        if (ShowSignInDialog(null, demo, account))
        {
            var host = account?.Account.Host ?? GitHubHosts.DotCom;
            Balloon("RunnerTray", account is not null && _watches.Count > 1
                ? Lang.Format(Strings.SignedInToNamed, host, account.Account.DisplayName)
                : Lang.Format(Strings.SignedInTo, host), ToolTipIcon.Info, null);
        }
    }

    /// <summary>
    /// Signs in and saves the tokens. github.com: "Sign in with GitHub" with the RunnerTray app. A GitHub Enterprise
    /// Server: the GitHub CLI, a pasted token, or the administrator's app. True when the user signed in.
    /// Demo mode never signs in.
    /// </summary>
    private bool ShowSignInDialog(IWin32Window? owner, bool demo, AccountServices? account = null)
    {
        if (_dialogs.BringToFront(SignInDialog))
        {
            return false;
        }

        account ??= _services?.First;
        if (demo || account is null)
        {
            using var demoForm = new SignInForm(
                _ => Task.FromResult(new DeviceCode("demo", "ABCD-1234", "https://github.com/login/device", TimeSpan.FromMinutes(15), TimeSpan.FromSeconds(5))),
                (_, ct) => Task.Delay(Timeout.Infinite, ct).ContinueWith<TokenSet>(_ => throw new OperationCanceledException(), TaskScheduler.Default));
            _dialogs.Show(SignInDialog, demoForm, owner);
            return false;
        }

        if (!account.Account.IsDotCom)
        {
            using var choose = new EnterpriseSignInForm(account.Account, account.Flow is not null);
            if (_dialogs.Show(SignInDialog, choose, owner) != DialogResult.OK)
            {
                return false;
            }

            if (choose.PastedToken is { } token)
            {
                account.SignedIn.SavePasted(token); // raises Changed → OnSignInChanged
                return true;
            }
        }

        if (account.Flow is not { } flow)
        {
            return false;
        }

        using var form = new SignInForm(flow.StartAsync, flow.WaitForTokenAsync);
        if (_dialogs.Show(SignInDialog, form, owner) == DialogResult.OK && form.Result is { } tokens)
        {
            account.SignedIn.Save(tokens); // raises Changed → OnSignInChanged
            return true;
        }

        return false;
    }

    private void SignOut(AccountServices account)
    {
        var pasted = account.SignedIn.Kind == TokenKind.Pasted;
        var where = account.Account.IsDotCom ? "GitHub" : account.Account.Host;
        var name = _watches.Count > 1 ? $" ({account.Account.DisplayName})" : "";
        var text = pasted
            ? Lang.Format(Strings.SignOutTokenConfirm, where, name)
            : Lang.Format(Strings.SignOutConfirm, where, name);
        var answer = MessageBox.Show(text, Strings.SignOutTitle, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        if (answer == DialogResult.Cancel)
        {
            return;
        }

        account.SignedIn.SignOut();
        if (answer == DialogResult.Yes)
        {
            Proc.OpenPage(pasted ? $"{GitHubHosts.Web(account.Account.Host)}settings/tokens" : GitHubHosts.AuthorizationsPage(account.Account.Host));
        }
    }

    private void OnSignInChanged(string accountId)
    {
        var account = _services?.Find(accountId);
        var watch = _watches.FirstOrDefault(w => w.Account.Id == accountId);
        if (account is null || watch is null)
        {
            return;
        }

        account.Api.ClearCache();
        account.Source.ResetIdentity();
        SnapshotStore.Delete(AccountPaths.SnapshotPath(accountId));
        watch.Notified = NotificationMemory.Empty;
        watch.Health = RunnerHealthMemory.Empty;
        StopPullRequests(watch, forget: true); // another user: started again after the next refresh
        RefreshNow();
    }

    /// <summary>
    /// One account: "Sign in with GitHub…" or "Sign out", as before accounts existed. Several: "Accounts" with
    /// sign in or sign out for each. Built again each time the menu opens.
    /// </summary>
    private void SyncSignInItem()
    {
        _signInItem.DropDownItems.Clear();
        _signInItem.Enabled = _services is not null || _watches.Count > 1;
        if (_watches.Count <= 1)
        {
            var signedIn = _services?.First?.SignedIn.IsSignedIn == true || _options.TestUi == "menu"; // UI test checks the Sign out text
            _signInItem.Text = signedIn ? Strings.MenuSignOut : Strings.MenuSignIn;
            _signInItem.Enabled = _services is not null;
            return;
        }

        _signInItem.Text = Strings.MenuAccounts;
        foreach (var watch in _watches)
        {
            var account = watch.Services;
            var signedIn = account?.SignedIn.IsSignedIn == true;
            var item = new ToolStripMenuItem(Lang.Format(signedIn ? Strings.MenuAccountSignOut : Strings.MenuAccountSignIn, watch.Account.DisplayName))
            {
                Enabled = account is not null,
                ToolTipText = watch.Account.Describe(),
            };
            item.Click += (_, _) =>
            {
                if (account is null) return;
                if (account.SignedIn.IsSignedIn) SignOut(account);
                else SignIn(accountId: account.Account.Id);
            };
            _signInItem.DropDownItems.Add(item);
        }
    }

    /// <summary>The services of an account as it is saved now (same server). Null: a new or changed account, or demo mode.</summary>
    private AccountServices? SavedAccount(AccountConfig config) =>
        _services?.Find(config.Id) is { } account && account.Account.Host.Equals(config.Host, StringComparison.OrdinalIgnoreCase) ? account : null;

    /// <summary>The sign-in of an account in words, for Settings.</summary>
    private string AccountState(AccountConfig config)
    {
        if (_services is null)
        {
            return Strings.AccountStateDemo;
        }

        var account = _services.Find(config.Id);
        if (account is null || !account.Account.Host.Equals(config.Host, StringComparison.OrdinalIgnoreCase))
        {
            return Strings.AccountStateNew;
        }

        var login = account.Source.Login;
        var known = login is not null;
        return account.Tokens.Kind switch
        {
            TokenKind.SignedIn => Lang.Format(known ? Strings.AccountStateSignedInAs : Strings.AccountStateSignedIn, login, config.IsDotCom ? "GitHub" : Strings.YourServersApp),
            TokenKind.Pasted => Lang.Format(known ? Strings.AccountStatePastedAs : Strings.AccountStatePasted, login),
            TokenKind.Environment => Lang.Format(known ? Strings.AccountStateEnvAs : Strings.AccountStateEnv, login),
            TokenKind.GitHubCli => Lang.Format(known ? Strings.AccountStateCliAs : Strings.AccountStateCli, login),
            _ => Strings.AccountStateNone,
        };
    }

    // ---------- settings ----------

    /// <param name="startWithWindows">Open on the General tab with the focus on Start with Windows.</param>
    private void OpenSettings(bool startWithWindows = false)
    {
        _popup.Hide();
        if (_dialogs.BringToFront(SettingsDialog))
        {
            return;
        }

        var startup = CurrentStartup;
        var mutedAtOpen = _config.MutedWorkflows.ToList(); // "Mute workflow" on a toast can add to it while Settings is open
        using var form = new SettingsForm(_config, AccountState, startup, _updater.Installed,
            account => _watches.FirstOrDefault(w => w.Account.Id == account.Id)?.Login,
            (owner, account) => SavedAccount(account) is { } saved && ShowSignInDialog(owner, false, saved),
            account => SavedAccount(account)?.Tokens.Kind is TokenKind.None);
        if (startWithWindows) form.ShowStartWithWindows();
        if (_dialogs.Show(SettingsDialog, form) != DialogResult.OK)
        {
            return;
        }

        var updated = form.Result;
        updated.ApplyPolicy(_config.Policy); // imported settings too: a value the organization sets stays set
        NotificationPolicy.KeepNewMutes(mutedAtOpen, _config.MutedWorkflows, updated);
        if (form.StartWithWindows != (startup == StartupState.On))
        {
            SetStartup(form.StartWithWindows);
        }

        if (_options.Demo)
        {
            ApplyConfig(updated); // nothing is saved; refreshes at once with new notification memory, so old runs do not notify
            return;
        }

        // Settings made from a broken file (defaults, LoadError) replace it; Save keeps a copy of the broken file first.
        if (!TrySave(updated, out var brokenCopy))
        {
            return;
        }

        if (brokenCopy is not null)
        {
            MessageBox.Show(Lang.Format(Strings.BrokenConfigReplaced, brokenCopy), "RunnerTray", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        var languageChanged = updated.Language != _config.Language;
        ApplyConfig(updated);
        if (languageChanged)
        {
            Balloon(Strings.LanguageAfterRestartTitle, Strings.LanguageAfterRestartText, ToolTipIcon.Info, null);
        }
    }

    private void ApplyConfig(AppConfig config)
    {
        var channelChanged = config.UpdateChannel != _config.UpdateChannel;

        // A removed account's sign-in is removed too, and so is the sign-in of an account that moved to another
        // server: a token is never sent to a server it was not made for. Also after a hand edit or an import.
        // Demo mode has no services and touches nothing; a broken settings file (defaults until fixed) removes nothing.
        // Settings that replace a broken file remove nothing either: its accounts were never known.
        var keep = _services is null || config.LoadError is not null || _config.LoadError is not null;
        // Its cache folder and last data go too. An ID that was only made up at load and never saved keeps its sign-in.
        foreach (var id in keep ? Array.Empty<string>() : AccountSecrets.Obsolete(_config.Accounts, config.Accounts, _config.UnsavedIds))
        {
            AccountSecrets.Forget(id, _services!.Store);
        }

        _config = config;
        ApplyStartupPolicy(); // a reload reads the policies again
        _popup.ConfigError = config.LoadError;
        _popup.HidePassingRuns = config.HidePassingRuns;
        ApplyAppearance();
        ApplyHotkey();
        _services?.Sync(config);
        BuildWatches();
        foreach (var watch in _watches)
        {
            watch.Services?.Api.ClearCache();
            watch.Notified = NotificationMemory.Empty;
        }

        ApplyPullRequestConfig();
        ApplyFeed();
        _teamScreen?.MoveTo(config.TeamScreenMonitor);

        // Each watch keeps its runner health memory: RunnerHealth starts over by itself when the owner, Docker label or
        // a runner alert setting changes (RunnerHealthMemory.Scope), so a theme or shortcut change does not lose offline runners.
        RefreshNow();
        _ = RefreshLocalAsync();
        if (channelChanged) _ = CheckUpdatesAsync(); // forgets the old channel's update, then checks the new one
    }

    /// <summary>Panel theme, groups and row size from the settings; the theme can follow Windows.</summary>
    private void ApplyAppearance()
    {
        _popup.ApplyAppearance(_config.Theme, _config.GroupRunsBy, _config.CompactRows);
        _teamScreen?.Recolor();
    }

    /// <summary>Registers the shortcut from the settings. When Windows refuses it, says so once for that shortcut.</summary>
    private void ApplyHotkey()
    {
        var text = _config.Hotkey;
        string problem;
        if (string.IsNullOrEmpty(text) || _options.TestUi is not null) // UI tests never take the user's shortcut
        {
            _hotkey.Unregister();
            _hotkeyProblemShown = null;
            return;
        }

        if (!GlobalHotkey.TryParse(text, out var hotkey))
        {
            _hotkey.Unregister();
            problem = Lang.Format(Strings.HotkeyNotUnderstood, text);
            Log.Warn($"RunnerTray does not understand the shortcut \"{text}\".");
        }
        else if (!_hotkey.Register(hotkey))
        {
            problem = Lang.Format(Strings.HotkeyInUse, hotkey);
            Log.Warn($"{hotkey} is already used by another app.");
            if (!_config.ReportHotkeyProblems)
            {
                // The default shortcut of settings from an older version: the user never turned it on. Log only.
                _hotkeyProblemShown = null;
                return;
            }
        }
        else
        {
            _hotkeyProblemShown = null;
            return;
        }

        if (_hotkeyProblemShown != text)
        {
            _hotkeyProblemShown = text;
            Balloon(Strings.HotkeyNotAvailable, problem, ToolTipIcon.Warning, null);
        }
    }

    /// <summary>Reload settings when config.json is edited by hand.</summary>
    private FileSystemWatcher? WatchConfig()
    {
        try
        {
            Directory.CreateDirectory(AppConfig.Dir);
            var watcher = new FileSystemWatcher(AppConfig.Dir, "config.json")
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
            };
            var debounce = new System.Windows.Forms.Timer { Interval = 700 };
            debounce.Tick += (_, _) =>
            {
                debounce.Stop();
                if (DateTime.Now < _ignoreConfigUntil)
                {
                    return;
                }

                Log.Info("config.json changed; reloading.");
                ApplyConfig(AppConfig.Load(policy: ReadPolicy()));
            };
            void Changed(object s, FileSystemEventArgs e) => Post(() =>
            {
                debounce.Stop();
                debounce.Start();
            });
            watcher.Changed += Changed;
            watcher.Created += Changed;
            watcher.Renamed += (s, e) => Changed(s, e);
            watcher.EnableRaisingEvents = true;
            return watcher;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            Log.Warn($"Cannot watch config.json: {ex.Message}");
            return null;
        }
    }

    // ---------- diagnostics ----------

    private void OpenDiagnostics()
    {
        _popup.Hide();
        if (_dialogs.BringToFront(DiagnosticsDialog))
        {
            return;
        }

        using var form = new DiagnosticsForm(DiagnosticsReport);
        _dialogs.Show(DiagnosticsDialog, form);
    }

    // The kinds of window that open once (SingleDialogs).
    private const string SettingsDialog = "settings";
    private const string DiagnosticsDialog = "diagnostics";
    private const string WelcomeDialog = "welcome";
    private const string SignInDialog = "sign-in";

    private string DiagnosticsReport()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"RunnerTray {AppVersion.Text} ({(_updater.Installed ? "installed" : "portable")}{(_options.Demo ? ", demo" : "")})");
        sb.AppendLine($"Windows {Environment.OSVersion.Version}, .NET {Environment.Version}, text scale {Theme.TextScale:P0}, high contrast {Theme.HighContrast}");
        sb.AppendLine();
        // One block per account: its server, where its token comes from, and its own rate limit.
        foreach (var watch in _watches)
        {
            sb.AppendLine($"Account:             {watch.Account.Describe()}{(_watches.Count > 1 ? $" [{watch.Account.DisplayName}]" : "")}");
            sb.AppendLine($"  Server:            {watch.Account.Host} ({(watch.Services?.Api.BaseAddress ?? GitHubHosts.ApiBase(watch.Account.Host)).AbsoluteUri})");
            if (watch.Services is { } s)
            {
                sb.AppendLine($"  Token source:      {s.Tokens.Kind} ({AccountTokens.Describe(s.Tokens.Kind)})");
                sb.AppendLine($"  Rate limit left:   {s.Api.RateRemaining?.ToString() ?? "?"} of {s.Api.RateLimit?.ToString() ?? "?"}{(s.Api.RateReset is { } r ? $" (resets {r.ToLocalTime():HH:mm})" : "")}");
                if (s.Api.SearchRateLimit is { } searchLimit) // only after a search (My pull requests): its own limit
                {
                    sb.AppendLine($"  Search limit left: {s.Api.SearchRateRemaining?.ToString() ?? "?"} of {searchLimit}{(s.Api.SearchRateReset is { } sr ? $" (resets {sr.ToLocalTime():HH:mm})" : "")}");
                }

                sb.AppendLine($"  Requests:          {s.Api.RequestCount} ({s.Api.NotModifiedCount} answered from cache with 304)");
                sb.AppendLine($"  Last success:      {s.Api.LastSuccess?.ToLocalTime().ToString("T") ?? "never"}");
                sb.AppendLine($"  Paused until:      {s.Api.PausedUntil?.ToLocalTime().ToString("T") ?? "-"}");
                if (s.Api.SearchPausedUntil is { } searchPaused && searchPaused > DateTimeOffset.UtcNow)
                {
                    sb.AppendLine($"  Search paused:     until {searchPaused.ToLocalTime():T} (runs still refresh)");
                }

                sb.AppendLine($"  Repositories:      {s.Source.WatchedRepos.Count} watched");
                sb.AppendLine($"  Access:            {s.Source.Access.Describe()}");
            }

            sb.AppendLine($"  Last result:       {watch.Last?.Failure.ToString() ?? "-"}{(watch.Last?.Error is { } e ? $": {e}" : "")}");
        }

        if (_services is { } services)
        {
            sb.AppendLine($"Docker:              {(string.IsNullOrEmpty(_config.DockerJobLabel) ? "off" : services.Docker.Available ? "available" : "not available")}");
        }

        sb.AppendLine($"Next refresh in:     {(_pollTimer.Enabled ? $"{_pollTimer.Interval / 1000} s" : _locked ? "paused (screen locked)" : "-")}");
        sb.AppendLine($"Start with Windows:  {CurrentStartup}{(_options.Demo ? "" : $" ({StartupEntry.CurrentUser.Command ?? "no entry"})")}");
        sb.AppendLine($"CCTray feed:         {(_feed is { Running: true } f ? FeedRoutes.Url(f.Port) : _config.ShareCcTrayFeed ? $"not listening on port {_config.FeedPort}{(_feed?.Problem is { } why ? $" ({why})" : "")}" : "off")}");
        sb.AppendLine($"Settings file:       {AppConfig.FilePath}{(_config.LoadError is null ? "" : " (has an error)")}");
        if (_config.DroppedRepos > 0)
        {
            sb.AppendLine($"  Repositories:      {_config.DroppedRepos} left out: an account lists more than {AppConfig.MaxRepos}; only the first {AppConfig.MaxRepos} are watched");
        }

        sb.AppendLine($"Preset file:         {PresetConfig.DefaultPath} ({(_options.Demo ? "none" : PresetConfig.Status(PresetConfig.DefaultPath))})");
        var policies = _config.Policy.Lines;
        sb.AppendLine($"Policies:            {(policies.Count == 0 ? "none" : $"{policies.Count} set by your organization")}");
        foreach (var line in policies) sb.AppendLine("  " + line);
        sb.AppendLine($"Log folder:          {Log.Dir}");
        sb.AppendLine();
        sb.AppendLine("Recent warnings and errors:");
        var recent = Log.Recent;
        if (recent.Count == 0) sb.AppendLine("  none");
        foreach (var line in recent.TakeLast(20)) sb.AppendLine("  " + line);
        return sb.ToString();
    }

    // ---------- team screen and CCTray feed ----------

    /// <summary>Opens the team screen, or brings it to the front. Full screen on the chosen display, except in UI tests.</summary>
    private void OpenTeamScreen()
    {
        _popup.Hide();
        if (_teamScreen is { IsDisposed: false })
        {
            _teamScreen.WindowState = FormWindowState.Normal;
            _teamScreen.Activate();
            return;
        }

        _teamScreen = new TeamScreenForm(_config.TeamScreenMonitor, fullScreen: _options.TestUi is null);
        _teamScreen.FormClosed += (s, _) =>
        {
            if (ReferenceEquals(s, _teamScreen)) _teamScreen = null;
            ((Form)s!).Dispose();
        };
        _teamScreen.ShowSnapshot(AllAccounts());
        _teamScreen.Show();
        _teamScreen.Activate();
    }

    /// <summary>A new refresh for the team screen and the feed: every account's runs. Neither makes requests.</summary>
    private void ShowOnTeamScreenAndFeed()
    {
        if (AllAccounts() is not { } snapshot)
        {
            return;
        }

        _teamScreen?.ShowSnapshot(snapshot);
        _feed?.Publish(snapshot);
    }

    /// <summary>Every account's last refresh in one snapshot; with several accounts, each run names its account. Null: no data yet.</summary>
    private Snapshot? AllAccounts() => AccountSnapshots.Combine(_watches
        .Where(w => w.Last is not null)
        .Select(w => (w.Account.DisplayName, w.Last!))
        .ToList());

    /// <summary>Starts, moves or stops the feed to match the settings. Says once per port when it cannot listen.</summary>
    private void ApplyFeed()
    {
        if (_feed is null)
        {
            return;
        }

        if (!_config.ShareCcTrayFeed)
        {
            _feed.Stop();
            _feedProblemShown = null;
            return;
        }

        if (AllAccounts() is { } all) _feed.Publish(all);
        if (_feed.Running && _feed.Port == _config.FeedPort)
        {
            return;
        }

        if (_feed.Start(_config.FeedPort) is { } problem)
        {
            if (_feedProblemShown != problem)
            {
                _feedProblemShown = problem;
                Balloon(Strings.FeedNotAvailable, problem, ToolTipIcon.Warning, null);
            }

            return;
        }

        _feedProblemShown = null;
    }

    // ---------- updates ----------

    private async Task DelayedUpdateCheckAsync()
    {
        var testing = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RUNNERTRAY_UPDATE_DIR"));
        await Task.Delay(TimeSpan.FromSeconds(testing ? 3 : 30));
        await CheckUpdatesAsync();
    }

    private async Task CheckUpdatesAsync()
    {
        if (!_updater.Installed)
        {
            return;
        }

        // A new channel forgets the update found on the old one at once, before the check finishes.
        if (_updater.SwitchChannel(_config.UpdateChannel)) SyncUpdateItem();
        var found = await _updater.CheckAsync(download: _config.AutoUpdate, _config.UpdateChannel);
        SyncUpdateItem();
        if (!found || !_updater.Announce())
        {
            return; // nothing new, or this version was already announced: the menu item still shows it
        }

        Balloon(Strings.UpdateTitle, Lang.Format(Strings.UpdateReady, _updater.PendingVersion), ToolTipIcon.Info, null);
    }

    /// <summary>Shows the update menu item only while an update is waiting.</summary>
    private void SyncUpdateItem()
    {
        _updateItem.Visible = _updater.PendingVersion is not null;
        _updateItem.Text = _updater.ReadyToRestart
            ? Lang.Format(Strings.MenuRestartToUpdate, _updater.PendingVersion)
            : Lang.Format(Strings.MenuUpdateTo, _updater.PendingVersion);
    }

    /// <summary>
    /// On the first start of a new version, one notification that opens its release page. Never on a first install.
    /// Then, once, the Start with Windows offer for a user who updated with it off (<see cref="StartupOffer"/>): a
    /// separate notification <see cref="StartupOffer.Delay"/> after start-up, so it never shows at the same moment.
    /// </summary>
    private async Task ShowWhatsNewAndStartupOfferAsync(bool settingsFileExisted)
    {
        // Earlier versions kept no version record; a settings file or saved data means this is an update, not a first
        // install. The settings file also covers 0.9.9 users who never signed in, who have no saved data.
        var version = WhatsNewNotice.Check(AppVersion.Text, ranBefore: FirstStart.RanBefore(settingsFileExisted, File.Exists(SnapshotStore.DefaultPath)));
        var started = DateTime.UtcNow;
        if (version is not null)
        {
            await Task.Delay(TimeSpan.FromSeconds(5)); // the tray is often still starting after an update restart
            Balloon("RunnerTray", Lang.Format(Strings.UpdatedTo, version), ToolTipIcon.Info, Releases.PageUrl(version));
        }

        if (!ShouldOfferStartup(settingsFileExisted || version is not null))
        {
            return;
        }

        var wait = StartupOffer.Delay - (DateTime.UtcNow - started);
        if (wait > TimeSpan.Zero) await Task.Delay(wait);
        if (ShouldOfferStartup(ranBefore: true)) // checked again: the user may have turned it on meanwhile
        {
            ShowStartupOffer();
        }
    }

    private bool ShouldOfferStartup(bool ranBefore) => StartupOffer.ShouldOffer(
        demo: _options.Demo || _options.TestUi is not null, ranBefore, CurrentStartup, _config.Policy.StartWithWindows,
        offeredBefore: _config.StartupOffered, canSave: _config.LoadError is null);

    /// <summary>
    /// "Start RunnerTray with Windows?" with Turn on and Not now. Shown once: it is remembered as soon as it shows.
    /// Without toasts, a balloon whose click opens Settings on the General tab; a balloon click never changes the setting.
    /// </summary>
    private void ShowStartupOffer()
    {
        Log.Info("Offering Start with Windows (off after an update).");
        RememberStartupOffered();
        if (_toasts?.ShowStartupOffer(_config.PlaySound) == true)
        {
            return;
        }

        ShowBalloon(new NotificationMessage(Strings.StartupOfferTitle, Strings.StartupOfferBalloon, false, null), ToolTipIcon.Info,
            () => OpenSettings(startWithWindows: true));
    }

    /// <summary>"Turn on" in the offer. A policy set since the offer wins: nothing changes then.</summary>
    private void TurnOnStartupFromOffer()
    {
        RememberStartupOffered(); // also when Windows started RunnerTray for the click
        if (_config.Policy.StartWithWindows is null)
        {
            SetStartup(true);
        }
        else
        {
            SyncStartupItem();
        }
    }

    /// <summary>Saves that Start with Windows was offered (welcome window or notification), so it is offered once.</summary>
    private void RememberStartupOffered()
    {
        if (_config.StartupOffered)
        {
            return;
        }

        _config.StartupOffered = true;
        if (!TrySaveConfig())
        {
            Log.Warn("Could not save that Start with Windows was offered.");
        }
    }

    // ---------- first start ----------

    /// <summary>After a new install (or the first start of a portable copy): the welcome window. A notification only if it cannot be shown.</summary>
    private async Task ShowWelcomeAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(1)); // let the tray icon appear first
        try
        {
            ShowWelcome();
        }
        catch (Exception ex)
        {
            // The window could not be created (for example no desktop yet); say where RunnerTray is instead.
            Log.Error("Welcome window failed", ex);
            Balloon(Strings.RunningTitle, CurrentStartup == StartupState.On ? Strings.RunningTextStartup : Strings.RunningText, ToolTipIcon.Info, null);
        }
    }

    /// <summary>Sign in, choose what to watch, Start with Windows. Done saves and opens the panel; Skip keeps the defaults.</summary>
    private void ShowWelcome()
    {
        _popup.Hide();
        if (_dialogs.BringToFront(WelcomeDialog))
        {
            return;
        }

        // The welcome window sets up the first account and starts with its values (demo mode shows a first start).
        var shownOwner = _options.Demo ? "" : _config.Accounts[0].Owner;
        var shownRepos = _options.Demo ? new List<string>() : _config.Accounts[0].Repos.ToList();
        var options = new WelcomeOptions(DetectSignInAsync, owner => ShowSignInDialog(owner, demo: _services is null), LoadOwnersAsync, CurrentStartup,
            shownOwner)
        {
            StartupPolicy = _config.Policy.StartWithWindows,
            AddEnterpriseAccount = AddEnterpriseAccount,
            CurrentRepos = shownRepos,
        };
        using var form = new WelcomeForm(options);
        var result = _dialogs.Show(WelcomeDialog, form);

        // Done and Skip both apply the Start with Windows check box. Without a change it stays as it is: Skip never turns it off.
        if (form.StartWithWindows != options.StartWithWindows)
        {
            SetStartup(form.StartWithWindows);
        }

        if (result != DialogResult.OK)
        {
            RememberStartupOffered(); // the user saw the choice: no offer after a later update
            return;
        }

        var updated = _config.Clone();
        updated.StartupOffered = true;
        WelcomeChoices.Apply(updated.Accounts[0], shownOwner, shownRepos, form.ChosenOwner, form.Repos); // only what the user changed
        updated.Normalize();
        updated.ApplyPolicy(_config.Policy); // an owner or repositories the organization sets stay set
        if (!_options.Demo && _config.LoadError is null) // demo mode never writes; a broken file is kept for the user to fix
        {
            try
            {
                _ignoreConfigUntil = DateTime.Now.AddSeconds(2);
                updated.Save();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(Lang.Format(Strings.SettingsNotSaved, ex.Message), "RunnerTray", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        ApplyConfig(updated);
        OpenPopup();
    }

    /// <summary>
    /// Welcome window: "Add a GitHub Enterprise Server account" opens the account dialog. The new account is saved
    /// at once (demo mode: kept until RunnerTray closes) and gets its own section in the panel. True when added.
    /// </summary>
    private bool AddEnterpriseAccount(IWin32Window owner)
    {
        if (_config.Accounts.Count >= AppConfig.MaxAccounts)
        {
            MessageBox.Show(owner, Lang.Format(Strings.MaxAccounts, AppConfig.MaxAccounts),
                "RunnerTray", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }

        using var form = new AccountForm(AccountConfig.Create(""), adding: true, policy: _config.Policy);
        if (form.ShowDialog(owner) != DialogResult.OK)
        {
            return false;
        }

        var updated = _config.Clone();
        updated.Accounts.Add(form.Result);
        updated.Normalize();
        if (!_options.Demo && _config.LoadError is null && !TrySave(updated))
        {
            return false;
        }

        ApplyConfig(updated);
        return true;
    }

    /// <summary>Saves the settings; says so when they cannot be saved.</summary>
    private bool TrySave(AppConfig config) => TrySave(config, out _);

    /// <summary>Saves the settings; says so when they cannot be saved. <paramref name="brokenCopy"/>: see <see cref="AppConfig.Save"/>.</summary>
    private bool TrySave(AppConfig config, out string? brokenCopy)
    {
        brokenCopy = null;
        try
        {
            _ignoreConfigUntil = DateTime.Now.AddSeconds(2);
            brokenCopy = config.Save();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(Lang.Format(Strings.SettingsNotSaved, ex.Message), "RunnerTray", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    private async Task<TokenKind> DetectSignInAsync(CancellationToken ct)
    {
        if (_services is null)
        {
            await Task.Delay(300, ct);
            return TokenKind.GitHubCli; // demo: shows both sign-in choices
        }

        if (_services.First is not { } first)
        {
            return TokenKind.None; // the organization allows none of the servers
        }

        await first.Tokens.GetTokenAsync(ct);
        return first.Tokens.Kind;
    }

    private async Task<OwnerList> LoadOwnersAsync(CancellationToken ct)
    {
        if (_services is null)
        {
            await Task.Delay(300, ct);
            return new OwnerList("octo-dev", new[]
            {
                new OwnerChoice("octo-dev", false, false),
                new OwnerChoice("northwind-labs", true, true),
            });
        }

        return _services.First is { } account
            ? await OwnerChoices.LoadAsync(account.Api, ct)
            : throw new InvalidOperationException("No account may be used.");
    }

    // ---------- menu ----------

    private ContextMenuStrip BuildMenu()
    {
        // Check marks are drawn in the check margin: without it, Start with Windows looks the same on and off.
        var menu = new ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = true, ShowItemToolTips = true };
        menu.Items.Add(Strings.MenuOpen, null, (_, _) => OpenPopup());
        menu.Items.Add(Strings.MenuRefresh, null, (_, _) => RefreshNow());
        menu.Items.Add(new ToolStripSeparator());
        _signInItem.Click += (_, _) =>
        {
            if (_signInItem.HasDropDownItems || _services is null) return; // several accounts: each has its own item
            if (_services.First is not { } first) return;
            if (first.SignedIn.IsSignedIn) SignOut(first);
            else SignIn();
        };
        SyncSignInItem();
        menu.Opening += (_, _) => SyncSignInItem();
        menu.Items.Add(_signInItem);
        _openItem.Click += (_, _) =>
        {
            if (!_openItem.HasDropDownItems && _watches.Count > 0) OpenOnGitHub(_watches[0]);
        };
        menu.Opening += (_, _) => SyncOpenItem();
        SyncOpenItem();
        menu.Items.Add(_openItem);
        menu.Items.Add(Strings.MenuSettings, null, (_, _) => OpenSettings());
        menu.Items.Add(Strings.MenuDiagnostics, null, (_, _) => OpenDiagnostics());
        menu.Items.Add(new ToolStripMenuItem(Strings.MenuTeamScreen, null, (_, _) => OpenTeamScreen())
        {
            ToolTipText = Strings.MenuTeamScreenTip,
        });
        menu.Items.Add(BuildNotificationsMenu());
        menu.Opening += (_, _) => SyncNotificationsItem(); // a pause ends on its own
        _startupItem.Click += (_, _) => SetStartup(_startupItem.Checked); // CheckOnClick already flipped it; SetStartup then shows the real state
        menu.Items.Add(_startupItem);

        // A toggle keeps the menu open, so the user sees the check mark change.
        var keepOpen = false;
        menu.ItemClicked += (_, e) => keepOpen = e.ClickedItem == _startupItem;
        menu.Closing += (_, e) =>
        {
            if (keepOpen && e.CloseReason == ToolStripDropDownCloseReason.ItemClicked) e.Cancel = true;
            keepOpen = false;
        };
        menu.Opening += (_, _) => SyncStartupItem(); // the user may have changed it in Task Manager
        SyncStartupItem();
        _updateItem.Click += async (_, _) => await _updater.ApplyAndRestartAsync(() => _icon.Visible = false, () => _icon.Visible = true);
        menu.Items.Add(_updateItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Uninstall.Installed ? Strings.MenuUninstall : Strings.MenuRemove, null, (_, _) =>
        {
            _popup.Hide();
            if (_options.Demo)
            {
                MessageBox.Show(Strings.UninstallDemo, "RunnerTray", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            Uninstall.Run();
        });
        menu.Items.Add(Strings.MenuExit, null, (_, _) => ExitThread());
        return menu;
    }

    /// <summary>"Open in GitHub": one account opens its page; several have one item each.</summary>
    private void SyncOpenItem()
    {
        _openItem.DropDownItems.Clear();
        if (_watches.Count <= 1)
        {
            return;
        }

        foreach (var watch in _watches)
        {
            var w = watch;
            _openItem.DropDownItems.Add(new ToolStripMenuItem(w.Account.DisplayName, null, (_, _) => OpenOnGitHub(w)) { ToolTipText = w.Account.Describe() });
        }
    }

    /// <summary>The watched owner's page on github.com or on the account's server: its runners for an organization.</summary>
    private static void OpenOnGitHub(Watch watch)
    {
        if (watch.Last is { } s && s.Owner.Length > 0)
        {
            Proc.OpenPage(s.OwnerIsOrg ? GitHubHosts.RunnersPage(s.Host, s.Owner) : GitHubHosts.OwnerPage(s.Host, s.Owner));
        }
    }

    /// <summary>UI tests: show the tray menu near the top-left corner and keep it open.</summary>
    private void ShowMenuForTest()
    {
        var menu = _icon.ContextMenuStrip!;
        menu.AutoClose = false;
        menu.Show(Screen.PrimaryScreen?.WorkingArea.Location ?? Point.Empty);
    }

    // ---------- Start with Windows ----------

    private StartupState CurrentStartup => _options.Demo
        ? (_demoStartup ? StartupState.On : StartupState.Off)
        : StartupEntry.CurrentUser.State;

    private void SetStartup(bool enabled)
    {
        enabled = _config.Policy.StartWithWindows ?? enabled; // the organization's choice wins
        if (_options.Demo)
        {
            _demoStartup = enabled;
        }
        else if (!StartupEntry.CurrentUser.Set(enabled, Uninstall.LaunchPath))
        {
            Balloon("RunnerTray", Strings.StartupNotChanged, ToolTipIcon.Warning, null);
            SyncStartupItem();
            return;
        }

        SyncStartupItem();
        ConfirmStartup();
    }

    private void SyncStartupItem()
    {
        var state = CurrentStartup;
        _startupItem.Checked = state == StartupState.On;
        _startupItem.Text = StartupText(state);
        _startupItem.Enabled = _config.Policy.StartWithWindows is null;
        _startupItem.ToolTipText = _config.Policy.StartWithWindows is not null ? PolicySettings.Note : state switch
        {
            StartupState.On => Strings.StartupTipOn,
            StartupState.DisabledInWindows => Strings.StartupTipDisabled,
            _ => Strings.StartupTipOff,
        };
    }

    /// <summary>
    /// The DisableStartWithWindows or ForceStartWithWindows policy: sets Start with Windows to the policy's value
    /// without a notification. Demo mode changes only its own pretend state.
    /// </summary>
    private void ApplyStartupPolicy()
    {
        if (_config.Policy.StartWithWindows is not { } wanted || (CurrentStartup == StartupState.On) == wanted)
        {
            return;
        }

        if (_options.Demo)
        {
            _demoStartup = wanted;
        }
        else if (StartupEntry.CurrentUser.Set(wanted, Uninstall.LaunchPath))
        {
            Log.Info($"Start with Windows turned {(wanted ? "on" : "off")} by a policy.");
        }

        if (_startupItem.Owner is not null) SyncStartupItem();
    }

    // ---------- organization policies and demo settings ----------

    /// <summary>
    /// The organization's policies: HKLM\Software\Policies\RunnerTray, then HKCU. Demo mode and UI tests never
    /// read the registry; UI tests give policy values as JSON in RUNNERTRAY_TEST_POLICY instead.
    /// </summary>
    private PolicySettings ReadPolicy() => _options.Demo
        ? PolicySettings.Read(DictionaryPolicyStore.FromJson(Environment.GetEnvironmentVariable("RUNNERTRAY_TEST_POLICY")))
        : PolicySettings.Read(RegistryPolicyStore.Machine, RegistryPolicyStore.User);

    /// <summary>
    /// Default settings with two made-up accounts (one on github.com, one on a GitHub Enterprise Server) and a few
    /// rules per workflow for the demo runs, so screenshots and UI tests show them.
    /// </summary>
    private static AppConfig DemoConfig(PolicySettings policy)
    {
        var config = new AppConfig
        {
            Accounts = DemoSource.Accounts(),
            Language = Lang.Setting,
            ShowPullRequests = true, // off by default for real users; the demo shows the section
            NotifyPullRequests = true,
            WorkflowRules = new List<WorkflowRule>
            {
                new("atlas-mobile/Android release", WorkflowNotify.All),
                new("payments-api", WorkflowNotify.Failures),
                new("*/Link check", WorkflowNotify.Off),
            },
        };
        config.Normalize();
        config.ApplyPolicy(policy);
        return config;
    }

    /// <summary>The menu text says the state in words too; the check mark alone is easy to miss.</summary>
    private static string StartupText(StartupState state) => state switch
    {
        StartupState.On => Strings.StartupMenuOn,
        StartupState.DisabledInWindows => Strings.StartupMenuDisabled,
        _ => Strings.StartupMenuOff,
    };

    /// <summary>Confirms a change the user made, in words, as a notification.</summary>
    private void ConfirmStartup()
    {
        var state = CurrentStartup;
        if (state == StartupState.On)
        {
            Balloon(Strings.StartupOnTitle, Strings.StartupOnText, ToolTipIcon.Info, null);
        }
        else
        {
            Balloon(Strings.StartupOffTitle, Strings.StartupOffText, ToolTipIcon.Info, null);
        }
    }

    /// <summary>
    /// One account as the tray sees it: where its data comes from, its last refresh, and what it notified about.
    /// Each account has its own memory, so a run in one account never hides a notification of another.
    /// </summary>
    private sealed class Watch
    {
        public Watch(AccountConfig account, IDataSource source, AccountServices? services)
        {
            Account = account;
            Source = source;
            Services = services;
        }

        public AccountConfig Account { get; set; }

        public IDataSource Source { get; }

        /// <summary>Null in demo mode.</summary>
        public AccountServices? Services { get; }

        /// <summary>The last refresh, after the scope filters. Null until the first one (or saved data) is there.</summary>
        public Snapshot? Last { get; set; }

        public NotificationMemory Notified { get; set; } = NotificationMemory.Empty;

        public RunnerHealthMemory Health { get; set; } = RunnerHealthMemory.Empty;

        public string RunsSignature { get; set; } = "";

        public DateTimeOffset LastChange { get; set; } = DateTimeOffset.Now;

        public int FailuresInRow { get; set; }

        /// <summary>The signed-in user's login for "Only my runs". Null in demo mode and until the first refresh.</summary>
        public string? Login => Services?.Source.Login;

        /// <summary>My pull requests of this account: made after its first good refresh, when the login is known.</summary>
        public PullRequestSource? PrSource { get; set; }

        public PullRequestMemory PrMemory { get; set; } = PullRequestMemory.Empty;
    }

    protected override void ExitThreadCore()
    {
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        NetworkChange.NetworkAvailabilityChanged -= OnNetworkChanged;
        Problems.Raised -= OnProblem;
        _showSignal.Dispose();
        _teamScreenSignal.Dispose();
        _feed?.Dispose();
        _teamScreen?.Dispose();
        _hotkey.Dispose();
        _configWatcher?.Dispose();
        _configDebounce.Dispose();
        _pollTimer.Dispose();
        _localTimer.Dispose();
        _updateTimer.Dispose();
        _prTimer.Dispose();
        _icon.Visible = false;
        _icon.Dispose();
        _popup.Dispose();
        _services?.Dispose();
        base.ExitThreadCore();
    }
}

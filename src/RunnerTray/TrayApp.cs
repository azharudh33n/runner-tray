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
    private readonly IDataSource _source;
    private readonly Updater _updater = new();
    private readonly NotifyIcon _icon;
    private readonly Toasts? _toasts; // null in demo mode and UI tests, or when Windows has no toasts: balloons then
    private readonly PopupForm _popup;
    private readonly System.Windows.Forms.Timer _pollTimer = new();
    private readonly System.Windows.Forms.Timer _localTimer = new() { Interval = 5000 };
    private readonly System.Windows.Forms.Timer _updateTimer = new() { Interval = 6 * 60 * 60 * 1000 };
    private readonly ToolStripMenuItem _notificationsItem = new("&Notifications");
    private readonly ToolStripMenuItem _resumeItem = new("&Resume");
    private readonly IDisposable _showSignal;
    private readonly FileSystemWatcher? _configWatcher;
    private readonly System.Windows.Forms.Timer _configDebounce = new() { Interval = 700 };
    private readonly ToolStripMenuItem _signInItem = new();
    private readonly ToolStripMenuItem _updateItem = new() { Visible = false };
    private readonly ToolStripMenuItem _startupItem = new("Start with &Windows") { CheckOnClick = true }; // CheckOnClick: screen readers hear "checked" or "not checked"
    private readonly HotkeyWindow _hotkey = new();

    private AppConfig _config;
    private Snapshot? _last;
    private IReadOnlyList<LocalJob> _local = Array.Empty<LocalJob>();
    private bool _fetching;
    private bool _refreshAgain;
    private bool _locked;
    private int _failuresInRow;
    private string _runsSignature = "";
    private DateTimeOffset _lastChange = DateTimeOffset.Now;
    private string? _balloonUrl;
    private (NotificationMessage Message, ToolTipIcon Icon, DateTime At)? _balloonShown; // to combine balloons of one refresh
    private DateTime _lastProblemBalloon = DateTime.MinValue;
    private DateTime _ignoreConfigUntil = DateTime.MinValue;
    private string? _hotkeyProblemShown;
    private NotificationMemory _notified = NotificationMemory.Empty;
    private bool _demoStartup; // demo and UI tests never touch the real Start with Windows entry

    // Team screen and CCTray feed.
    private readonly FeedServer? _feed; // null in demo mode and UI tests: they never open a network listener
    private readonly IDisposable _teamScreenSignal;
    private TeamScreenForm? _teamScreen;
    private string? _feedProblemShown;

    public TrayApp(StartOptions options)
    {
        _options = options;
        // Checked before Load, which creates the file. Covers the portable zip, where Velopack reports no first run.
        var showWelcome = FirstStart.ShowWelcome(options.Demo, options.FirstRun, File.Exists(AppConfig.FilePath));
        if (!options.Demo)
        {
            PresetConfig.CopyOnFirstStart(PresetConfig.DefaultPath, AppConfig.FilePath); // the IT department's defaults for a new user
        }

        _config = options.Demo ? DemoConfig(ReadPolicy()) : AppConfig.Load(policy: ReadPolicy());

        _popup = new PopupForm { AutoHide = options.TestUi is null, ConfigError = _config.LoadError, HidePassingRuns = _config.HidePassingRuns };
        _popup.RefreshRequested += (_, _) => RefreshNow();
        _popup.BannerActionRequested += (_, a) => OnBannerAction(a);
        _popup.JobsLoader = (run, ct) => _source!.FetchJobsAsync(run, ct); // _source is set below, before the panel can open.
        ApplyAppearance();
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

        if (options.Demo)
        {
            _source = new DemoSource();
        }
        else
        {
            _services = Services.Create(_config);
            _source = _services.Source;
            _services.SignedIn.Changed += (_, _) => Post(OnSignInChanged);
            if (SnapshotStore.Load() is { } saved)
            {
                _services.Source.Seed(saved);
                _last = RunFilter.Apply(saved, _config, null); // the login is known after the first refresh
                _popup.FilterNote = RunFilter.Note(_config, null);
                _popup.ShowSnapshot(_last);
            }

            _configWatcher = WatchConfig();
            Uninstall.RepairStartup();
        }

        ApplyStartupPolicy();

        _icon = new NotifyIcon
        {
            Icon = Icons.Get(TrayState.Unknown),
            Text = options.Demo ? "RunnerTray (demo)" : "RunnerTray: loading…",
            Visible = true,
            ContextMenuStrip = BuildMenu(),
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) TogglePopup();
        };
        _icon.BalloonTipClicked += (_, _) =>
        {
            if (_balloonUrl is not null) Proc.Open(_balloonUrl);
        };

        // Toasts register RunnerTray with Windows (registry), so demo mode and UI tests never use them.
        _toasts = options.Demo ? null : Toasts.TryCreate();
        if (_toasts is not null)
        {
            _toasts.OnActivated(command => Post(() => OnToastActivated(command)));
        }
        _hotkey.Pressed += (_, _) => TogglePopup(fromKeyboard: true);
        ApplyHotkey();

        _pollTimer.Tick += (_, _) => RefreshNow();
        SetUpPullRequests();
        _localTimer.Tick += async (_, _) => await RefreshLocalAsync();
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
        if (!options.Demo) _ = ShowWhatsNewAsync();
        if (showWelcome) _ = ShowWelcomeAsync();

        switch (options.TestUi)
        {
            case "settings": Post(OpenSettings); break;
            case "settings-then-panel": Post(() => { OpenSettings(); OpenPopup(); }); break;
            case "signin": Post(() => SignIn(demo: true)); break;
            case "diagnostics": Post(OpenDiagnostics); break;
            case "workflow-rules": Post(() => { using var f = new WorkflowRulesForm(_config.WorkflowRules, new[] { "docs-portal" }); f.ShowDialog(); }); break;
            case "welcome": Post(ShowWelcome); break;
            case "uninstall": Post(() => { using var f = new UninstallForm(installed: true); f.ShowDialog(); }); break;
            case "menu": Post(ShowMenuForTest); break;
            case "team-screen": Post(OpenTeamScreen); break;
            case not null: Post(OpenPopup); break;
            case null when options.TeamScreen: Post(OpenTeamScreen); break;
        }
    }

    // ---------- panel ----------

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
        switch (action)
        {
            case BannerAction.SignIn: SignIn(); break;
            case BannerAction.Install: Proc.Open(_last?.InstallUrl ?? GitHubAppInfo.InstallUrl); break;
            case BannerAction.Retry: RefreshNow(); break;
            case BannerAction.Status: Proc.Open("https://www.githubstatus.com/"); break;
            case BannerAction.Settings: OpenSettings(); break;
            case BannerAction.Diagnostics: OpenDiagnostics(); break;
            case BannerAction.Authorize or BannerAction.ChooseRepositories or BannerAction.FixPermission:
                Proc.Open(_last?.Access?.Url ?? _popup.PullRequestHint?.Url ?? GitHubAppInfo.InstallUrl); // a github.com page, checked in AccessCheck
                break;
        }
    }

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

    private async Task RefreshAsync()
    {
        _fetching = true;
        _pollTimer.Stop();
        try
        {
            var fetched = await _source.FetchAsync(CancellationToken.None);

            // Scope filters (branch, only my runs) apply to the icon, notifications and panel alike.
            // The source keeps every run it read, unfiltered; stale snapshots carry that data, so they are filtered too.
            var snapshot = RunFilter.Apply(fetched, _config, ViewerLogin);
            _popup.FilterNote = RunFilter.Note(_config, ViewerLogin);
            _failuresInRow = snapshot.Failure is FailureKind.Offline or FailureKind.ServerError or FailureKind.Unexpected
                ? _failuresInRow + 1
                : 0;

            if (snapshot.Failure == FailureKind.None)
            {
                var signature = string.Join(",", snapshot.Runs.Select(r => $"{r.Id}:{r.State}"));
                if (signature != _runsSignature)
                {
                    _runsSignature = signature;
                    _lastChange = DateTimeOffset.Now;
                }

                Notify(snapshot);
                NotifyRunnerHealth(snapshot, fetched.Runs);
                SnapshotStore.Save(fetched); // unfiltered, so a wider filter after a restart still has runs to show
                StartPullRequests();
            }

            _last = snapshot;
            _popup.ShowSnapshot(snapshot);
            ShowOnTeamScreenAndFeed(snapshot);
            UpdateIcon();
        }
        catch (Exception ex)
        {
            Problems.Report("Refresh failed", ex);
            _failuresInRow++;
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

    /// <summary>The signed-in user's login for "Only my runs". Null in demo mode and until the first refresh.</summary>
    private string? ViewerLogin => _services?.Source.Login;

    private void Schedule()
    {
        if (_locked || _last is null)
        {
            return;
        }

        var next = PollPolicy.Next(_last, _config.RefreshSeconds, DateTimeOffset.Now - _lastChange, _failuresInRow,
            _services?.Api.MinPollInterval, DateTimeOffset.Now);
        _pollTimer.Interval = (int)Math.Clamp(next.TotalMilliseconds, 5000, int.MaxValue);
        _pollTimer.Start();
    }

    private async Task RefreshLocalAsync()
    {
        try
        {
            _local = await _source.FetchLocalAsync(CancellationToken.None);
            _popup.ShowLocal(_local);
            UpdateIcon();
        }
        catch (Exception ex)
        {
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
            if (_prSource is { Stopped: false }) _prTimer.Start();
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
            Problems.Report("Unexpected error", ex);
        }
    }, null);

    // ---------- notifications and icon ----------

    private void Notify(Snapshot snapshot)
    {
        var result = NotificationPolicy.Evaluate(_notified, snapshot, _config, DateTimeOffset.Now, WindowsQuietState.IsQuiet());
        _notified = result.Memory;
        if (NotificationPolicy.Message(result.Notifications, snapshot.Owner) is { } message)
        {
            Show(message, message.IsError ? ToolTipIcon.Error : ToolTipIcon.Info);
        }
    }

    /// <summary>A click on a toast or one of its buttons. Runs on the UI thread.</summary>
    private void OnToastActivated(ToastCommand command)
    {
        Log.Info($"Toast clicked: {command.Action}.");
        switch (command.Action)
        {
            case ToastAction.Open when command.Url is not null: Proc.Open(command.Url); break;
            case ToastAction.Open: OpenPopup(); break;
            case ToastAction.OpenLogs: _ = OpenLogsAsync(command); break;
            case ToastAction.Mute when command.Mute is not null: MuteWorkflow(command.Mute); break;
        }
    }

    /// <summary>Opens the failed job's logs. Reads the run's jobs once (one request, on click); else opens the run.</summary>
    private async Task OpenLogsAsync(ToastCommand command)
    {
        var run = _last?.Runs.FirstOrDefault(r => r.Id == command.RunId);
        JobsResult? jobs = null;
        if (run is not null && run.State == RunState.Failure)
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                jobs = await _source.FetchJobsAsync(run, timeout.Token);
            }
            catch (Exception ex)
            {
                Log.Warn($"Could not read the jobs for Open logs: {ex.Message}");
            }
        }

        var url = run is not null ? NotificationPolicy.LogsUrl(run, jobs) : command.Url;
        if (url is not null)
        {
            Proc.Open(url);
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
        Balloon("Workflow muted", saved
            ? $"{pattern} does not notify any more. Change this in Settings, Notifications."
            : $"{pattern} does not notify until RunnerTray closes. The settings could not be saved.", saved ? ToolTipIcon.Info : ToolTipIcon.Warning, null);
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
        _notificationsItem.DropDownItems.Add("Pause for 1 &hour", null, (_, _) => PauseNotifications(DateTimeOffset.Now.AddHours(1)));
        _notificationsItem.DropDownItems.Add("Pause until &tomorrow", null, (_, _) => PauseNotifications(NotificationPolicy.NextMorning(DateTimeOffset.Now, TimeZoneInfo.Local)));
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
            Balloon("RunnerTray", "The pause could not be saved. It ends when RunnerTray closes.", ToolTipIcon.Warning, null);
        }

        Log.Info(until is null ? "Notifications resumed." : $"Notifications paused until {until.Value.ToLocalTime():g}.");
        SyncNotificationsItem();
    }

    private void SyncNotificationsItem()
    {
        var paused = NotificationPolicy.PauseText(_config, DateTimeOffset.Now, TimeZoneInfo.Local);
        _notificationsItem.Text = paused is null ? "&Notifications" : $"&Notifications ({paused})";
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

        // A second balloon within its 8 seconds would hide the first and take its click page: combine them.
        if (_balloonShown is { } shown && DateTime.Now - shown.At < TimeSpan.FromMilliseconds(BalloonMilliseconds))
        {
            message = NotificationPolicy.Combine(shown.Message, message);
            icon = Worst(shown.Icon, icon);
        }

        _balloonShown = (message, icon, DateTime.Now);
        _balloonUrl = message.Url;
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

    private void UpdateIcon()
    {
        var s = _last;
        TrayState state;
        string tip;
        if (s is null)
        {
            state = TrayState.Unknown;
            tip = "loading…";
        }
        else if (s.Failure == FailureKind.SignInRequired)
        {
            state = TrayState.Error;
            tip = "sign in needed";
        }
        else if (s.Failure is FailureKind.Offline)
        {
            state = TrayState.Unknown;
            tip = "offline";
        }
        else if (s.Failure != FailureKind.None)
        {
            state = TrayState.Error;
            tip = s.Failure == FailureKind.RateLimited ? "paused (rate limit)" : "GitHub problem";
        }
        else
        {
            var failing = RunLogic.Failing(s.Runs).Count;
            var running = s.Runs.Count(r => r.State == RunState.Running) + _local.Count(j => j.Busy);
            state = failing > 0 ? TrayState.Failing : running > 0 ? TrayState.Busy : TrayState.Idle;
            tip = failing > 0 ? $"{failing} failing" : running > 0 ? $"{running} running" : "all passing";
            if (_local.Count > 0)
            {
                tip += $" · this PC {_local.Count(j => j.Busy)}/{_local.Count} busy";
            }
        }

        _icon.Icon = Icons.Get(state);
        var text = $"RunnerTray: {tip}";
        _icon.Text = text.Length > 63 ? text[..63] : text; // NotifyIcon limit
    }

    // ---------- runner health ----------

    private RunnerHealthMemory _health = RunnerHealthMemory.Empty;

    /// <summary>Alerts for runners offline too long, runs waiting too long and stopped containers on this PC.</summary>
    /// <param name="snapshot">The refresh, after the scope filters.</param>
    /// <param name="allRuns">Every run read, unfiltered: a stopped container's job can be in any of them.</param>
    private void NotifyRunnerHealth(Snapshot snapshot, IReadOnlyList<RunInfo> allRuns)
    {
        _popup.RunnerWaitingMinutes = _config.AlertJobWaiting ? _config.JobWaitingMinutes : 0;

        // Null: the containers on this PC are unknown now (not set up, or Docker not reachable), so none "stopped".
        var now = DateTimeOffset.Now;
        var local = _options.Demo || (_config.DockerJobLabel.Length > 0 && _services?.Docker.Available != false) ? _local : null;
        var result = RunnerHealth.Evaluate(_health, snapshot, local, _config, now, WindowsQuietState.IsQuiet());
        var (memory, stopped) = RunnerHealth.TakeStopped(result.Memory, now);
        _health = memory;
        if (!result.Silent && (result.Alerts.Count > 0 || stopped.Count > 0))
        {
            _ = ShowRunnerAlertsAsync(result.Alerts, stopped, allRuns, snapshot);
        }
    }

    /// <summary>
    /// Shows the alerts in one balloon. For a run that waits for a runner, its jobs are read first to name the
    /// labels it waits for. A stopped container is told only when its job did not finish on GitHub. Each is at
    /// most one jobs request per incident, through ApiClient with ETags.
    /// </summary>
    private async Task ShowRunnerAlertsAsync(
        IReadOnlyList<RunnerAlert> alerts, IReadOnlyList<StoppedContainer> stopped, IReadOnlyList<RunInfo> allRuns, Snapshot snapshot)
    {
        try
        {
            alerts = alerts.Concat(await RunnerHealth.ResolveStoppedAsync(
                stopped, allRuns, run => _source.FetchJobsAsync(run, CancellationToken.None), DateTimeOffset.Now)).ToList();
            var withLabels = new List<RunnerAlert>(alerts.Count);
            var reads = 0;
            foreach (var alert in alerts)
            {
                if (alert.Kind == RunnerAlertKind.JobWaiting && alert.Run is { } run && reads++ < RunnerHealth.MaxLines)
                {
                    var jobs = await _source.FetchJobsAsync(run, CancellationToken.None);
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
                Balloon(message.Title, message.Text, message.Warning ? ToolTipIcon.Warning : ToolTipIcon.Info, message.Url);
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
    private PullRequestSource? _prSource; // made after the first refresh, when the login is known; one per account
    private PullRequestMemory _prMemory = PullRequestMemory.Empty;
    private bool _prFetching;

    /// <summary>Wires My pull requests: the panel section, its open or closed state and its own timer.</summary>
    private void SetUpPullRequests()
    {
        _popup.PullRequestsCollapsed = _config.PullRequestsCollapsed;
        _popup.PullRequestsCollapsedChanged += (_, collapsed) =>
        {
            _config.PullRequestsCollapsed = collapsed;
            TrySaveConfig(); // remembered; demo mode saves nothing
        };
        _prTimer.Tick += async (_, _) => await RefreshPullRequestsAsync();
        if (_options.Demo && _config.ShowPullRequests)
        {
            _popup.ShowPullRequests(((DemoSource)_source).PullRequests());
        }
    }

    /// <summary>
    /// After a good refresh: starts reading pull requests once the login is known. The source reads at most every
    /// two minutes, so a run refresh never reads pull requests more often.
    /// </summary>
    private void StartPullRequests()
    {
        if (_services is null || !_config.ShowPullRequests || _prSource is not null || _locked)
        {
            return;
        }

        _prSource = new PullRequestSource(_services.Api, ViewerLogin ?? "");
        _prTimer.Start();
        _ = RefreshPullRequestsAsync();
    }

    /// <summary>Reads pull requests (bounded by the source), updates the panel and notifies about changes.</summary>
    private async Task RefreshPullRequestsAsync()
    {
        if (_prSource is not { } source || _prFetching || _locked || !source.Due)
        {
            return;
        }

        if (_services?.Api.PausedUntil is { } paused && paused > DateTimeOffset.UtcNow)
        {
            return; // GitHub asked to wait: the run refresh shows why
        }

        _prFetching = true;
        try
        {
            var result = await source.FetchAsync(CancellationToken.None);
            if (!ReferenceEquals(source, _prSource))
            {
                return; // signed out or turned off while reading
            }

            if (result.PermissionProblem is { } problem)
            {
                _popup.PullRequestHint = problem; // once; polling stops until the settings change
                _prTimer.Stop();
            }

            if (result.Error is null && result.Requests > 0)
            {
                var (memory, events) = PullRequestNotifications.Evaluate(
                    _prMemory, result.PullRequests, _config, DateTimeOffset.Now, WindowsQuietState.IsQuiet());
                _prMemory = memory;
                if (PullRequestNotifications.Message(events) is { } message)
                {
                    Show(message, message.IsError ? ToolTipIcon.Error : ToolTipIcon.Info);
                }
            }

            _popup.ShowPullRequests(result);
        }
        catch (Exception ex)
        {
            // Pull requests must never break the run refresh.
            Log.Error("Reading pull requests failed", ex);
        }
        finally
        {
            _prFetching = false;
        }
    }

    /// <summary>
    /// Settings changed: hides or shows the section, and starts over after a missing permission stopped polling.
    /// The SHA cache is kept otherwise, so a theme change costs no requests.
    /// </summary>
    private void ApplyPullRequestConfig()
    {
        _popup.PullRequestsCollapsed = _config.PullRequestsCollapsed;
        if (_options.Demo)
        {
            _popup.ShowPullRequests(_config.ShowPullRequests ? ((DemoSource)_source).PullRequests() : null);
            return;
        }

        if (!_config.ShowPullRequests || _prSource?.Stopped == true)
        {
            StopPullRequests(forget: !_config.ShowPullRequests);
        }

        StartPullRequests();
    }

    /// <summary>Stops reading pull requests and hides the section. <paramref name="forget"/>: notifications start over too.</summary>
    private void StopPullRequests(bool forget)
    {
        _prTimer.Stop();
        _prSource = null;
        _popup.PullRequestHint = null;
        _popup.ShowPullRequests(null);
        if (forget) _prMemory = PullRequestMemory.Empty;
    }

    // ---------- sign-in ----------

    private void SignIn(bool demo = false)
    {
        if (_services is null && !demo)
        {
            MessageBox.Show("Sign-in is not available in demo mode.", "RunnerTray", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        _popup.Hide();
        if (ShowSignInDialog(null, demo))
        {
            Balloon("RunnerTray", "Signed in to GitHub.", ToolTipIcon.Info, null);
        }
    }

    /// <summary>Shows "Sign in with GitHub" and saves the tokens. True when the user signed in. Demo mode never signs in.</summary>
    private bool ShowSignInDialog(IWin32Window? owner, bool demo)
    {
        using var form = demo || _services is null
            ? new SignInForm(
                _ => Task.FromResult(new DeviceCode("demo", "ABCD-1234", "https://github.com/login/device", TimeSpan.FromMinutes(15), TimeSpan.FromSeconds(5))),
                (_, ct) => Task.Delay(Timeout.Infinite, ct).ContinueWith<TokenSet>(_ => throw new OperationCanceledException(), TaskScheduler.Default))
            : new SignInForm(_services.Flow.StartAsync, _services.Flow.WaitForTokenAsync);

        if (form.ShowDialog(owner) == DialogResult.OK && form.Result is { } tokens && _services is not null)
        {
            _services.SignedIn.Save(tokens); // raises Changed → OnSignInChanged
            return true;
        }

        return false;
    }

    private void SignOut()
    {
        if (_services is null)
        {
            return;
        }

        var answer = MessageBox.Show(
            "Sign out of GitHub in RunnerTray?\n\nTo remove RunnerTray's access completely, also revoke it on GitHub (Settings > Applications). Open that page now?",
            "Sign out - RunnerTray", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        if (answer == DialogResult.Cancel)
        {
            return;
        }

        _services.SignedIn.SignOut();
        if (answer == DialogResult.Yes)
        {
            Proc.Open("https://github.com/settings/apps/authorizations");
        }
    }

    private void OnSignInChanged()
    {
        if (_services is null)
        {
            return;
        }

        _services.Api.ClearCache();
        _services.Source.ResetIdentity();
        SnapshotStore.Delete();
        _notified = NotificationMemory.Empty;
        _health = RunnerHealthMemory.Empty;
        StopPullRequests(forget: true); // another account: started again after the next refresh
        UpdateSignInItem();
        RefreshNow();
    }

    private void UpdateSignInItem()
    {
        var signedIn = _services?.SignedIn.IsSignedIn == true || _options.TestUi == "menu"; // UI test checks the Sign out text
        _signInItem.Text = signedIn ? "Sign ou&t" : "&Sign in with GitHub…";
        _signInItem.Enabled = _services is not null;
    }

    // ---------- settings ----------

    private void OpenSettings()
    {
        _popup.Hide();
        var account = _services is null
            ? "Demo mode: no account."
            : _services.Tokens.Kind switch
            {
                TokenKind.SignedIn => $"Signed in with GitHub{(_last is { Stale: false } ? $", watching {_last.Owner}" : "")}.",
                TokenKind.Environment => "Using the GITHUB_TOKEN environment variable.",
                TokenKind.GitHubCli => "Using the GitHub CLI sign-in (gh). You can also sign in with GitHub from the menu.",
                _ => "Not signed in. Use Sign in with GitHub from the menu.",
            };
        var startup = CurrentStartup;
        var mutedAtOpen = _config.MutedWorkflows.ToList(); // "Mute workflow" on a toast can add to it while Settings is open
        using var form = new SettingsForm(_config, account, startup, _updater.Installed, ViewerLogin);
        if (form.ShowDialog() != DialogResult.OK)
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

        try
        {
            _ignoreConfigUntil = DateTime.Now.AddSeconds(2);
            updated.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show($"The settings could not be saved: {ex.Message}", "RunnerTray", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        ApplyConfig(updated);
    }

    private void ApplyConfig(AppConfig config)
    {
        var channelChanged = config.UpdateChannel != _config.UpdateChannel;
        _config = config;
        ApplyStartupPolicy(); // a reload reads the policies again
        _popup.ConfigError = config.LoadError;
        _popup.HidePassingRuns = config.HidePassingRuns;
        ApplyAppearance();
        ApplyHotkey();
        _services?.Source.UpdateConfig(config);
        _services?.Api.ClearCache();
        _notified = NotificationMemory.Empty;
        ApplyPullRequestConfig();
        ApplyFeed();
        _teamScreen?.MoveTo(config.TeamScreenMonitor);

        // _health is kept: RunnerHealth starts over by itself when the owner, Docker label or a runner alert
        // setting changes (RunnerHealthMemory.Scope), so a theme or shortcut change does not lose offline runners.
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
            problem = $"RunnerTray does not understand the shortcut \"{text}\". Choose another one in Settings.";
        }
        else if (!_hotkey.Register(hotkey))
        {
            problem = $"{hotkey} is already used by another app. Choose another shortcut in Settings.";
        }
        else
        {
            _hotkeyProblemShown = null;
            return;
        }

        Log.Warn(problem);
        if (_hotkeyProblemShown != text)
        {
            _hotkeyProblemShown = text;
            Balloon("Shortcut not available", problem, ToolTipIcon.Warning, null);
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
        using var form = new DiagnosticsForm(DiagnosticsReport);
        form.ShowDialog();
    }

    private string DiagnosticsReport()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"RunnerTray {AppVersion.Text} ({(_updater.Installed ? "installed" : "portable")}{(_options.Demo ? ", demo" : "")})");
        sb.AppendLine($"Windows {Environment.OSVersion.Version}, .NET {Environment.Version}, text scale {Theme.TextScale:P0}, high contrast {Theme.HighContrast}");
        sb.AppendLine();
        if (_services is { } s)
        {
            sb.AppendLine($"Token source:        {s.Tokens.Kind}");
            sb.AppendLine($"Rate limit left:     {s.Api.RateRemaining?.ToString() ?? "?"} of {s.Api.RateLimit?.ToString() ?? "?"}{(s.Api.RateReset is { } r ? $" (resets {r.ToLocalTime():HH:mm})" : "")}");
            sb.AppendLine($"Requests:            {s.Api.RequestCount} ({s.Api.NotModifiedCount} answered from cache with 304)");
            sb.AppendLine($"Last success:        {s.Api.LastSuccess?.ToLocalTime().ToString("T") ?? "never"}");
            sb.AppendLine($"Paused until:        {s.Api.PausedUntil?.ToLocalTime().ToString("T") ?? "-"}");
            sb.AppendLine($"Repositories:        {s.Source.WatchedRepos.Count} watched");
            sb.AppendLine($"Access:              {s.Source.Access.Describe()}");
            sb.AppendLine($"Docker:              {(string.IsNullOrEmpty(_config.DockerJobLabel) ? "off" : s.Docker.Available ? "available" : "not available")}");
        }

        sb.AppendLine($"Next refresh in:     {(_pollTimer.Enabled ? $"{_pollTimer.Interval / 1000} s" : _locked ? "paused (screen locked)" : "-")}");
        sb.AppendLine($"Last result:         {_last?.Failure.ToString() ?? "-"}{(_last?.Error is { } e ? $": {e}" : "")}");
        sb.AppendLine($"Start with Windows:  {CurrentStartup}{(_options.Demo ? "" : $" ({StartupEntry.CurrentUser.Command ?? "no entry"})")}");
        sb.AppendLine($"CCTray feed:         {(_feed is { Running: true } f ? FeedRoutes.Url(f.Port) : _config.ShareCcTrayFeed ? $"not listening on port {_config.FeedPort}" : "off")}");
        sb.AppendLine($"Settings file:       {AppConfig.FilePath}{(_config.LoadError is null ? "" : " (has an error)")}");
        sb.AppendLine($"Preset file:         {PresetConfig.DefaultPath}{(!_options.Demo && File.Exists(PresetConfig.DefaultPath) ? "" : " (none)")}");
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
        _teamScreen.ShowSnapshot(_last);
        _teamScreen.Show();
        _teamScreen.Activate();
    }

    /// <summary>A new refresh for the team screen and the feed. Both use this snapshot; neither makes requests.</summary>
    private void ShowOnTeamScreenAndFeed(Snapshot snapshot)
    {
        _teamScreen?.ShowSnapshot(snapshot);
        _feed?.Publish(snapshot);
    }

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

        if (_last is not null) _feed.Publish(_last);
        if (_feed.Running && _feed.Port == _config.FeedPort)
        {
            return;
        }

        if (_feed.Start(_config.FeedPort) is { } problem)
        {
            if (_feedProblemShown != problem)
            {
                _feedProblemShown = problem;
                Balloon("CCTray feed not available", problem, ToolTipIcon.Warning, null);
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
        if (!found)
        {
            return;
        }

        Balloon("RunnerTray update", $"Version {_updater.PendingVersion} is ready. Choose it in the RunnerTray menu.", ToolTipIcon.Info, null);
    }

    /// <summary>Shows the update menu item only while an update is waiting.</summary>
    private void SyncUpdateItem()
    {
        _updateItem.Visible = _updater.PendingVersion is not null;
        _updateItem.Text = _updater.ReadyToRestart
            ? $"Restart to update to {_updater.PendingVersion}"
            : $"Update to {_updater.PendingVersion}…";
    }

    /// <summary>On the first start of a new version, one balloon that opens its release page. Never on a first install.</summary>
    private async Task ShowWhatsNewAsync()
    {
        // Earlier versions kept no version record; saved data means this is an update, not a first install.
        var version = WhatsNewNotice.Check(AppVersion.Text, ranBefore: File.Exists(SnapshotStore.DefaultPath));
        if (version is null)
        {
            return;
        }

        await Task.Delay(TimeSpan.FromSeconds(5)); // the tray is often still starting after an update restart
        Balloon("RunnerTray", $"Updated to {version}. See what's new.", ToolTipIcon.Info, Releases.PageUrl(version));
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
            var startup = CurrentStartup == StartupState.On ? " It starts when you sign in to Windows." : "";
            Balloon("RunnerTray is running", $"Click the icon in the taskbar corner to see your runs.{startup} Right-click it for settings.", ToolTipIcon.Info, null);
        }
    }

    /// <summary>Sign in, choose what to watch, Start with Windows. Done saves and opens the panel; Skip keeps the defaults.</summary>
    private void ShowWelcome()
    {
        _popup.Hide();
        var startup = CurrentStartup == StartupState.On;
        var options = new WelcomeOptions(DetectSignInAsync, owner => ShowSignInDialog(owner, demo: _services is null), LoadOwnersAsync, startup, _config.Owner);
        using var form = new WelcomeForm(options);
        if (form.ShowDialog() != DialogResult.OK)
        {
            return;
        }

        if (form.StartWithWindows != startup)
        {
            SetStartup(form.StartWithWindows);
        }

        var updated = _config.Clone();
        updated.Owner = form.ChosenOwner;
        updated.Repos = form.Repos.ToList();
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
                MessageBox.Show($"The settings could not be saved: {ex.Message}", "RunnerTray", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        ApplyConfig(updated);
        OpenPopup();
    }

    private async Task<TokenKind> DetectSignInAsync(CancellationToken ct)
    {
        if (_services is null)
        {
            await Task.Delay(300, ct);
            return TokenKind.GitHubCli; // demo: shows both sign-in choices
        }

        await _services.Tokens.GetTokenAsync(ct);
        return _services.Tokens.Kind;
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

        return await OwnerChoices.LoadAsync(_services.Api, ct);
    }

    // ---------- menu ----------

    private ContextMenuStrip BuildMenu()
    {
        // Check marks are drawn in the check margin: without it, Start with Windows looks the same on and off.
        var menu = new ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = true, ShowItemToolTips = true };
        menu.Items.Add("&Open", null, (_, _) => OpenPopup());
        menu.Items.Add("&Refresh now", null, (_, _) => RefreshNow());
        menu.Items.Add(new ToolStripSeparator());
        _signInItem.Click += (_, _) =>
        {
            if (_services?.SignedIn.IsSignedIn == true) SignOut();
            else SignIn();
        };
        UpdateSignInItem();
        menu.Items.Add(_signInItem);
        menu.Items.Add("Open in &GitHub", null, (_, _) =>
        {
            if (_last is { } s && s.Owner.Length > 0)
            {
                Proc.Open(s.OwnerIsOrg ? $"https://github.com/organizations/{s.Owner}/settings/actions/runners" : $"https://github.com/{s.Owner}");
            }
        });
        menu.Items.Add("S&ettings…", null, (_, _) => OpenSettings());
        menu.Items.Add("&Diagnostics…", null, (_, _) => OpenDiagnostics());
        menu.Items.Add(new ToolStripMenuItem("Te&am screen", null, (_, _) => OpenTeamScreen())
        {
            ToolTipText = "A big view of the builds for a team monitor. F11 full screen, Esc leave full screen, Alt+F4 close.",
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
        _updateItem.Click += async (_, _) => await _updater.ApplyAndRestartAsync();
        menu.Items.Add(_updateItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Uninstall.Installed ? "&Uninstall RunnerTray…" : "Re&move RunnerTray…", null, (_, _) =>
        {
            _popup.Hide();
            if (_options.Demo)
            {
                MessageBox.Show("Uninstalling is not available in demo mode.", "RunnerTray", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            Uninstall.Run();
        });
        menu.Items.Add("E&xit", null, (_, _) => ExitThread());
        return menu;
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
            Balloon("RunnerTray", "Start with Windows could not be changed. Details were saved in the log.", ToolTipIcon.Warning, null);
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
            StartupState.On => "RunnerTray starts when you sign in to Windows. Select to turn it off.",
            StartupState.DisabledInWindows => "Turned off in Task Manager's Startup tab. Select to turn it back on.",
            _ => "RunnerTray does not start with Windows. Select to turn it on.",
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

    /// <summary>Default settings with a few rules per workflow for the demo runs, so screenshots and UI tests show them.</summary>
    private static AppConfig DemoConfig(PolicySettings policy)
    {
        var config = new AppConfig
        {
            WorkflowRules = new List<WorkflowRule>
            {
                new("atlas-mobile/Android release", WorkflowNotify.All),
                new("payments-api", WorkflowNotify.Failures),
                new("*/Link check", WorkflowNotify.Off),
            },
        };
        config.ApplyPolicy(policy);
        return config;
    }

    /// <summary>The menu text says the state in words too; the check mark alone is easy to miss.</summary>
    private static string StartupText(StartupState state) => state switch
    {
        StartupState.On => "Start with &Windows: on",
        StartupState.DisabledInWindows => "Start with &Windows: off in Task Manager",
        _ => "Start with &Windows: off",
    };

    /// <summary>Confirms a change the user made, in words, as a notification.</summary>
    private void ConfirmStartup()
    {
        var state = CurrentStartup;
        if (state == StartupState.On)
        {
            Balloon("Start with Windows is on", "RunnerTray starts when you sign in to Windows. Turn it off in the tray menu or in Settings.", ToolTipIcon.Info, null);
        }
        else
        {
            Balloon("Start with Windows is off", "RunnerTray does not start when you sign in. Turn it on in the tray menu or in Settings.", ToolTipIcon.Info, null);
        }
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

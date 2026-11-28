namespace RunnerTray;

/// <summary>
/// Settings window. Standard controls with system colours: keyboard, Narrator and high contrast work as in
/// any Windows dialog. Every field has a visible label that is also its accessible name. Four tabs keep the
/// window short enough for a 768-pixel-high screen; Save and Cancel stay below every tab.
/// </summary>
internal sealed class SettingsForm : Form
{
    private const string HotkeyOff = "Off";
    private const string QuietNote = "RunnerTray stays quiet while a full-screen app or presentation runs. Windows Do Not Disturb also applies.";

    private readonly AppConfig _config;
    private readonly Func<AccountConfig, string> _accountState;
    private readonly Func<AccountConfig, string?> _viewerLogin;
    private readonly List<AccountConfig> _accountList;
    private readonly AccountList _accounts = new() { IntegralHeight = false };
    private readonly Label _accountNote = new() { AutoSize = true, UseMnemonic = false };
    private readonly Button _addAccount = new() { Text = "&Add…", AutoSize = true };
    private readonly Button _editAccount = new() { Text = "&Edit…", AutoSize = true };
    private readonly Button _removeAccount = new() { Text = "Re&move", AutoSize = true };
    private readonly Button _moveUp = new() { Text = "Move &up", AutoSize = true };
    private readonly Button _moveDown = new() { Text = "Move do&wn", AutoSize = true };
    private readonly NumericUpDown _lookback = new() { Minimum = 1, Maximum = 90 };
    private readonly NumericUpDown _runCount = new() { Minimum = 5, Maximum = 50 };
    private readonly CheckBox _hidePassing = new() { Text = "&Hide passing runs", AutoSize = true };
    private readonly CheckBox _showPullRequests = new() { Text = "Show my pull re&quests", AutoSize = true };
    private readonly CheckBox _notifyPullRequests = new() { Text = "Noti&fy about them", AutoSize = true };
    private readonly NumericUpDown _refresh = new() { Minimum = 30, Maximum = 900, Increment = 30 };
    private readonly CheckBox _runners = new() { Text = "Show the organi&zation's self-hosted runners", AutoSize = true };
    private readonly TextBox _runnerFilter = new();
    private readonly TextBox _dockerLabel = new();
    private readonly TextBox _dockerDir = new();
    private readonly CheckBox _alertOffline = new() { Text = "Alert when a runner is &offline for more than", AutoSize = true };
    private readonly NumericUpDown _offlineMinutes = new() { Minimum = 1, Maximum = AppConfig.MaxAlertMinutes };
    private readonly CheckBox _alertWaiting = new() { Text = "Alert when a job &waits for a runner more than", AutoSize = true };
    private readonly NumericUpDown _waitingMinutes = new() { Minimum = 1, Maximum = AppConfig.MaxAlertMinutes };
    private readonly CheckBox _alertContainer = new() { Text = "Alert when a runner container on this PC &stops", AutoSize = true };
    private readonly CheckBox _notifyFail = new() { Text = "Notif&y when a run fails", AutoSize = true };
    private readonly CheckBox _notifyPass = new() { Text = "Notify when a run &passes", AutoSize = true };
    private readonly CheckBox _notifyStart = new() { Text = "Notify when a run s&tarts", AutoSize = true };
    private readonly CheckBox _notifyFixed = new() { Text = "Notify when a failing workflow is fi&xed", AutoSize = true };
    private readonly CheckBox _notifyStill = new() { Text = "Notify when a workflow fails &again", AutoSize = true };
    private readonly TextBox _muted = new();
    private readonly TextBox _mutedActors = new();
    private readonly CheckBox _muteBots = new() { Text = "Mute &bots", AutoSize = true };
    private readonly CheckBox _sound = new() { Text = "Play a &sound", AutoSize = true };

    // Run events that notify, in the order of NotificationPolicy.EventGroups.
    private readonly CheckBox[] _events =
    {
        new() { Text = "P&ush", AutoSize = true },
        new() { Text = "Pu&ll request", AutoSize = true },
        new() { Text = "Sc&hedule", AutoSize = true },
        new() { Text = "Ma&nual", AutoSize = true },
        new() { Text = "Othe&r", AutoSize = true },
    };
    private readonly ComboBox _hotkey = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ComboBox _theme = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ComboBox _groupRuns = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly CheckBox _compactRows = new() { Text = "&Compact rows (one line per run)", AutoSize = true };
    private static readonly string[] ThemeValues = { ThemeModes.System, ThemeModes.Light, ThemeModes.Dark };
    private static readonly string[] GroupValues = { RunGroupings.None, RunGroupings.Repository, RunGroupings.Status };
    private readonly CheckBox _startup = new() { Text = "Start with &Windows", AutoSize = true };
    private readonly CheckBox _autoUpdate = new() { Text = "Install &updates automatically", AutoSize = true };
    private readonly ComboBox _channel = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly CheckBox _exportDocker = new() { Text = "Include &Docker settings when exporting", AutoSize = true };
    private readonly ComboBox _teamMonitor = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly List<string> _teamMonitorValues = new();
    private readonly CheckBox _shareFeed = new() { Text = "Share status as a CCTray &feed on this PC", AutoSize = true };
    private readonly NumericUpDown _feedPort = new() { Minimum = AppConfig.MinFeedPort, Maximum = AppConfig.MaxFeedPort, Width = 80 };
    private readonly LinkLabel _feedUrl = new() { AutoSize = true, Margin = new Padding(8, 6, 0, 0) };
    private AppConfig? _imported;
    private List<WorkflowRule> _rules;
    private readonly Label _rulesSummary = new() { AutoSize = true, ForeColor = SystemColors.GrayText, Anchor = AnchorStyles.Left, Margin = new Padding(8, 7, 0, 4) };

    /// <param name="config">The settings now.</param>
    /// <param name="accountState">The sign-in of an account in words, for example "Signed in as octo-dev."</param>
    /// <param name="startup">Start with Windows now.</param>
    /// <param name="updatesAvailable">True for an installed copy, which can update itself.</param>
    /// <param name="viewerLogin">The signed-in user of an account, for Only my runs. Null: not known.</param>
    public SettingsForm(
        AppConfig config, Func<AccountConfig, string> accountState, StartupState startup, bool updatesAvailable, Func<AccountConfig, string?>? viewerLogin = null)
    {
        _config = config.Clone();
        _config.Normalize();
        _accountState = accountState;
        _viewerLogin = viewerLogin ?? (_ => null);
        _accountList = _config.Accounts.Select(a => a.Clone()).ToList();
        _rules = _config.WorkflowRules.Select(r => new WorkflowRule(r.Pattern, r.Notify)).ToList();
        var policy = _config.Policy;

        Text = "Settings - RunnerTray";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Font = new Font("Segoe UI", 9.5f * Theme.TextScale);
        Padding = new Padding(16);
        Icon = AppIcon.Value;

        // Ctrl+Tab and Ctrl+Page Down move between the tabs, as in any Windows dialog.
        var tabs = new FittingTabControl { AutoSize = true, Dock = DockStyle.Fill };
        var bold = new Font(Font, FontStyle.Bold);

        TableLayoutPanel Page(string title)
        {
            var page = new TabPage(title) { Padding = new Padding(12, 4, 12, 12), UseVisualStyleBackColor = true };
            var grid = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Dock = DockStyle.Top };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Theme.Scaled(300)));
            page.Controls.Add(grid);
            tabs.TabPages.Add(page);
            return grid;
        }

        void Heading(TableLayoutPanel grid, string text)
        {
            var l = new Label { Text = text, AutoSize = true, Font = bold, Margin = new Padding(0, 10, 0, 4), AccessibleRole = AccessibleRole.StaticText };
            grid.Controls.Add(l);
            grid.SetColumnSpan(l, 2);
        }

        static void Row(TableLayoutPanel grid, string label, Control field, string? hint = null)
        {
            var l = new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 12, 6) };
            field.AccessibleName = label.Replace("&", "", StringComparison.Ordinal).TrimEnd(':');
            field.Dock = DockStyle.Fill;
            if (hint is not null) field.AccessibleDescription = hint;
            grid.Controls.Add(l);
            grid.Controls.Add(field);
            if (hint is not null)
            {
                grid.Controls.Add(new Label());
                grid.Controls.Add(new Label { Text = hint, AutoSize = true, ForeColor = SystemColors.GrayText, MaximumSize = new Size(Theme.Scaled(300), 0), Margin = new Padding(3, 0, 0, 6) });
            }
        }

        static void Check(TableLayoutPanel grid, CheckBox box)
        {
            box.Margin = new Padding(0, 4, 0, 4);
            grid.Controls.Add(box);
            grid.SetColumnSpan(box, 2);
        }

        // A grey note under a check box, also read by screen readers as the box's description.
        static void Note(TableLayoutPanel grid, CheckBox box, string text)
        {
            box.AccessibleDescription = text;
            var note = new Label { Text = text, AutoSize = true, ForeColor = SystemColors.GrayText, MaximumSize = new Size(Theme.Scaled(460), 0), Margin = new Padding(20, 0, 0, 6) };
            grid.Controls.Add(note);
            grid.SetColumnSpan(note, 2);
        }

        // A check box that the organization sets: turned off, with the note on the same line, so the window
        // stays within 700 pixels.
        static void Enforced(TableLayoutPanel grid, CheckBox box)
        {
            box.Enabled = false;
            box.AccessibleDescription = PolicySettings.Note;
            var index = grid.Controls.GetChildIndex(box);
            var line = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = box.Margin };
            grid.Controls.Remove(box);
            box.Margin = new Padding(0, 0, 8, 0);
            line.Controls.Add(box);
            line.Controls.Add(new Label { Text = PolicySettings.Note, AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(0, 1, 0, 0) });
            grid.Controls.Add(line);
            grid.Controls.SetChildIndex(line, index);
            grid.SetColumnSpan(line, 2);
        }

        // Accounts: a list with its buttons. The owner, repositories and filters of an account are in Edit.
        var watch = Page("Watch");
        Heading(watch, "Accounts");
        _accounts.AccessibleName = "Accounts";
        _accounts.AccessibleDescription = $"Up to {AppConfig.MaxAccounts} accounts, on github.com or a GitHub Enterprise Server. Each has its own section in the panel. Enter edits the selected account.";
        _accounts.Height = Theme.Scaled(96);
        _accounts.Dock = DockStyle.Fill;
        _accounts.Margin = new Padding(0, 0, 0, 4);
        watch.Controls.Add(_accounts);
        watch.SetColumnSpan(_accounts, 2);
        var accountButtons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        accountButtons.Controls.AddRange(new Control[] { _addAccount, _editAccount, _removeAccount, _moveUp, _moveDown });
        watch.Controls.Add(accountButtons);
        watch.SetColumnSpan(accountButtons, 2);
        _accountNote.MaximumSize = new Size(Theme.Scaled(460), 0);
        _accountNote.ForeColor = SystemColors.GrayText;
        _accountNote.Margin = new Padding(0, 2, 0, 6);
        _accountNote.AccessibleRole = AccessibleRole.StaticText;
        watch.Controls.Add(_accountNote);
        watch.SetColumnSpan(_accountNote, 2);
        _addAccount.AccessibleDescription = "Adds an account on github.com or on a GitHub Enterprise Server.";
        // The account dialog opens after the click returns, so screen readers and UI Automation get the click done first.
        _addAccount.Click += (_, _) => BeginInvoke(AddAccount);
        _editAccount.Click += (_, _) => BeginInvoke(EditAccount);
        _removeAccount.Click += (_, _) => RemoveAccount();
        _moveUp.Click += (_, _) => MoveAccount(-1);
        _moveDown.Click += (_, _) => MoveAccount(1);
        _accounts.SelectedIndexChanged += (_, _) => SyncAccountButtons();
        _accounts.DoubleClick += (_, _) => EditAccount();
        _accounts.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                EditAccount();
                e.Handled = e.SuppressKeyPress = true;
            }
        };

        Heading(watch, "Runs");
        Row(watch, "&Look back (days):", _lookback);
        Row(watch, "Runs &shown:", _runCount);
        Check(watch, _hidePassing);

        // My pull requests: both switches on one line, so the Watch tab stays short (the window fits 700 pixels).
        var mine = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        _showPullRequests.Margin = new Padding(0, 4, 8, 4);
        _notifyPullRequests.Margin = new Padding(0, 4, 0, 4);
        _showPullRequests.AccessibleDescription = "Your open pull requests with their checks, and the ones that wait for your review, below Recent runs of each account.";
        _notifyPullRequests.AccessibleName = "Notify about my pull requests";
        _notifyPullRequests.AccessibleDescription = "When checks fail or turn green, and when someone asks for your review. Needs: show my pull requests.";
        _showPullRequests.CheckedChanged += (_, _) => _notifyPullRequests.Enabled = _showPullRequests.Checked;
        mine.Controls.AddRange(new Control[] { _showPullRequests, _notifyPullRequests });
        watch.Controls.Add(mine);
        watch.SetColumnSpan(mine, 2);
        Row(watch, "Refresh when &idle (seconds):", _refresh, "Running jobs always refresh every 15 seconds.");

        var runners = Page("Runners");
        Check(runners, _runners);
        Row(runners, "Runner name &contains:", _runnerFilter, "Show only runners whose name has this text. Empty: all.");
        Row(runners, "&Docker label on this PC:", _dockerLabel, "For example ci-job=build-box. Empty: off.");
        Row(runners, "Runner work &folder:", _dockerDir, "Work folder inside those containers. Used with the Docker label.");

        // Runner health alerts: a check box and its limit in minutes on one line.
        Heading(runners, "Runner health alerts");
        void AlertRow(CheckBox box, NumericUpDown? minutes, string minutesName)
        {
            var line = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 2, 0, 2) };
            box.Margin = new Padding(0, 4, 4, 4);
            line.Controls.Add(box);
            if (minutes is not null)
            {
                minutes.AccessibleName = minutesName;
                minutes.Width = Theme.Scaled(64);
                minutes.Margin = new Padding(0, 1, 4, 1);
                line.Controls.Add(minutes);
                line.Controls.Add(new Label { Text = "minutes", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 5, 0, 4) });
                box.CheckedChanged += (_, _) => minutes.Enabled = box.Checked && box.Enabled;
            }

            runners.Controls.Add(line);
            runners.SetColumnSpan(line, 2);
        }

        AlertRow(_alertOffline, _offlineMinutes, "Minutes offline before an alert");
        AlertRow(_alertWaiting, _waitingMinutes, "Minutes waiting before an alert");
        AlertRow(_alertContainer, null, "");
        _alertContainer.AccessibleDescription = "Needs the Docker label. Only when the job did not finish on GitHub; ephemeral runners that exit after each job stay quiet.";
        void SyncRunnerFields()
        {
            _runnerFilter.Enabled = _runners.Checked;
            _dockerDir.Enabled = _dockerLabel.Text.Trim().Length > 0;
            _alertOffline.Enabled = _runners.Checked;
            _offlineMinutes.Enabled = _runners.Checked && _alertOffline.Checked;
            _alertContainer.Enabled = _dockerDir.Enabled;
        }

        _runners.CheckedChanged += (_, _) => SyncRunnerFields();
        _dockerLabel.TextChanged += (_, _) => SyncRunnerFields();
        Shown += (_, _) => SyncRunnerFields();

        var notifications = Page("Notifications");
        // In the order a run goes through: starts, fails, fails again, is fixed, passes.
        Check(notifications, _notifyStart);
        Check(notifications, _notifyFail);
        Check(notifications, _notifyStill);
        Check(notifications, _notifyFixed);
        Check(notifications, _notifyPass);
        _notifyStill.AccessibleDescription = "Needs: notify when a run fails.";
        _notifyFail.CheckedChanged += (_, _) => _notifyStill.Enabled = _notifyFail.Checked;
        var events = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0, 2, 0, 2), AccessibleRole = AccessibleRole.Grouping };
        foreach (var box in _events)
        {
            box.Margin = new Padding(0, 3, 10, 3);
            box.AccessibleDescription = "Notify for runs started by this event.";
            events.Controls.Add(box);
        }

        Row(notifications, "Run events:", events);
        _events[3].AccessibleDescription = "Notify for runs started by hand (workflow_dispatch).";
        _events[4].AccessibleDescription = "Notify for runs started by any other event, for example release.";
        Check(notifications, _sound);

        // Rules per workflow: a small dialog, so this tab stays short.
        var rulesLine = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 4, 0, 2) };
        var rulesButton = new Button { Text = "Rules per &workflow…", AutoSize = true, Margin = new Padding(0, 2, 0, 2) };
        rulesButton.AccessibleDescription = "Every result, failures only or off for one workflow or repository.";
        rulesButton.Click += (_, _) => EditRules();
        rulesLine.Controls.AddRange(new Control[] { rulesButton, _rulesSummary });
        notifications.Controls.Add(rulesLine);
        notifications.SetColumnSpan(rulesLine, 2);
        SyncRulesSummary();
        Heading(notifications, "Mute");
        Row(notifications, "Mut&e workflows:", _muted, "Comma-separated: repo, owner/repo or repo/Workflow name. Put a name with a comma in quotes: \"web/Build, test\".");
        Row(notifications, "Mute pe&ople:", _mutedActors, "Comma-separated GitHub logins. Their runs still show in the panel.");
        Check(notifications, _muteBots);
        Note(notifications, _muteBots, "Accounts whose login ends in [bot], for example dependabot[bot].");
        var quiet = new Label { Text = QuietNote, AutoSize = true, ForeColor = SystemColors.GrayText, MaximumSize = new Size(Theme.Scaled(460), 0), Margin = new Padding(0, 0, 0, 6) };
        notifications.Controls.Add(quiet);
        notifications.SetColumnSpan(quiet, 2);

        var general = Page("General");
        Row(general, "Shortcut &key:", _hotkey, policy.Hotkey is null ? "Opens or closes the panel from anywhere." : PolicySettings.Note);
        _hotkey.Enabled = policy.Hotkey is null;

        // Appearance: a small group, so the General tab stays short.
        var appearance = new GroupBox { Text = "Appearance", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Padding = new Padding(8, 4, 8, 4), Margin = new Padding(0, 6, 0, 6) };
        var look = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Dock = DockStyle.Fill };
        look.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        look.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Theme.Scaled(200)));
        appearance.Controls.Add(look);
        Row(look, "&Theme:", _theme);
        Row(look, "Group runs &by:", _groupRuns);
        Check(look, _compactRows);
        general.Controls.Add(appearance);
        general.SetColumnSpan(appearance, 2);
        Check(general, _startup);
        if (policy.StartWithWindows is not null)
        {
            Enforced(general, _startup);
        }
        else if (startup == StartupState.DisabledInWindows)
        {
            Note(general, _startup, "Turned off in Task Manager. Select it to turn it back on.");
        }

        Heading(general, "Updates");
        Check(general, _autoUpdate);
        _autoUpdate.Enabled = updatesAvailable && policy.AutoUpdate is null;
        if (!updatesAvailable)
        {
            _autoUpdate.Text += " (release version only)";
        }

        if (policy.AutoUpdate is not null)
        {
            Enforced(general, _autoUpdate);
        }

        Row(general, "&Get updates from:", _channel, policy.UpdateChannel is null
            ? "Update channel. Beta also installs pre-releases. A change applies at the next update check."
            : PolicySettings.Note);
        _channel.Enabled = updatesAvailable && policy.UpdateChannel is null;

        // Share settings with a team: the watch list, filters and notification rules, never the sign-in.
        Heading(general, "Share settings");
        var share = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        var exportButton = new Button { Text = "&Export settings…", AutoSize = true };
        var importButton = new Button { Text = "&Import settings…", AutoSize = true };
        exportButton.AccessibleDescription = "Saves the watch list, filters and notification rules to a file for your team. Never your sign-in.";
        importButton.AccessibleDescription = "Reads settings from a file. RunnerTray shows what changes before it imports them.";
        exportButton.Click += (_, _) => ExportSettings();
        importButton.Click += (_, _) => ImportSettings();
        share.Controls.AddRange(new Control[] { exportButton, importButton });
        general.Controls.Add(share);
        general.SetColumnSpan(share, 2);
        Check(general, _exportDocker);
        Note(general, _exportDocker, "The watch list, filters and notification rules. Your sign-in is never in the file.");

        // Team screen and CCTray feed: settings of this PC, never exported. No heading or hint lines, so the
        // window stays within 700 pixels; the descriptions are read by screen readers.
        Row(general, "Team screen &monitor:", _teamMonitor);
        _teamMonitor.AccessibleDescription = "The display the team screen fills. Open it from the tray menu or with --team-screen.";
        Check(general, _shareFeed);
        _shareFeed.Margin = new Padding(0, 2, 0, 0);
        _shareFeed.AccessibleDescription = "Other build monitors on this PC, for example CCMenu or Nevergreen, can read the status. Other PCs cannot.";
        if (policy.FeedAllowed == false)
        {
            Enforced(general, _shareFeed);
        }
        var portLabel = new Label { Text = "P&ort:", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(20, 3, 12, 3) };
        var portRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty, Dock = DockStyle.Fill };
        _feedPort.AccessibleName = "Port";
        _feedPort.AccessibleDescription = "The feed listens on 127.0.0.1 only, at this port.";
        _feedUrl.AccessibleDescription = "Copies the feed address. Paste it into your build monitor.";
        _feedUrl.LinkClicked += (_, _) => CopyFeedUrl();
        portRow.Controls.AddRange(new Control[] { _feedPort, _feedUrl });
        general.Controls.Add(portLabel);
        general.Controls.Add(portRow);
        _shareFeed.CheckedChanged += (_, _) => SyncFeed();
        _feedPort.ValueChanged += (_, _) => SyncFeed();

        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, Margin = new Padding(0, 12, 0, 0) };
        var save = new Button { Text = "Save", AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var file = new LinkLabel { Text = "Open settings file", AutoSize = true, Margin = new Padding(0, 8, 24, 0) };
        file.LinkClicked += (_, _) => Proc.OpenLocal(AppConfig.FilePath);
        buttons.Controls.AddRange(new Control[] { cancel, save, file });
        AcceptButton = save;
        CancelButton = cancel;

        var root = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };
        root.Controls.Add(tabs);
        root.Controls.Add(buttons);
        Controls.Add(root);
        ActiveControl = _accounts;

        ShowAccounts(0);
        _lookback.Value = _config.LookbackDays;
        _runCount.Value = _config.RunCount;
        _hidePassing.Checked = _config.HidePassingRuns;
        _showPullRequests.Checked = _config.ShowPullRequests;
        _notifyPullRequests.Checked = _config.NotifyPullRequests;
        _notifyPullRequests.Enabled = _config.ShowPullRequests;
        _hotkey.Items.AddRange(new object[] { HotkeyOff, GlobalHotkey.Default, "Ctrl+Alt+R" });
        var hotkey = string.IsNullOrEmpty(_config.Hotkey) ? HotkeyOff : _config.Hotkey;
        if (!_hotkey.Items.Contains(hotkey)) _hotkey.Items.Add(hotkey); // a shortcut written in the settings file
        _hotkey.SelectedItem = hotkey;
        _theme.Items.AddRange(new object[] { "System (follow Windows)", "Light", "Dark" });
        _theme.SelectedIndex = Math.Max(0, Array.IndexOf(ThemeValues, _config.Theme));
        _groupRuns.Items.AddRange(new object[] { "None", "Repository", "Status" });
        _groupRuns.SelectedIndex = Math.Max(0, Array.IndexOf(GroupValues, _config.GroupRunsBy));
        _compactRows.Checked = _config.CompactRows;
        _refresh.Value = _config.RefreshSeconds;
        _runners.Checked = _config.ShowSelfHostedRunners;
        _runnerFilter.Text = _config.RunnerNameFilter;
        _dockerLabel.Text = _config.DockerJobLabel;
        _dockerDir.Text = _config.DockerWorkDir;
        _alertOffline.Checked = _config.AlertRunnerOffline;
        _offlineMinutes.Value = _config.RunnerOfflineMinutes;
        _offlineMinutes.Enabled = _config.AlertRunnerOffline;
        _alertWaiting.Checked = _config.AlertJobWaiting;
        _waitingMinutes.Value = _config.JobWaitingMinutes;
        _waitingMinutes.Enabled = _config.AlertJobWaiting;
        _alertContainer.Checked = _config.AlertContainerStopped;
        _notifyFail.Checked = _config.NotifyOnFailure;
        _notifyPass.Checked = _config.NotifyOnSuccess;
        _notifyStart.Checked = _config.NotifyOnStart;
        _notifyFixed.Checked = _config.NotifyOnFixed;
        _notifyStill.Checked = _config.NotifyStillFailing;
        _notifyStill.Enabled = _config.NotifyOnFailure;
        _muted.Text = ListText.Format(_config.MutedWorkflows);
        _mutedActors.Text = string.Join(", ", _config.MutedActors);
        _muteBots.Checked = _config.MuteBots;
        _sound.Checked = _config.PlaySound;
        for (var i = 0; i < _events.Length; i++)
        {
            _events[i].Checked = _config.NotifyEvents.Contains(NotificationPolicy.EventGroups[i], StringComparer.OrdinalIgnoreCase);
        }
        _startup.Checked = policy.StartWithWindows ?? startup == StartupState.On;
        _autoUpdate.Checked = _config.AutoUpdate;
        _channel.Items.AddRange(new object[] { "Stable releases", "Beta: stable and pre-releases" });
        _channel.SelectedIndex = _config.UpdateChannel == UpdateChannels.Beta ? 1 : 0;
        FillTeamMonitors();
        _shareFeed.Checked = _config.ShareCcTrayFeed;
        _feedPort.Value = Math.Clamp(_config.FeedPort, AppConfig.MinFeedPort, AppConfig.MaxFeedPort);
        SyncFeed();
    }

    /// <summary>The displays for the team screen. A display that is not connected now stays in the list.</summary>
    private void FillTeamMonitors()
    {
        _teamMonitorValues.Add("");
        _teamMonitor.Items.Add("Main display");
        foreach (var (device, text) in TeamScreenForm.Displays())
        {
            _teamMonitorValues.Add(device);
            _teamMonitor.Items.Add(text);
        }

        var index = _teamMonitorValues.FindIndex(v => string.Equals(v, _config.TeamScreenMonitor, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            _teamMonitorValues.Add(_config.TeamScreenMonitor);
            _teamMonitor.Items.Add($"{_config.TeamScreenMonitor} (not connected)");
            index = _teamMonitorValues.Count - 1;
        }

        _teamMonitor.SelectedIndex = index;
    }

    /// <summary>The feed address follows the port; the port and the address are only usable while the feed is on.</summary>
    private void SyncFeed()
    {
        _feedPort.Enabled = _shareFeed.Checked;
        _feedUrl.Enabled = _shareFeed.Checked;
        _feedUrl.Text = FeedRoutes.Url((int)_feedPort.Value);
        _feedUrl.AccessibleName = $"Copy feed address {_feedUrl.Text}";
    }

    private void CopyFeedUrl()
    {
        try
        {
            Clipboard.SetText(_feedUrl.Text);
            _feedUrl.LinkVisited = true;
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            // Another app holds the clipboard; the address stays visible to copy by hand.
        }
    }

    public bool StartWithWindows => _startup.Checked;

    /// <summary>The edited settings, already checked and kept in safe ranges.</summary>
    public AppConfig Result
    {
        get
        {
            if (_imported is not null) return _imported; // Import settings closed the window with the imported settings

            _config.Accounts = _accountList.Select(a => a.Clone()).ToList();
            _config.LookbackDays = (int)_lookback.Value;
            _config.RunCount = (int)_runCount.Value;
            _config.HidePassingRuns = _hidePassing.Checked;
            _config.ShowPullRequests = _showPullRequests.Checked;
            _config.NotifyPullRequests = _notifyPullRequests.Checked;
            _config.Hotkey = _hotkey.SelectedItem is string picked && picked != HotkeyOff ? picked : "";
            _config.Theme = ThemeValues[Math.Max(0, _theme.SelectedIndex)];
            _config.GroupRunsBy = GroupValues[Math.Max(0, _groupRuns.SelectedIndex)];
            _config.CompactRows = _compactRows.Checked;
            _config.RefreshSeconds = (int)_refresh.Value;
            _config.ShowSelfHostedRunners = _runners.Checked;
            _config.RunnerNameFilter = _runnerFilter.Text;
            _config.DockerJobLabel = _dockerLabel.Text;
            _config.DockerWorkDir = _dockerDir.Text;
            _config.AlertRunnerOffline = _alertOffline.Checked;
            _config.RunnerOfflineMinutes = (int)_offlineMinutes.Value;
            _config.AlertJobWaiting = _alertWaiting.Checked;
            _config.JobWaitingMinutes = (int)_waitingMinutes.Value;
            _config.AlertContainerStopped = _alertContainer.Checked;
            _config.NotifyOnFailure = _notifyFail.Checked;
            _config.NotifyOnSuccess = _notifyPass.Checked;
            _config.NotifyOnStart = _notifyStart.Checked;
            _config.NotifyOnFixed = _notifyFixed.Checked;
            _config.NotifyStillFailing = _notifyStill.Checked;
            _config.MutedWorkflows = ListText.Parse(_muted.Text);
            _config.MutedActors = SplitList(_mutedActors.Text);
            _config.MuteBots = _muteBots.Checked;
            _config.PlaySound = _sound.Checked;
            _config.NotifyEvents = NotificationPolicy.EventGroups.Where((_, i) => _events[i].Checked).ToList();
            _config.WorkflowRules = _rules.Select(r => new WorkflowRule(r.Pattern, r.Notify)).ToList();
            _config.AutoUpdate = _autoUpdate.Checked;
            _config.UpdateChannel = _channel.SelectedIndex == 1 ? UpdateChannels.Beta : UpdateChannels.Stable;
            _config.TeamScreenMonitor = _teamMonitorValues[Math.Max(0, _teamMonitor.SelectedIndex)];
            _config.ShareCcTrayFeed = _shareFeed.Checked;
            _config.FeedPort = (int)_feedPort.Value;
            _config.Normalize();
            _config.ApplyPolicy(_config.Policy); // a value the organization sets stays set
            return _config;
        }
    }

    private void ExportSettings()
    {
        using var dialog = new SaveFileDialog
        {
            Title = "Export settings", Filter = "RunnerTray settings (*.json)|*.json", FileName = "runnertray-settings.json",
            DefaultExt = "json", AddExtension = true,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        try
        {
            File.WriteAllText(dialog.FileName, SettingsTransfer.Export(Result, _exportDocker.Checked, DateTimeOffset.Now));
            MessageBox.Show(this, $"Settings exported to {Path.GetFileName(dialog.FileName)}. Share the file with your team; they choose Import settings.",
                "Export settings - RunnerTray", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"The settings could not be exported: {ex.Message}", "Export settings - RunnerTray", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    /// <summary>Reads a settings file, shows what changes, and on Yes closes the window with the imported settings.</summary>
    private void ImportSettings()
    {
        const string title = "Import settings - RunnerTray";
        using var dialog = new OpenFileDialog { Title = "Import settings", Filter = "RunnerTray settings (*.json)|*.json|All files (*.*)|*.*" };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        string text;
        try
        {
            text = new FileInfo(dialog.FileName).Length > 1_000_000 ? "" : File.ReadAllText(dialog.FileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"The file could not be read: {ex.Message}", title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        var import = SettingsTransfer.Read(text, Result);
        if (import.Config is null)
        {
            MessageBox.Show(this, import.Error, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (import.Changes.Count == 0)
        {
            MessageBox.Show(this, "This file has the same settings as you have now. Nothing changes.", title, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var shown = import.Changes.Take(12).Select(c => "• " + c).ToList();
        if (import.Changes.Count > shown.Count) shown.Add($"• and {import.Changes.Count - shown.Count} more");
        shown.InsertRange(0, import.Warnings.Select(w => "• " + w)); // a too-long list is said first: it would cost many requests
        var answer = MessageBox.Show(this, $"Import these settings? They apply at once.\n\n{string.Join("\n", shown)}",
            title, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
        if (answer == DialogResult.Yes)
        {
            _imported = import.Config;
            DialogResult = DialogResult.OK; // saved and applied like Save
        }
    }

    /// <summary>Opens Rules per workflow. "Add muted workflows as rules" there empties the Mute workflows box.</summary>
    private void EditRules()
    {
        using var form = new WorkflowRulesForm(_rules, ListText.Parse(_muted.Text));
        if (form.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        _rules = form.Rules;
        if (form.MutesAdded)
        {
            _muted.Text = "";
        }

        SyncRulesSummary();
    }

    private void SyncRulesSummary() => _rulesSummary.Text = _rules.Count switch
    {
        0 => "No rules",
        1 => "1 rule",
        var n => $"{n} rules",
    };

    // ---------- accounts ----------

    /// <summary>Fills the account list and selects one.</summary>
    private void ShowAccounts(int select)
    {
        _accounts.BeginUpdate();
        _accounts.Items.Clear();
        foreach (var account in _accountList)
        {
            _accounts.Items.Add(account.Describe());
        }

        _accounts.EndUpdate();
        _accounts.SelectedIndex = Math.Clamp(select, 0, _accountList.Count - 1);
        SyncAccountButtons();
    }

    private void SyncAccountButtons()
    {
        var i = _accounts.SelectedIndex;
        _addAccount.Enabled = _accountList.Count < AppConfig.MaxAccounts;
        _editAccount.Enabled = i >= 0;
        _removeAccount.Enabled = i >= 0 && _accountList.Count > 1; // at least one account is watched
        _moveUp.Enabled = i > 0;
        _moveDown.Enabled = i >= 0 && i < _accountList.Count - 1;
        _accountNote.Text = i < 0 ? "" : _accountState(_accountList[i]);
    }

    private void AddAccount()
    {
        if (_accountList.Count >= AppConfig.MaxAccounts)
        {
            return;
        }

        if (ShowAccountForm(AccountConfig.Create(""), adding: true) is { } added)
        {
            _accountList.Add(added);
            ShowAccounts(_accountList.Count - 1);
        }
    }

    /// <summary>Settings, Watch: the edit dialog of the selected account. Also opened by Enter and a double-click.</summary>
    private void EditAccount()
    {
        var i = _accounts.SelectedIndex;
        if (i < 0)
        {
            return;
        }

        if (ShowAccountForm(_accountList[i], adding: false) is { } edited)
        {
            _accountList[i] = edited;
            ShowAccounts(i);
        }
    }

    private AccountConfig? ShowAccountForm(AccountConfig account, bool adding)
    {
        // The Owner and Repos policies set the first github.com account; the AllowedHosts policy limits the servers.
        var policyAccount = _accountList.FirstOrDefault(a => a.IsDotCom)?.Id == account.Id;
        using var form = new AccountForm(account, adding, _viewerLogin(account), _config.Policy, policyAccount);
        return form.ShowDialog(this) == DialogResult.OK ? form.Result : null;
    }

    private void RemoveAccount()
    {
        var i = _accounts.SelectedIndex;
        if (i < 0 || _accountList.Count <= 1)
        {
            return;
        }

        var answer = MessageBox.Show(this, $"Remove {_accountList[i].Describe()}? Its sign-in on this PC is removed when you save.",
            "Remove account - RunnerTray", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
        if (answer == DialogResult.Yes)
        {
            _accountList.RemoveAt(i);
            ShowAccounts(Math.Min(i, _accountList.Count - 1));
        }
    }

    private void MoveAccount(int by)
    {
        var i = _accounts.SelectedIndex;
        var j = i + by;
        if (i < 0 || j < 0 || j >= _accountList.Count)
        {
            return;
        }

        (_accountList[i], _accountList[j]) = (_accountList[j], _accountList[i]);
        ShowAccounts(j);
        _accounts.Focus();
    }

    private static List<string> SplitList(string text) =>
        text.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    /// <summary>The account list: Enter edits the selected account instead of saving the settings.</summary>
    private sealed class AccountList : ListBox
    {
        protected override bool IsInputKey(Keys keyData) => keyData == Keys.Enter || base.IsInputKey(keyData);
    }

    /// <summary>A tab control as big as its largest page, so the window sizes itself like the other dialogs.</summary>
    private sealed class FittingTabControl : TabControl
    {
        public override Size GetPreferredSize(Size proposedSize)
        {
            var content = Size.Empty;
            foreach (TabPage page in TabPages)
            {
                var size = page.Controls.Count == 0 ? Size.Empty : page.Controls[0].GetPreferredSize(Size.Empty) + page.Padding.Size;
                content = new Size(Math.Max(content.Width, size.Width), Math.Max(content.Height, size.Height));
            }

            // Tab headers and borders: the difference between the control and its page area.
            return content + (Size - DisplayRectangle.Size);
        }
    }
}

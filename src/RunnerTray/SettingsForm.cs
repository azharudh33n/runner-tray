namespace RunnerTray;

/// <summary>
/// Settings window. Standard controls with system colours: keyboard, Narrator and high contrast work as in
/// any Windows dialog. Every field has a visible label that is also its accessible name. Four tabs keep the
/// window short enough for a 768-pixel-high screen; Save and Cancel stay below every tab.
/// </summary>
internal sealed class SettingsForm : Form
{
    private static string HotkeyOff => Strings.HotkeyOff;

    /// <summary>The field column. Wide enough that hints in longer languages (German, Spanish) wrap to few lines and Settings stays within 700 pixels.</summary>
    private static int FieldWidth => Theme.Scaled(420);

    /// <summary>Notes under a check box, across both columns.</summary>
    private static int NoteWidth => Theme.Scaled(540);

    private readonly AppConfig _config;
    private readonly TabControl _tabs;
    private readonly TabPage _generalTab;
    private readonly Func<AccountConfig, string> _accountState;
    private readonly Func<AccountConfig, string?> _viewerLogin;
    private readonly List<AccountConfig> _accountList;
    private readonly AccountList _accounts = new() { IntegralHeight = false };
    private readonly Label _accountNote = new() { AutoSize = true, UseMnemonic = false };
    private readonly Button _addAccount = new() { Text = Strings.SettingsAddAccount, AutoSize = true };
    private readonly Button _editAccount = new() { Text = Strings.SettingsEditAccount, AutoSize = true };
    private readonly Button _removeAccount = new() { Text = Strings.SettingsRemoveAccount, AutoSize = true };
    private readonly Button _moveUp = new() { Text = Strings.SettingsMoveUp, AutoSize = true };
    private readonly Button _moveDown = new() { Text = Strings.SettingsMoveDown, AutoSize = true };
    private readonly Button _signIn = new() { Text = Strings.SettingsSignIn, AutoSize = true, Margin = new Padding(12, 3, 3, 3) };
    private readonly Func<IWin32Window, AccountConfig, bool>? _signInAccount;
    private readonly Func<AccountConfig, bool> _canSignIn;

    // The help text of a field, also as a tooltip: the descriptions are not only for screen readers.
    private readonly ToolTip _help = new() { AutoPopDelay = 20000 };
    private readonly NumericUpDown _lookback = new() { Minimum = 1, Maximum = 90 };
    private readonly NumericUpDown _runCount = new() { Minimum = 5, Maximum = 50 };
    private readonly CheckBox _hidePassing = new() { Text = Strings.SettingsHidePassing, AutoSize = true };
    private readonly CheckBox _showPullRequests = new() { Text = Strings.SettingsShowPrs, AutoSize = true };
    private readonly CheckBox _notifyPullRequests = new() { Text = Strings.SettingsNotifyPrs, AutoSize = true };
    private readonly NumericUpDown _refresh = new() { Minimum = 30, Maximum = 900, Increment = 30 };
    private readonly CheckBox _runners = new() { Text = Strings.SettingsShowRunners, AutoSize = true };
    private readonly TextBox _runnerFilter = new();
    private readonly TextBox _dockerLabel = new();
    private readonly TextBox _dockerDir = new();
    private readonly CheckBox _alertOffline = new() { Text = Strings.SettingsAlertOffline, AutoSize = true };
    private readonly NumericUpDown _offlineMinutes = new() { Minimum = 1, Maximum = AppConfig.MaxAlertMinutes };
    private readonly CheckBox _alertWaiting = new() { Text = Strings.SettingsAlertWaiting, AutoSize = true };
    private readonly NumericUpDown _waitingMinutes = new() { Minimum = 1, Maximum = AppConfig.MaxAlertMinutes };
    private readonly CheckBox _alertContainer = new() { Text = Strings.SettingsAlertContainer, AutoSize = true };
    private readonly CheckBox _notifyFail = new() { Text = Strings.SettingsNotifyFail, AutoSize = true };
    private readonly CheckBox _notifyPass = new() { Text = Strings.SettingsNotifyPass, AutoSize = true };
    private readonly CheckBox _notifyStart = new() { Text = Strings.SettingsNotifyStart, AutoSize = true };
    private readonly CheckBox _notifyFixed = new() { Text = Strings.SettingsNotifyFixed, AutoSize = true };
    private readonly CheckBox _notifyStill = new() { Text = Strings.SettingsNotifyStill, AutoSize = true };
    private readonly TextBox _muted = new();
    private readonly TextBox _mutedActors = new();
    private readonly CheckBox _muteBots = new() { Text = Strings.SettingsMuteBots, AutoSize = true };
    private readonly CheckBox _sound = new() { Text = Strings.SettingsPlaySound, AutoSize = true };

    // Run events that notify, in the order of NotificationPolicy.EventGroups.
    private readonly CheckBox[] _events =
    {
        new() { Text = Strings.EventPush, AutoSize = true },
        new() { Text = Strings.EventPullRequest, AutoSize = true },
        new() { Text = Strings.EventSchedule, AutoSize = true },
        new() { Text = Strings.EventManual, AutoSize = true },
        new() { Text = Strings.EventOther, AutoSize = true },
    };
    private readonly ComboBox _hotkey = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ComboBox _theme = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ComboBox _groupRuns = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly CheckBox _compactRows = new() { Text = Strings.SettingsCompactRows, AutoSize = true };
    private static readonly string[] ThemeValues = { ThemeModes.System, ThemeModes.Light, ThemeModes.Dark };
    private static readonly string[] GroupValues = { RunGroupings.None, RunGroupings.Repository, RunGroupings.Status };
    private readonly ComboBox _language = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly List<string> _languageValues = new() { Lang.System };
    private readonly CheckBox _startup = new() { Text = Strings.SettingsStartup, AutoSize = true };
    private readonly CheckBox _autoUpdate = new() { Text = Strings.SettingsAutoUpdate, AutoSize = true };
    private readonly ComboBox _channel = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly CheckBox _exportDocker = new() { Text = Strings.SettingsExportDocker, AutoSize = true };
    private readonly ComboBox _teamMonitor = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly List<string> _teamMonitorValues = new();
    private readonly CheckBox _shareFeed = new() { Text = Strings.SettingsShareFeed, AutoSize = true };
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
    /// <param name="signIn">Signs in to a saved account over this window; true when signed in. Null: no Sign in button.</param>
    /// <param name="canSignIn">True when an account is saved and not signed in, so Sign in applies to it.</param>
    public SettingsForm(
        AppConfig config, Func<AccountConfig, string> accountState, StartupState startup, bool updatesAvailable, Func<AccountConfig, string?>? viewerLogin = null,
        Func<IWin32Window, AccountConfig, bool>? signIn = null, Func<AccountConfig, bool>? canSignIn = null)
    {
        _signInAccount = signIn;
        _canSignIn = canSignIn ?? (_ => false);
        _config = config.Clone();
        _config.Normalize();
        _accountState = accountState;
        _viewerLogin = viewerLogin ?? (_ => null);
        _accountList = _config.Accounts.Select(a => a.Clone()).ToList();
        _rules = _config.WorkflowRules.Select(r => new WorkflowRule(r.Pattern, r.Notify)).ToList();
        var policy = _config.Policy;

        Text = Strings.SettingsTitle;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Font = new Font(Theme.UiFont, 9.5f * Theme.TextScale);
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
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, FieldWidth));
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
            field.AccessibleName = Lang.PlainLabel(label);
            if (field is NumericUpDown)
            {
                field.Anchor = AnchorStyles.Left; // a number needs little room
                field.Width = Theme.Scaled(80);
            }
            else
            {
                field.Dock = DockStyle.Fill;
            }

            if (hint is not null) field.AccessibleDescription = hint;
            grid.Controls.Add(l);
            grid.Controls.Add(field);
            if (hint is not null)
            {
                grid.Controls.Add(new Label());
                grid.Controls.Add(new Label { Text = hint, AutoSize = true, ForeColor = SystemColors.GrayText, MaximumSize = new Size(FieldWidth - 3, 0), Margin = new Padding(3, 0, 0, 6) });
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
            var note = new Label { Text = text, AutoSize = true, ForeColor = SystemColors.GrayText, MaximumSize = new Size(NoteWidth, 0), Margin = new Padding(20, 0, 0, 6) };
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
        var watch = Page(Strings.TabWatch);
        Heading(watch, Strings.HeadingAccounts);
        _accounts.AccessibleName = Strings.HeadingAccounts;
        _accounts.AccessibleDescription = Lang.Format(Strings.AccountsDescription, AppConfig.MaxAccounts);
        _accounts.Height = Theme.Scaled(96);
        _accounts.Dock = DockStyle.Fill;
        _accounts.Margin = new Padding(0, 0, 0, 4);
        watch.Controls.Add(_accounts);
        watch.SetColumnSpan(_accounts, 2);
        // The buttons wrap to a second line in longer languages instead of making the window wider.
        var accountButtons = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = Padding.Empty, MaximumSize = new Size(NoteWidth, 0) };
        accountButtons.Controls.AddRange(new Control[] { _addAccount, _editAccount, _removeAccount, _moveUp, _moveDown });
        if (_signInAccount is not null)
        {
            // "Not signed in" under the list comes with the way to fix it.
            _signIn.AccessibleDescription = Strings.SettingsSignInDescription;
            _signIn.Click += (_, _) => BeginInvoke(SignInSelected);
            accountButtons.Controls.Add(_signIn);
        }

        watch.Controls.Add(accountButtons);
        watch.SetColumnSpan(accountButtons, 2);
        _accountNote.MaximumSize = new Size(NoteWidth, 0);
        _accountNote.ForeColor = SystemColors.GrayText;
        _accountNote.Margin = new Padding(0, 2, 0, 6);
        _accountNote.AccessibleRole = AccessibleRole.StaticText;
        watch.Controls.Add(_accountNote);
        watch.SetColumnSpan(_accountNote, 2);
        _addAccount.AccessibleDescription = Strings.AddAccountDescription;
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

        Heading(watch, Strings.HeadingRuns);
        Row(watch, Strings.LabelLookBack, _lookback);
        Row(watch, Strings.LabelRunsShown, _runCount);
        Check(watch, _hidePassing);

        // My pull requests: Notify on its own line, under the switch it needs. A tab taller than 700 pixels scrolls.
        _showPullRequests.AccessibleDescription = Strings.ShowPrsDescription;
        _notifyPullRequests.AccessibleDescription = Strings.NotifyPrsDescription;
        _showPullRequests.CheckedChanged += (_, _) => _notifyPullRequests.Enabled = _showPullRequests.Checked;
        Check(watch, _showPullRequests);
        Check(watch, _notifyPullRequests);
        _notifyPullRequests.Margin = new Padding(20, 0, 0, 4);
        Row(watch, Strings.LabelRefresh, _refresh, Strings.HintRefresh);

        var runners = Page(Strings.TabRunners);
        Check(runners, _runners);
        Row(runners, Strings.LabelRunnerFilter, _runnerFilter, Strings.HintRunnerFilter);
        Row(runners, Strings.LabelDockerLabel, _dockerLabel, Strings.HintDockerLabel);
        Row(runners, Strings.LabelDockerDir, _dockerDir, Strings.HintDockerDir);

        // Runner health alerts: a check box and its limit in minutes on one line.
        Heading(runners, Strings.HeadingHealth);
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
                line.Controls.Add(new Label { Text = Strings.MinutesWord, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 5, 0, 4) });
                box.CheckedChanged += (_, _) => minutes.Enabled = box.Checked && box.Enabled;
            }

            runners.Controls.Add(line);
            runners.SetColumnSpan(line, 2);
        }

        AlertRow(_alertOffline, _offlineMinutes, Strings.MinutesOfflineName);
        AlertRow(_alertWaiting, _waitingMinutes, Strings.MinutesWaitingName);
        AlertRow(_alertContainer, null, "");
        _alertContainer.AccessibleDescription = Strings.AlertContainerDescription;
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

        var notifications = Page(Strings.TabNotifications);
        // In the order a run goes through: starts, fails, fails again, is fixed, passes.
        Check(notifications, _notifyStart);
        Check(notifications, _notifyFail);
        Check(notifications, _notifyStill);
        Check(notifications, _notifyFixed);
        Check(notifications, _notifyPass);
        _notifyStill.AccessibleDescription = Strings.NotifyStillDescription;
        _notifyFail.CheckedChanged += (_, _) => _notifyStill.Enabled = _notifyFail.Checked;
        var events = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0, 2, 0, 2), AccessibleRole = AccessibleRole.Grouping };
        foreach (var box in _events)
        {
            box.Margin = new Padding(0, 3, 10, 3);
            box.AccessibleDescription = Strings.EventDescription;
            events.Controls.Add(box);
        }

        Row(notifications, Strings.LabelRunEvents, events);
        _events[3].AccessibleDescription = Strings.EventManualDescription;
        _events[4].AccessibleDescription = Strings.EventOtherDescription;
        Check(notifications, _sound);

        // Rules per workflow: a small dialog, so this tab stays short.
        var rulesLine = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 4, 0, 2) };
        var rulesButton = new Button { Text = Strings.RulesButton, AutoSize = true, Margin = new Padding(0, 2, 0, 2) };
        rulesButton.AccessibleDescription = Strings.RulesButtonDescription;
        rulesButton.Click += (_, _) => EditRules();
        rulesLine.Controls.AddRange(new Control[] { rulesButton, _rulesSummary });
        notifications.Controls.Add(rulesLine);
        notifications.SetColumnSpan(rulesLine, 2);
        SyncRulesSummary();
        Heading(notifications, Strings.HeadingMute);
        Row(notifications, Strings.LabelMuteWorkflows, _muted, Strings.HintMuteWorkflows);
        Row(notifications, Strings.LabelMutePeople, _mutedActors, Strings.HintMutePeople);
        Check(notifications, _muteBots);
        Note(notifications, _muteBots, Strings.MuteBotsNote);
        var quiet = new Label { Text = Strings.QuietNote, AutoSize = true, ForeColor = SystemColors.GrayText, MaximumSize = new Size(NoteWidth, 0), Margin = new Padding(0, 0, 0, 6) };
        notifications.Controls.Add(quiet);
        notifications.SetColumnSpan(quiet, 2);

        var general = Page(Strings.TabGeneral);
        _tabs = tabs;
        _generalTab = (TabPage)general.Parent!;
        Row(general, Strings.LabelHotkey, _hotkey, policy.Hotkey is null ? Strings.HintHotkey : PolicySettings.Note);
        _hotkey.Enabled = policy.Hotkey is null;
        // Language: the note on the same line as the list, so the General tab stays within 700 pixels.
        var languageLine = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        _language.Width = Theme.Scaled(190);
        _language.Margin = new Padding(0, 3, 8, 3);
        languageLine.Controls.Add(_language);
        languageLine.Controls.Add(new Label { Text = Strings.HintLanguage, AutoSize = true, ForeColor = SystemColors.GrayText, MaximumSize = new Size(FieldWidth - Theme.Scaled(200), 0), Margin = new Padding(0, 6, 0, 0) });
        Row(general, Strings.LabelLanguage, languageLine);
        _language.AccessibleName = Lang.PlainLabel(Strings.LabelLanguage);
        _language.AccessibleDescription = Strings.HintLanguage;

        // Appearance: a small group, so the General tab stays short.
        var appearance = new GroupBox { Text = Strings.GroupAppearance, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Padding = new Padding(8, 4, 8, 4), Margin = new Padding(0, 6, 0, 6) };
        var look = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Dock = DockStyle.Fill };
        look.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        look.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Theme.Scaled(200)));
        appearance.Controls.Add(look);
        Row(look, Strings.LabelTheme, _theme);
        Row(look, Strings.LabelGroupBy, _groupRuns);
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
            Note(general, _startup, Strings.StartupDisabledNote);
        }

        Heading(general, Strings.HeadingUpdates);
        Check(general, _autoUpdate);
        _autoUpdate.Enabled = updatesAvailable && policy.AutoUpdate is null;
        if (!updatesAvailable)
        {
            _autoUpdate.Text += " " + Strings.ReleaseVersionOnly;
        }

        if (policy.AutoUpdate is not null)
        {
            Enforced(general, _autoUpdate);
        }

        Row(general, Strings.LabelChannel, _channel, policy.UpdateChannel is null
            ? Strings.HintChannel
            : PolicySettings.Note);
        _channel.Enabled = updatesAvailable && policy.UpdateChannel is null;

        // Share settings with a team: the watch list, filters and notification rules, never the sign-in.
        Heading(general, Strings.HeadingShare);
        var share = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        var exportButton = new Button { Text = Strings.ExportButton, AutoSize = true };
        var importButton = new Button { Text = Strings.ImportButton, AutoSize = true };
        exportButton.AccessibleDescription = Strings.ExportDescription;
        importButton.AccessibleDescription = Strings.ImportDescription;
        exportButton.Click += (_, _) => ExportSettings();
        importButton.Click += (_, _) => ImportSettings();
        share.Controls.AddRange(new Control[] { exportButton, importButton });
        general.Controls.Add(share);
        general.SetColumnSpan(share, 2);
        Check(general, _exportDocker);
        Note(general, _exportDocker, Strings.ExportNote);

        // Team screen and CCTray feed: settings of this PC, never exported. No heading or hint lines, so the
        // window stays within 700 pixels; the descriptions are read by screen readers.
        Row(general, Strings.LabelTeamMonitor, _teamMonitor);
        _teamMonitor.AccessibleDescription = Strings.TeamMonitorDescription;
        Check(general, _shareFeed);
        _shareFeed.Margin = new Padding(0, 2, 0, 0);
        _shareFeed.AccessibleDescription = Strings.ShareFeedDescription;
        if (policy.FeedAllowed == false)
        {
            Enforced(general, _shareFeed);
        }
        var portLabel = new Label { Text = Strings.LabelPort, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(20, 3, 12, 3) };
        // The port and the feed address on one line across both columns, so a longer label does not cut the address.
        var portRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        _feedPort.AccessibleName = Strings.PortName;
        _feedPort.AccessibleDescription = Strings.PortDescription;
        _feedUrl.AccessibleDescription = Strings.FeedUrlDescription;
        _feedUrl.LinkClicked += (_, _) => CopyFeedUrl();
        portRow.Controls.AddRange(new Control[] { portLabel, _feedPort, _feedUrl });
        general.Controls.Add(portRow);
        general.SetColumnSpan(portRow, 2);
        _shareFeed.CheckedChanged += (_, _) => SyncFeed();
        _feedPort.ValueChanged += (_, _) => SyncFeed();

        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, Margin = new Padding(0, 12, 0, 0) };
        var save = new Button { Text = Strings.Save, AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = Strings.Cancel, AutoSize = true, DialogResult = DialogResult.Cancel };
        var file = new LinkLabel { Text = Strings.OpenSettingsFile, AutoSize = true, Margin = new Padding(0, 8, 24, 0) };
        file.LinkClicked += (_, _) => Proc.OpenLocal(AppConfig.FilePath);
        buttons.Controls.AddRange(new Control[] { cancel, save, file });
        AcceptButton = save;
        CancelButton = cancel;

        var root = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };
        root.Controls.Add(tabs);
        root.Controls.Add(buttons);
        Controls.Add(root);
        ActiveControl = _accounts;
        if (LayoutCheck.ReportPath is not null)
        {
            // UI tests of longer languages: every tab in turn, then back to the first.
            Shown += (_, _) => BeginInvoke(() =>
            {
                var problems = new List<string>();
                foreach (TabPage page in tabs.TabPages)
                {
                    tabs.SelectedTab = page;
                    page.PerformLayout();
                    problems.AddRange(LayoutCheck.Problems($"Settings, {page.Text}", page));
                }

                problems.AddRange(LayoutCheck.Problems("Settings", buttons));
                tabs.SelectedIndex = 0;
                LayoutCheck.Write("Settings", problems);
            });
        }

        ShowAccounts(0);
        foreach (var control in Descendants(this))
        {
            if (!string.IsNullOrEmpty(control.AccessibleDescription)) _help.SetToolTip(control, control.AccessibleDescription);
        }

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
        FillLanguages();
        _theme.Items.AddRange(new object[] { Strings.ThemeSystem, Strings.ThemeLight, Strings.ThemeDark });
        _theme.SelectedIndex = Math.Max(0, Array.IndexOf(ThemeValues, _config.Theme));
        _groupRuns.Items.AddRange(new object[] { Strings.GroupNone, Strings.GroupRepository, Strings.GroupStatus });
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
        _startup.Checked = StartupOffer.IsChecked(startup, policy.StartWithWindows); // Off and turned off in Task Manager: not checked
        _autoUpdate.Checked = _config.AutoUpdate;
        _channel.Items.AddRange(new object[] { Strings.ChannelStable, Strings.ChannelBeta });
        _channel.SelectedIndex = _config.UpdateChannel == UpdateChannels.Beta ? 1 : 0;
        FillTeamMonitors();
        _shareFeed.Checked = _config.ShareCcTrayFeed;
        _feedPort.Value = Math.Clamp(_config.FeedPort, AppConfig.MinFeedPort, AppConfig.MaxFeedPort);
        SyncFeed();
    }

    /// <summary>
    /// The languages, each in its own language, after "System" (the Windows display language). Pseudo-localization
    /// is listed only while it is on.
    /// </summary>
    private void FillLanguages()
    {
        _language.Items.Add(Lang.Format(Strings.LanguageSystem, Lang.SystemLanguageName));
        foreach (var language in Lang.Languages)
        {
            _languageValues.Add(language);
            _language.Items.Add(Lang.NativeName(language));
        }

        if (_config.Language == Lang.Pseudo)
        {
            _languageValues.Add(Lang.Pseudo);
            _language.Items.Add(Lang.NativeName(Lang.Pseudo));
        }

        _language.SelectedIndex = Math.Max(0, _languageValues.IndexOf(_config.Language));
    }

    /// <summary>The displays for the team screen. A display that is not connected now stays in the list.</summary>
    private void FillTeamMonitors()
    {
        _teamMonitorValues.Add("");
        _teamMonitor.Items.Add(Strings.MainDisplay);
        foreach (var (device, text) in TeamScreenForm.Displays())
        {
            _teamMonitorValues.Add(device);
            _teamMonitor.Items.Add(text);
        }

        var index = _teamMonitorValues.FindIndex(v => string.Equals(v, _config.TeamScreenMonitor, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            _teamMonitorValues.Add(_config.TeamScreenMonitor);
            _teamMonitor.Items.Add(Lang.Format(Strings.NotConnected, _config.TeamScreenMonitor));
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
        _feedUrl.AccessibleName = Lang.Format(Strings.CopyFeedAddress, _feedUrl.Text);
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

    /// <summary>Opens on the General tab with the focus on Start with Windows (the offer after an update).</summary>
    public void ShowStartWithWindows()
    {
        _tabs.SelectedTab = _generalTab;
        if (_startup.Enabled) ActiveControl = _startup;
    }

    private static IEnumerable<Control> Descendants(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            yield return child;
            foreach (var grandchild in Descendants(child)) yield return grandchild;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _help.Dispose();
        base.Dispose(disposing);
    }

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
            _config.Language = _languageValues[Math.Max(0, _language.SelectedIndex)];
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
            Title = Strings.ExportTitle, Filter = Strings.SettingsFileFilter, FileName = "runnertray-settings.json",
            DefaultExt = "json", AddExtension = true,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        try
        {
            File.WriteAllText(dialog.FileName, SettingsTransfer.Export(Result, _exportDocker.Checked, DateTimeOffset.Now));
            MessageBox.Show(this, Lang.Format(Strings.ExportDone, Path.GetFileName(dialog.FileName)),
                Strings.ExportDialogTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, Lang.Format(Strings.ExportFailed, ex.Message), Strings.ExportDialogTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    /// <summary>Reads a settings file, shows what changes, and on Yes closes the window with the imported settings.</summary>
    private void ImportSettings()
    {
        var title = Strings.ImportDialogTitle;
        using var dialog = new OpenFileDialog { Title = Strings.ImportTitle, Filter = Strings.SettingsFileFilterAll };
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
            MessageBox.Show(this, Lang.Format(Strings.FileUnreadable, ex.Message), title, MessageBoxButtons.OK, MessageBoxIcon.Error);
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
            MessageBox.Show(this, Strings.ImportSame, title, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var shown = import.Changes.Take(12).Select(c => "• " + c).ToList();
        if (import.Changes.Count > shown.Count) shown.Add(Lang.Format(Strings.ImportAndMore, import.Changes.Count - shown.Count));
        shown.InsertRange(0, import.Warnings.Select(w => "• " + w)); // a too-long list is said first: it would cost many requests
        var answer = MessageBox.Show(this, $"{Strings.ImportConfirm}\n\n{string.Join("\n", shown)}",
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

    private void SyncRulesSummary() => _rulesSummary.Text = _rules.Count == 0
        ? Strings.NoRules
        : Lang.Plural(_rules.Count, Strings.RulesOne, Strings.RulesOther);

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
        _signIn.Enabled = i >= 0 && _canSignIn(_accountList[i]);
    }

    /// <summary>Settings, Accounts: signs in to the selected account, then shows its new state.</summary>
    private void SignInSelected()
    {
        var i = _accounts.SelectedIndex;
        if (i < 0 || _signInAccount is null || !_canSignIn(_accountList[i]))
        {
            return;
        }

        _signInAccount(this, _accountList[i]);
        SyncAccountButtons();
        _accounts.Focus();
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

    /// <summary>Settings, Accounts: the edit dialog of the selected account. Also opened by Enter and a double-click.</summary>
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

        var answer = MessageBox.Show(this, Lang.Format(Strings.RemoveAccountConfirm, _accountList[i].Describe()),
            Strings.RemoveAccountTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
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
        /// <summary>
        /// Highest tab area at 100 % scaling. With the buttons, padding and title bar the window stays within
        /// 700 px, whatever the language or the fonts of the PC. A taller tab scrolls instead.
        /// </summary>
        private const int MaxLogicalHeight = 560;

        public override Size GetPreferredSize(Size proposedSize)
        {
            var content = Size.Empty;
            foreach (TabPage page in TabPages)
            {
                page.AutoScroll = true;
                var size = page.Controls.Count == 0 ? Size.Empty : page.Controls[0].GetPreferredSize(Size.Empty) + page.Padding.Size;
                content = new Size(Math.Max(content.Width, size.Width), Math.Max(content.Height, size.Height));
            }

            // Tab headers and borders: the difference between the control and its page area.
            var preferred = content + (Size - DisplayRectangle.Size);
            var limit = LogicalToDeviceUnits(MaxLogicalHeight);
            if (IsHandleCreated)
            {
                limit = Math.Min(limit, (int)(Screen.FromControl(this).WorkingArea.Height * 0.75));
            }

            if (preferred.Height > limit)
            {
                // Room for the vertical scroll bar, so no field is covered.
                preferred = new Size(preferred.Width + SystemInformation.VerticalScrollBarWidth, limit);
            }

            return preferred;
        }
    }
}

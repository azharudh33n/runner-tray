namespace RunnerTray;

/// <summary>What the welcome window needs from the app. Demo mode and UI tests pass made-up versions.</summary>
/// <param name="DetectSignIn">Finds the token RunnerTray would use now.</param>
/// <param name="SignIn">Shows "Sign in with GitHub" over the given window. True when the user signed in.</param>
/// <param name="LoadOwners">Reads the signed-in user and their organizations.</param>
/// <param name="Startup">Start with Windows now (on after a new install).</param>
/// <param name="CurrentOwner">The owner in the settings now. Empty: the signed-in user.</param>
internal sealed record WelcomeOptions(
    Func<CancellationToken, Task<TokenKind>> DetectSignIn,
    Func<IWin32Window, bool> SignIn,
    Func<CancellationToken, Task<OwnerList>> LoadOwners,
    StartupState Startup,
    string CurrentOwner)
{
    /// <summary>The organization's Start with Windows policy: the check box shows it and cannot be changed. Null: none.</summary>
    public bool? StartupPolicy { get; init; }

    /// <summary>The check box as the window shows it at first. Closing with Done or Skip applies only a change from this.</summary>
    public bool StartWithWindows => StartupOffer.IsChecked(Startup, StartupPolicy);

    /// <summary>Opens the account dialog for a GitHub Enterprise Server account over the given window. True when added. Null: no link.</summary>
    public Func<IWin32Window, bool>? AddEnterpriseAccount { get; init; }

    /// <summary>The repositories in the settings now, shown in the Repositories box. Empty: none.</summary>
    public IReadOnlyList<string> CurrentRepos { get; init; } = Array.Empty<string>();
}

/// <summary>
/// First start: sign in, choose what to watch, Start with Windows, on one small window. It is the setup step of the
/// install: Setup.exe has no options page and starts RunnerTray when it finishes.
/// Done saves the choices and opens the panel; Skip keeps the defaults. Until the user is signed in, step 2 and
/// Done are off and Sign in is the default button (see <see cref="WelcomeSteps"/>). The Start with Windows check box
/// works at all times, and Done and Skip both apply it. Standard controls with system colours, so the keyboard,
/// Narrator and high contrast work as in any Windows dialog.
/// </summary>
internal sealed class WelcomeForm : Form
{
    private static string OwnAccount => Strings.YourAccount;

    private readonly WelcomeOptions _options;
    private readonly Label _status;
    private readonly Button _signIn;
    private readonly Button _useCli;
    private readonly ComboBox _owner = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox _repos = new();
    private readonly CheckBox _startup = new() { AutoSize = true };
    private readonly CancellationTokenSource _cts = new();
    private readonly TableLayoutPanel _watch;
    private readonly Button _done;
    private TokenKind _kind = TokenKind.None;
    private bool _cliChosen;
    private bool _enterpriseAdded;

    public WelcomeForm(WelcomeOptions options)
    {
        _options = options;

        Text = Strings.WelcomeTitle;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Font = new Font(Theme.UiFont, 10f * Theme.TextScale);
        Padding = new Padding(20);
        Icon = AppIcon.Value;
        var bold = new Font(Font, FontStyle.Bold);
        var width = Theme.Scaled(460);

        Label Heading(string text) => new()
        {
            Text = text, AutoSize = true, Font = bold, Margin = new Padding(0, 14, 0, 4), AccessibleRole = AccessibleRole.StaticText,
        };

        var intro = new Label
        {
            AutoSize = true, MaximumSize = new Size(width, 0),
            Text = Strings.WelcomeIntro,
        };

        _status = new Label
        {
            AutoSize = true, MaximumSize = new Size(width, 0), Margin = new Padding(0, 0, 0, 6),
            Text = Strings.CheckingSignIn, AccessibleRole = AccessibleRole.StatusBar,
        };
        _signIn = new Button { AutoSize = true, Text = Strings.WelcomeSignIn, Padding = new Padding(8, 2, 8, 2) };
        _signIn.Click += async (_, _) => await SignInAsync();
        _useCli = new Button { AutoSize = true, Text = Strings.WelcomeUseCli, Visible = false, Padding = new Padding(8, 2, 8, 2) };
        _useCli.Click += async (_, _) =>
        {
            _useCli.Visible = false;
            _cliChosen = true;
            SyncSteps();
            await LoadOwnersAsync();
        };
        var signInButtons = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty };
        signInButtons.Controls.AddRange(new Control[] { _signIn, _useCli });

        var grid = _watch = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Margin = Padding.Empty };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Theme.Scaled(300)));
        void Row(string label, Control field)
        {
            grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 12, 6) });
            field.AccessibleName = Lang.PlainLabel(label);
            field.Dock = DockStyle.Fill;
            grid.Controls.Add(field);
        }

        Row(Strings.WelcomeWatch, _owner);
        Row(Strings.WelcomeRepos, _repos);
        var reposHint = Strings.ReposHint;
        _repos.AccessibleDescription = reposHint;
        grid.Controls.Add(new Label());
        grid.Controls.Add(new Label { Text = reposHint, AutoSize = true, ForeColor = SystemColors.GrayText, MaximumSize = new Size(Theme.Scaled(300), 0), Margin = new Padding(3, 0, 0, 4) });
        // The settings now are shown until the user changes them, also before (or without) the organizations
        // loading: a reinstall that kept its settings, or a preset from IT, must not lose its owner or repositories.
        _owner.Items.Add(new OwnerItem("", OwnAccount));
        if (options.CurrentOwner.Length > 0)
        {
            _owner.Items.Add(new OwnerItem(options.CurrentOwner, options.CurrentOwner));
        }

        _owner.SelectedIndex = _owner.Items.Count - 1;
        _repos.Text = string.Join(", ", options.CurrentRepos);

        // Start with Windows: the most visible choice (bold), with a note under it. Not GitHub-related, so it works
        // before the sign-in. The organization's policy: shown, cannot be changed.
        _startup.Text = Strings.WelcomeStartupBox;
        _startup.Font = bold;
        _startup.Margin = new Padding(0, 2, 0, 0);
        _startup.Checked = options.StartWithWindows;
        _startup.Enabled = options.StartupPolicy is null;
        var startupNote = new Label
        {
            AutoSize = true, MaximumSize = new Size(width - Theme.Scaled(20), 0), ForeColor = SystemColors.GrayText,
            Margin = new Padding(20, 0, 0, 0),
            Text = options.StartupPolicy is not null ? PolicySettings.Note
                : options.Startup == StartupState.DisabledInWindows ? Strings.StartupDisabledNote
                : Strings.WelcomeStartupNote,
        };
        _startup.AccessibleDescription = startupNote.Text;

        // A work account on a GitHub Enterprise Server: the account dialog. Its own section shows in the panel.
        var enterprise = new LinkLabel
        {
            Text = Strings.AddEnterprise, AutoSize = true, Margin = new Padding(0, 8, 0, 0), Visible = options.AddEnterpriseAccount is not null,
            AccessibleDescription = Strings.AddEnterpriseDescription,
        };
        enterprise.LinkClicked += (_, _) =>
        {
            if (_options.AddEnterpriseAccount?.Invoke(this) == true)
            {
                enterprise.Text = Strings.EnterpriseAdded;
                _enterpriseAdded = true;
                SyncSteps();
            }
        };

        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, Margin = new Padding(0, 16, 0, 0) };
        var done = _done = new Button { Text = Strings.Done, AutoSize = true, DialogResult = DialogResult.OK };
        var skip = new Button { Text = Strings.Skip, AutoSize = true, DialogResult = DialogResult.Cancel };
        skip.AccessibleDescription = Strings.SkipDescription;
        done.AccessibleDescription = Strings.DoneDescription;
        buttons.Controls.AddRange(new Control[] { done, skip });
        CancelButton = skip;

        var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };
        layout.Controls.AddRange(new Control[]
        {
            intro,
            Heading(Strings.StepSignIn), _status, signInButtons,
            Heading(Strings.StepWatch), grid, enterprise,
            Heading(Strings.StepStartup), _startup, startupNote,
            buttons,
        });
        Controls.Add(layout);
        ActiveControl = _signIn;
        SyncSteps();
    }

    /// <summary>
    /// Step 2 and Done follow the sign-in: off until RunnerTray can read GitHub, with Sign in as the default
    /// button; then Done is the default. Skip always works.
    /// </summary>
    private void SyncSteps()
    {
        var finish = WelcomeSteps.CanFinish(_kind, _cliChosen, _enterpriseAdded);
        _watch.Enabled = WelcomeSteps.CanChooseWatch(_kind, _cliChosen);
        _done.Enabled = finish;
        AcceptButton = finish ? _done : _signIn;
    }

    /// <summary>The chosen owner. Empty: the signed-in user's own account.</summary>
    public string ChosenOwner => _owner.SelectedItem is OwnerItem item ? item.Owner : "";

    /// <summary>The repositories typed, if any.</summary>
    public IReadOnlyList<string> Repos =>
        _repos.Text.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public bool StartWithWindows => _startup.Checked;

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        await DetectAsync();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _cts.Cancel();
        _cts.Dispose();
        base.OnFormClosed(e);
    }

    private async Task DetectAsync()
    {
        TokenKind kind;
        try
        {
            kind = await _options.DetectSignIn(_cts.Token);
        }
        catch (OperationCanceledException)
        {
            return; // window closed
        }

        _kind = kind;
        SyncSteps();
        switch (kind)
        {
            case TokenKind.SignedIn:
                _signIn.Text = Strings.SignInAgain;
                await LoadOwnersAsync();
                break;
            case TokenKind.Environment:
                SetStatus(Strings.WelcomeEnvToken);
                await LoadOwnersAsync();
                break;
            case TokenKind.GitHubCli:
                _useCli.Visible = true;
                SetStatus(Strings.WelcomeCliSignedIn);
                break;
            default:
                SetStatus(Strings.WelcomeNotSignedIn);
                break;
        }
    }

    private async Task SignInAsync()
    {
        if (!_options.SignIn(this))
        {
            _signIn.Focus();
            return;
        }

        _useCli.Visible = false;
        _signIn.Text = Strings.SignInAgain;
        _kind = TokenKind.SignedIn;
        SyncSteps();
        await LoadOwnersAsync();
    }

    private async Task LoadOwnersAsync()
    {
        SetStatus(Strings.ReadingOrganizations);
        _owner.Enabled = false;
        try
        {
            var list = await _options.LoadOwners(_cts.Token);
            var current = _options.CurrentOwner;
            _owner.Items.Clear();
            foreach (var choice in list.Owners)
            {
                var yours = string.Equals(choice.Login, list.Login, StringComparison.OrdinalIgnoreCase);
                _owner.Items.Add(new OwnerItem(yours ? "" : choice.Login, choice.Label(yours)));
            }

            var match = _owner.Items.Cast<OwnerItem>().ToList().FindIndex(i => string.Equals(i.Owner, current, StringComparison.OrdinalIgnoreCase));
            if (match < 0 && current.Length > 0)
            {
                match = _owner.Items.Add(new OwnerItem(current, current)); // not one of the user's organizations: kept as set
            }

            _owner.SelectedIndex = Math.Max(0, match);
            var orgs = list.Owners.Count - 1;
            SetStatus(orgs == 0
                ? Lang.Format(Strings.SignedInWatchesAccount, list.Login)
                : Lang.Plural(orgs, Strings.SignedInChooseOne, Strings.SignedInChooseOther, list.Login));
            _owner.Focus();
        }
        catch (OperationCanceledException)
        {
            // Window closed.
        }
        catch (GitHubException ex)
        {
            Log.Warn($"Welcome: reading organizations failed ({ex.Kind}): {ex.Message}");
            if (ex.Kind == FailureKind.SignInRequired && !IsDisposed)
            {
                _kind = TokenKind.None; // the token does not work: sign in first
                _cliChosen = false;
                SyncSteps();
            }

            SetStatus(ex.Kind == FailureKind.SignInRequired
                ? Strings.WelcomeNotSignedIn
                : Strings.CouldNotReadOrgs);
        }
        catch (Exception ex)
        {
            // Unexpected data must not close the welcome window; the user can still choose Done or Skip.
            Log.Error("Welcome: reading organizations failed", ex);
            SetStatus(Strings.CouldNotReadOrgs);
        }
        finally
        {
            if (!IsDisposed) _owner.Enabled = true;
        }
    }

    private void SetStatus(string text)
    {
        if (IsDisposed)
        {
            return;
        }

        _status.Text = text;
        // Screen readers announce the new status (WCAG 4.1.3 Status messages).
        if (_status.IsHandleCreated)
        {
            _status.AccessibilityObject.RaiseAutomationNotification(
                System.Windows.Forms.Automation.AutomationNotificationKind.Other,
                System.Windows.Forms.Automation.AutomationNotificationProcessing.ImportantMostRecent, text);
        }
    }

    /// <summary>One entry of the Watch list. The text is what the list shows and screen readers say.</summary>
    private sealed record OwnerItem(string Owner, string Text)
    {
        public override string ToString() => Text;
    }
}

namespace RunnerTray;

/// <summary>What the welcome window needs from the app. Demo mode and UI tests pass made-up versions.</summary>
/// <param name="DetectSignIn">Finds the token RunnerTray would use now.</param>
/// <param name="SignIn">Shows "Sign in with GitHub" over the given window. True when the user signed in.</param>
/// <param name="LoadOwners">Reads the signed-in user and their organizations.</param>
/// <param name="StartWithWindows">True when Start with Windows is on now.</param>
/// <param name="CurrentOwner">The owner in the settings now. Empty: the signed-in user.</param>
internal sealed record WelcomeOptions(
    Func<CancellationToken, Task<TokenKind>> DetectSignIn,
    Func<IWin32Window, bool> SignIn,
    Func<CancellationToken, Task<OwnerList>> LoadOwners,
    bool StartWithWindows,
    string CurrentOwner)
{
    /// <summary>Opens the account dialog for a GitHub Enterprise Server account over the given window. True when added. Null: no link.</summary>
    public Func<IWin32Window, bool>? AddEnterpriseAccount { get; init; }
}

/// <summary>
/// First start: sign in, choose what to watch, Start with Windows, on one small window.
/// Done saves the choices and opens the panel; Skip keeps the defaults. Standard controls with system
/// colours, so the keyboard, Narrator and high contrast work as in any Windows dialog.
/// </summary>
internal sealed class WelcomeForm : Form
{
    private const string OwnAccount = "Your account";

    private readonly WelcomeOptions _options;
    private readonly Label _status;
    private readonly Button _signIn;
    private readonly Button _useCli;
    private readonly ComboBox _owner = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox _repos = new();
    private readonly CheckBox _startup = new() { AutoSize = true };
    private readonly CancellationTokenSource _cts = new();

    public WelcomeForm(WelcomeOptions options)
    {
        _options = options;

        Text = "Welcome to RunnerTray";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Font = new Font("Segoe UI", 10f * Theme.TextScale);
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
            Text = "RunnerTray shows your GitHub Actions runs and runners in the taskbar corner. Three short steps, then you see your runs.",
        };

        _status = new Label
        {
            AutoSize = true, MaximumSize = new Size(width, 0), Margin = new Padding(0, 0, 0, 6),
            Text = "Checking your sign-in…", AccessibleRole = AccessibleRole.StatusBar,
        };
        _signIn = new Button { AutoSize = true, Text = "&Sign in with GitHub…", Padding = new Padding(8, 2, 8, 2) };
        _signIn.Click += async (_, _) => await SignInAsync();
        _useCli = new Button { AutoSize = true, Text = "Use the GitHub &CLI sign-in", Visible = false, Padding = new Padding(8, 2, 8, 2) };
        _useCli.Click += async (_, _) =>
        {
            _useCli.Visible = false;
            await LoadOwnersAsync();
        };
        var signInButtons = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty };
        signInButtons.Controls.AddRange(new Control[] { _signIn, _useCli });

        var grid = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Margin = Padding.Empty };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Theme.Scaled(300)));
        void Row(string label, Control field)
        {
            grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 12, 6) });
            field.AccessibleName = label.Replace("&", "", StringComparison.Ordinal).TrimEnd(':');
            field.Dock = DockStyle.Fill;
            grid.Controls.Add(field);
        }

        Row("&Watch:", _owner);
        Row("&Repositories (optional):", _repos);
        const string reposHint = "Comma-separated names. Empty: all with recent pushes.";
        _repos.AccessibleDescription = reposHint;
        grid.Controls.Add(new Label());
        grid.Controls.Add(new Label { Text = reposHint, AutoSize = true, ForeColor = SystemColors.GrayText, MaximumSize = new Size(Theme.Scaled(300), 0), Margin = new Padding(3, 0, 0, 4) });
        _owner.Items.Add(new OwnerItem("", OwnAccount));
        _owner.SelectedIndex = 0;

        // The state in words too, so on and off never look alike.
        _startup.Checked = options.StartWithWindows;
        _startup.CheckedChanged += (_, _) => SyncStartupText();
        _startup.AccessibleDescription = "RunnerTray starts when you sign in to Windows.";
        SyncStartupText();

        // A work account on a GitHub Enterprise Server: the account dialog. Its own section shows in the panel.
        var enterprise = new LinkLabel
        {
            Text = "Add a GitHub &Enterprise Server account", AutoSize = true, Margin = new Padding(0, 8, 0, 0), Visible = options.AddEnterpriseAccount is not null,
            AccessibleDescription = "Watch a work account on your company's GitHub server too. It gets its own section in the panel.",
        };
        enterprise.LinkClicked += (_, _) =>
        {
            if (_options.AddEnterpriseAccount?.Invoke(this) == true)
            {
                enterprise.Text = "GitHub Enterprise Server account added. Add &another";
            }
        };

        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, Margin = new Padding(0, 16, 0, 0) };
        var done = new Button { Text = "&Done", AutoSize = true, DialogResult = DialogResult.OK };
        var skip = new Button { Text = "S&kip", AutoSize = true, DialogResult = DialogResult.Cancel };
        skip.AccessibleDescription = "Closes this window and keeps the default settings.";
        done.AccessibleDescription = "Saves your choices and opens the panel.";
        buttons.Controls.AddRange(new Control[] { done, skip });
        AcceptButton = done;
        CancelButton = skip;

        var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };
        layout.Controls.AddRange(new Control[]
        {
            intro,
            Heading("1. Sign in"), _status, signInButtons,
            Heading("2. Choose what to watch"), grid, enterprise,
            Heading("3. Start with Windows"), _startup,
            buttons,
        });
        Controls.Add(layout);
        ActiveControl = _signIn;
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

        switch (kind)
        {
            case TokenKind.SignedIn:
                _signIn.Text = "&Sign in again…";
                await LoadOwnersAsync();
                break;
            case TokenKind.Environment:
                SetStatus("RunnerTray uses the GITHUB_TOKEN environment variable. You can also sign in with GitHub.");
                await LoadOwnersAsync();
                break;
            case TokenKind.GitHubCli:
                _useCli.Visible = true;
                SetStatus("The GitHub CLI (gh) is signed in. Use it, or sign in with GitHub for read-only access.");
                break;
            default:
                SetStatus("Not signed in yet. Sign in with GitHub: you copy a code and approve on github.com.");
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
        _signIn.Text = "&Sign in again…";
        await LoadOwnersAsync();
    }

    private async Task LoadOwnersAsync()
    {
        SetStatus("Reading your organizations…");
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
            _owner.SelectedIndex = Math.Max(0, match);
            var orgs = list.Owners.Count - 1;
            SetStatus(orgs == 0
                ? $"Signed in as {list.Login}. RunnerTray watches your account."
                : $"Signed in as {list.Login}. Choose your account or one of your {orgs} organization{(orgs == 1 ? "" : "s")}.");
            _owner.Focus();
        }
        catch (OperationCanceledException)
        {
            // Window closed.
        }
        catch (GitHubException ex)
        {
            Log.Warn($"Welcome: reading organizations failed ({ex.Kind}): {ex.Message}");
            SetStatus(ex.Kind == FailureKind.SignInRequired
                ? "Not signed in yet. Sign in with GitHub: you copy a code and approve on github.com."
                : "Could not read your organizations. You can choose an owner later in Settings.");
        }
        catch (Exception ex)
        {
            // Unexpected data must not close the welcome window; the user can still choose Done or Skip.
            Log.Error("Welcome: reading organizations failed", ex);
            SetStatus("Could not read your organizations. You can choose an owner later in Settings.");
        }
        finally
        {
            if (!IsDisposed) _owner.Enabled = true;
        }
    }

    private void SyncStartupText() => _startup.Text = _startup.Checked ? "S&tart with Windows: on" : "S&tart with Windows: off";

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

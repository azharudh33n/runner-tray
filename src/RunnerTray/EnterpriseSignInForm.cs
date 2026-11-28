namespace RunnerTray;

/// <summary>
/// Sign in to a GitHub Enterprise Server, where the RunnerTray GitHub App does not exist. Three ways: the
/// GitHub CLI sign-in of that server, a personal access token the user pastes (kept in Windows Credential
/// Manager), or "Sign in with GitHub" with an app an administrator registered on the server.
/// </summary>
internal sealed class EnterpriseSignInForm : Form
{
    /// <summary>The read-only permissions a token needs, as the dialog and the README list them.</summary>
    public const string TokenScopes =
        "Read-only is enough. Fine-grained token: Actions (read), Metadata (read), Pull requests (read) and Checks (read) "
        + "on the repositories, and the organization permission Self-hosted runners (read) to see runners. Classic token: "
        + "repo, and admin:org only to see the organization's runners. RunnerTray never changes anything.";

    private readonly TextBox _token = new() { UseSystemPasswordChar = true };

    /// <param name="account">The account on the server.</param>
    /// <param name="canUseApp">True when the account has the client ID of an app on the server.</param>
    public EnterpriseSignInForm(AccountConfig account, bool canUseApp)
    {
        Text = "Sign in to GitHub Enterprise Server - RunnerTray";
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
        var width = Theme.Scaled(440);
        var bold = new Font(Font, FontStyle.Bold);
        var host = account.Host;

        Label Para(string text, bool heading = false) => new()
        {
            Text = text, AutoSize = true, MaximumSize = new Size(width, 0), UseMnemonic = false,
            Font = heading ? bold : Font, Margin = heading ? new Padding(0, 12, 0, 4) : new Padding(0, 0, 0, 6),
            AccessibleRole = AccessibleRole.StaticText,
        };

        var intro = Para($"Choose how RunnerTray signs in to {host} for {account.DisplayName}. The RunnerTray GitHub App is on github.com only.");

        // 1. GitHub CLI.
        var cliCommand = $"gh auth login --hostname {host}";
        var copy = new Button { Text = "&Copy the command", AutoSize = true };
        copy.AccessibleDescription = $"Copies {cliCommand}. Run it in a terminal, then RunnerTray uses that sign-in.";
        copy.Click += (_, _) =>
        {
            Clipboard.SetText(cliCommand);
            copy.Text = "Copied";
        };

        // 2. A token.
        var tokenLabel = new Label { Text = "&Token:", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 6) };
        _token.AccessibleName = "Personal access token";
        _token.AccessibleDescription = TokenScopes;
        _token.Width = Theme.Scaled(300);
        var tokenRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        tokenRow.Controls.AddRange(new Control[] { tokenLabel, _token });
        var create = new LinkLabel { Text = $"Create a token on {host}", AutoSize = true, Margin = new Padding(0, 0, 0, 6) };
        create.LinkClicked += (_, _) => Proc.OpenPage(GitHubHosts.NewTokenPage(host));
        var save = new Button { Text = "&Save token", AutoSize = true };
        save.Click += (_, _) => SaveToken();

        // 3. The administrator's app.
        var app = new Button { Text = "Sign in with &GitHub…", AutoSize = true, Enabled = canUseApp };
        app.Click += (_, _) =>
        {
            UseApp = true;
            DialogResult = DialogResult.OK;
        };
        var appNote = canUseApp
            ? "Uses the app your administrator registered on the server. You copy a code and approve on the server."
            : "Needs the client ID of an app your administrator registered on the server. Add it in Settings, Edit account.";
        app.AccessibleDescription = appNote;

        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, Margin = new Padding(0, 12, 0, 0) };
        buttons.Controls.Add(cancel);
        CancelButton = cancel;
        AcceptButton = save;

        var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };
        layout.Controls.AddRange(new Control[]
        {
            intro,
            Para("GitHub CLI", heading: true),
            Para($"If you use the GitHub CLI, sign in to the server with: {cliCommand}. RunnerTray then uses that sign-in."),
            copy,
            Para("Personal access token", heading: true),
            Para(TokenScopes),
            tokenRow, create, save,
            Para("Your administrator's app", heading: true),
            Para(appNote),
            app,
            buttons,
        });
        Controls.Add(layout);
        ActiveControl = _token;
    }

    /// <summary>The token the user pasted, or null.</summary>
    public string? PastedToken { get; private set; }

    /// <summary>True when the user chose "Sign in with GitHub" with the administrator's app.</summary>
    public bool UseApp { get; private set; }

    private void SaveToken()
    {
        var token = _token.Text.Trim();
        if (token.Length == 0 || token.Any(char.IsWhiteSpace))
        {
            MessageBox.Show(this, "Paste the whole token, without spaces.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _token.Focus();
            return;
        }

        PastedToken = token;
        DialogResult = DialogResult.OK;
    }
}

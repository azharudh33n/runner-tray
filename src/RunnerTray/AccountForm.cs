namespace RunnerTray;

/// <summary>
/// Add or edit one account: its name, server (github.com or a GitHub Enterprise Server), owner, repositories
/// and filters. Standard controls with system colours; every field has a visible label that is also its
/// accessible name.
/// </summary>
internal sealed class AccountForm : Form
{
    private readonly AccountConfig _account;
    private readonly TextBox _name = new();
    private readonly TextBox _host = new();
    private readonly TextBox _owner = new();
    private readonly TextBox _repos = new();
    private readonly TextBox _branches = new();
    private readonly CheckBox _onlyMine = new() { Text = "Only &my runs", AutoSize = true };
    private readonly TextBox _pinned = new();
    private readonly TextBox _clientId = new();
    private readonly PolicySettings _policy;

    /// <param name="account">The account to edit, or a new one (<see cref="AccountConfig.Create"/>).</param>
    /// <param name="adding">True for a new account: the title says "Add account".</param>
    /// <param name="viewerLogin">The signed-in user of this account, for the Only my runs note. Null: not known.</param>
    /// <param name="policy">The organization's policies: AllowedHosts limits the servers.</param>
    /// <param name="policyAccount">True for the first github.com account, whose owner and repositories the Owner and Repos policies set.</param>
    public AccountForm(AccountConfig account, bool adding, string? viewerLogin = null, PolicySettings? policy = null, bool policyAccount = false)
    {
        _account = account.Clone();
        _policy = policy ?? PolicySettings.None;
        var ownerSet = policyAccount && _policy.Owner is not null;
        var reposSet = policyAccount && _policy.Repos is not null;

        Text = adding ? "Add account - RunnerTray" : "Edit account - RunnerTray";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Font = new Font("Segoe UI", 9.5f * Theme.TextScale);
        Padding = new Padding(16);
        Icon = AppIcon.Value;

        var grid = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Dock = DockStyle.Top };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Theme.Scaled(300)));

        void Row(string label, Control field, string? hint = null)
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

        Row("&Name:", _name, "Shown in the panel and in notifications, for example Work. Empty: the owner.");
        Row("&Server:", _host, _policy.AllowedHosts is { } allowed
            ? $"Your organization allows only these servers: {string.Join(", ", allowed)}."
            : "github.com, or the address of your GitHub Enterprise Server, for example github.example.com.");
        Row("&Owner:", _owner, ownerSet ? PolicySettings.Note : "User or organization. Empty: your own account.");
        Row("&Repositories:", _repos, reposSet ? PolicySettings.Note : "Comma-separated names. Empty: all with recent pushes.");
        _owner.Enabled = !ownerSet;
        _repos.Enabled = !reposSet;
        Row("&Branches:", _branches, "Comma-separated. * matches any text, for example main, release/*. Empty: all.");
        _onlyMine.Margin = new Padding(0, 4, 0, 4);
        grid.Controls.Add(_onlyMine);
        grid.SetColumnSpan(_onlyMine, 2);
        var mineNote = string.IsNullOrEmpty(viewerLogin)
            ? "RunnerTray does not know your GitHub login yet, so all runs are shown."
            : $"Runs started by {viewerLogin}.";
        _onlyMine.AccessibleDescription = mineNote;
        var note = new Label { Text = mineNote, AutoSize = true, ForeColor = SystemColors.GrayText, MaximumSize = new Size(Theme.Scaled(460), 0), Margin = new Padding(20, 0, 0, 6) };
        grid.Controls.Add(note);
        grid.SetColumnSpan(note, 2);
        Row("Pi&nned repositories:", _pinned, "Comma-separated names. Their runs come first.");
        Row("&Client ID:", _clientId, "GitHub Enterprise Server only, optional: the client ID of a GitHub App or OAuth app your administrator registered, for Sign in with GitHub. Without it, use the GitHub CLI or a token.");
        _host.TextChanged += (_, _) => SyncClientId();

        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, Margin = new Padding(0, 12, 0, 0) };
        var ok = new Button { Text = "OK", AutoSize = true };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        ok.Click += (_, _) => Accept();
        buttons.Controls.AddRange(new Control[] { cancel, ok });
        AcceptButton = ok;
        CancelButton = cancel;

        var root = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };
        root.Controls.Add(grid);
        root.Controls.Add(buttons);
        Controls.Add(root);
        ActiveControl = adding ? _host : _owner;

        _name.Text = _account.Name;
        _host.Text = _account.Host;
        _owner.Text = _account.Owner;
        _repos.Text = string.Join(", ", _account.Repos);
        _branches.Text = string.Join(", ", _account.BranchFilter);
        _onlyMine.Checked = _account.OnlyMyRuns;
        _pinned.Text = string.Join(", ", _account.PinnedRepos);
        _clientId.Text = _account.ClientId;
        SyncClientId();
    }

    /// <summary>The edited account, cleaned. Same <see cref="AccountConfig.Id"/> as the one given.</summary>
    public AccountConfig Result => _account;

    /// <summary>The client ID is only for a GitHub Enterprise Server: github.com uses the RunnerTray app.</summary>
    private void SyncClientId() => _clientId.Enabled = !GitHubHosts.IsDotCom(GitHubHosts.Normalize(_host.Text) is { Length: > 0 } h ? h : null);

    private void Accept()
    {
        var host = _host.Text.Trim().Length == 0 ? GitHubHosts.DotCom : GitHubHosts.Normalize(_host.Text);
        if (host.Length == 0)
        {
            MessageBox.Show(this, "Type github.com, or the address of your GitHub Enterprise Server, for example github.example.com.",
                Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _host.Focus();
            return;
        }

        if (AppConfig.HostRefused(_policy, host) is { } refused)
        {
            MessageBox.Show(this, refused, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _host.Focus();
            return;
        }

        _account.Name = _name.Text;
        _account.Host = host;
        _account.Owner = _owner.Text;
        _account.Repos = Split(_repos.Text);
        _account.BranchFilter = Split(_branches.Text);
        _account.OnlyMyRuns = _onlyMine.Checked;
        _account.PinnedRepos = Split(_pinned.Text);
        _account.ClientId = GitHubHosts.IsDotCom(host) ? "" : _clientId.Text;
        _account.Normalize();
        DialogResult = DialogResult.OK;
    }

    private static List<string> Split(string text) =>
        text.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
}

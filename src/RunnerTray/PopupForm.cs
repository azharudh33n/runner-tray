using System.Runtime.InteropServices;

namespace RunnerTray;

/// <summary>The panel that opens above the tray icon.</summary>
internal sealed class PopupForm : Form
{
    private readonly Label _title;
    private readonly Label _status;
    private readonly Button _refresh;
    private readonly Button _searchButton;
    private readonly PictureBox? _brand;
    private readonly TableLayoutPanel _searchBar;
    private readonly Panel _searchBorder;
    private readonly TextBox _search;
    private readonly SummaryControl _summary;
    private readonly Banner _banner;
    private readonly Panel _viewport;
    private readonly FlowLayoutPanel _list;
    private readonly System.Windows.Forms.Timer _tick;
    private readonly ToolTip _tips = new() { ShowAlways = true, AutoPopDelay = 15000 };
    private readonly ToolTip _headerTips = new() { ShowAlways = true, AutoPopDelay = 15000 };

    private readonly List<RowControl> _noticeRows = new();
    private readonly ScrollHint _scrollHint;

    // The focused row during a rebuild: it stays in the list when the refresh has the same row, so screen readers
    // do not read it again and the focus does not move. -1: not placed yet.
    private RowControl? _keep;
    private int _keepAt = -1;
    private bool _keepChanged;
    private IReadOnlyList<PanelSection> _sections = Array.Empty<PanelSection>();
    private IReadOnlyList<LocalJob> _local = Array.Empty<LocalJob>();
    private bool _hidePassing;
    private long? _expandedRun;
    private JobsResult? _expandedJobs;
    private RunInfo? _jobsReadFor;
    private RunDetails? _details;
    private int _jobsLoad;
    private string _groupBy = RunGroupings.None;
    private bool _compactRows;
    private int _matches;

    public event EventHandler? RefreshRequested;

    /// <summary>
    /// Reads the jobs of a run when the user expands its row; never during a refresh.
    /// Null: run details are not available (screenshots, self-test).
    /// </summary>
    public Func<RunInfo, CancellationToken, Task<JobsResult>>? JobsLoader { get; set; }

    /// <summary>The user chose the action in the banner (sign in, install, retry, ...).</summary>
    public event EventHandler<BannerAction>? BannerActionRequested;

    /// <summary>Problem with config.json, shown in the banner until fixed.</summary>
    public string? ConfigError { get; set; }

    public DateTime LastHidden { get; private set; }

    /// <summary>Leave passing runs out of the Recent runs list. The summary line still counts them.</summary>
    public bool HidePassingRuns
    {
        get => _hidePassing;
        set
        {
            if (_hidePassing == value) return;
            _hidePassing = value;
            if (_sections.Count > 0) Rebuild();
        }
    }

    /// <summary>Line under Recent runs when the branch or my-runs filter hid runs, for example "Filtered: branch main". Null: none.</summary>
    /// <remarks>For <see cref="ShowSnapshot"/>; each <see cref="PanelSection"/> has its own.</remarks>
    public string? FilterNote { get; set; }

    /// <summary>The account the banner's action is for (sign in, install, authorize).</summary>
    public string BannerAccountId { get; private set; } = AccountConfig.DefaultId;

    /// <summary>Hide when the popup loses focus (off for screenshots).</summary>
    public bool AutoHide { get; set; } = true;

    /// <summary>Runs that wait longer than this for a runner are counted in the runner summary. 0: not counted.</summary>
    public int RunnerWaitingMinutes { get; set; } = 10;

    // ---------- pull requests ----------

    private readonly Dictionary<string, PullRequestResult> _pullRequests = new(StringComparer.Ordinal); // per account ID
    private bool _pullRequestsCollapsed;
    private AccessProblem? _pullRequestHint;
    private bool _pullRequestHintSeen;

    /// <summary>The user opened or closed the My pull requests section. The new value: true when closed.</summary>
    public event EventHandler<bool>? PullRequestsCollapsedChanged;

    /// <summary>The My pull requests section is closed.</summary>
    public bool PullRequestsCollapsed
    {
        get => _pullRequestsCollapsed;
        set
        {
            if (_pullRequestsCollapsed == value) return;
            _pullRequestsCollapsed = value;
            if (_sections.Count > 0) Rebuild();
        }
    }

    /// <summary>
    /// Why pull requests cannot be read (a missing permission). Shown once in the banner, when no other banner
    /// shows: it goes away after the panel was open with it. Null: none.
    /// </summary>
    public AccessProblem? PullRequestHint
    {
        get => _pullRequestHint;
        set
        {
            _pullRequestHint = value;
            _pullRequestHintSeen = false;
            if (_sections.Count > 0) UpdateBanner(_sections);
        }
    }

    /// <summary>Shows My pull requests below Recent runs. Null or no pull requests: the section is hidden.</summary>
    /// <param name="result">The pull requests, or null to hide them.</param>
    /// <param name="accountId">The account they belong to: each account shows its own below its runs. Default: the first account.</param>
    public void ShowPullRequests(PullRequestResult? result, string accountId = AccountConfig.DefaultId)
    {
        if (result is null) _pullRequests.Remove(accountId);
        else _pullRequests[accountId] = result;
        if (_sections.Count > 0) Rebuild();
    }

    public PopupForm()
    {
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        KeyPreview = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Theme.Bg;
        ForeColor = Theme.Fg;
        Font = Theme.Body;
        ClientSize = new Size(Theme.Scaled(480), Theme.Scaled(640));
        Text = "RunnerTray";
        AccessibleName = Strings.PanelName;

        // Header: title and refresh button, then status line, then summary. Sizes follow the text.
        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, RowCount = 3,
            BackColor = Theme.Bg, Padding = new Padding(14, 10, 10, 6), TabIndex = 0,
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        // A long owner name ends with "…"; the full title is in the tooltip and the accessible name.
        _title = new Label
        {
            Text = "RunnerTray", Font = Theme.Title, AutoSize = false, AutoEllipsis = true, UseMnemonic = false, ForeColor = Theme.Fg,
            Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0, 2, 0, 0), AccessibleName = "RunnerTray",
        };
        _title.Height = _title.PreferredHeight;

        // The RunnerTray mark, then the title, side by side. The title gets the room the buttons leave.
        var titleRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty, BackColor = Theme.Bg,
        };
        titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        if (BrandMark(LogicalToDeviceUnits(Theme.Scaled(24))) is { } mark)
        {
            _brand = new PictureBox
            {
                Image = mark, SizeMode = PictureBoxSizeMode.AutoSize, Margin = new Padding(0, 4, 8, 0),
                AccessibleRole = AccessibleRole.Graphic, AccessibleName = Strings.LogoName,
            };
            titleRow.Controls.Add(_brand, 0, 0);
        }

        titleRow.Controls.Add(_title, 1, 0);
        // Three square icon buttons, so a long owner name keeps as much room as it can.
        var buttonSize = LogicalToDeviceUnits(Theme.Scaled(30));
        _searchButton = IconButton("", Strings.SearchRunsTip, buttonSize);
        _searchButton.Click += (_, _) => OpenSearch();
        var settings = IconButton("", Strings.SettingsButton, buttonSize);
        settings.Click += (_, _) => BannerActionRequested?.Invoke(this, BannerAction.Settings);
        _refresh = IconButton("", Strings.RefreshTip, buttonSize);
        _refresh.AccessibleName = Strings.RefreshName;
        _refresh.Margin = new Padding(0, 3, 0, 3);
        _refresh.Click += (_, _) => RefreshRequested?.Invoke(this, EventArgs.Empty);
        var buttons = new FlowLayoutPanel
        {
            AutoSize = true, WrapContents = false, Margin = Padding.Empty, BackColor = Theme.Bg, Anchor = AnchorStyles.Top | AnchorStyles.Right,
        };
        buttons.Controls.Add(_searchButton);
        buttons.Controls.Add(settings);
        buttons.Controls.Add(_refresh);

        _status = new Label { AutoSize = true, UseMnemonic = false, ForeColor = Theme.Muted, Font = Theme.Small, Margin = new Padding(1, 2, 0, 4) };
        _summary = new SummaryControl { Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top, Margin = new Padding(0, 2, 0, 0) };

        header.Controls.Add(titleRow, 0, 0);
        header.Controls.Add(buttons, 1, 0);
        header.Controls.Add(_status, 0, 1);
        header.SetColumnSpan(_status, 2);
        header.Controls.Add(_summary, 0, 2);
        header.SetColumnSpan(_summary, 2);

        _banner = new Banner { Dock = DockStyle.Top, Visible = false, TabIndex = 1 };
        _banner.ActionClicked += (_, a) => BannerActionRequested?.Invoke(this, a);

        // Search box above the list: hidden until Ctrl+F or the search button. Filters the recent runs as you type.
        _search = new TextBox
        {
            BorderStyle = BorderStyle.None, BackColor = Theme.Surface, ForeColor = Theme.Fg, Font = Theme.Body, Dock = DockStyle.Top,
            AccessibleName = Strings.SearchRunsName,
            AccessibleDescription = Strings.SearchDescription,
        };
        _search.TextChanged += (_, _) => OnSearchChanged();
        var searchInner = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Surface, Padding = new Padding(6, 4, 6, 4), Margin = Padding.Empty };
        searchInner.Controls.Add(_search);

        // A 1-pixel border in the muted text colour (at least 4.5:1), in the focus colour while the box has focus.
        _searchBorder = new Panel
        {
            Dock = DockStyle.Fill, BackColor = Theme.Muted, Padding = new Padding(1), Margin = new Padding(0, 0, 6, 0),
            Height = _search.PreferredHeight + 10,
        };
        _searchBorder.Controls.Add(searchInner);
        _search.GotFocus += (_, _) => Theme.Paint(_searchBorder, ColorRole.Focus);
        _search.LostFocus += (_, _) => Theme.Paint(_searchBorder, ColorRole.Muted);

        var searchLabel = new Label
        {
            Text = Strings.SearchLabel, AutoSize = true, UseMnemonic = false, ForeColor = Theme.Muted, Font = Theme.Small,
            Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 6, 0),
        };
        var closeSearch = IconButton("", Strings.CloseSearchTip, _search.PreferredHeight + 10);
        closeSearch.Margin = Padding.Empty;
        closeSearch.Click += (_, _) => CloseSearch();
        _searchBar = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3, RowCount = 1, Visible = false, BackColor = Theme.Bg,
            Padding = new Padding(14, 2, 10, 8), TabIndex = 2,
        };
        _searchBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _searchBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _searchBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _searchBar.Controls.Add(searchLabel, 0, 0);
        _searchBar.Controls.Add(_searchBorder, 1, 0);
        _searchBar.Controls.Add(closeSearch, 2, 0);

        // The list is wider than its viewport, so the light Windows scrollbar is clipped away.
        // Scrolling works with the mouse wheel, and keyboard focus scrolls the focused row into view.
        _viewport = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, TabIndex = 3 };
        _list = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown, WrapContents = false, Location = Point.Empty,
            AutoScroll = true, BackColor = Theme.Bg, Padding = new Padding(8, 0, 8, 10),
            AccessibleRole = AccessibleRole.List, AccessibleName = Strings.RunsListName,
        };
        _viewport.Controls.Add(_list);
        _viewport.Resize += (_, _) => FitRows();

        // A thin bar at the right edge shows that the list scrolls and where it is, because the scrollbar is clipped away.
        _scrollHint = new ScrollHint(_list) { Dock = DockStyle.Right, Width = LogicalToDeviceUnits(Theme.Scaled(3)) };
        _viewport.Controls.Add(_scrollHint);
        _scrollHint.BringToFront();

        // Docking runs in reverse order of adding: header first, then the banner, then search, then the list fills the rest.
        Controls.Add(_viewport);
        Controls.Add(_searchBar);
        Controls.Add(_banner);
        Controls.Add(header);

        // Colour roles: after a theme change (light, dark, high contrast) every part is coloured again by what it is
        // for. Matching old colours cannot work: in high contrast mode many roles share one system colour.
        Theme.Paint(this, ColorRole.Bg, ColorRole.Fg);
        foreach (var c in new Control[] { header, titleRow, buttons, _searchBar, _viewport, _list }) Theme.Paint(c, ColorRole.Bg);
        Theme.Paint(_title, fore: ColorRole.Fg);
        Theme.Paint(_status, fore: ColorRole.Muted);
        Theme.Paint(searchLabel, fore: ColorRole.Muted);
        Theme.Paint(_search, ColorRole.Surface, ColorRole.Fg);
        Theme.Paint(searchInner, ColorRole.Surface);
        Theme.Paint(_searchBorder, ColorRole.Muted);

        _tick = new System.Windows.Forms.Timer { Interval = 1000 };
        _tick.Tick += (_, _) =>
        {
            foreach (Control c in _list.Controls)
            {
                if (c is RowControl { Live: true } row)
                {
                    row.Invalidate();
                }
            }
        };
    }

    /// <summary>One account, without an account header: screenshots and the self-test.</summary>
    public void ShowSnapshot(Snapshot snapshot) =>
        ShowAccounts(new[] { new PanelSection(new AccountConfig { Id = AccountConfig.DefaultId, Host = snapshot.Host }, snapshot, FilterNote) });

    /// <summary>
    /// Shows every account. One account looks as before accounts existed; with several, each has its own section
    /// with its name, owner and summary.
    /// </summary>
    public void ShowAccounts(IReadOnlyList<PanelSection> sections)
    {
        _sections = sections;
        Rebuild();
    }

    public void ShowLocal(IReadOnlyList<LocalJob> local)
    {
        var changed = local.Count != _local.Count || local.Zip(_local).Any(p => p.First != p.Second);
        _local = local;
        if (changed) Rebuild();
    }

    /// <summary>
    /// Place the popup next to the tray, on the screen where the cursor is. Opened from the keyboard there is
    /// no click position, so it goes in the corner of the main screen where the notification area is.
    /// </summary>
    public void PlaceNearTray(bool fromKeyboard = false)
    {
        var cursor = Cursor.Position;
        var wa = Screen.FromPoint(cursor).WorkingArea;
        var margin = LogicalToDeviceUnits(12);
        if (fromKeyboard)
        {
            var screen = Screen.PrimaryScreen ?? Screen.FromPoint(cursor);
            wa = screen.WorkingArea;
            var left = wa.Left > screen.Bounds.Left;  // taskbar on the left
            var top = wa.Top > screen.Bounds.Top;     // taskbar at the top
            Location = new Point(
                left ? wa.Left + margin : wa.Right - Width - margin,
                top ? wa.Top + margin : Math.Max(wa.Top + margin, wa.Bottom - Height - margin));
            return;
        }

        var x = Math.Clamp(cursor.X - Width / 2, wa.Left + margin, wa.Right - Width - margin);
        int y;
        if (cursor.Y >= wa.Bottom) y = wa.Bottom - Height - margin;      // taskbar at the bottom
        else if (cursor.Y <= wa.Top) y = wa.Top + margin;                // taskbar at the top
        else y = wa.Bottom - Height - margin;                            // taskbar at a side
        Location = new Point(x, Math.Max(wa.Top + margin, y));
    }

    /// <summary>Give keyboard focus to the first row, so Tab and arrow keys work at once. Every row takes the focus, also notes.</summary>
    public void FocusFirst()
    {
        if (_banner.Visible && _banner.ActionButton.Visible)
        {
            _banner.ActionButton.Focus();
            return;
        }

        var first = _list.Controls.OfType<RowControl>().FirstOrDefault(r => r.TabStop);
        if (first is not null) first.Focus();
        else _refresh.Focus();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // Windows 11: rounded corners and a border colour.
        var round = 2;
        _ = DwmSetWindowAttribute(Handle, 33, ref round, sizeof(int));
        SetWindowBorder();
    }

    private void SetWindowBorder()
    {
        if (!IsHandleCreated) return;
        var border = ColorTranslator.ToWin32(Theme.Border);
        _ = DwmSetWindowAttribute(Handle, 34, ref border, sizeof(int));
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        _tick.Enabled = Visible;
        _scrollHint.Watching = Visible;
        if (!Visible && _searchBar.Visible) CloseSearch(); // the panel opens again with the full list
        if (Visible && _banner.Visible && _pullRequestHint is not null && _banner.AccessibleName == _pullRequestHint.Message) _pullRequestHintSeen = true;
        if (!Visible && _pullRequestHintSeen) PullRequestHint = null; // a hint, shown once
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (AutoHide)
        {
            Hide();
            LastHidden = DateTime.Now;
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Escape:
                // The first Esc clears and closes the search; the next one closes the panel.
                if (_searchBar.Visible)
                {
                    CloseSearch();
                    return true;
                }

                Hide();
                LastHidden = DateTime.Now;
                return true;
            case Keys.Control | Keys.F:
                OpenSearch();
                return true;
            case Keys.Down when _search.Focused:
                FocusFirstRun();
                return true;
            case Keys.F5:
                RefreshRequested?.Invoke(this, EventArgs.Empty);
                return true;
            case Keys.Down:
            case Keys.Up:
                SelectNextControl(ActiveControl, keyData == Keys.Down, true, true, true);
                return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void Rebuild()
    {
        var sections = _sections;
        var multi = sections.Count > 1;
        var hadFocus = _list.ContainsFocus;
        RunInfo? reload = null;

        // Keep keyboard focus on the same run (or its details) after a refresh.
        var focusedRow = _list.Controls.OfType<RowControl>().FirstOrDefault(r => r.Focused);
        var focusRun = _details?.ContainsFocus == true ? _expandedRun : focusedRow?.Tag; // a run ID, a pull request key or a row key
        _keep = focusedRow is { Tag: not null } && Visible ? focusedRow : null;
        _keepAt = -1;
        _keepChanged = false;
        _list.SuspendLayout();
        // Hide a tooltip that is showing: its row goes away, and a tooltip without a row has no text for screen readers.
        _tips.Active = false;
        _tips.RemoveAll();
        _details = null;
        for (var i = _list.Controls.Count - 1; i >= 0; i--)
        {
            var c = _list.Controls[i];
            if (ReferenceEquals(c, _keep)) continue;
            _list.Controls.RemoveAt(i);
            c.Dispose();
        }

        _matches = 0;
        if (sections.Count > 0)
        {
            // One account: its owner in the title and its summary in the header, as before accounts existed.
            // Several: each account has its own section with its name, owner and summary.
            var known = sections.Where(x => !x.Snapshot.Loading).ToList();
            var owner = sections[0].Snapshot.Owner;
            SetTitle(multi || owner.Length == 0 ? "RunnerTray" : $"RunnerTray  ·  {owner}");
            if (known.Count > 0)
            {
                var at = known.Max(x => x.Snapshot.At);
                var stale = known.Where(x => x.Snapshot.Stale).Select(x => x.Snapshot.DataAt).Min();
                var status = RunView.Status(at.ToLocalTime(), stale?.ToLocalTime(), known.Sum(x => x.Snapshot.Runs.Count));
                _status.Text = status.Text;
                _status.AccessibleName = status.Spoken;
            }
            else
            {
                _status.Text = Strings.LoadingEllipsis; // the first refresh has not finished
                _status.AccessibleName = Strings.LoadingEllipsis;
            }

            _headerTips.SetToolTip(_status, RunView.KeyHelp);
            _summary.Visible = !multi && known.Count > 0;
            if (_summary.Visible) _summary.Parts = SummaryParts(sections[0].Snapshot);

            // The summary in words for screen readers when they read the panel, also with several accounts.
            AccessibleDescription = multi
                ? string.Join(". ", known.Select(x => $"{x.Account.DisplayName}: {SummaryWords(x.Snapshot)}"))
                : known.Count > 0 ? SummaryWords(sections[0].Snapshot) : null;

            UpdateBanner(sections);
            if (!multi) AddNotices(sections[0].Snapshot);
        }

        foreach (var row in _noticeRows) AddRow(row);
        _noticeRows.Clear();

        // 1. Runner containers on this PC, above the runs with one account. With several accounts they come after
        // the account sections, so each account's summary stays at the top of its section.
        if (!multi) AddLocal(sections);

        var shownIds = new HashSet<long>();
        foreach (var section in sections)
        {
            var s = section.Snapshot;
            if (multi)
            {
                AddAccountHeader(section);
                if (!s.Loading) // before the first refresh nothing is known: no "No failures"
                {
                    var summary = new SummaryControl { Margin = new Padding(LogicalToDeviceUnits(6), 0, 0, 0) };
                    summary.Parts = SummaryParts(s);
                    _list.Controls.Add(summary);
                }
                AddNotices(s);
                foreach (var row in _noticeRows) AddRow(row);
                _noticeRows.Clear();
            }

            reload = AddRuns(section, shownIds) ?? reload;
        }

        if (multi) AddLocal(sections);

        if (_expandedRun is { } open && !shownIds.Contains(open))
        {
            ForgetDetails(); // The run left the list.
        }

        var kept = _keep is not null && _keepAt >= 0;
        if (_keep is { } keep)
        {
            if (kept)
            {
                _list.Controls.SetChildIndex(keep, _keepAt);
            }
            else
            {
                _list.Controls.Remove(keep); // the row left the list: the focus goes to the same run or the first row below
                keep.Dispose();
            }
        }

        FitRows();
        _list.ResumeLayout();
        _tips.Active = true;
        if (kept)
        {
            // Same row, still focused: screen readers hear it again only when what it says changed.
            if (_keepChanged) Announce(_keep!, _keep!.SpokenText);
        }
        else if (hadFocus && Visible)
        {
            var same = _list.Controls.OfType<RowControl>().FirstOrDefault(r => focusRun is not null && Equals(r.Tag, focusRun));
            if (same is not null) same.Focus();
            else FocusFirst();
        }

        _keep = null;
        _scrollHint.Sync();
        if (reload is not null) _ = LoadJobsAsync(reload);
    }

    /// <summary>Runner containers on this PC. They belong to the first account.</summary>
    private void AddLocal(IReadOnlyList<PanelSection> sections)
    {
        if (_local.Count == 0)
        {
            return;
        }

        var first = sections.Count > 0 && !sections[0].Snapshot.Loading ? sections[0].Snapshot : null;
        var busy = _local.Where(j => j.Busy).ToList();
        AddSection(Lang.Format(Strings.SectionThisMachine, busy.Count, _local.Count));
        foreach (var j in busy)
        {
            var started = j.Started;
            AddRow(new RowControl
            {
                Dot = Theme.Blue, Glyph = Glyph.Play, Live = true, Compact = _compactRows, StateWords = Strings.RunningOnThisMachine,
                Title = j.Repo ?? Strings.CheckingOut, Subtitle = j.Job ?? "",
                RightText = () => started is null ? "" : Theme.Elapsed(started.Value),
                RightWords = () => started is null ? "" : Theme.ElapsedWords(started.Value),
                Url = j.Repo is null || first is null ? null : $"{GitHubHosts.Web(first.Host)}{first.Owner}/{j.Repo}/actions",
                Tag = $"local:{j.Repo}/{j.Job}",
            });
        }

        var idle = _local.Count - busy.Count;
        if (idle > 0)
        {
            AddRow(new RowControl
            {
                Dot = Theme.Green, Glyph = Glyph.Check, Compact = true, StateWords = Strings.StateIdle,
                Title = Lang.Format(Strings.IdleCount, idle), Subtitle = Strings.WaitingForJob, Tag = "local:idle",
            });
        }
    }

    /// <summary>The summary of one account in words, for example "2 running, 1 failing since a run by ana".</summary>
    private static string SummaryWords(Snapshot s) => string.Join(", ", SummaryParts(s).Select(p => p.Text));

    /// <summary>Running, queued and failing counts with "who broke it", and the runners online, each with a badge.</summary>
    private static List<SummaryPart> SummaryParts(Snapshot s)
    {
        var running = s.Runs.Count(r => r.State == RunState.Running);
        var queued = s.Runs.Count(r => r.State == RunState.Queued);
        var failingRuns = Failing(s.Runs);
        var failing = failingRuns.Count;
        var culprits = RunInsights.Culprits(failingRuns.Select(r => s.Insights.BrokenBy(r)).OfType<RunBreak>());
        var parts = new List<SummaryPart>
        {
            running > 0 ? new(Lang.Format(Strings.SummaryRunning, running), Theme.Blue, Glyph.Play) : new(Strings.SummaryNothingRunning, Theme.Gray, Glyph.Dash),
        };
        if (queued > 0) parts.Add(new(Lang.Format(Strings.SummaryQueued, queued), Theme.Yellow, Glyph.Clock));
        parts.Add(failing > 0
            ? new(culprits is null ? Lang.Format(Strings.SummaryFailing, failing) : Lang.Format(Strings.SummaryFailingBy, failing, culprits), Theme.Red, Glyph.Cross)
            : new(Strings.SummaryNoFailures, Theme.Green, Glyph.Check));
        if (s.Runners.Count > 0)
        {
            var online = s.Runners.Count(r => r.Online);
            parts.Add(online == s.Runners.Count
                ? new(Lang.Format(Strings.SummaryRunnersOnline, online, s.Runners.Count), Theme.Green, Glyph.Check)
                : new(Lang.Format(Strings.SummaryRunnersOnline, online, s.Runners.Count), Theme.Yellow, Glyph.Bang));
        }

        return parts;
    }

    private void AddNotices(Snapshot s)
    {
        foreach (var notice in s.Notices)
        {
            _noticeRows.Add(new RowControl
            {
                Compact = true, Dot = Theme.Yellow, Glyph = Glyph.Bang, StateWords = Strings.StateNote, Title = notice, Tag = $"notice:{notice}",
            });
        }
    }

    /// <summary>
    /// The header of an account's section when there are several accounts, for example "Work  ·  contoso  ·
    /// ghes.example.com". Not focusable: Tab goes from row to row. Screen readers read it as a heading.
    /// </summary>
    private void AddAccountHeader(PanelSection section)
    {
        var text = AccountLabels.Section(section.Account, section.Snapshot.Owner);
        _list.Controls.Add(new Label
        {
            Text = text, Font = Theme.Strong, ForeColor = Theme.Fg, AutoSize = false, AutoEllipsis = true, UseMnemonic = false,
            Height = LogicalToDeviceUnits(Theme.Scaled(34)), TextAlign = ContentAlignment.BottomLeft,
            Padding = new Padding(LogicalToDeviceUnits(6), 0, 0, LogicalToDeviceUnits(4)), Margin = Padding.Empty,
            AccessibleRole = AccessibleRole.StaticText, AccessibleName = Lang.Format(Strings.AccountSectionName, text.Replace("  ·  ", ", ", StringComparison.Ordinal)),
        });
    }

    /// <summary>The recent runs and self-hosted runners of one account. Returns a run whose jobs must be read again, or null.</summary>
    private RunInfo? AddRuns(PanelSection section, HashSet<long> shownIds)
    {
        var s = section.Snapshot;
        var filterNote = section.FilterNote;
        RunInfo? reload = null;
        if (s.Blocked)
        {
            // An account on a server the organization does not allow: never read. Its section says so.
            AddRow(new RowControl
            {
                Compact = true, Dot = Theme.Gray, Glyph = Glyph.Dash, StateWords = Strings.StateNotUsed, Title = s.Error ?? PolicySettings.Note,
                Tag = $"blocked:{section.Account.Id}",
            });
            return null;
        }

        // 2. Recent runs.
        var visible = RunLogic.Visible(s.Runs, _hidePassing);
        var hidden = s.Runs.Count - visible.Count;
        var query = _search.Text.Trim();
        var shown = RunView.Search(visible, query);
        _matches += shown.Count;
        AddSection(query.Length > 0 ? Lang.Format(Strings.SectionRecentRunsMatch, shown.Count, visible.Count)
            : hidden > 0 ? Lang.Format(Strings.SectionRecentRunsHidden, hidden) : Strings.SectionRecentRuns);
        if (filterNote is not null)
        {
            _list.Controls.Add(new Label
            {
                Text = filterNote, Font = Theme.Small, ForeColor = Theme.Muted, AutoSize = false, AutoEllipsis = true, UseMnemonic = false,
                Height = LogicalToDeviceUnits(Theme.Scaled(22)), Padding = new Padding(LogicalToDeviceUnits(6), 0, 0, 0),
                Margin = Padding.Empty, AccessibleRole = AccessibleRole.StaticText, AccessibleName = filterNote,
            });
        }

        var empty = $"empty:{section.Account.Id}";
        if (s.Runs.Count == 0)
        {
            // "No runs yet" only when RunnerTray read the runs; after a failed refresh the banner says why.
            switch (RunView.NoRuns(s))
            {
                case NoRunsLine.Loading:
                    AddRow(new RowControl { Compact = true, Glyph = Glyph.Loading, Title = Strings.LoadingEllipsis, Tag = empty });
                    break;
                case NoRunsLine.SignIn:
                    AddRow(new RowControl { Compact = true, Title = Strings.NoRunsSignIn, Tag = empty });
                    break;
                case NoRunsLine.NoRunsYet:
                    AddRow(new RowControl { Compact = true, Title = Strings.NoRunsYet, Subtitle = filterNote is null ? Strings.InWatchedRepos : Strings.ThatMatchFilters, Tag = empty });
                    break;
            }
        }
        else if (shown.Count == 0 && query.Length > 0)
        {
            AddRow(new RowControl { Compact = true, Title = Lang.Format(Strings.NoRunsMatchQuery, query), Subtitle = Strings.EscClears, Tag = empty });
        }
        else if (shown.Count == 0)
        {
            AddRow(new RowControl { Compact = true, Title = Strings.AllPassed, Subtitle = Strings.PassingHidden, Tag = empty });
        }

        var insights = s.Insights;
        var groups = shown.Count == 0 ? new List<RunGroup>() : RunView.Group(shown, _groupBy);
        foreach (var (group, r) in groups.SelectMany(g => g.Runs.Select(run => (g, run))))
        {
            if (group.Title.Length > 0 && ReferenceEquals(group.Runs[0], r)) AddGroupHeader(group);
            var run = r;
            shownIds.Add(run.Id);
            var start = run.Started ?? run.Created;
            var running = run.State == RunState.Running;
            var brokenBy = run.State == RunState.Failure ? insights.BrokenBy(run)?.Describe() : null;
            var row = new RowControl
            {
                Dot = Theme.For(run.State),
                Glyph = Badge.For(run.State),
                Live = running,
                StateWords = Theme.Words(run.State),
                Title = $"{run.Repo}  ·  {run.Workflow}",
                Subtitle = $"{run.Branch}   ·   {EventName(run.Event)}   ·   {run.Actor}",
                Description = string.Join("\n", new[] { run.Message, brokenBy }.Where(t => !string.IsNullOrEmpty(t))),
                RightText = () => running ? Theme.Elapsed(start)
                    : run.State == RunState.Queued ? RunnerHealth.WaitingText(run, DateTimeOffset.Now) : Theme.Age(run.Updated),
                RightDetail = () => running ? insights.Estimate(run, DateTimeOffset.Now)?.Text ?? "" : "",
                RightWords = () => running
                    ? Theme.ElapsedWords(start) + (insights.Estimate(run, DateTimeOffset.Now) is { } e ? $", {e.Words}" : "")
                    : run.State == RunState.Queued ? RunnerHealth.WaitingText(run, DateTimeOffset.Now) : Theme.Age(run.Updated),
                Url = run.Url,
                Expandable = true,
                Expanded = run.Id == _expandedRun,
                Compact = _compactRows,
                Tag = run.Id,
            };
            row.ToggleRequested += (sender, _) => ToggleDetails((RowControl)sender!, run); // the sender: a focused row is kept through a refresh
            AddRow(row);
            if (row.Expanded)
            {
                // The run changed (for example it failed) since its jobs were read: read them again, once.
                if (_jobsReadFor is { } read && JobLogic.Outdated(read, run))
                {
                    _expandedJobs = null;
                    reload = run;
                }

                AddDetails(run);
            }
        }

        AddPullRequests(section.Account.Id);

        // 3. Self-hosted runners.
        if (s.Runners.Count > 0)
        {
            AddSection(Lang.Format(Strings.SectionRunners, s.Runners.Count(r => r.Busy), s.Runners.Count(r => r.Online)));
            var runnerSummary = new RunnerSummaryControl();
            runnerSummary.SetRunners(RunnerHealth.Summarize(s.Runners), RunnerWaitingMinutes > 0
                ? RunnerHealth.WaitingTooLong(s.Runs, RunnerWaitingMinutes, DateTimeOffset.Now) : Array.Empty<RunInfo>(), RunnerWaitingMinutes);
            _list.Controls.Add(runnerSummary);
            foreach (var r in s.Runners)
            {
                var words = !r.Online ? Strings.RunnerWordOffline : r.Busy ? Strings.RunnerWordBusy : Strings.RunnerWordIdle;
                AddRow(new RowControl
                {
                    Compact = true,
                    Dot = !r.Online ? Theme.Gray : r.Busy ? Theme.Blue : Theme.Green,
                    Glyph = !r.Online ? Glyph.Dash : r.Busy ? Glyph.Play : Glyph.Check,
                    StateWords = Lang.Format(Strings.RunnerState, words),
                    Title = r.Name,
                    Subtitle = string.Join(", ", r.Labels),
                    RightText = () => words,
                    RightWords = () => "", // the state is said once, at the start
                    Url = s.OwnerIsOrg ? GitHubHosts.RunnersPage(s.Host, s.Owner) : null,
                    Tag = $"runner:{section.Account.Id}:{r.Name}",
                });
            }
        }

        return reload;
    }

    // ---------- run details ----------

    /// <summary>Show or hide the jobs under a run. One run is open at a time.</summary>
    private void ToggleDetails(RowControl row, RunInfo run)
    {
        if (_expandedRun == run.Id)
        {
            CloseDetails();
            Announce(row, Strings.JobsHidden);
            return;
        }

        CloseDetails();
        _expandedRun = run.Id;
        row.Expanded = true;
        var details = AddDetails(run);
        _list.Controls.SetChildIndex(details, _list.Controls.GetChildIndex(row) + 1);
        FitRows();
        Announce(row, Strings.LoadingJobs);
        _ = LoadJobsAsync(run);
    }

    /// <summary>Adds the details panel for the open run, with the jobs already read or a loading line.</summary>
    private RunDetails AddDetails(RunInfo run)
    {
        _details = new RunDetails(run);
        _list.Controls.Add(_details);
        if (_expandedJobs is { } jobs) _details.ShowJobs(jobs);
        else _details.ShowLoading();
        return _details;
    }

    private void CloseDetails()
    {
        foreach (var r in _list.Controls.OfType<RowControl>().Where(r => r.Expanded)) r.Expanded = false;
        if (_details is { } d)
        {
            _list.Controls.Remove(d);
            d.Dispose();
        }

        ForgetDetails();
    }

    private void ForgetDetails()
    {
        _details = null;
        _expandedRun = null;
        _expandedJobs = null;
        _jobsReadFor = null;
        _jobsLoad++; // A read still running is ignored when it ends.
    }

    private async Task LoadJobsAsync(RunInfo run)
    {
        var load = ++_jobsLoad;
        _jobsReadFor = run;
        JobsResult result;
        try
        {
            result = JobsLoader is null
                ? JobsResult.Failed(Strings.RunDetailsNotAvailable)
                : await JobsLoader(run, CancellationToken.None);
        }
        catch (Exception ex)
        {
            // The loader never throws by contract; if it does, the panel must keep working.
            Log.Error("Reading jobs failed", ex);
            result = JobsResult.Failed(Strings.JobsReadError);
        }

        if (IsDisposed || load != _jobsLoad || _expandedRun != run.Id)
        {
            return;
        }

        _expandedJobs = result;
        if (_details is { } details)
        {
            var spoken = details.ShowJobs(result);
            FitRows();
            var row = _list.Controls.OfType<RowControl>().FirstOrDefault(r => Equals(r.Tag, run.Id));
            if (row is not null) Announce(row, spoken);
        }
    }

    /// <summary>Screen readers say what changed (WCAG 4.1.3 Status messages).</summary>
    private static void Announce(Control control, string text)
    {
        if (!control.IsHandleCreated) return;
        control.AccessibilityObject.RaiseAutomationNotification(
            System.Windows.Forms.Automation.AutomationNotificationKind.Other,
            System.Windows.Forms.Automation.AutomationNotificationProcessing.ImportantMostRecent, text);
    }

    /// <summary>
    /// One banner at a time, most important first, each with a way out. With several accounts, the first account
    /// with a problem, its name first; <see cref="BannerAccountId"/> says which one the action is for.
    /// </summary>
    private void UpdateBanner(IReadOnlyList<PanelSection> sections)
    {
        BannerAccountId = sections[0].Account.Id;
        if (ConfigError is not null)
        {
            _banner.Show(ConfigError, BannerAction.Settings, true);
            return;
        }

        foreach (var section in sections)
        {
            var (text, action, urgent) = BannerFor(section.Snapshot);
            if (text is not null)
            {
                BannerAccountId = section.Account.Id;
                _banner.Show(sections.Count > 1 ? $"{section.Account.DisplayName}: {text}" : text, action, urgent);
                return;
            }
        }

        if (_pullRequestHint is { } hint)
        {
            _banner.Show(hint.Message, BannerAction.FixPermission, false); // pull requests need a permission: a hint, not an error
            if (Visible) _pullRequestHintSeen = true;
            return;
        }

        _banner.Show(null, null, true);
    }

    /// <summary>The banner for one account's refresh: text (null: none), action and whether it is urgent.</summary>
    private static (string? Text, BannerAction? Action, bool Urgent) BannerFor(Snapshot s)
    {
        if (s.Blocked)
        {
            return (null, null, true); // said in the account's section, not as a problem to fix
        }

        if (s.Access is { } access && s.Failure is FailureKind.None or FailureKind.Forbidden or FailureKind.NotFound)
        {
            // Organization access problems (R4): each names the cause and opens the page that fixes it.
            return (access.Message, access.Kind switch
            {
                AccessProblemKind.SingleSignOn => BannerAction.Authorize,
                AccessProblemKind.SomeRepositories => BannerAction.ChooseRepositories,
                _ => BannerAction.FixPermission,
            }, access.Kind != AccessProblemKind.SomeRepositories);
        }

        return s.Failure switch
        {
            FailureKind.SignInRequired => (Strings.BannerSignIn, BannerAction.SignIn, false),
            FailureKind.RateLimited => (s.RetryAt is { } retry
                ? Lang.Format(Strings.BannerRateLimitUntil, retry.ToLocalTime())
                : Strings.BannerRateLimit, null, true),
            FailureKind.Offline => (s.DataAt is { } at ? Lang.Format(Strings.BannerOfflineData, at.ToLocalTime()) : Strings.BannerOfflineNoData, BannerAction.Retry, true),
            FailureKind.ServerError => (Strings.BannerServerError, BannerAction.Status, true),
            FailureKind.None when s.InstallUrl is not null => (Lang.Format(Strings.BannerInstall, s.Owner), BannerAction.Install, false),
            FailureKind.None => (null, null, true),
            _ => (s.Error ?? Strings.BannerSomethingWrong, BannerAction.Diagnostics, true),
        };
    }

    /// <summary>
    /// My pull requests, below Recent runs: a header row that opens or closes the section (remembered), then one
    /// row per pull request. Enter or a click opens it; Ctrl+Enter opens the failing check. Hidden without pull requests.
    /// </summary>
    private void AddPullRequests(string accountId)
    {
        if (_pullRequests.GetValueOrDefault(accountId) is not { PullRequests.Count: > 0 } result)
        {
            return;
        }

        var tag = $"pull-requests:{accountId}";

        var prs = result.PullRequests;
        var view = PullRequestView.Summary(prs);
        var header = new RowControl
        {
            Compact = true, Dot = Theme.Get(view.Color), Glyph = MarkGlyph(view.Mark),
            Title = Strings.MyPullRequests, Subtitle = view.Subtitle, ToggleWords = Strings.PullRequestsWords,
            Expandable = true, Expanded = !_pullRequestsCollapsed, Tag = tag,
            KeyHelp = Strings.PrHeaderKeyHelp,
        };
        header.ToggleRequested += (_, _) =>
        {
            _pullRequestsCollapsed = !_pullRequestsCollapsed;
            PullRequestsCollapsedChanged?.Invoke(this, _pullRequestsCollapsed);
            Rebuild();
            var again = _list.Controls.OfType<RowControl>().FirstOrDefault(r => Equals(r.Tag, tag));
            if (again is not null)
            {
                again.Focus();
                Announce(again, _pullRequestsCollapsed ? Strings.PrsHidden : Lang.Format(Strings.PrsShown, prs.Count));
            }
        };
        AddRow(header);
        if (_pullRequestsCollapsed)
        {
            return;
        }

        foreach (var pr in prs)
        {
            var row = PullRequestView.Row(pr);
            var updated = pr.Updated;
            AddRow(new RowControl
            {
                Dot = Theme.Get(row.Color), Glyph = MarkGlyph(row.Mark), StateWords = row.Words, Title = $"#{pr.Number} {pr.Title}", Subtitle = row.Subtitle,
                RightText = () => Theme.Age(updated), Url = pr.Url, AltUrl = pr.FailingCheckUrl.Length > 0 ? pr.FailingCheckUrl : null,
                KeyHelp = pr.FailingCheckUrl.Length > 0
                    ? Strings.PrKeyHelpCheck
                    : Strings.PrKeyHelp,
                Compact = _compactRows, Tag = $"pr:{pr.Repo}#{pr.Number}",
            });
        }
    }

    /// <summary>The badge shape for a pull request mark.</summary>
    private static Glyph MarkGlyph(PullRequestMark mark) => mark switch
    {
        PullRequestMark.Failing => Glyph.Cross,
        PullRequestMark.Running => Glyph.Play,
        PullRequestMark.Passing => Glyph.Check,
        PullRequestMark.Review => Glyph.Bang,
        PullRequestMark.Unknown => Glyph.Dots,
        _ => Glyph.Dash,
    };

    /// <summary>Runs whose latest run for the same workflow and branch failed.</summary>
    public static List<RunInfo> Failing(IEnumerable<RunInfo> runs) => RunLogic.Failing(runs);
    private void AddSection(string text)
    {
        _list.Controls.Add(new Label
        {
            Text = text, Font = Theme.Section, ForeColor = Theme.Muted, AutoSize = false, AutoEllipsis = true, UseMnemonic = false,
            Height = LogicalToDeviceUnits(Theme.Scaled(30)), TextAlign = ContentAlignment.BottomLeft,
            Padding = new Padding(LogicalToDeviceUnits(6), 0, 0, LogicalToDeviceUnits(4)), Margin = Padding.Empty,
            AccessibleRole = AccessibleRole.StaticText,
        });
    }

    /// <summary>
    /// A group header in Recent runs. Not focusable, so Tab and the arrow keys go from run to run, top to bottom;
    /// screen readers read it, for example "Repository atlas-mobile, 3 runs".
    /// </summary>
    private void AddGroupHeader(RunGroup group)
    {
        _list.Controls.Add(new Label
        {
            Text = $"{group.Title}  ·  {group.Runs.Count}", Font = Theme.Group, ForeColor = Theme.Fg, AutoSize = false, AutoEllipsis = true,
            UseMnemonic = false, Height = LogicalToDeviceUnits(Theme.Scaled(26)), TextAlign = ContentAlignment.BottomLeft,
            Padding = new Padding(LogicalToDeviceUnits(Theme.Scaled(10)), 0, 0, LogicalToDeviceUnits(3)), Margin = Padding.Empty,
            AccessibleRole = AccessibleRole.StaticText, AccessibleName = group.Spoken,
        });
    }

    private void AddRow(RowControl row)
    {
        if (_keep is { } keep && _keepAt < 0 && Equals(row.Tag, keep.Tag))
        {
            // The focused row is still in the list: the old control takes the new content and stays where the focus is.
            _keepChanged = keep.CopyFrom(row);
            row.Dispose();
            row = keep;
            _keepAt = _list.Controls.Count - 1; // the kept row is in the list already
        }
        else
        {
            _list.Controls.Add(row);
        }

        var height = _compactRows ? 32 : row.Compact ? 34 : 48;
        row.Height = LogicalToDeviceUnits(Theme.Scaled(height));

        // A tooltip with the full text when the row has a description or a long name that ends with "…".
        if (!string.IsNullOrEmpty(row.Description) || IsCut(row))
        {
            _tips.SetToolTip(row, string.Join("\n", new[] { row.Title, row.Subtitle, row.Description }.Where(t => !string.IsNullOrEmpty(t))));
        }
    }

    /// <summary>True when the title or subtitle is probably too long for the row (badge, time and chevron take the rest).</summary>
    private bool IsCut(RowControl row)
    {
        var room = _viewport.ClientSize.Width - _list.Padding.Horizontal - LogicalToDeviceUnits(Theme.Scaled(150));
        var oneLine = row.Compact || string.IsNullOrEmpty(row.Subtitle);
        var title = TextRenderer.MeasureText(row.Title, oneLine ? Theme.Body : Theme.Strong).Width;
        var subtitle = TextRenderer.MeasureText(row.Subtitle, Theme.Small).Width;
        return oneLine ? title + subtitle > room : Math.Max(title, subtitle) > room;
    }

    // ---------- search ----------

    private void OpenSearch()
    {
        _searchBar.Visible = true;
        _search.Focus();
        _search.SelectAll();
    }

    /// <summary>Clears the search and hides the box. The focus goes back to the list when the box had it.</summary>
    private void CloseSearch()
    {
        var hadFocus = _searchBar.ContainsFocus;
        _search.Text = "";
        _searchBar.Visible = false;
        if (hadFocus && Visible) FocusFirst();
    }

    private void OnSearchChanged()
    {
        if (_sections.Count == 0) return;
        Rebuild();
        if (_search.Text.Trim().Length > 0) Announce(_search, RunView.MatchWords(_matches));
    }

    private void FocusFirstRun() => _list.Controls.OfType<RowControl>().FirstOrDefault(r => r.TabStop)?.Focus();

    // ---------- appearance ----------

    /// <summary>
    /// Applies the Theme, GroupRunsBy and CompactRows settings. Called again when Windows changes its app mode or
    /// high contrast: the panel changes colours at once, without being built again.
    /// </summary>
    public void ApplyAppearance(string theme, string groupBy, bool compactRows)
    {
        var recolor = Theme.Use(theme);
        var relist = recolor || groupBy != _groupBy || compactRows != _compactRows;
        _groupBy = groupBy;
        _compactRows = compactRows;
        if (recolor)
        {
            Theme.Repaint(this);
            if (_brand is not null)
            {
                var old = _brand.Image;
                _brand.Image = BrandMark(LogicalToDeviceUnits(Theme.Scaled(24)));
                old?.Dispose();
            }

            SetWindowBorder();
        }

        if (relist) Rebuild();
        if (recolor) Invalidate(true);
    }

    private void SetTitle(string text)
    {
        _title.Text = text;
        _title.AccessibleName = text;
        _headerTips.SetToolTip(_title, text);
    }

    /// <summary>A small square header button with an icon, a tooltip, and the same words for screen readers.</summary>
    private Button IconButton(string glyph, string words, int size)
    {
        var button = new Button
        {
            Text = glyph, AutoSize = false, FlatStyle = FlatStyle.Flat, ForeColor = Theme.Fg, BackColor = Theme.Surface,
            Font = Theme.Icon, Cursor = Cursors.Hand, AccessibleName = words, UseMnemonic = false,
            Padding = Padding.Empty, Size = new Size(size, size), Margin = new Padding(0, 3, 6, 3),
        };
        Theme.Paint(button, ColorRole.Surface, ColorRole.Fg, ColorRole.Border, ColorRole.Hover);
        _headerTips.SetToolTip(button, words);
        return button;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tips.Dispose();
            _headerTips.Dispose();
        }

        base.Dispose(disposing);
    }

    private void FitRows()
    {
        _list.Size = new Size(_viewport.ClientSize.Width + SystemInformation.VerticalScrollBarWidth, _viewport.ClientSize.Height);
        var w = _viewport.ClientSize.Width - _list.Padding.Horizontal;
        foreach (Control c in _list.Controls)
        {
            if (c is RunDetails details) details.FitWidth(w);
            else c.Width = w;
        }
    }

    private static string EventName(string e) => e switch
    {
        "push" => Strings.EventNamePush,
        "pull_request" => Strings.EventNamePullRequest,
        "workflow_dispatch" => Strings.EventNameManual,
        "schedule" => Strings.EventNameScheduled,
        _ => e.Replace('_', ' '),
    };

    /// <summary>The RunnerTray mark for the header, from the embedded TrayIcons/brand-*.png.</summary>
    private static Bitmap? BrandMark(int size)
    {
        var pick = new[] { 20, 24, 32, 40 }.FirstOrDefault(x => x >= size, 40);
        using var stream = typeof(PopupForm).Assembly.GetManifestResourceStream($"RunnerTray.TrayIcons.brand-{pick}.png");
        if (stream is null || Theme.HighContrast) return null;
        using var src = new Bitmap(stream);
        var mark = new Bitmap(src, size, size);
        if (Theme.IsLight)
        {
            // The mark is white and orange, made for dark backgrounds: draw the white part in the text colour.
            var ink = Theme.Fg;
            for (var y = 0; y < mark.Height; y++)
            {
                for (var x = 0; x < mark.Width; x++)
                {
                    var p = mark.GetPixel(x, y);
                    if (p.A > 0 && p.R > 200 && p.G > 200 && p.B > 200) mark.SetPixel(x, y, Color.FromArgb(p.A, ink));
                }
            }
        }

        return mark;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}

internal sealed record SummaryPart(string Text, Color Color, Glyph Glyph);

/// <summary>One account in the panel: its settings, its last refresh (after the filters) and its filter line.</summary>
internal sealed record PanelSection(AccountConfig Account, Snapshot Snapshot, string? FilterNote);

/// <summary>
/// Status parts in the header, each with a badge shape and words.
/// Parts wrap onto more lines when the panel is narrow or Windows text is large (WCAG 1.4.10).
/// </summary>
internal sealed class SummaryControl : Control
{
    private IReadOnlyList<SummaryPart> _parts = Array.Empty<SummaryPart>();

    public SummaryControl()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
                 | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Theme.Paint(this, ColorRole.Bg);
        AccessibleRole = AccessibleRole.StaticText;
        TabStop = true; // the keyboard reaches the summary too, with a focus ring
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); (Parent as ScrollableControl)?.ScrollControlIntoView(this); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    public IReadOnlyList<SummaryPart> Parts
    {
        get => _parts;
        set
        {
            _parts = value;
            AccessibleName = Lang.Format(Strings.SummaryName, string.Join(", ", value.Select(p => p.Text)));
            Height = GetPreferredSize(new Size(Width, 0)).Height;
            Invalidate();
        }
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        var width = proposedSize.Width > 0 ? proposedSize.Width : Width;
        var places = Place(width);
        var lines = places.Count == 0 ? 1 : places.Max(p => p.Line) + 1;
        return new Size(width, lines * LineHeight);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        var h = GetPreferredSize(new Size(Width, 0)).Height;
        if (h != Height) Height = h;
    }

    private int LineHeight => TextRenderer.MeasureText("Ag", Theme.Body).Height + LogicalToDeviceUnits(6);
    private int BadgeSize => LogicalToDeviceUnits(Theme.Scaled(14));

    private List<(SummaryPart Part, int X, int Line)> Place(int width)
    {
        var result = new List<(SummaryPart, int, int)>();
        var x = 2;
        var line = 0;
        var gap = LogicalToDeviceUnits(14);
        foreach (var p in _parts)
        {
            var w = BadgeSize + LogicalToDeviceUnits(6) + TextRenderer.MeasureText(p.Text, Theme.Body).Width;
            if (x > 2 && x + w > width)
            {
                x = 2;
                line++;
            }

            result.Add((p, x, line));
            x += w + gap;
        }

        return result;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var lh = LineHeight;
        var badge = BadgeSize;
        foreach (var (p, x, line) in Place(Width))
        {
            var top = line * lh;
            Badge.Draw(g, new RectangleF(x, top + (lh - badge) / 2f, badge, badge), p.Color, p.Glyph);
            var tx = x + badge + LogicalToDeviceUnits(6);
            var size = TextRenderer.MeasureText(g, p.Text, Theme.Body);
            TextRenderer.DrawText(g, p.Text, Theme.Body, new Rectangle(tx, top, size.Width, lh), Theme.Fg,
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        if (Focused)
        {
            using var ring = new Pen(Theme.Focus, Math.Max(2f, LogicalToDeviceUnits(2)));
            g.DrawRectangle(ring, 1, 1, Width - 3, Height - 3);
        }
    }
}

/// <summary>
/// A thin bar at the right edge of the run list: shown only when the list is longer than the panel, with a thumb
/// where the visible part is. The list's own scrollbar is clipped away to keep the panel clean.
/// </summary>
internal sealed class ScrollHint : Control
{
    private readonly ScrollableControl _list;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 150 };
    private (int Top, int Height) _thumb = (-1, 0);

    public ScrollHint(ScrollableControl list)
    {
        _list = list;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        Theme.Paint(this, ColorRole.Bg);
        _timer.Tick += (_, _) => Sync();
    }

    /// <summary>Follow the scroll position while the panel is open.</summary>
    public bool Watching
    {
        set
        {
            _timer.Enabled = value;
            if (value) Sync();
        }
    }

    /// <summary>Moves the thumb to the list's scroll position; repaints only when it moved.</summary>
    public void Sync()
    {
        var total = _list.DisplayRectangle.Height;
        var view = _list.ClientSize.Height;
        var thumb = (-1, 0);
        if (total > view + 1 && view > 0 && Height > 0)
        {
            var height = Math.Max(LogicalToDeviceUnits(24), Height * view / total);
            var offset = Math.Clamp(-_list.DisplayRectangle.Y, 0, total - view);
            thumb = ((Height - height) * offset / (total - view), height);
        }

        if (thumb == _thumb) return;
        _thumb = thumb;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (_thumb.Top < 0) return;
        using var brush = new SolidBrush(Theme.Muted);
        e.Graphics.FillRectangle(brush, 0, _thumb.Top, Width, _thumb.Height);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _timer.Dispose();
        base.Dispose(disposing);
    }
}

public enum BannerAction { SignIn, Install, Retry, Status, Settings, Diagnostics, Authorize, ChooseRepositories, FixPermission }

/// <summary>A message line under the header with one action button. Announced to screen readers.</summary>
internal sealed class Banner : Panel
{
    private readonly Label _text;
    private readonly Button _button;
    private BannerAction? _action;

    public Banner()
    {
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(14, 8, 10, 8);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, BackColor = Color.Transparent };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _text = new Label { AutoSize = true, UseMnemonic = false, Font = Theme.Small, ForeColor = Theme.Fg, Anchor = AnchorStyles.Left, Margin = new Padding(0, 4, 8, 4) };
        _button = new Button
        {
            AutoSize = true, FlatStyle = FlatStyle.Flat, Font = Theme.Small, ForeColor = Theme.Fg, BackColor = Theme.Surface,
            Anchor = AnchorStyles.Right, MinimumSize = new Size(Theme.Scaled(28), Theme.Scaled(28)), Cursor = Cursors.Hand,
        };
        Theme.Paint(_text, fore: ColorRole.Fg);
        Theme.Paint(_button, ColorRole.Surface, ColorRole.Fg, ColorRole.Border);
        _button.Click += (_, _) => { if (_action is { } a) ActionClicked?.Invoke(this, a); };
        layout.Controls.Add(_text, 0, 0);
        layout.Controls.Add(_button, 1, 0);
        Controls.Add(layout);
        Resize += (_, _) => _text.MaximumSize = new Size(Math.Max(100, Width - _button.Width - Padding.Horizontal - 24), 0);
    }

    public event EventHandler<BannerAction>? ActionClicked;

    public void Show(string? text, BannerAction? action, bool urgent)
    {
        if (text is null)
        {
            Visible = false;
            return;
        }

        var changed = text != _text.Text;
        Theme.Paint(this, urgent ? ColorRole.ErrorBg : ColorRole.Surface);
        _text.Text = text;
        _action = action;
        _button.Visible = action is not null;
        _button.Text = action switch
        {
            BannerAction.SignIn => Strings.BannerSignInButton,
            BannerAction.Install => Strings.BannerInstallButton,
            BannerAction.Retry => Strings.BannerRetryButton,
            BannerAction.Status => Strings.BannerStatusButton,
            BannerAction.Settings => Strings.BannerSettingsButton,
            BannerAction.Diagnostics => Strings.BannerDetailsButton,
            BannerAction.Authorize => Strings.BannerAuthorizeButton,
            BannerAction.ChooseRepositories => Strings.BannerChooseReposButton,
            BannerAction.FixPermission => Strings.BannerHowToFixButton,
            _ => "",
        };
        AccessibleRole = AccessibleRole.Alert;
        AccessibleName = text;
        Visible = true;
        if (changed && IsHandleCreated)
        {
            // Screen readers announce the new message (WCAG 4.1.3 Status messages).
            AccessibilityObject.RaiseAutomationNotification(
                System.Windows.Forms.Automation.AutomationNotificationKind.Other,
                System.Windows.Forms.Automation.AutomationNotificationProcessing.ImportantMostRecent, text);
        }
    }

    public Button ActionButton => _button;
}
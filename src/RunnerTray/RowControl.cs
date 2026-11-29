using System.Drawing.Drawing2D;

namespace RunnerTray;

/// <summary>
/// One line in the popup: status badge, title, subtitle, and a right-aligned value.
/// Accessible: every row is focusable with Tab and the arrow keys, also notes and empty states, so the keyboard
/// reaches all text; a row with a page or details opens (or expands) with Enter or Space. Visible focus ring, and
/// a screen-reader name that includes the status in words (WCAG 2.1.1, 2.4.7, 4.1.2, 1.4.1).
/// </summary>
internal sealed class RowControl : Control
{
    private bool _hover;
    private bool _expanded;

    // The values can change after the row is made: a focused row takes the content of the next refresh (CopyFrom).
    public Color Dot { get; set; } = Theme.Gray;
    public Glyph Glyph { get; set; } = Glyph.None;
    public bool Live { get; set; }
    public string StateWords { get; set; } = "";
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";

    /// <summary>Extra text for the tooltip and screen readers, for example the commit message. Empty: none.</summary>
    public string Description { get; set; } = "";
    public Func<string> RightText { get; set; } = () => "";
    public Func<string>? RightWords { get; set; }

    /// <summary>Second right-aligned line under <see cref="RightText"/>, for example "about 4 min left". Empty: none.</summary>
    public Func<string> RightDetail { get; set; } = () => "";
    public string? Url { get; set; }

    /// <summary>A second page that Ctrl+Enter opens, for example a pull request's failing check. Null: none.</summary>
    public string? AltUrl { get; set; }

    /// <summary>Keyboard help for screen readers when the row has its own keys. Null: the default help.</summary>
    public string? KeyHelp { get; set; }

    /// <summary>What an expandable row shows and hides, for screen readers: "jobs" (default) or, for example, "pull requests".</summary>
    public string ToggleWords { get; set; } = Strings.ToggleJobs;

    public bool Compact { get; set; }

    /// <summary>Click, Enter or Space show or hide details under the row instead of opening <see cref="Url"/>.</summary>
    public bool Expandable { get; set; }

    /// <summary>The details under the row are shown. Drawn as a chevron and told to screen readers.</summary>
    public bool Expanded
    {
        get => _expanded;
        set
        {
            if (_expanded == value) return;
            _expanded = value;
            AccessibleDefaultActionDescription = ActionWords;
            Invalidate();
        }
    }

    /// <summary>The user asked to show or hide the details of an expandable row.</summary>
    public event EventHandler? ToggleRequested;

    private bool Interactive => Url is not null || Expandable;

    private string? ActionWords => Expandable ? Lang.Format(Expanded ? Strings.HideToggle : Strings.ShowToggle, ToggleWords) : Url is null ? null : Strings.OpenOnGitHub;

    private AccessibleRole RowRole => Expandable ? AccessibleRole.PushButton : Url is null ? AccessibleRole.StaticText : AccessibleRole.Link;

    public RowControl()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                 | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Theme.Bg;
        Margin = new Padding(0, 0, 0, 2);
    }

    /// <summary>The text a screen reader announces for this row.</summary>
    public string SpokenText
    {
        get
        {
            var parts = new[] { StateWords, Title, Subtitle, (RightWords ?? RightText)() };
            return string.Join(". ", parts.Where(p => !string.IsNullOrWhiteSpace(p))).Replace("  ·  ", ", ").Replace("   ·   ", ", ");
        }
    }

    protected override void OnCreateControl()
    {
        base.OnCreateControl();
        ApplyState();
    }

    private void ApplyState()
    {
        TabStop = true; // also rows without an action: notes, idle runners and empty states are read with the keyboard
        Cursor = Interactive ? Cursors.Hand : Cursors.Default;
        AccessibleName = SpokenText;
        AccessibleDescription = string.IsNullOrEmpty(Description) ? null : Description;
        AccessibleRole = RowRole;
        AccessibleDefaultActionDescription = ActionWords;
    }

    /// <summary>
    /// Takes the content and actions of <paramref name="source"/>, the same row made by the latest refresh. The
    /// panel keeps a focused row this way, so the focus does not move. True when what the row says changed
    /// (status, title or subtitle), not only its time.
    /// </summary>
    public bool CopyFrom(RowControl source)
    {
        var changed = StateWords != source.StateWords || Title != source.Title || Subtitle != source.Subtitle;
        Dot = source.Dot;
        Glyph = source.Glyph;
        Live = source.Live;
        StateWords = source.StateWords;
        Title = source.Title;
        Subtitle = source.Subtitle;
        Description = source.Description;
        RightText = source.RightText;
        RightWords = source.RightWords;
        RightDetail = source.RightDetail;
        Url = source.Url;
        AltUrl = source.AltUrl;
        KeyHelp = source.KeyHelp;
        ToggleWords = source.ToggleWords;
        Compact = source.Compact;
        Expandable = source.Expandable;
        Expanded = source.Expanded;
        Tag = source.Tag;
        ToggleRequested = source.ToggleRequested;
        ApplyState();
        Invalidate();
        return changed;
    }

    protected override AccessibleObject CreateAccessibilityInstance() => new RowAccessible(this);

    protected override void OnMouseEnter(EventArgs e) { _hover = Interactive; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        (Parent as ScrollableControl)?.ScrollControlIntoView(this);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        Activate();
    }

    protected override bool IsInputKey(Keys keyData) =>
        keyData is Keys.Enter or Keys.Space or (Keys.Enter | Keys.Control) || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Enter && e.Control && Expandable && Url is not null)
        {
            // Ctrl+Enter opens an expandable row on GitHub without showing its details.
            Proc.OpenPage(Url);
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Enter && e.Control && AltUrl is not null)
        {
            // Ctrl+Enter opens the second page, for example the failing check of a pull request.
            Proc.OpenPage(AltUrl);
            e.Handled = true;
        }
        else if (e.KeyCode is Keys.Enter or Keys.Space && !e.Control)
        {
            Activate();
            e.Handled = true;
        }
    }

    /// <summary>Keyboard help for screen readers. Null: none.</summary>
    public string? HelpText => KeyHelp ?? (Expandable && Url is not null
        ? Strings.RowKeyHelp
        : null);

    public void Activate()
    {
        if (Expandable) ToggleRequested?.Invoke(this, EventArgs.Empty);
        else if (Url is not null) Proc.OpenPage(Url);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float S(float v) => LogicalToDeviceUnits((int)Math.Round(v * 10 * Theme.TextScale)) / 10f;

        if (_hover || Focused)
        {
            using var path = Theme.Rounded(new RectangleF(1, 1, Width - 3, Height - 3), S(6));
            if (_hover)
            {
                using var hover = new SolidBrush(Theme.Hover);
                g.FillPath(hover, path);
            }

            if (Focused)
            {
                using var ring = new Pen(Theme.Focus, Math.Max(2f, S(2)));
                g.DrawPath(ring, path);
            }
        }

        // Status badge: colour plus a shape, so the meaning does not depend on colour.
        var cy = Height / 2f;
        var size = S(16);
        var bx = S(10);
        if (Live)
        {
            using var halo = new SolidBrush(Color.FromArgb(70, Dot));
            if (!Theme.HighContrast) g.FillEllipse(halo, bx - S(3), cy - size / 2 - S(3), size + S(6), size + S(6));
        }

        Badge.Draw(g, new RectangleF(bx, cy - size / 2, size, size), Dot, Glyph);

        var fg = _hover && Theme.HighContrast ? SystemColors.HighlightText : Theme.Fg;
        var muted = _hover && Theme.HighContrast ? SystemColors.HighlightText : Theme.Muted;
        var rightColor = Live ? (Theme.HighContrast ? fg : Theme.Blue) : muted;

        // Chevron at the right edge of expandable rows: pointing right when closed, down when open.
        var rightEdge = Width - (int)S(12);
        if (Expandable)
        {
            var cx = rightEdge - S(5);
            var arm = S(4);
            using var pen = new Pen(muted, Math.Max(1.5f, S(1.5f)));
            var points = Expanded
                ? new[] { new PointF(cx - arm, cy - arm / 2), new PointF(cx, cy + arm / 2), new PointF(cx + arm, cy - arm / 2) }
                : new[] { new PointF(cx - arm / 2, cy - arm), new PointF(cx + arm / 2, cy), new PointF(cx - arm / 2, cy + arm) };
            g.DrawLines(pen, points);
            rightEdge -= (int)S(18);
        }

        var right = RightText();
        var rightSize = TextRenderer.MeasureText(g, right, Theme.Small);
        var detail = Compact || string.IsNullOrEmpty(Subtitle) ? "" : RightDetail();
        var textX = (int)S(36);
        var textW = Math.Max(0, rightEdge - textX - rightSize.Width - (int)S(6)); // long names end with "…" before the time column
        const TextFormatFlags flags = TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

        if (Compact || string.IsNullOrEmpty(Subtitle))
        {
            var r = new Rectangle(textX, 0, textW, Height);
            TextRenderer.DrawText(g, Title, Theme.Body, r, fg, flags | TextFormatFlags.VerticalCenter);
            if (!string.IsNullOrEmpty(Subtitle))
            {
                var tw = Math.Min(TextRenderer.MeasureText(g, Title, Theme.Body).Width, textW);
                TextRenderer.DrawText(g, Subtitle, Theme.Small,
                    new Rectangle(textX + tw + (int)S(6), 0, Math.Max(0, textW - tw - (int)S(6)), Height), muted,
                    flags | TextFormatFlags.VerticalCenter);
            }
        }
        else
        {
            var lineH = TextRenderer.MeasureText(g, "Ag", Theme.Strong).Height;
            var subH = TextRenderer.MeasureText(g, "Ag", Theme.Small).Height;
            var top = (Height - lineH - subH) / 2;
            TextRenderer.DrawText(g, Title, Theme.Strong, new Rectangle(textX, top, textW, lineH), fg, flags);
            if (detail.Length > 0)
            {
                // Two lines on the right: the value next to the title, the detail next to the subtitle.
                var detailSize = TextRenderer.MeasureText(g, detail, Theme.Small);
                var subW = Math.Max(0, rightEdge - textX - detailSize.Width - (int)S(6));
                TextRenderer.DrawText(g, Subtitle, Theme.Small, new Rectangle(textX, top + lineH, subW, subH), muted, flags);
                TextRenderer.DrawText(g, right, Theme.Small, new Rectangle(rightEdge - rightSize.Width, top, rightSize.Width, lineH), rightColor,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, detail, Theme.Small, new Rectangle(rightEdge - detailSize.Width, top + lineH, detailSize.Width, subH), muted,
                    TextFormatFlags.Right | TextFormatFlags.NoPrefix);
                return;
            }

            TextRenderer.DrawText(g, Subtitle, Theme.Small, new Rectangle(textX, top + lineH, textW, subH), muted, flags);
        }

        TextRenderer.DrawText(g, right, Theme.Small,
            new Rectangle(rightEdge - rightSize.Width, 0, rightSize.Width, Height), rightColor,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.NoPrefix);
    }

    private sealed class RowAccessible : ControlAccessibleObject
    {
        private readonly RowControl _row;

        public RowAccessible(RowControl row) : base(row) => _row = row;

        public override string? Name => _row.SpokenText;
        public override string? Description => string.IsNullOrEmpty(_row.Description) ? null : _row.Description;
        public override AccessibleRole Role => _row.RowRole;
        public override string? DefaultAction => _row.ActionWords;
        public override string? Help => _row.HelpText;
        public override void DoDefaultAction() => _row.Activate();

        public override AccessibleStates State => _row.Expandable
            ? base.State | (_row.Expanded ? AccessibleStates.Expanded : AccessibleStates.Collapsed)
            : base.State;
    }
}

/// <summary>
/// The jobs of one run, shown under its row when the user expands it. Made of standard labels and
/// links, so the keyboard and screen readers work without extra code.
/// </summary>
internal sealed class RunDetails : FlowLayoutPanel
{
    private const int MaxJobs = 10;
    private readonly RunInfo _run;

    public RunDetails(RunInfo run)
    {
        _run = run;
        FlowDirection = FlowDirection.TopDown;
        WrapContents = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        BackColor = Theme.Bg;
        Margin = new Padding(0, 0, 0, 6);
        Padding = new Padding(Theme.Scaled(36), 0, Theme.Scaled(8), Theme.Scaled(4));
        AccessibleRole = AccessibleRole.Grouping;
        AccessibleName = Lang.Format(Strings.JobsOf, run.Repo, run.Workflow);
    }

    public long RunId => _run.Id;

    /// <summary>Use the full width of the list; long text wraps.</summary>
    public void FitWidth(int width)
    {
        MinimumSize = new Size(width, 0);
        MaximumSize = new Size(width, 0);
        foreach (Control c in Controls)
        {
            if (c is Label label) label.MaximumSize = new Size(Math.Max(60, width - Padding.Horizontal - label.Margin.Horizontal), 0);
        }
    }

    public void ShowLoading() => Replace(new Control[] { Line(Strings.LoadingJobsEllipsis, Theme.Muted) });

    /// <summary>Shows the jobs or the error. Returns a short text for screen readers to announce.</summary>
    public string ShowJobs(JobsResult result)
    {
        var controls = new List<Control>();
        if (result.Error is not null)
        {
            controls.Add(Line(result.Error, Theme.Fg));
        }
        else if (result.Jobs.Count == 0)
        {
            controls.Add(Line(Strings.NoJobsYet, Theme.Muted));
        }
        else
        {
            var (shown, more) = JobLogic.ForDisplay(result.Jobs, MaxJobs, result.Total);
            foreach (var job in shown)
            {
                controls.Add(Line($"{JobLogic.Words(job)}   ·   {job.Name}", Theme.Fg));
                if (job.State != RunState.Failure) continue;
                if (job.FailedStep.Length > 0) controls.Add(Line(Lang.Format(Strings.FailedStep, job.FailedStep), Theme.Muted, indent: true));
                if (job.Url.Length > 0) controls.Add(Link(Lang.Format(Strings.OpenLogsFor, job.Name), job.Url, indent: true));
            }

            if (more > 0) controls.Add(Line(Lang.Format(Strings.MoreJobsOnGitHub, more), Theme.Muted));
        }

        controls.Add(Link(Strings.OpenRunOnGitHub, _run.Url));
        Replace(controls);
        return result.Error ?? JobLogic.Summary(result.Jobs, result.Total);
    }

    private void Replace(IReadOnlyList<Control> controls)
    {
        SuspendLayout();
        while (Controls.Count > 0)
        {
            var c = Controls[0];
            Controls.RemoveAt(0);
            c.Dispose();
        }

        Controls.AddRange(controls.ToArray());
        if (MaximumSize.Width > 0) FitWidth(MaximumSize.Width);
        ResumeLayout();
    }

    private static Label Line(string text, Color color, bool indent = false) => new()
    {
        Text = text, AutoSize = true, Font = Theme.Small, ForeColor = color, UseMnemonic = false,
        Margin = new Padding(indent ? Theme.Scaled(14) : 0, 2, 0, 2),
    };

    private LinkLabel Link(string text, string url, bool indent = false)
    {
        var color = Theme.HighContrast ? SystemColors.HotTrack : Theme.Blue;
        var link = new LinkLabel
        {
            Text = text, AutoSize = true, Font = Theme.Small, UseMnemonic = false, TabStop = true,
            LinkColor = color, ActiveLinkColor = color, VisitedLinkColor = color, LinkBehavior = LinkBehavior.AlwaysUnderline,
            Margin = new Padding(indent ? Theme.Scaled(14) : 0, 2, 0, 4),
        };
        link.LinkClicked += (_, _) => Proc.OpenPage(url);
        link.GotFocus += (_, _) => (Parent as ScrollableControl)?.ScrollControlIntoView(link);
        return link;
    }
}

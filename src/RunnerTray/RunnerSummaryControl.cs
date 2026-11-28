namespace RunnerTray;

/// <summary>
/// Runner health in the panel: one line per runner label ("linux-x64: 3 busy, 1 idle, 1 offline") and a
/// line for runs that wait too long for a runner. Each line has a status badge and words, so offline
/// runners never depend on colour alone. Lines wrap when the panel is narrow or Windows text is large.
/// </summary>
internal sealed class RunnerSummaryControl : Control
{
    private IReadOnlyList<(string Text, Color Color, Glyph Glyph)> _lines = Array.Empty<(string, Color, Glyph)>();

    public RunnerSummaryControl()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
                 | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false); // read-only text: the runner rows below take the focus
        TabStop = false;
        BackColor = Theme.Bg;
        ForeColor = Theme.Fg;
        Margin = Padding.Empty;
        AccessibleRole = AccessibleRole.StaticText;
        AccessibleName = "Runner summary";
    }

    /// <summary>Shows the runner groups and the runs that wait too long for a runner.</summary>
    public void SetRunners(IReadOnlyList<RunnerGroup> groups, IReadOnlyList<RunInfo> waiting, int waitingMinutes)
    {
        var lines = groups.Select(g => g.Offline > 0
                ? (g.Text, Theme.Yellow, Glyph.Bang)
                : g.Busy > 0 ? (g.Text, Theme.Blue, Glyph.Play) : (g.Text, Theme.Green, Glyph.Check))
            .ToList();
        if (waiting.Count > 0)
        {
            var runs = waiting.Count == 1 ? "1 run waits" : $"{waiting.Count} runs wait";
            lines.Add(($"{runs} for a runner for more than {waitingMinutes} minutes", Theme.Yellow, Glyph.Clock));
        }

        _lines = lines;
        AccessibleName = "Runner summary: " + string.Join(". ", lines.Select(l => l.Text)) + ".";
        Height = GetPreferredSize(new Size(Width, 0)).Height;
        Invalidate();
    }

    /// <summary>The lines in words, for tests and screen readers.</summary>
    public IEnumerable<string> Lines => _lines.Select(l => l.Text);

    public override Size GetPreferredSize(Size proposedSize)
    {
        var width = proposedSize.Width > 0 ? proposedSize.Width : Width;
        var height = Pad * 2 + _lines.Sum(l => LineHeight(l.Text, width));
        return new Size(width, Math.Max(height, Pad * 2));
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        var h = GetPreferredSize(new Size(Width, 0)).Height;
        if (h != Height) Height = h;
    }

    private int Pad => LogicalToDeviceUnits(4);
    private int Indent => LogicalToDeviceUnits(6);
    private int BadgeSize => LogicalToDeviceUnits(Theme.Scaled(14));
    private int TextLeft => Indent + BadgeSize + LogicalToDeviceUnits(8);
    private int MinLine => TextRenderer.MeasureText("Ag", Theme.Body).Height + LogicalToDeviceUnits(6);

    private const TextFormatFlags Flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.Left;

    private int LineHeight(string text, int width)
    {
        var room = Math.Max(1, width - TextLeft - Indent);
        var size = TextRenderer.MeasureText(text, Theme.Body, new Size(room, 0), Flags);
        return Math.Max(MinLine, size.Height + LogicalToDeviceUnits(6));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var top = Pad;
        var badge = BadgeSize;
        var min = MinLine;
        foreach (var (text, color, glyph) in _lines)
        {
            var h = LineHeight(text, Width);
            Badge.Draw(g, new RectangleF(Indent, top + (min - badge) / 2f, badge, badge), color, glyph);
            var rect = new Rectangle(TextLeft, top + LogicalToDeviceUnits(3), Math.Max(1, Width - TextLeft - Indent), h);
            TextRenderer.DrawText(g, text, Theme.Body, rect, Theme.Fg, Flags);
            top += h;
        }
    }
}

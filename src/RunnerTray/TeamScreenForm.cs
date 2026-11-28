using System.Runtime.InteropServices;

namespace RunnerTray;

/// <summary>
/// A big window for a team monitor: one tile per watched workflow and branch, failing first, with a header
/// of counts and runner health. Shows the snapshot the tray already has (no extra GitHub requests).
/// Full screen on the chosen display; F11 switches full screen, Esc leaves it, Alt+F4 closes.
/// Each tile has its status in words and a shape, never colour alone; Tab and the arrow keys move between
/// tiles, Enter opens the run on GitHub. Text grows with the window. Colours come from Theme roles.
/// </summary>
internal sealed class TeamScreenForm : Form
{
    public const string WindowTitle = "Team screen - RunnerTray";
    private const string KeyHelp = "F11 full screen, Esc leave full screen, Alt+F4 close";

    /// <summary>Flags to measure one line. Without EndEllipsis: with it, a measure in no space gives only "...".</summary>
    private const TextFormatFlags Measure = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;

    private readonly HeaderControl _header = new();
    private readonly Panel _grid = new() { Dock = DockStyle.Fill };
    private readonly Label _empty = new()
    {
        Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Visible = false, AccessibleRole = AccessibleRole.StaticText,
    };
    private readonly List<TileControl> _tiles = new();
    private readonly System.Windows.Forms.Timer _clock = new() { Interval = 1000 };
    private readonly bool _canFullScreen;
    private Snapshot? _snapshot;
    private string _monitor;
    private bool _fullScreen;
    private Rectangle _windowed;
    private TileFonts? _fonts;
    private int _fontHeight;

    /// <param name="monitor">The display's device name (see <see cref="Screen.DeviceName"/>). Empty: the main display.</param>
    /// <param name="fullScreen">Start in full screen. UI tests start in a window, so other windows stay usable.</param>
    public TeamScreenForm(string monitor, bool fullScreen)
    {
        _monitor = monitor;
        _canFullScreen = fullScreen;
        Text = WindowTitle;
        AccessibleDescription = KeyHelp;
        Icon = AppIcon.Value;
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.Manual;
        KeyPreview = true;
        ShowInTaskbar = true;
        DoubleBuffered = true;
        Font = Theme.Body;
        MinimumSize = new Size(480, 320);
        Theme.Paint(this, back: ColorRole.Bg, fore: ColorRole.Fg);
        Theme.Paint(_grid, back: ColorRole.Bg, fore: ColorRole.Fg);
        Theme.Paint(_empty, back: ColorRole.Bg, fore: ColorRole.Muted);
        _grid.Controls.Add(_empty);
        Controls.Add(_grid);
        Controls.Add(_header);
        _grid.Resize += (_, _) => Relayout();
        _clock.Tick += (_, _) => Relayout(); // elapsed times and ages; no requests
        Bounds = WindowBounds(ScreenFor(monitor));
        ShowSnapshot(null);
    }

    /// <summary>The tiles shown now, in screen order, for tests.</summary>
    public IReadOnlyList<TeamTile> ShownTiles => _tiles.Select(t => t.Tile!).ToList();

    /// <summary>Shows a new refresh. Null: nothing read yet.</summary>
    public void ShowSnapshot(Snapshot? snapshot)
    {
        _snapshot = snapshot;
        Relayout();
    }

    /// <summary>Colours again after the theme or high contrast mode changed.</summary>
    public void Recolor()
    {
        Theme.Repaint(this);
        Invalidate(true);
    }

    /// <summary>Moves to another display (the setting changed).</summary>
    public void MoveTo(string monitor)
    {
        if (string.Equals(monitor, _monitor, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _monitor = monitor;
        _windowed = Rectangle.Empty;
        if (_fullScreen)
        {
            Bounds = ScreenFor(monitor).Bounds;
        }
        else
        {
            Bounds = WindowBounds(ScreenFor(monitor));
        }
    }

    /// <summary>Displays were added, removed or changed: fill the display again in full screen.</summary>
    public void FitScreen()
    {
        if (_fullScreen)
        {
            Bounds = ScreenFor(_monitor).Bounds;
        }
    }

    /// <summary>The display with this device name, else the main display.</summary>
    public static Screen ScreenFor(string device) =>
        Screen.AllScreens.FirstOrDefault(s => string.Equals(s.DeviceName, device, StringComparison.OrdinalIgnoreCase))
        ?? Screen.PrimaryScreen
        ?? Screen.AllScreens[0];

    /// <summary>The displays for the Settings list: device name and words, for example "Display 2 (2560 × 1440)".</summary>
    public static List<(string Device, string Text)> Displays() => Screen.AllScreens
        .Select((s, i) =>
        {
            var digits = new string(s.DeviceName.Reverse().TakeWhile(char.IsAsciiDigit).Reverse().ToArray());
            var number = digits.Length > 0 ? digits : (i + 1).ToString();
            return (s.DeviceName, $"Display {number} ({s.Bounds.Width} × {s.Bounds.Height}{(s.Primary ? ", main" : "")})");
        })
        .ToList();

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (_canFullScreen) SetFullScreen(true);
        _clock.Start();
        if (_tiles.Count > 0) _tiles[0].Focus();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.F11:
                SetFullScreen(!_fullScreen);
                return true;
            case Keys.Escape when _fullScreen:
                SetFullScreen(false);
                return true;
            case Keys.Left or Keys.Right or Keys.Up or Keys.Down when MoveFocus(keyData):
                return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        KeepDisplayOn(false);
        _clock.Stop();
        base.OnFormClosed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _clock.Dispose();
            _fonts?.Dispose();
        }

        base.Dispose(disposing);
    }

    private void SetFullScreen(bool on)
    {
        if (on == _fullScreen)
        {
            return;
        }

        if (on)
        {
            _windowed = Bounds;
            FormBorderStyle = FormBorderStyle.None;
            WindowState = FormWindowState.Normal;
            Bounds = ScreenFor(_monitor).Bounds;
        }
        else
        {
            FormBorderStyle = FormBorderStyle.Sizable;
            Bounds = _windowed.IsEmpty ? WindowBounds(ScreenFor(_monitor)) : _windowed;
        }

        _fullScreen = on;
        KeepDisplayOn(on); // a team monitor must not go dark while it shows the builds
        Relayout();
    }

    /// <summary>A window of 80 % of the display's work area, in its middle.</summary>
    private static Rectangle WindowBounds(Screen screen)
    {
        var area = screen.WorkingArea;
        var size = new Size(area.Width * 4 / 5, area.Height * 4 / 5);
        return new Rectangle(area.X + (area.Width - size.Width) / 2, area.Y + (area.Height - size.Height) / 2, size.Width, size.Height);
    }

    /// <summary>Builds the tiles for the snapshot and the window size. Tile controls are reused, so the focus stays.</summary>
    private void Relayout()
    {
        if (IsDisposed)
        {
            return;
        }

        var now = DateTimeOffset.Now;
        var snapshot = _snapshot;
        var all = snapshot is null ? new List<TeamTile>() : TeamScreenView.Tiles(snapshot, now);
        var gap = LogicalToDeviceUnits(12);
        var area = _grid.ClientRectangle;
        area.Inflate(-gap, -gap);
        var grid = TeamScreenView.Layout(area.Width, area.Height, all.Count, LogicalToDeviceUnits(Theme.Scaled(96)), gap);
        var shown = TeamScreenView.Fit(all, grid.Shown);
        var header = snapshot is null
            ? new TeamHeader("Loading…", "", "", "", "Loading.")
            : TeamScreenView.Header(all, snapshot.Runners, snapshot, all.Count - shown.Count);
        _header.Owner = snapshot?.Owner ?? "";
        _header.Data = header;
        _header.Height = Math.Clamp(ClientSize.Height / 9, LogicalToDeviceUnits(Theme.Scaled(56)), LogicalToDeviceUnits(Theme.Scaled(140)));
        _header.AccessibleName = $"Team screen summary: {header.Spoken}";
        _header.Invalidate();

        _empty.Visible = shown.Count == 0;
        if (shown.Count == 0)
        {
            _empty.Text = EmptyText(snapshot);
            _empty.AccessibleName = _empty.Text;
            _empty.Font = Theme.Title;
        }

        while (_tiles.Count > shown.Count)
        {
            var last = _tiles[^1];
            _tiles.RemoveAt(_tiles.Count - 1);
            _grid.Controls.Remove(last);
            last.Dispose();
        }

        while (_tiles.Count < shown.Count)
        {
            var tile = new TileControl();
            tile.KeyDown += (_, e) => e.Handled = e.KeyCode is Keys.Enter or Keys.Space && Open(tile);
            tile.Click += (_, _) => Open(tile);
            _tiles.Add(tile);
            _grid.Controls.Add(tile);
        }

        if (shown.Count == 0)
        {
            return;
        }

        var width = (area.Width - gap * (grid.Columns - 1)) / grid.Columns;
        var height = (area.Height - gap * (grid.Rows - 1)) / grid.Rows;
        height = Math.Min(height, (int)(width / 1.2)); // a few tiles on a big screen stay wide, not tall
        var fontHeight = Math.Min(height, (int)(width / TeamScreenView.MinAspect));
        if (_fonts is null || fontHeight != _fontHeight)
        {
            var old = _fonts;
            _fonts = new TileFonts(fontHeight);
            _fontHeight = fontHeight;
            foreach (var t in _tiles) t.Fonts = _fonts;
            old?.Dispose();
        }

        for (var i = 0; i < shown.Count; i++)
        {
            var tile = _tiles[i];
            tile.Fonts = _fonts;
            tile.Tile = shown[i];
            tile.Bounds = new Rectangle(area.X + (i % grid.Columns) * (width + gap), area.Y + (i / grid.Columns) * (height + gap), width, height);
            tile.TabIndex = i;
            tile.Invalidate();
        }
    }

    private static string EmptyText(Snapshot? snapshot) => snapshot switch
    {
        null => "Loading…",
        { Failure: FailureKind.SignInRequired } => "Sign in to GitHub from the RunnerTray menu to see the builds.",
        { Runs.Count: 0, Stale: true } => "No data yet. RunnerTray tries again soon.",
        _ => "No runs yet. Each watched workflow shows here after its first run.",
    };

    private static bool Open(TileControl tile)
    {
        if (tile.Tile?.Run.Url is { Length: > 0 } url)
        {
            Proc.OpenPage(url);
            return true;
        }

        return false;
    }

    /// <summary>Arrow keys move between tiles in the grid. False when the focus is not on a tile or cannot move.</summary>
    private bool MoveFocus(Keys key)
    {
        var index = _tiles.FindIndex(t => t.Focused);
        if (index < 0 || _tiles.Count == 0)
        {
            return false;
        }

        var columns = Math.Max(1, _tiles.Count(t => t.Top == _tiles[0].Top));
        var next = key switch
        {
            Keys.Left => index - 1,
            Keys.Right => index + 1,
            Keys.Up => index - columns,
            _ => index + columns,
        };
        if (next < 0 || next >= _tiles.Count)
        {
            return true; // at the edge: stay
        }

        _tiles[next].Focus();
        return true;
    }

    private static void KeepDisplayOn(bool on)
    {
        try
        {
            _ = SetThreadExecutionState(on ? EsContinuous | EsDisplayRequired : EsContinuous);
        }
        catch (EntryPointNotFoundException)
        {
            // Not on this Windows: the display may sleep as usual.
        }
    }

    private const uint EsContinuous = 0x80000000;
    private const uint EsDisplayRequired = 0x00000002;

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint SetThreadExecutionState(uint flags);

    /// <summary>Fonts sized from the tile height, in pixels, shared by all tiles.</summary>
    private sealed class TileFonts : IDisposable
    {
        public TileFonts(int tileHeight)
        {
            var h = Math.Max(40, tileHeight);
            Status = new Font("Segoe UI Semibold", h * 0.16f, GraphicsUnit.Pixel);
            Title = new Font("Segoe UI Semibold", h * 0.14f, GraphicsUnit.Pixel);
            Small = new Font("Segoe UI", h * 0.105f, GraphicsUnit.Pixel);
        }

        public Font Status { get; }

        public Font Title { get; }

        public Font Small { get; }

        public void Dispose()
        {
            Status.Dispose();
            Title.Dispose();
            Small.Dispose();
        }
    }

    /// <summary>One tile: a status band and badge in the status colour, the status in words, names and times.</summary>
    private sealed class TileControl : Control
    {
        private const TextFormatFlags Line = TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix
            | TextFormatFlags.Left | TextFormatFlags.VerticalCenter;

        public TileControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
                     | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
            AccessibleRole = AccessibleRole.PushButton;
            AccessibleDescription = "Enter opens the run on GitHub.";
            Cursor = Cursors.Hand;
        }

        public TileFonts? Fonts { get; set; }

        public TeamTile? Tile
        {
            get => _tile;
            set
            {
                _tile = value;
                AccessibleName = value?.Spoken ?? "";
            }
        }

        private TeamTile? _tile;

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            Invalidate();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            Invalidate();
        }

        protected override bool IsInputKey(Keys keyData) => keyData is Keys.Enter or Keys.Space || base.IsInputKey(keyData);

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Bg);
            if (_tile is not { } t || Fonts is not { } f)
            {
                return;
            }

            var h = Height;
            var colour = t.Category switch
            {
                TileCategory.Failing => Theme.Red,
                TileCategory.Running => t.Run.State == RunState.Queued ? Theme.Yellow : Theme.Blue,
                TileCategory.Passing => Theme.Green,
                _ => Theme.Gray,
            };
            var radius = Math.Max(4, h / 20f);
            var box = new RectangleF(0.5f, 0.5f, Width - 1.5f, h - 1.5f);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var path = Theme.Rounded(box, radius))
            using (var fill = new SolidBrush(Theme.Surface))
            using (var border = new Pen(Focused ? Theme.Focus : Theme.Border, Focused ? Math.Max(3f, h / 40f) : Math.Max(1f, h / 120f)))
            {
                g.FillPath(fill, path);
                g.SetClip(path);
                using (var band = new SolidBrush(colour)) g.FillRectangle(band, 0, 0, Math.Max(6, h / 14), h); // the status band
                g.ResetClip();
                g.DrawPath(border, path);
            }

            var pad = (int)(h * 0.08f);
            var left = Math.Max(6, h / 14) + pad;
            var right = Width - pad;
            var badge = (int)(h * 0.26f);
            Badge.Draw(g, new RectangleF(left, pad, badge, badge), colour, Badge.For(t.Run.State));

            // The status word comes first; the time gets the space that is left.
            var statusLeft = left + badge + pad / 2;
            var statusNeeds = TextRenderer.MeasureText(g, t.Status, f.Status, Size.Empty, Measure).Width + pad / 2;
            var statusWidth = Math.Clamp(statusNeeds, 0, Math.Max(0, right - statusLeft));
            TextRenderer.DrawText(g, t.Status, f.Status, new Rectangle(statusLeft, pad, statusWidth, badge), Theme.Fg, Line);
            TextRenderer.DrawText(g, t.Time, f.Small, new Rectangle(statusLeft + statusWidth, pad, right - statusLeft - statusWidth, badge), Theme.Muted,
                Line & ~TextFormatFlags.Left | TextFormatFlags.Right);

            var y = pad + badge + (int)(h * 0.04f);
            var rest = h - y - pad;
            var titleHeight = rest * 38 / 100;
            var lineHeight = (rest - titleHeight) / 2;
            TextRenderer.DrawText(g, t.Title, f.Title, new Rectangle(left, y, right - left, titleHeight), Theme.Fg, Line);
            y += titleHeight;
            TextRenderer.DrawText(g, t.Subtitle, f.Small, new Rectangle(left, y, right - left, lineHeight), Theme.Muted, Line);
            y += lineHeight;
            TextRenderer.DrawText(g, t.Detail, f.Small, new Rectangle(left, y, right - left, lineHeight), Theme.Fg, Line);
        }
    }

    /// <summary>The header: counts on the left, runner health and the time of the data on the right.</summary>
    private sealed class HeaderControl : Control
    {
        private const TextFormatFlags Line = TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix
            | TextFormatFlags.VerticalCenter;

        public HeaderControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
                     | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            Dock = DockStyle.Top;
            AccessibleRole = AccessibleRole.StaticText;
            AccessibleName = "Team screen summary";
        }

        public string Owner { get; set; } = "";

        public TeamHeader Data { get; set; } = new("", "", "", "", "");

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Bg);
            var h = Height;
            var pad = Math.Max(8, h / 6);
            var lineHeight = (h - pad) / 2;
            using var big = new Font("Segoe UI Semibold", Math.Max(9f, lineHeight * 0.62f), GraphicsUnit.Pixel);
            using var small = new Font("Segoe UI", Math.Max(8f, lineHeight * 0.48f), GraphicsUnit.Pixel);
            var width = Width - pad * 2;

            // Left: counts, then the owner and the keys. Right: the time of the data, then runner health.
            var counts = new Rectangle(pad, pad / 2, width * 3 / 5, lineHeight);
            TextRenderer.DrawText(g, Data.Counts, big, counts, Theme.Fg, Line | TextFormatFlags.Left);
            var under = string.Join("  ·  ", new[] { Owner, Data.Hidden, "F11 full screen" }.Where(s => s.Length > 0));
            TextRenderer.DrawText(g, under, small, new Rectangle(pad, pad / 2 + lineHeight, width * 3 / 5, lineHeight), Theme.Muted, Line | TextFormatFlags.Left);

            var rightX = pad + width * 3 / 5;
            var rightWidth = width - width * 3 / 5;
            TextRenderer.DrawText(g, Data.Updated, small, new Rectangle(rightX, pad / 2, rightWidth, lineHeight), Theme.Muted, Line | TextFormatFlags.Right);
            if (Data.Runners.Length > 0)
            {
                var textWidth = Math.Min(rightWidth, TextRenderer.MeasureText(g, Data.Runners, small, Size.Empty, Measure).Width);
                var badge = (int)(lineHeight * 0.55f);
                var textRect = new Rectangle(rightX + rightWidth - textWidth, pad / 2 + lineHeight, textWidth, lineHeight);
                TextRenderer.DrawText(g, Data.Runners, small, textRect, Theme.Fg, Line | TextFormatFlags.Right);
                var badgeRect = new RectangleF(textRect.X - badge - badge / 3f, textRect.Y + (lineHeight - badge) / 2f, badge, badge);
                Badge.Draw(g, badgeRect, Data.RunnersOffline ? Theme.Yellow : Theme.Green, Data.RunnersOffline ? Glyph.Bang : Glyph.Check);
            }

            using var line = new Pen(Theme.Border, Math.Max(1, h / 60));
            g.DrawLine(line, pad, h - 1, Width - pad, h - 1);
        }
    }
}

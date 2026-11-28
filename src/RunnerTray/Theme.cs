using System.Drawing.Drawing2D;
using Microsoft.Win32;

namespace RunnerTray;

/// <summary>
/// Colours and fonts.
/// Palettes: GitHub dark (default) and GitHub light, chosen by the Theme setting ("system" follows the Windows
/// app mode). Both are checked in unit tests: text at least 4.5:1 (WCAG 2.2 AA, 1.4.3), badges, badge glyphs and
/// the focus ring at least 3:1 (1.4.11); see <see cref="Palette.Checks"/>.
/// Windows high contrast mode: system colours are used instead, whatever the setting (1.4.11, 1.4.8).
/// Windows "Text size" (Settings > Accessibility) scales all text (1.4.4).
/// </summary>
internal static class Theme
{
    private static Palette _palette = Palette.Dark;

    /// <summary>Windows high contrast mode is on. Read again by <see cref="Use"/>.</summary>
    public static bool HighContrast { get; private set; } = SystemInformation.HighContrast;

    /// <summary>The light palette is in use (never in high contrast mode).</summary>
    public static bool IsLight => !HighContrast && _palette == Palette.Light;

    /// <summary>Windows text scaling: 1.0 to 2.25.</summary>
    public static readonly float TextScale = ReadTextScale();

    public static Color Bg => HighContrast ? SystemColors.Window : C(_palette.Bg);
    public static Color Surface => HighContrast ? SystemColors.Window : C(_palette.Surface);
    public static Color Hover => HighContrast ? SystemColors.Highlight : C(_palette.Hover);
    public static Color Border => HighContrast ? SystemColors.WindowText : C(_palette.Border);
    public static Color Fg => HighContrast ? SystemColors.WindowText : C(_palette.Fg);
    public static Color Muted => HighContrast ? SystemColors.WindowText : C(_palette.Muted);
    public static Color Focus => HighContrast ? SystemColors.Highlight : C(_palette.Focus);
    public static Color Green => HighContrast ? SystemColors.WindowText : C(_palette.Green);
    public static Color Red => HighContrast ? SystemColors.WindowText : C(_palette.Red);
    public static Color Blue => HighContrast ? SystemColors.WindowText : C(_palette.Blue);
    public static Color Yellow => HighContrast ? SystemColors.WindowText : C(_palette.Yellow);
    public static Color Gray => HighContrast ? SystemColors.WindowText : C(_palette.Gray);
    public static Color ErrorBg => HighContrast ? SystemColors.Window : C(_palette.ErrorBg);

    /// <summary>Glyph colour drawn on top of a status badge.</summary>
    public static Color OnBadge => HighContrast ? SystemColors.Window : C(_palette.OnBadge);

    /// <summary>
    /// Every themed colour, most used first. A control colour found here can be mapped to the same entry of
    /// another palette, so the panel can switch without being built again.
    /// </summary>
    public static Color[] Swatches() => new[] { Bg, Fg, Surface, Muted, Hover, Border, Focus, Blue, Green, Red, Yellow, Gray, ErrorBg, OnBadge };

    /// <summary>
    /// Picks the palette for the Theme setting and reads high contrast mode again.
    /// Returns true when the colours changed, so the panel must be redrawn.
    /// </summary>
    public static bool Use(string? mode)
    {
        var before = (HighContrast, _palette);
        HighContrast = SystemInformation.HighContrast;
        _palette = Palette.For(ThemeModes.UseLight(mode, AppsUseLightTheme()));
        return before != (HighContrast, _palette);
    }

    /// <summary>The Windows app mode (Settings > Personalization > Colors). Null when Windows does not say.</summary>
    private static bool? AppsUseLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v ? v == 1 : null;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    private static Color C(Rgb c) => Color.FromArgb(c.R, c.G, c.B);

    public static readonly Font Title = Make("Segoe UI Semibold", 12f);
    public static readonly Font Body = Make("Segoe UI", 9.5f);
    public static readonly Font Strong = Make("Segoe UI Semibold", 9.5f);
    public static readonly Font Small = Make("Segoe UI", 8.5f);
    public static readonly Font Section = Make("Segoe UI Semibold", 8f);

    /// <summary>Group headers in Recent runs.</summary>
    public static readonly Font Group = Make("Segoe UI Semibold", 8.5f);

    /// <summary>Icons on small buttons (search, close), from the Windows icon font.</summary>
    public static readonly Font Icon = Make("Segoe MDL2 Assets", 9f);

    public static int Scaled(int logical) => (int)Math.Round(logical * TextScale);

    private static Font Make(string family, float size) => new(family, size * TextScale);

    private static float ReadTextScale()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Accessibility");
        return key?.GetValue("TextScaleFactor") is int v && v is >= 100 and <= 225 ? v / 100f : 1f;
    }

    public static Color For(RunState s) => s switch
    {
        RunState.Success => Green,
        RunState.Failure => Red,
        RunState.Running => Blue,
        RunState.Queued => Yellow,
        _ => Gray,
    };

    /// <summary>Words for screen readers and tooltips, so state never depends on colour alone (1.4.1).</summary>
    public static string Words(RunState s) => s switch
    {
        RunState.Success => "Passed",
        RunState.Failure => "Failed",
        RunState.Running => "Running",
        RunState.Queued => "Queued",
        RunState.Cancelled => "Cancelled",
        _ => "Finished",
    };

    public static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var d = radius * 2;
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static string Age(DateTimeOffset t)
    {
        var s = (DateTimeOffset.Now - t).TotalSeconds;
        return s switch
        {
            < 60 => "now",
            < 3600 => $"{(int)(s / 60)}m ago",
            < 86400 => $"{(int)(s / 3600)}h ago",
            _ => $"{(int)(s / 86400)}d ago",
        };
    }

    public static string Elapsed(DateTimeOffset start)
    {
        var e = DateTimeOffset.Now - start;
        if (e < TimeSpan.Zero) e = TimeSpan.Zero;
        return e.TotalHours >= 1 ? $"{(int)e.TotalHours}:{e.Minutes:00}:{e.Seconds:00}" : $"{(int)e.TotalMinutes}:{e.Seconds:00}";
    }

    /// <summary>Spoken form of a duration, for screen readers.</summary>
    public static string ElapsedWords(DateTimeOffset start)
    {
        var e = DateTimeOffset.Now - start;
        if (e < TimeSpan.Zero) e = TimeSpan.Zero;
        return e.TotalHours >= 1 ? $"running for {(int)e.TotalHours} hours {e.Minutes} minutes"
            : $"running for {(int)e.TotalMinutes} minutes {e.Seconds} seconds";
    }
}

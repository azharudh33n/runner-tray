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

    public static Color Bg => Get(ColorRole.Bg);
    public static Color Surface => Get(ColorRole.Surface);
    public static Color Hover => Get(ColorRole.Hover);
    public static Color Border => Get(ColorRole.Border);
    public static Color Fg => Get(ColorRole.Fg);
    public static Color Muted => Get(ColorRole.Muted);
    public static Color Focus => Get(ColorRole.Focus);
    public static Color Green => Get(ColorRole.Green);
    public static Color Red => Get(ColorRole.Red);
    public static Color Blue => Get(ColorRole.Blue);
    public static Color Yellow => Get(ColorRole.Yellow);
    public static Color Gray => Get(ColorRole.Gray);
    public static Color ErrorBg => Get(ColorRole.ErrorBg);

    /// <summary>Glyph colour drawn on top of a status badge.</summary>
    public static Color OnBadge => Get(ColorRole.OnBadge);

    private static readonly ColorRoleMap<Control> Roles = new();

    /// <summary>The colour of a role: a system colour in high contrast mode, else from the palette.</summary>
    public static Color Get(ColorRole role) => !HighContrast ? C(_palette.Get(role)) : ColorRoles.HighContrast(role) switch
    {
        SystemColorRole.Window => SystemColors.Window,
        SystemColorRole.Highlight => SystemColors.Highlight,
        _ => SystemColors.WindowText,
    };

    /// <summary>
    /// Colours a control by role and remembers the roles, so <see cref="Repaint"/> can colour it again after the
    /// theme changes. Null: that colour is not set.
    /// </summary>
    public static void Paint(Control control, ColorRole? back = null, ColorRole? fore = null, ColorRole? border = null, ColorRole? hoverBack = null)
    {
        if (back is { } b) Roles.Set(control, ColorPart.Back, b);
        if (fore is { } f) Roles.Set(control, ColorPart.Fore, f);
        if (border is { } r) Roles.Set(control, ColorPart.Border, r);
        if (hoverBack is { } h) Roles.Set(control, ColorPart.HoverBack, h);
        Apply(control);
    }

    /// <summary>Colours a control and everything in it again from their roles. Controls without roles stay as they are.</summary>
    public static void Repaint(Control root)
    {
        Apply(root);
        foreach (Control child in root.Controls) Repaint(child);
    }

    private static void Apply(Control control)
    {
        foreach (var (part, role) in Roles.Get(control))
        {
            var color = Get(role);
            switch (part)
            {
                case ColorPart.Back: control.BackColor = color; break;
                case ColorPart.Fore: control.ForeColor = color; break;
                case ColorPart.Border when control is Button button: button.FlatAppearance.BorderColor = color; break;
                case ColorPart.HoverBack when control is Button button: button.FlatAppearance.MouseOverBackColor = color; break;
            }
        }
    }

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

    /// <summary>The user interface font: Segoe UI, or Yu Gothic UI for Japanese (Segoe UI has no Japanese letters).</summary>
    public static string UiFont => Japanese ? "Yu Gothic UI" : "Segoe UI";

    /// <summary>The semibold user interface font, for titles and headings.</summary>
    public static string UiFontSemibold => Japanese ? "Yu Gothic UI Semibold" : "Segoe UI Semibold";

    private static bool Japanese => System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ja";

    public static readonly Font Title = Make(UiFontSemibold, 12f);
    public static readonly Font Body = Make(UiFont, 9.5f);
    public static readonly Font Strong = Make(UiFontSemibold, 9.5f);
    public static readonly Font Small = Make(UiFont, 8.5f);
    public static readonly Font Section = Make(UiFontSemibold, 8f);

    /// <summary>Group headers in Recent runs.</summary>
    public static readonly Font Group = Make(UiFontSemibold, 8.5f);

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
        RunState.Success => Strings.StatePassed,
        RunState.Failure => Strings.StateFailed,
        RunState.Running => Strings.StateRunning,
        RunState.Queued => Strings.StateQueued,
        RunState.Cancelled => Strings.StateCancelled,
        _ => Strings.StateFinished,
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
            < 60 => Strings.AgeNow,
            < 3600 => Lang.Format(Strings.AgeMinutes, (int)(s / 60)),
            < 86400 => Lang.Format(Strings.AgeHours, (int)(s / 3600)),
            _ => Lang.Format(Strings.AgeDays, (int)(s / 86400)),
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
        return e.TotalHours >= 1 ? Lang.Format(Strings.RunningForHours, (int)e.TotalHours, e.Minutes)
            : Lang.Format(Strings.RunningForMinutes, (int)e.TotalMinutes, e.Seconds);
    }
}

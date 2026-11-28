namespace RunnerTray;

/// <summary>A colour as red, green and blue (0 to 255), with WCAG contrast maths.</summary>
public readonly record struct Rgb(byte R, byte G, byte B)
{
    /// <summary>Reads "#RRGGBB" or "RRGGBB".</summary>
    public static Rgb Parse(string hex)
    {
        var h = hex.TrimStart('#');
        if (h.Length != 6)
        {
            throw new FormatException($"Expected #RRGGBB, got \"{hex}\".");
        }

        var value = Convert.ToInt32(h, 16);
        return new Rgb((byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }

    /// <summary>Relative luminance, 0 (black) to 1 (white), as WCAG 2.2 defines it.</summary>
    public double Luminance => (0.2126 * Channel(R)) + (0.7152 * Channel(G)) + (0.0722 * Channel(B));

    /// <summary>WCAG contrast ratio between two colours: 1 (same) to 21 (black on white).</summary>
    public static double Contrast(Rgb a, Rgb b)
    {
        var la = a.Luminance;
        var lb = b.Luminance;
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    public override string ToString() => $"#{R:X2}{G:X2}{B:X2}";

    private static double Channel(byte v)
    {
        var c = v / 255.0;
        return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }
}

/// <summary>One colour pair that must meet a WCAG contrast minimum.</summary>
public sealed record ContrastCheck(string What, Rgb Front, Rgb Back, double Minimum)
{
    public double Ratio => Rgb.Contrast(Front, Back);

    public bool Passes => Ratio >= Minimum;
}

/// <summary>
/// Panel colours. Text colours (Fg, Muted, Link) have at least 4.5:1 against every background they are drawn on
/// (WCAG 2.2 AA, 1.4.3). Status badges, badge glyphs and the focus ring have at least 3:1 (1.4.11).
/// </summary>
public sealed record Palette(
    string Name,
    Rgb Bg,
    Rgb Surface,
    Rgb Hover,
    Rgb Border,
    Rgb Fg,
    Rgb Muted,
    Rgb Focus,
    Rgb Green,
    Rgb Red,
    Rgb Blue,
    Rgb Yellow,
    Rgb Gray,
    Rgb ErrorBg,
    Rgb OnBadge)
{
    /// <summary>The GitHub dark palette.</summary>
    public static readonly Palette Dark = new(
        "dark",
        Bg: Rgb.Parse("#0D1117"),
        Surface: Rgb.Parse("#161B22"),
        Hover: Rgb.Parse("#21262D"),
        Border: Rgb.Parse("#30363D"),
        Fg: Rgb.Parse("#E6EDF3"),
        Muted: Rgb.Parse("#8B949E"),
        Focus: Rgb.Parse("#79C0FF"),
        Green: Rgb.Parse("#3FB950"),
        Red: Rgb.Parse("#F85149"),
        Blue: Rgb.Parse("#58A6FF"),
        Yellow: Rgb.Parse("#D29922"),
        Gray: Rgb.Parse("#6E7681"),
        ErrorBg: Rgb.Parse("#490202"),
        OnBadge: Rgb.Parse("#0D1117"));

    /// <summary>The GitHub light palette, with a darker blue so live timers stay readable on the hover colour.</summary>
    public static readonly Palette Light = new(
        "light",
        Bg: Rgb.Parse("#FFFFFF"),
        Surface: Rgb.Parse("#F6F8FA"),
        Hover: Rgb.Parse("#EAEEF2"),
        Border: Rgb.Parse("#D0D7DE"),
        Fg: Rgb.Parse("#1F2328"),
        Muted: Rgb.Parse("#59636E"),
        Focus: Rgb.Parse("#0969DA"),
        Green: Rgb.Parse("#1A7F37"),
        Red: Rgb.Parse("#CF222E"),
        Blue: Rgb.Parse("#0550AE"),
        Yellow: Rgb.Parse("#9A6700"),
        Gray: Rgb.Parse("#6E7781"),
        ErrorBg: Rgb.Parse("#FFEBE9"),
        OnBadge: Rgb.Parse("#FFFFFF"));

    /// <summary>The light or the dark palette.</summary>
    public static Palette For(bool light) => light ? Light : Dark;

    /// <summary>Every colour pair the panel draws, with the WCAG minimum it must meet.</summary>
    public IEnumerable<ContrastCheck> Checks()
    {
        const double text = 4.5;
        const double graphic = 3.0;
        var backgrounds = new[] { ("Bg", Bg), ("Surface", Surface), ("Hover", Hover) };
        foreach (var (name, back) in backgrounds)
        {
            yield return new ContrastCheck($"Fg text on {name}", Fg, back, text);
            yield return new ContrastCheck($"Muted text on {name}", Muted, back, text);
            yield return new ContrastCheck($"Blue text (timers, links) on {name}", Blue, back, text);
            yield return new ContrastCheck($"Focus ring on {name}", Focus, back, graphic);
        }

        yield return new ContrastCheck("Fg text on ErrorBg", Fg, ErrorBg, text);
        yield return new ContrastCheck("Fg text on Surface button over ErrorBg", Fg, Surface, text);

        var badges = new[] { ("Green", Green), ("Red", Red), ("Blue", Blue), ("Yellow", Yellow), ("Gray", Gray) };
        foreach (var (name, fill) in badges)
        {
            yield return new ContrastCheck($"{name} badge on Bg", fill, Bg, graphic);
            yield return new ContrastCheck($"{name} badge on Hover", fill, Hover, graphic);
            yield return new ContrastCheck($"Glyph on {name} badge", OnBadge, fill, graphic);
        }
    }
}

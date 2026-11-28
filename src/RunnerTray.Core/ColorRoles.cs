using System.Runtime.CompilerServices;

namespace RunnerTray;

/// <summary>What a colour is for in the panel. Each palette, and high contrast mode, gives every role a colour.</summary>
public enum ColorRole { Bg, Surface, Hover, Border, Fg, Muted, Focus, Green, Red, Blue, Yellow, Gray, ErrorBg, OnBadge }

/// <summary>Which colour of a control a role is used for.</summary>
public enum ColorPart { Back, Fore, Border, HoverBack }

/// <summary>The Windows system colours used in high contrast mode.</summary>
public enum SystemColorRole { Window, WindowText, Highlight }

/// <summary>Colours by role.</summary>
public static class ColorRoles
{
    /// <summary>
    /// The system colour for a role in high contrast mode. Several roles share one system colour, so a colour
    /// alone cannot tell which role it had: keep the role (see <see cref="ColorRoleMap{TKey}"/>).
    /// </summary>
    public static SystemColorRole HighContrast(ColorRole role) => role switch
    {
        ColorRole.Bg or ColorRole.Surface or ColorRole.ErrorBg or ColorRole.OnBadge => SystemColorRole.Window,
        ColorRole.Hover or ColorRole.Focus => SystemColorRole.Highlight,
        _ => SystemColorRole.WindowText,
    };

    /// <summary>The colour of a role in a palette.</summary>
    public static Rgb Get(this Palette p, ColorRole role) => role switch
    {
        ColorRole.Bg => p.Bg,
        ColorRole.Surface => p.Surface,
        ColorRole.Hover => p.Hover,
        ColorRole.Border => p.Border,
        ColorRole.Fg => p.Fg,
        ColorRole.Muted => p.Muted,
        ColorRole.Focus => p.Focus,
        ColorRole.Green => p.Green,
        ColorRole.Red => p.Red,
        ColorRole.Blue => p.Blue,
        ColorRole.Yellow => p.Yellow,
        ColorRole.Gray => p.Gray,
        ColorRole.ErrorBg => p.ErrorBg,
        ColorRole.OnBadge => p.OnBadge,
        _ => throw new ArgumentOutOfRangeException(nameof(role), role, null),
    };
}

/// <summary>
/// Remembers the colour role of each part of an element (a control), so the colours can be set again by role
/// when the theme changes. Elements are held weakly: a disposed control is forgotten.
/// </summary>
public sealed class ColorRoleMap<TKey>
    where TKey : class
{
    private readonly ConditionalWeakTable<TKey, Dictionary<ColorPart, ColorRole>> _roles = new();

    /// <summary>Gives a part of an element a role. A later call for the same part replaces it.</summary>
    public void Set(TKey element, ColorPart part, ColorRole role) => _roles.GetOrCreateValue(element)[part] = role;

    /// <summary>The roles of an element's parts. Empty when the element has none.</summary>
    public IReadOnlyDictionary<ColorPart, ColorRole> Get(TKey element) =>
        _roles.TryGetValue(element, out var roles) ? roles : new Dictionary<ColorPart, ColorRole>();
}

using System.Globalization;
using System.Reflection;
using System.Resources;
using System.Text;

namespace RunnerTray;

/// <summary>
/// The language of the user interface: the "Language" setting, formatting of translated text, and plural forms.
/// Translated text is in Strings.resx (Core) and Strings.resx (app); see docs/TRANSLATION.md.
/// </summary>
public static partial class Lang
{
    /// <summary>The default setting: follow the Windows display language.</summary>
    public const string System = "system";

    /// <summary>Pseudo-localization: English made 40 % longer, with accents. For layout tests; not in the Language list.</summary>
    public const string Pseudo = "qps-ploc";

    /// <summary>The languages RunnerTray speaks. English is the neutral language (Strings.resx).</summary>
    public static IReadOnlyList<string> Languages { get; } = new[] { "en", "de", "es", "fr", "ja" };

    /// <summary>True while pseudo-localization is on.</summary>
    public static bool IsPseudo { get; private set; }

    /// <summary>The Windows display language when RunnerTray started, before <see cref="Apply"/> set the chosen one.</summary>
    public static CultureInfo SystemCulture { get; private set; } = CultureInfo.CurrentUICulture;

    /// <summary>The name of <see cref="SystemCulture"/> in that language, for "System (Deutsch)".</summary>
    public static string SystemLanguageName => LanguageName(SystemCulture);

    /// <summary>"Deutsch" for de-DE: the language without the country, in that language, starting with a capital.</summary>
    public static string LanguageName(CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        var neutral = culture.IsNeutralCulture || culture.Parent.Equals(CultureInfo.InvariantCulture) ? culture : culture.Parent;
        var name = neutral.NativeName;
        return name.Length == 0 ? "English" : string.Concat(char.ToUpper(name[0], neutral).ToString(), name[1..]);
    }

    /// <summary>The Language setting in use since start: "system", a language, or <see cref="Pseudo"/>.</summary>
    public static string Setting { get; private set; } = System;

    private static bool _applied;

    /// <summary>"system", a language of <see cref="Languages"/>, or <see cref="Pseudo"/>. Anything else is "system".</summary>
    public static string Normalize(string? language)
    {
        var value = (language ?? "").Trim();
        if (value.Equals(Pseudo, StringComparison.OrdinalIgnoreCase))
        {
            return Pseudo;
        }

        if (value.Length == 0 || value.Equals(System, StringComparison.OrdinalIgnoreCase))
        {
            return System;
        }

        try
        {
            // "de-AT" or "ja-JP" become their language.
            var name = CultureInfo.GetCultureInfo(value).TwoLetterISOLanguageName;
            return Languages.FirstOrDefault(l => l.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? System;
        }
        catch (CultureNotFoundException)
        {
            return System;
        }
    }

    /// <summary>The name of a language in that language, for the Language list: "Deutsch", "日本語".</summary>
    public static string NativeName(string language) => Normalize(language) switch
    {
        "en" => "English",
        "de" => "Deutsch",
        "es" => "Español",
        "fr" => "Français",
        "ja" => "日本語",
        Pseudo => "[Ƥšéûðö]",
        var other => other,
    };

    /// <summary>
    /// The culture for the text of the user interface. "system": <paramref name="system"/> (the Windows display
    /// language at start; a language without a translation shows English).
    /// </summary>
    public static CultureInfo Resolve(string? language, CultureInfo system)
    {
        var value = Normalize(language);
        return value == System ? system : CultureInfo.GetCultureInfo(value);
    }

    /// <summary>
    /// Sets the user interface language for the whole app. Call once at start, before any window is created.
    /// <paramref name="stringClasses"/> are the generated Strings classes of the app (this library's is added); with
    /// <see cref="Pseudo"/> they return pseudo-localized English.
    /// </summary>
    public static void Apply(string? language, params Type[] stringClasses)
    {
        ArgumentNullException.ThrowIfNull(stringClasses);
        if (!_applied)
        {
            SystemCulture = CultureInfo.CurrentUICulture;
            _applied = true;
        }

        Setting = Normalize(language);
        var culture = Resolve(language, SystemCulture);
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        IsPseudo = Normalize(language) == Pseudo;
        if (!IsPseudo)
        {
            return;
        }

        foreach (var type in stringClasses.Append(typeof(Strings)).Distinct())
        {
            // The generated class keeps its ResourceManager in a private field; give it one that lengthens the English text.
            var field = type.GetField("resourceMan", BindingFlags.NonPublic | BindingFlags.Static);
            if (field is null)
            {
                Log.Warn($"Pseudo-localization is not available for {type.FullName}.");
                continue;
            }

            field.SetValue(null, new PseudoResourceManager("RunnerTray.Strings", type.Assembly));
        }
    }

    /// <summary>A translated text with its values: string.Format in the user interface culture.</summary>
    public static string Format(string format, params object?[] args) =>
        string.Format(CultureInfo.CurrentUICulture, format, args);

    /// <summary>
    /// The plural form for <paramref name="count"/> in the user interface language, formatted with the count as {0}
    /// and <paramref name="args"/> as {1}, {2} and so on. Languages without plural forms (Japanese) use <paramref name="other"/>.
    /// </summary>
    public static string Plural(long count, string one, string other, params object?[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var form = IsOne(count, CultureInfo.CurrentUICulture) ? one : other;
        return string.Format(CultureInfo.CurrentUICulture, form, new object?[] { count }.Concat(args).ToArray());
    }

    /// <summary>
    /// A label without its access key and colon, for an accessible name: "&amp;Theme:" gives "Theme",
    /// "テーマ(&amp;T):" gives "テーマ", "&amp;Thème :" gives "Thème".
    /// </summary>
    public static string PlainLabel(string label)
    {
        ArgumentNullException.ThrowIfNull(label);
        var text = AccessKeyInBrackets().Replace(label, "");
        text = text.Replace("&&", "\u0001", StringComparison.Ordinal).Replace("&", "", StringComparison.Ordinal).Replace('\u0001', '&');
        return text.Trim().TrimEnd(':', '：').TrimEnd();
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"\s?\(&\w\)")]
    private static partial System.Text.RegularExpressions.Regex AccessKeyInBrackets();

    /// <summary>The CLDR "one" category for whole numbers: 1 in most languages, 0 and 1 in French, never in Japanese.</summary>
    public static bool IsOne(long count, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        return culture.TwoLetterISOLanguageName switch
        {
            "ja" or "zh" or "ko" => false,
            "fr" or "pt" => count is 0 or 1,
            _ => count == 1,
        };
    }

    /// <summary>
    /// English made about 40 % longer with accented letters, in brackets: "[Šéţţîñĝš ·····]". Placeholders such as {0},
    /// access keys (&amp;) and line breaks stay as they are, so the text still works where it is used.
    /// </summary>
    public static string ToPseudo(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length == 0)
        {
            return text;
        }

        var result = new StringBuilder("[", text.Length * 2);
        var inPlaceholder = false;
        var letters = 0;
        foreach (var c in text)
        {
            if (c == '{') inPlaceholder = true;
            if (!inPlaceholder && char.IsLetter(c)) letters++;
            result.Append(inPlaceholder ? c : Accent(c));
            if (c == '}') inPlaceholder = false;
        }

        var padding = Math.Max(1, (int)Math.Ceiling(text.Length * 0.4));
        result.Append(' ').Append('·', Math.Max(1, padding - 2)).Append(']');
        return result.ToString();
    }

    private const string Plain = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const string Accented = "àƀçðéƒĝĥîĵķļɱñöþǫŕšţûṽŵẋýžÅƁÇÐÉƑĜĤÎĴĶĻṀÑÖÞǪŔŠŢÛṼŴẊÝŽ";

    private static char Accent(char c)
    {
        var i = Plain.IndexOf(c, StringComparison.Ordinal);
        return i < 0 ? c : Accented[i];
    }

    /// <summary>
    /// Returns the English text of a Strings class as pseudo-localized text. English asked for on purpose
    /// (<see cref="CultureInfo.InvariantCulture"/>, for example for the CCTray feed) stays English.
    /// </summary>
    private sealed class PseudoResourceManager(string baseName, Assembly assembly) : ResourceManager(baseName, assembly)
    {
        public override string? GetString(string name, CultureInfo? culture) =>
            base.GetString(name, CultureInfo.InvariantCulture) is { } text
                ? (CultureInfo.InvariantCulture.Equals(culture) ? text : ToPseudo(text))
                : null;
    }
}

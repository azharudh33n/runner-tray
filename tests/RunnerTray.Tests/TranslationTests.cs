using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace RunnerTray.Tests;

/// <summary>
/// Every translation has the same keys, placeholders and access keys as English (Strings.resx in Core and in the
/// app), every text formats in its culture, and the plural helper picks the right form.
/// </summary>
public partial class TranslationTests
{
    private static readonly string[] Translations = { "de", "es", "fr", "ja" };

    public static TheoryData<string, string> Files()
    {
        var data = new TheoryData<string, string>();
        foreach (var project in new[] { "RunnerTray.Core", "RunnerTray" })
        {
            foreach (var language in Translations)
            {
                data.Add(project, language);
            }
        }

        return data;
    }

    private static string SourceFolder(string project)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "RunnerTray.sln")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        return Path.Combine(dir.FullName, "src", project);
    }

    /// <summary>The texts of Strings.resx (language null) or Strings.LANGUAGE.resx, by key.</summary>
    private static Dictionary<string, string> Texts(string project, string? language)
    {
        var name = language is null ? "Strings.resx" : $"Strings.{language}.resx";
        var file = XDocument.Load(Path.Combine(SourceFolder(project), name));
        return file.Root!.Elements("data").ToDictionary(d => (string)d.Attribute("name")!, d => (string?)d.Element("value") ?? "", StringComparer.Ordinal);
    }

    [GeneratedRegex(@"\{(\d+)(?:[,:][^}]*)?\}")]
    private static partial Regex Placeholder();

    private static List<string> Placeholders(string text) =>
        Placeholder().Matches(text).Select(m => m.Value).Distinct().Order(StringComparer.Ordinal).ToList();

    /// <summary>The number of access keys: "&amp;" before a letter, not "&amp;&amp;".</summary>
    private static int AccessKeys(string text) => Regex.Matches(text.Replace("&&", "", StringComparison.Ordinal), "&[^&]").Count;

    [Theory]
    [MemberData(nameof(Files))]
    public void Every_language_has_exactly_the_english_keys(string project, string language)
    {
        var english = Texts(project, null);
        var translated = Texts(project, language);

        Assert.Empty(english.Keys.Except(translated.Keys).Order(StringComparer.Ordinal)); // missing
        Assert.Empty(translated.Keys.Except(english.Keys).Order(StringComparer.Ordinal)); // extra
        Assert.DoesNotContain(translated, t => t.Value.Trim().Length == 0 && english[t.Key].Trim().Length > 0);
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void Every_translation_keeps_the_placeholders_and_the_access_key(string project, string language)
    {
        var english = Texts(project, null);
        var problems = Texts(project, language)
            .Where(t => english.ContainsKey(t.Key))
            .Where(t => !Placeholders(t.Value).SequenceEqual(Placeholders(english[t.Key])) || AccessKeys(t.Value) != AccessKeys(english[t.Key]))
            .Select(t => $"{t.Key}: \"{english[t.Key]}\" / \"{t.Value}\"")
            .ToList();

        Assert.Empty(problems);
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void Every_text_formats_in_its_culture(string project, string language)
    {
        var culture = CultureInfo.GetCultureInfo(language);
        var time = new DateTimeOffset(2026, 11, 28, 14, 5, 9, TimeSpan.Zero);
        foreach (var (key, text) in Texts(project, language))
        {
            // A placeholder with a format such as {0:HH:mm} gets a time; the others get a number or a name.
            var matches = Placeholder().Matches(text);
            var count = matches.Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) + 1).DefaultIfEmpty(0).Max();
            var timed = matches.Where(m => m.Value.Contains(':', StringComparison.Ordinal)).Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).ToHashSet();
            var args = Enumerable.Range(0, count).Select(i => timed.Contains(i) ? time : i % 2 == 0 ? 3 : (object)"octo").ToArray();
            var formatted = string.Format(culture, text, args);
            Assert.False(formatted.Contains('{', StringComparison.Ordinal) && !text.Contains("{{", StringComparison.Ordinal), $"{key} keeps a placeholder: {formatted}");
        }
    }

    [Fact]
    public void Every_plural_text_has_both_forms()
    {
        foreach (var project in new[] { "RunnerTray.Core", "RunnerTray" })
        {
            var keys = Texts(project, null).Keys.ToHashSet(StringComparer.Ordinal);
            foreach (var key in keys.Where(k => k.EndsWith("One", StringComparison.Ordinal)))
            {
                Assert.Contains(key[..^3] + "Other", keys);
            }
        }
    }

    [Fact]
    public void Translations_say_they_are_machine_made()
    {
        foreach (var project in new[] { "RunnerTray.Core", "RunnerTray" })
        {
            foreach (var language in Translations)
            {
                var text = File.ReadAllText(Path.Combine(SourceFolder(project), $"Strings.{language}.resx"));
                Assert.Contains("Machine translation", text, StringComparison.Ordinal);
            }
        }
    }

    [Theory]
    [InlineData("de", "Runner offline")]
    [InlineData("es", "Runner sin conexión")]
    [InlineData("fr", "Runner hors ligne")]
    [InlineData("ja", "ランナーがオフライン")]
    public void The_satellite_assembly_gives_the_translated_text(string language, string expected)
    {
        Assert.Equal(expected, Strings.ResourceManager.GetString(nameof(Strings.HealthTitleOffline), CultureInfo.GetCultureInfo(language)));
        Assert.Equal("Runner offline", Strings.ResourceManager.GetString(nameof(Strings.HealthTitleOffline), CultureInfo.GetCultureInfo("en-US")));
        Assert.Equal("Runner offline", Strings.ResourceManager.GetString(nameof(Strings.HealthTitleOffline), CultureInfo.GetCultureInfo("pt-BR"))); // no translation: English
    }

    [Fact]
    public void Text_follows_the_user_interface_culture_with_its_number_format()
    {
        var before = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
            Assert.Equal("1 Repository übersprungen (Actions aus oder kein Zugriff).", Lang.Plural(1, Strings.ReposSkippedOne, Strings.ReposSkippedOther));
            Assert.Equal("1500 Repositorys übersprungen (Actions aus oder kein Zugriff).", Lang.Plural(1500, Strings.ReposSkippedOne, Strings.ReposSkippedOther));
            Assert.Equal("2 Stunden 5 Minuten", RunnerHealth.Minutes(TimeSpan.FromMinutes(125)));

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("ja-JP");
            Assert.Equal("1 時間 1 分", RunnerHealth.Minutes(TimeSpan.FromMinutes(61)));
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }
    }

    [Theory]
    [InlineData("en", 1, true)]
    [InlineData("en", 0, false)]
    [InlineData("en", 2, false)]
    [InlineData("de", 1, true)]
    [InlineData("de", 21, false)]
    [InlineData("es", 1, true)]
    [InlineData("es", 0, false)]
    [InlineData("fr", 0, true)]
    [InlineData("fr", 1, true)]
    [InlineData("fr", 2, false)]
    [InlineData("ja", 1, false)]
    [InlineData("ja", 5, false)]
    public void Plural_category_one_follows_the_language(string language, long count, bool one) =>
        Assert.Equal(one, Lang.IsOne(count, CultureInfo.GetCultureInfo(language)));

    [Fact]
    public void Plural_formats_the_count_and_the_other_values()
    {
        Assert.Equal("1 run", Lang.Plural(1, "{0} run", "{0} runs"));
        Assert.Equal("2 runs", Lang.Plural(2, "{0} run", "{0} runs"));
        Assert.Equal("broken by ana and 3 others", Lang.Plural(3, "broken by {1} and {0} other", "broken by {1} and {0} others", "ana"));
        Assert.Equal("0 runs", Lang.Plural(0, "{0} run", "{0} runs"));
    }

    [Theory]
    [InlineData(null, "system")]
    [InlineData("", "system")]
    [InlineData("System", "system")]
    [InlineData("de", "de")]
    [InlineData("DE-at", "de")]
    [InlineData("ja-JP", "ja")]
    [InlineData("fr", "fr")]
    [InlineData("pt-BR", "system")] // no translation yet
    [InlineData("klingon", "system")]
    [InlineData("qps-ploc", "qps-ploc")]
    public void Language_setting_is_normalized(string? value, string expected) => Assert.Equal(expected, Lang.Normalize(value));

    [Fact]
    public void System_language_follows_windows_and_a_choice_wins()
    {
        var windows = CultureInfo.GetCultureInfo("es-MX");
        Assert.Equal(windows, Lang.Resolve("system", windows));
        Assert.Equal("ja", Lang.Resolve("ja", windows).Name);
        Assert.Equal("Español", Lang.LanguageName(windows));
        Assert.Equal("Deutsch", Lang.NativeName("de"));
        Assert.Equal("日本語", Lang.NativeName("ja"));
    }

    [Theory]
    [InlineData("&Theme:", "Theme")]
    [InlineData("Group runs &by:", "Group runs by")]
    [InlineData("テーマ(&T):", "テーマ")]
    [InlineData("&Thème :", "Thème")]
    [InlineData("R&&D &team", "R&D team")]
    public void Plain_label_drops_the_access_key_and_the_colon(string label, string expected) =>
        Assert.Equal(expected, Lang.PlainLabel(label));

    [Fact]
    public void Pseudo_localization_is_40_percent_longer_with_accents_and_keeps_placeholders()
    {
        const string english = "Notify when a run &fails: {0} of {1:HH:mm}";
        var pseudo = Lang.ToPseudo(english);

        Assert.True(pseudo.Length >= english.Length * 1.4, pseudo);
        Assert.Contains("{0}", pseudo, StringComparison.Ordinal);
        Assert.Contains("{1:HH:mm}", pseudo, StringComparison.Ordinal);
        Assert.Contains("&ƒ", pseudo, StringComparison.Ordinal); // the access key stays on the same letter
        Assert.DoesNotContain("Notify", pseudo, StringComparison.Ordinal);
        Assert.StartsWith("[", pseudo, StringComparison.Ordinal);
        var formatted = string.Format(CultureInfo.InvariantCulture, pseudo, 3, new DateTime(2026, 1, 1, 14, 5, 0));
        Assert.Contains(" 3 ", formatted, StringComparison.Ordinal);
        Assert.Contains("14:05", formatted, StringComparison.Ordinal);
        Assert.Equal("", Lang.ToPseudo(""));
    }

    [Fact]
    public void Language_setting_defaults_to_system_and_is_cleaned()
    {
        Assert.Equal("system", new AppConfig().Language);
        var config = new AppConfig { Language = "fr-CA" };
        config.Normalize();
        Assert.Equal("fr", config.Language);
        config.Language = "xx";
        config.Normalize();
        Assert.Equal("system", config.Language);
    }

    [Fact]
    public void Language_is_read_from_the_file_before_start_without_changing_it()
    {
        var path = Path.Combine(Path.GetTempPath(), $"rt-lang-{Guid.NewGuid():N}.json");
        try
        {
            Assert.Equal("system", AppConfig.ReadLanguage(path)); // missing file: not created
            Assert.False(File.Exists(path));
            File.WriteAllText(path, "{ \"language\": \"ja\", // comment\n }");
            Assert.Equal("ja", AppConfig.ReadLanguage(path));
            File.WriteAllText(path, "{ \"language\": 5 }");
            Assert.Equal("system", AppConfig.ReadLanguage(path));
            File.WriteAllText(path, "[ broken");
            Assert.Equal("system", AppConfig.ReadLanguage(path));
            Assert.Equal("[ broken", File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Language_is_a_setting_of_this_pc_and_never_exported()
    {
        var config = new AppConfig { Language = "de" };
        config.Normalize();
        var file = JsonNode.Parse(SettingsTransfer.Export(config, includeDocker: true, DateTimeOffset.Now))!;
        Assert.Null(file["settings"]!["language"]);

        var mine = new AppConfig { Language = "ja" };
        mine.Normalize();
        var import = SettingsTransfer.Read("{\"format\":\"runnertray-settings\",\"version\":1,\"settings\":{\"language\":\"de\"}}", mine);
        Assert.Equal("ja", import.Config!.Language);
    }

    [Fact]
    public void Feed_state_stays_english_in_another_language()
    {
        var before = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
            var run = new RunInfo(1, "web", "CI", "main", "push", "ana", RunState.Failure, DateTimeOffset.Now, DateTimeOffset.Now, "https://github.com/o/web/actions/runs/1");
            Assert.Equal("Fehlgeschlagen", TeamScreenView.Words(run));
            Assert.Equal("Failed", TeamScreenView.Words(run, CultureInfo.InvariantCulture));
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }
    }
}

using System.Text.Json;
using System.Text.Json.Nodes;

namespace RunnerTray;

/// <summary>
/// Default settings for new users from an IT department: %ProgramData%\RunnerTray\preset.json. On the first
/// start of a user (no config.json yet), RunnerTray copies it into config.json. Later starts never read it, so
/// users can change every setting a policy does not set. The file has the shape of config.json, or of a file
/// made with Export settings.
/// </summary>
public static class PresetConfig
{
    /// <summary>Largest preset file read: 1 MB.</summary>
    public const int MaxBytes = 1_000_000;

    /// <summary>%ProgramData%\RunnerTray\preset.json.</summary>
    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "RunnerTray", "preset.json");

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private static readonly JsonDocumentOptions ReadOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>
    /// Default settings with the preset's values over them. Names are matched without regard to case; unknown
    /// names are ignored. Null with <paramref name="error"/> when the text cannot be used.
    /// </summary>
    public static AppConfig? Parse(string json, out string? error)
    {
        error = null;
        try
        {
            if (JsonNode.Parse(json, documentOptions: ReadOptions) is not JsonObject root)
            {
                error = "preset.json is not a JSON object.";
                return null;
            }

            // A file made with Export settings has the settings inside "settings".
            var values = root["format"] is JsonValue format && format.TryGetValue<string>(out var name) && name == SettingsTransfer.Format
                && root["settings"] is JsonObject exported
                ? exported
                : root;

            var merged = JsonSerializer.SerializeToNode(new AppConfig(), Options)!.AsObject();
            var known = merged.Select(p => p.Key).ToList();
            foreach (var (key, value) in values)
            {
                if (known.FirstOrDefault(k => k.Equals(key, StringComparison.OrdinalIgnoreCase)) is { } match)
                {
                    merged[match] = value?.DeepClone();
                }
            }

            var config = merged.Deserialize<AppConfig>(Options) ?? new AppConfig();
            config.Normalize();
            return config;
        }
        catch (JsonException ex)
        {
            error = $"preset.json has an error{(ex.LineNumber is { } line ? $" on line {line + 1}" : "")}: {ex.Message}";
            return null;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or FormatException)
        {
            // A name written twice, or a value of the wrong kind.
            error = $"preset.json has a value RunnerTray cannot use: {ex.Message}";
            return null;
        }
    }

    /// <summary>
    /// On a user's first start (no settings file yet), writes the preset as the settings file. True when it did.
    /// A missing, too large or broken preset changes nothing (the problem is logged). Never throws.
    /// </summary>
    public static bool CopyOnFirstStart(string presetPath, string configPath)
    {
        try
        {
            if (File.Exists(configPath) || !File.Exists(presetPath))
            {
                return false;
            }

            if (new FileInfo(presetPath).Length > MaxBytes)
            {
                Log.Warn($"{presetPath} is larger than 1 MB; it is not used.");
                return false;
            }

            if (Parse(File.ReadAllText(presetPath), out var error) is not { } preset)
            {
                Log.Warn($"{presetPath}: {error} It is not used.");
                return false;
            }

            preset.Save(configPath);
            Log.Info($"Settings created from {presetPath}.");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Could not use {presetPath}: {ex.Message}");
            return false;
        }
    }
}

using System.Text.Json;
using System.Text.Json.Nodes;

namespace RunnerTray;

/// <summary>The settings read from a shared file, what they change, or why the file cannot be used.</summary>
/// <param name="Config">The current settings with the shared ones replaced, or null when the file cannot be used.</param>
/// <param name="Changes">One line per changed setting, for example "Owner: your account → acme".</param>
/// <param name="Error">A sentence for the user when the file cannot be used, or null.</param>
public sealed record SettingsImport(AppConfig? Config, IReadOnlyList<string> Changes, string? Error)
{
    /// <summary>Lists in the file that are longer than RunnerTray keeps, for example "500 repositories; only the first 100 are kept."</summary>
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();

    public static SettingsImport Failed(string error) => new(null, Array.Empty<string>(), error);
}

/// <summary>
/// Shares settings with a team as a JSON file: the watch list, filters and notification rules.
/// Personal and machine settings stay on this PC: the shortcut key, refresh interval, updates, a pause,
/// and the Docker settings unless the user asks for them. RunnerTray keeps no tokens in its settings.
/// </summary>
public static class SettingsTransfer
{
    /// <summary>The value of "format" in every exported file.</summary>
    public const string Format = "runnertray-settings";

    /// <summary>The file version written. Newer files are read too; settings this version does not know are ignored.</summary>
    public const int Version = 1;

    /// <summary>Settings that are never exported or imported (camelCase names as in config.json).</summary>
    internal static readonly string[] LocalOnly =
    {
        "hotkey", "refreshSeconds", "autoUpdate", "updateChannel", "notificationsPausedUntil",
        "playSound", // a personal choice, like the shortcut key
        "theme", "groupRunsBy", "compactRows", // how the panel looks on this PC
        "pullRequestsCollapsed", // an open or closed panel section on this PC
        "shareCcTrayFeed", "feedPort", "teamScreenMonitor", // a listener and a display on this PC
    };

    /// <summary>Settings about this PC's Docker containers, shared only when the user ticks "include Docker settings".</summary>
    internal static readonly string[] Docker = { "dockerJobLabel", "dockerWorkDir" };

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

    /// <summary>Lists with a limit (see <see cref="AppConfig.Normalize"/>): the noun for the warning and the most entries kept.</summary>
    private static readonly (string Key, string Noun, int Max)[] Limits =
    {
        ("repos", "repositories", AppConfig.MaxRepos),
        ("branchFilter", "branches", AppConfig.MaxListItems),
        ("pinnedRepos", "pinned repositories", AppConfig.MaxListItems),
        ("mutedWorkflows", "muted workflows", AppConfig.MaxMutedWorkflows),
        ("mutedActors", "muted people", AppConfig.MaxListItems),
        ("workflowRules", "rules per workflow", WorkflowRules.Max),
    };

    /// <summary>Names people see in the change summary. Other settings get words from their name.</summary>
    private static readonly Dictionary<string, string> Names = new(StringComparer.Ordinal)
    {
        ["owner"] = "Owner",
        ["repos"] = "Repositories",
        ["lookbackDays"] = "Look back (days)",
        ["runCount"] = "Runs shown",
        ["branchFilter"] = "Branches",
        ["pinnedRepos"] = "Pinned repositories",
        ["showPullRequests"] = "Show my pull requests",
        ["notifyPullRequests"] = "Notify about my pull requests",
        ["showSelfHostedRunners"] = "Self-hosted runners",
        ["mutedWorkflows"] = "Mute workflows",
        ["mutedActors"] = "Mute people",
        ["muteBots"] = "Mute bots",
        ["notifyEvents"] = "Run events",
        ["workflowRules"] = "Rules per workflow",
        ["notifyOnFailure"] = "Notify when a run fails",
        ["notifyOnSuccess"] = "Notify when a run passes",
        ["notifyOnStart"] = "Notify when a run starts",
        ["notifyOnFixed"] = "Notify when a failing workflow is fixed",
        ["notifyStillFailing"] = "Notify when a workflow fails again",
        ["dockerJobLabel"] = "Docker label on this PC",
        ["dockerWorkDir"] = "Runner work folder",
    };

    /// <summary>The shared settings as an indented JSON file.</summary>
    public static string Export(AppConfig config, bool includeDocker, DateTimeOffset now)
    {
        var settings = new JsonObject();
        foreach (var (name, value) in ToObject(config))
        {
            if (IsShared(name, includeDocker))
            {
                settings[name] = value?.DeepClone();
            }
        }

        var file = new JsonObject
        {
            ["format"] = Format,
            ["version"] = Version,
            ["exported"] = now.ToString("O"),
            ["settings"] = settings,
        };
        return file.ToJsonString(Options);
    }

    /// <summary>
    /// Reads a file made by <see cref="Export"/> and puts its shared settings over <paramref name="current"/>.
    /// Settings that are unknown or kept local are ignored. Never throws for a bad file.
    /// </summary>
    public static SettingsImport Read(string json, AppConfig current)
    {
        try
        {
            return ReadFile(json, current);
        }
        catch (ArgumentException)
        {
            // JsonObject refuses a name that is written twice.
            return SettingsImport.Failed("The file has the same setting twice. It is not a RunnerTray settings file, or it was changed by hand. Nothing was changed.");
        }
        catch (Exception ex)
        {
            // A file from someone else must never stop Settings; say that it cannot be used.
            Log.Warn($"Settings import failed: {ex.GetType().Name}: {ex.Message}");
            return SettingsImport.Failed("The file has a value RunnerTray cannot use. Nothing was changed.");
        }
    }

    private static SettingsImport ReadFile(string json, AppConfig current)
    {
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(json, documentOptions: ReadOptions);
        }
        catch (JsonException ex)
        {
            var where = ex.LineNumber is { } line ? $" on line {line + 1}" : "";
            return SettingsImport.Failed($"The file has an error{where}. It is not a RunnerTray settings file, or it was changed by hand.");
        }

        if (root is not JsonObject file
            || file["format"] is not JsonValue format || !format.TryGetValue<string>(out var name) || name != Format
            || file["settings"] is not JsonObject settings)
        {
            return SettingsImport.Failed("This file is not a RunnerTray settings file. Choose a file made with Export settings.");
        }

        var before = ToObject(current);
        var merged = ToObject(current);
        foreach (var (key, value) in settings)
        {
            // Names are matched as config.json writes them; a setting this version does not know is skipped.
            if (merged.ContainsKey(key) && IsShared(key, includeDocker: true))
            {
                merged[key] = value?.DeepClone();
            }
        }

        AppConfig result;
        try
        {
            result = merged.Deserialize<AppConfig>(Options) ?? current.Clone();
        }
        catch (JsonException ex)
        {
            var setting = ex.Path is { Length: > 2 } path ? path.TrimStart('$', '.') : "a setting";
            return SettingsImport.Failed($"The file has a value RunnerTray cannot read ({setting}). Nothing was changed.");
        }

        result.Normalize();
        var after = ToObject(result);
        var changes = new List<string>();
        foreach (var (key, value) in after)
        {
            var old = before[key];
            if (IsShared(key, includeDocker: true) && !JsonNode.DeepEquals(old, value))
            {
                changes.Add($"{Label(key)}: {Show(key, old)} → {Show(key, value)}");
            }
        }

        return new SettingsImport(result, changes, null) { Warnings = LimitWarnings(settings) };
    }

    /// <summary>"500 repositories; only the first 100 are kept." for each list in the file over its limit.</summary>
    private static List<string> LimitWarnings(JsonObject settings)
    {
        var warnings = new List<string>();
        foreach (var (key, noun, max) in Limits)
        {
            if (settings[key] is JsonArray list)
            {
                var count = list
                    .Select(v => v switch
                    {
                        JsonValue value when value.TryGetValue<string>(out var text) => text.Trim(),
                        JsonObject rule when rule["pattern"] is JsonValue pattern && pattern.TryGetValue<string>(out var text) => text.Trim(),
                        _ => "",
                    })
                    .Where(t => t.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Count();
                if (count > max)
                {
                    warnings.Add($"{count} {noun}; only the first {max} are kept.");
                }
            }
        }

        return warnings;
    }

    private static JsonObject ToObject(AppConfig config) => JsonSerializer.SerializeToNode(config, Options)!.AsObject();

    private static bool IsShared(string name, bool includeDocker) =>
        !LocalOnly.Contains(name, StringComparer.Ordinal) && (includeDocker || !Docker.Contains(name, StringComparer.Ordinal));

    private static string Label(string key)
    {
        if (Names.TryGetValue(key, out var known))
        {
            return known;
        }

        // "muteBots" gives "Mute bots".
        var words = string.Concat(key.Select((c, i) => i > 0 && char.IsUpper(c) ? " " + char.ToLowerInvariant(c) : c.ToString()));
        return string.Concat(char.ToUpperInvariant(words[0]).ToString(), words[1..]);
    }

    private static string Show(string key, JsonNode? value)
    {
        switch (value)
        {
            case null:
                return "none";
            case JsonArray list:
                var items = list.Select(Item).Where(i => i.Length > 0).ToList();
                return items.Count == 0 ? "none"
                    : items.Count <= 4 ? string.Join(", ", items)
                    : $"{string.Join(", ", items.Take(3))} and {items.Count - 3} more";
            case JsonValue v when v.TryGetValue<bool>(out var flag):
                return flag ? "on" : "off";
            case JsonValue v when v.TryGetValue<string>(out var text):
                return text.Length > 0 ? text : key == "owner" ? "your account" : "none";
            default:
                return value.ToJsonString();
        }
    }

    /// <summary>A list entry for the change summary: a rule per workflow is "web/Deploy: all".</summary>
    private static string Item(JsonNode? item) => item is JsonObject rule
        ? $"{rule["pattern"]}: {rule["notify"]}"
        : item?.ToString() ?? "";
}

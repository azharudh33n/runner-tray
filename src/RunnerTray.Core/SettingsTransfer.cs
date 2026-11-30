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
/// The accounts (server, owner, repositories, filters) are shared without their IDs; the first account is also
/// written in the top-level settings of older versions, so RunnerTray 1.2 reads the file too.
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
        "language", // the language of this PC's user
        "pullRequestsCollapsed", // an open or closed panel section on this PC
        "shareCcTrayFeed", "feedPort", "teamScreenMonitor", // a listener and a display on this PC
        "startupOffered", // whether this PC's user saw the Start with Windows offer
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

    /// <summary>Lists with a limit (see <see cref="AppConfig.Normalize"/>): the warning ({0} entries, {1} kept) and the most entries kept.</summary>
    private static readonly (string Key, Func<string> Warning, int Max)[] Limits =
    {
        ("repos", () => Strings.LimitRepos, AppConfig.MaxRepos),
        ("branchFilter", () => Strings.LimitBranches, AppConfig.MaxListItems),
        ("pinnedRepos", () => Strings.LimitPinned, AppConfig.MaxListItems),
        ("mutedWorkflows", () => Strings.LimitMutedWorkflows, AppConfig.MaxMutedWorkflows),
        ("mutedActors", () => Strings.LimitMutedPeople, AppConfig.MaxListItems),
        ("workflowRules", () => Strings.LimitRules, WorkflowRules.Max),
    };

    /// <summary>Names people see in the change summary, in the user interface language. Other settings get words from their name.</summary>
    private static readonly Dictionary<string, Func<string>> Names = new(StringComparer.Ordinal)
    {
        ["accounts"] = () => Strings.SettingAccounts,
        ["host"] = () => Strings.SettingServer,
        ["name"] = () => Strings.SettingName,
        ["clientId"] = () => Strings.SettingClientId,
        ["owner"] = () => Strings.SettingOwner,
        ["repos"] = () => Strings.SettingRepositories,
        ["lookbackDays"] = () => Strings.SettingLookBack,
        ["runCount"] = () => Strings.SettingRunsShown,
        ["branchFilter"] = () => Strings.SettingBranches,
        ["pinnedRepos"] = () => Strings.SettingPinned,
        ["showPullRequests"] = () => Strings.SettingShowPrs,
        ["notifyPullRequests"] = () => Strings.SettingNotifyPrs,
        ["showSelfHostedRunners"] = () => Strings.SettingSelfHosted,
        ["mutedWorkflows"] = () => Strings.SettingMuteWorkflows,
        ["mutedActors"] = () => Strings.SettingMutePeople,
        ["muteBots"] = () => Strings.SettingMuteBots,
        ["notifyEvents"] = () => Strings.SettingRunEvents,
        ["workflowRules"] = () => Strings.SettingRules,
        ["notifyOnFailure"] = () => Strings.SettingNotifyFailure,
        ["notifyOnSuccess"] = () => Strings.SettingNotifySuccess,
        ["notifyOnStart"] = () => Strings.SettingNotifyStart,
        ["notifyOnFixed"] = () => Strings.SettingNotifyFixed,
        ["notifyStillFailing"] = () => Strings.SettingNotifyStillFailing,
        ["dockerJobLabel"] = () => Strings.SettingDockerLabel,
        ["dockerWorkDir"] = () => Strings.SettingDockerWorkDir,
    };

    /// <summary>The shared settings as an indented JSON file.</summary>
    public static string Export(AppConfig config, bool includeDocker, DateTimeOffset now)
    {
        var settings = new JsonObject();
        foreach (var (name, value) in ToObject(Normalized(config)))
        {
            if (IsShared(name, includeDocker))
            {
                settings[name] = value?.DeepClone();
            }
        }

        // An account's ID names its sign-in on this PC; it means nothing on another PC.
        foreach (var account in (settings["accounts"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
        {
            account.Remove("id");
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
            return SettingsImport.Failed(Strings.ImportSameSettingTwice);
        }
        catch (Exception ex)
        {
            // A file from someone else must never stop Settings; say that it cannot be used.
            Log.Warn($"Settings import failed: {ex.GetType().Name}: {ex.Message}");
            return SettingsImport.Failed(Strings.ImportBadValue);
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
            return SettingsImport.Failed(ex.LineNumber is { } line ? Lang.Format(Strings.ImportErrorOnLine, line + 1) : Strings.ImportError);
        }

        if (root is not JsonObject file
            || file["format"] is not JsonValue format || !format.TryGetValue<string>(out var name) || name != Format
            || file["settings"] is not JsonObject settings)
        {
            return SettingsImport.Failed(Strings.ImportNotSettingsFile);
        }

        current = Normalized(current);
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

        if (settings["accounts"] is JsonArray accounts)
        {
            KeepSignIns(accounts, merged, current);
        }
        else if (merged["accounts"] is JsonArray { Count: > 0 } mine && mine[0] is JsonObject first)
        {
            // A file from RunnerTray 1.2 or older: its watch settings are for the first account.
            foreach (var legacy in AppConfig.LegacyWatchNames.Where(settings.ContainsKey))
            {
                first[legacy] = settings[legacy]?.DeepClone();
            }
        }

        AppConfig result;
        try
        {
            result = merged.Deserialize<AppConfig>(Options) ?? current.Clone();
        }
        catch (JsonException ex)
        {
            var setting = ex.Path is { Length: > 2 } path ? path[(path.LastIndexOf('.') + 1)..] : Strings.ASetting;
            return SettingsImport.Failed(Lang.Format(Strings.ImportCannotRead, setting));
        }

        result.Normalize();
        result.KeepLoadError(current); // imported over a broken file: saving keeps a copy of it
        var after = ToObject(result);
        var changes = new List<string>();
        foreach (var (key, value) in after)
        {
            var old = before[key];
            if (key == "accounts")
            {
                changes.AddRange(AccountChanges(current.Accounts, result.Accounts));
            }
            else if (IsShared(key, includeDocker: true) && !AppConfig.LegacyWatchNames.Contains(key) && !JsonNode.DeepEquals(old, value))
            {
                changes.Add(Lang.Format(Strings.ChangeLine, Label(key), Show(key, old), Show(key, value)));
            }
        }

        var warnings = LimitWarnings(settings);
        foreach (var account in (settings["accounts"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
        {
            warnings.AddRange(LimitWarnings(account));
        }

        if (settings["accounts"] is JsonArray { Count: > AppConfig.MaxAccounts } many)
        {
            warnings.Insert(0, Lang.Format(Strings.LimitAccounts, many.Count, AppConfig.MaxAccounts));
        }

        return new SettingsImport(result, changes, null) { Warnings = warnings.Distinct().ToList() };
    }

    /// <summary>A normalized copy, so settings from before 1.3 have their account.</summary>
    private static AppConfig Normalized(AppConfig config)
    {
        var copy = config.Clone();
        copy.Normalize();
        return copy;
    }

    /// <summary>
    /// The file has no account IDs. An imported account on the same server as one of this PC's accounts takes its
    /// ID, so its sign-in is kept; other accounts get a new ID and need a sign-in.
    /// </summary>
    private static void KeepSignIns(JsonArray imported, JsonObject merged, AppConfig current)
    {
        var free = current.Accounts.ToList();
        var copy = new JsonArray();
        foreach (var node in imported)
        {
            if (node is not JsonObject account)
            {
                copy.Add(node?.DeepClone());
                continue;
            }

            var clone = account.DeepClone().AsObject();
            var host = GitHubHosts.Normalize(clone["host"] is JsonValue h && h.TryGetValue<string>(out var text) ? text : GitHubHosts.DotCom);
            var same = free.FirstOrDefault(a => a.Host.Equals(host.Length == 0 ? GitHubHosts.DotCom : host, StringComparison.OrdinalIgnoreCase));
            clone.Remove("id");
            if (same is not null)
            {
                clone["id"] = same.Id;
                free.Remove(same);
            }

            copy.Add(clone);
        }

        merged["accounts"] = copy;
    }

    /// <summary>
    /// What changes in the accounts, in words. The same number of accounts on the same servers: each changed
    /// setting, with the account's name first when there are several. Otherwise one line with both lists.
    /// </summary>
    private static IEnumerable<string> AccountChanges(List<AccountConfig> before, List<AccountConfig> after)
    {
        var sameShape = before.Count == after.Count
            && before.Zip(after).All(p => p.First.Host.Equals(p.Second.Host, StringComparison.OrdinalIgnoreCase));
        if (!sameShape)
        {
            yield return Lang.Format(Strings.ChangeLine, Strings.SettingAccounts, string.Join(", ", before.Select(a => a.Describe())), string.Join(", ", after.Select(a => a.Describe())));
            yield break;
        }

        for (var i = 0; i < after.Count; i++)
        {
            var old = JsonSerializer.SerializeToNode(before[i], Options)!.AsObject();
            var now = JsonSerializer.SerializeToNode(after[i], Options)!.AsObject();
            var prefix = after.Count > 1 ? $"{after[i].DisplayName}: " : "";
            foreach (var (key, value) in now)
            {
                if (key != "id" && !JsonNode.DeepEquals(old[key], value))
                {
                    yield return prefix + Lang.Format(Strings.ChangeLine, Label(key), Show(key, old[key]), Show(key, value));
                }
            }
        }
    }

    /// <summary>"500 repositories; only the first 100 are kept." for each list in the file over its limit.</summary>
    private static List<string> LimitWarnings(JsonObject? settings)
    {
        var warnings = new List<string>();
        foreach (var (key, warning, max) in Limits)
        {
            if (settings?[key] is JsonArray list)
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
                    warnings.Add(Lang.Format(warning(), count, max));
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
            return known();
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
                return Strings.ValueNone;
            case JsonArray list:
                var items = list.Select(Item).Where(i => i.Length > 0).ToList();
                return items.Count == 0 ? Strings.ValueNone
                    : items.Count <= 4 ? string.Join(", ", items)
                    : Lang.Format(Strings.ListAndMore, string.Join(", ", items.Take(3)), items.Count - 3);
            case JsonValue v when v.TryGetValue<bool>(out var flag):
                return flag ? Strings.ValueOn : Strings.ValueOff;
            case JsonValue v when v.TryGetValue<string>(out var text):
                return text.Length > 0 ? text : key == "owner" ? Strings.YourAccount : Strings.ValueNone;
            default:
                return value.ToJsonString();
        }
    }

    /// <summary>A list entry for the change summary: a rule per workflow is "web/Deploy: all".</summary>
    private static string Item(JsonNode? item) => item is JsonObject rule
        ? $"{rule["pattern"]}: {rule["notify"]}"
        : item?.ToString() ?? "";
}

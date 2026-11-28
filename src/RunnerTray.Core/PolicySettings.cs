using System.Security;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32;

namespace RunnerTray;

/// <summary>Reads policy values by name. A DWORD is an int, a string is a string, a multi-string is a string array.</summary>
public interface IPolicyStore
{
    /// <summary>The value, or null when it is not set or cannot be read.</summary>
    object? Read(string name);
}

/// <summary>Policy values in the registry, for example HKLM\Software\Policies\RunnerTray. Never throws.</summary>
public sealed class RegistryPolicyStore : IPolicyStore
{
    /// <summary>The policy key under HKLM and HKCU.</summary>
    public const string KeyPath = @"Software\Policies\RunnerTray";

    private readonly RegistryKey _root;
    private readonly string _keyPath;

    /// <summary>Tests pass their own key path so they never read the real policies.</summary>
    public RegistryPolicyStore(RegistryKey root, string keyPath = KeyPath)
    {
        _root = root;
        _keyPath = keyPath;
    }

    /// <summary>Policies for every user of this PC (HKLM).</summary>
    public static RegistryPolicyStore Machine { get; } = new(Registry.LocalMachine);

    /// <summary>Policies for the signed-in user (HKCU).</summary>
    public static RegistryPolicyStore User { get; } = new(Registry.CurrentUser);

    public object? Read(string name)
    {
        try
        {
            using var key = _root.OpenSubKey(_keyPath);
            return key?.GetValue(name);
        }
        catch (Exception ex) when (ex is SecurityException or IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Could not read the policy {name}: {ex.Message}");
            return null;
        }
    }
}

/// <summary>Policy values from a dictionary: for tests, and for demo mode through RUNNERTRAY_TEST_POLICY.</summary>
public sealed class DictionaryPolicyStore : IPolicyStore
{
    private readonly Dictionary<string, object> _values;

    public DictionaryPolicyStore(IDictionary<string, object> values)
    {
        _values = new Dictionary<string, object>(values, StringComparer.OrdinalIgnoreCase);
    }

    public object? Read(string name) => _values.TryGetValue(name, out var value) ? value : null;

    /// <summary>
    /// Values from a JSON object, for example {"Owner":"acme","AutoUpdate":0,"AllowedHosts":["ghe.acme.com"]}:
    /// a number is a DWORD, text is a string, a list is a multi-string. Bad JSON gives no values.
    /// </summary>
    public static DictionaryPolicyStore FromJson(string? json)
    {
        var values = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!string.IsNullOrWhiteSpace(json) && JsonNode.Parse(json) is JsonObject root)
            {
                foreach (var (name, node) in root)
                {
                    object? value = node switch
                    {
                        JsonValue v when v.TryGetValue<int>(out var number) => number,
                        JsonValue v when v.TryGetValue<string>(out var text) => text,
                        JsonArray list => list.Select(i => i?.ToString() ?? "").ToArray(),
                        _ => null,
                    };
                    if (value is not null) values[name] = value;
                }
            }
        }
        catch (JsonException)
        {
            // Test input only; no values.
        }

        return new DictionaryPolicyStore(values);
    }
}

/// <summary>
/// Settings that an organization sets with Group Policy or Intune, in HKLM\Software\Policies\RunnerTray
/// (every user) and HKCU\Software\Policies\RunnerTray (one user). A value in HKLM wins over the same value in
/// HKCU. A set value overrides config.json, and Settings shows it turned off with "Set by your organization".
/// Values of the wrong kind are ignored. Null properties are not set.
/// </summary>
public sealed record PolicySettings
{
    /// <summary>The note next to a setting that a policy sets.</summary>
    public const string Note = "Set by your organization.";

    /// <summary>Value names in the registry and in the ADMX template.</summary>
    public static class Names
    {
        public const string AutoUpdate = "AutoUpdate";
        public const string UpdateChannel = "UpdateChannel";
        public const string DisableStartWithWindows = "DisableStartWithWindows";
        public const string ForceStartWithWindows = "ForceStartWithWindows";
        public const string Owner = "Owner";
        public const string Repos = "Repos";
        public const string AllowedHosts = "AllowedHosts";
        public const string FeedAllowed = "FeedAllowed";
        public const string Hotkey = "Hotkey";
    }

    /// <summary>No policies.</summary>
    public static PolicySettings None { get; } = new();

    /// <summary>Install updates automatically: on (1) or off (0).</summary>
    public bool? AutoUpdate { get; init; }

    /// <summary>"stable" or "beta".</summary>
    public string? UpdateChannel { get; init; }

    /// <summary>
    /// Start with Windows: false when DisableStartWithWindows is 1, true when ForceStartWithWindows is 1.
    /// When both are 1, off wins.
    /// </summary>
    public bool? StartWithWindows { get; init; }

    /// <summary>The owner to watch. Empty: the signed-in account.</summary>
    public string? Owner { get; init; }

    /// <summary>The repositories to watch, from a comma-separated string. Empty: all with recent pushes.</summary>
    public IReadOnlyList<string>? Repos { get; init; }

    /// <summary>Server host names RunnerTray may use, for example github.com and a GitHub Enterprise Server.</summary>
    public IReadOnlyList<string>? AllowedHosts { get; init; }

    /// <summary>Whether the local CCTray feed may be turned on: 1 allowed, 0 never.</summary>
    public bool? FeedAllowed { get; init; }

    /// <summary>The shortcut key. Empty: off.</summary>
    public string? Hotkey { get; init; }

    /// <summary>
    /// Reads the policies from the stores. For each value, the first store that has a usable value wins:
    /// pass HKLM first, then HKCU.
    /// </summary>
    public static PolicySettings Read(params IPolicyStore[] stores)
    {
        T? First<T>(string name, Func<object, T?> parse) where T : class
        {
            foreach (var store in stores)
            {
                if (store.Read(name) is not { } raw) continue;
                if (parse(raw) is { } value) return value;
                Log.Warn($"The policy {name} has a value RunnerTray cannot use; it is ignored.");
            }

            return null;
        }

        bool? Flag(string name) => First<object>(name, v => v is int n && n is 0 or 1 ? n == 1 : null) as bool?;

        var disable = Flag(Names.DisableStartWithWindows) == true;
        var force = Flag(Names.ForceStartWithWindows) == true;
        return new PolicySettings
        {
            AutoUpdate = Flag(Names.AutoUpdate),
            UpdateChannel = First(Names.UpdateChannel, v => v is string s && s.Trim().ToLowerInvariant() is UpdateChannels.Stable or UpdateChannels.Beta ? s.Trim().ToLowerInvariant() : null),
            StartWithWindows = disable ? false : force ? true : null,
            Owner = First(Names.Owner, v => v is string s ? s.Trim() : null),
            Repos = First(Names.Repos, v => List(v) is { } list ? list.Take(AppConfig.MaxRepos).ToList() : null),
            // "https://GHE.acme.com/" and "ghe.acme.com" are the same server, as in the account settings.
            AllowedHosts = First(Names.AllowedHosts, v => List(v)?.Select(GitHubHosts.Normalize).Where(h => h.Length > 0).Distinct().ToList()),
            FeedAllowed = Flag(Names.FeedAllowed),
            Hotkey = First(Names.Hotkey, v => v is not string s ? null
                : string.IsNullOrWhiteSpace(s) ? ""
                : GlobalHotkey.TryParse(s, out var key) ? key.ToString()
                : null),
        };
    }

    /// <summary>One line per policy that is set, for example "Owner: acme", in the order of <see cref="Names"/>.</summary>
    public IReadOnlyList<string> Lines
    {
        get
        {
            static string OnOff(bool value) => value ? "on" : "off";
            static string Text(string value) => value.Length == 0 ? "(empty)" : value;
            static string Items(IReadOnlyList<string> items) => items.Count == 0 ? "(empty)" : string.Join(", ", items);
            var lines = new List<string>();
            if (AutoUpdate is { } update) lines.Add($"Install updates automatically: {OnOff(update)}");
            if (UpdateChannel is { } channel) lines.Add($"Get updates from: {channel}");
            if (StartWithWindows is { } startup) lines.Add($"Start with Windows: {OnOff(startup)}");
            if (Owner is { } owner) lines.Add($"Owner: {(owner.Length == 0 ? "the signed-in account" : owner)}");
            if (Repos is { } repos) lines.Add($"Repositories: {(repos.Count == 0 ? "all with recent pushes" : string.Join(", ", repos))}");
            if (AllowedHosts is { } hosts) lines.Add($"Allowed servers: {Items(hosts)}");
            if (FeedAllowed is { } feed) lines.Add($"CCTray feed allowed: {(feed ? "yes" : "no")}");
            if (Hotkey is { } hotkey) lines.Add($"Shortcut key: {(hotkey.Length == 0 ? "off" : Text(hotkey))}");
            return lines;
        }
    }

    /// <summary>How many policies are set.</summary>
    public int Count => Lines.Count;

    /// <summary>True when RunnerTray may use this server: no AllowedHosts policy, or the host is in it. Case does not matter.</summary>
    public bool IsHostAllowed(string host) =>
        AllowedHosts is null || AllowedHosts.Contains((host ?? "").Trim(), StringComparer.OrdinalIgnoreCase);

    /// <summary>A comma- or semicolon-separated string, or a multi-string: trimmed, no empty entries, no duplicates.</summary>
    private static List<string>? List(object value) => (value switch
    {
        string s => s.Split(new[] { ',', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
        string[] items => items.Select(i => (i ?? "").Trim()),
        _ => null,
    })?.Where(i => i.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}

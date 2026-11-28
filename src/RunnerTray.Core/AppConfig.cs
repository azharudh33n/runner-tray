using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace RunnerTray;

/// <summary>Settings in %APPDATA%\RunnerTray\config.json.</summary>
public sealed class AppConfig
{
    /// <summary>GitHub user or organization to watch. Empty: the signed-in user.</summary>
    public string Owner { get; set; } = "";

    /// <summary>Repositories to watch. Empty: every repository pushed in the last LookbackDays.</summary>
    public List<string> Repos { get; set; } = new();

    public int LookbackDays { get; set; } = 2;

    public int RunCount { get; set; } = 15;

    /// <summary>Leave passing runs out of the Recent runs list. The summary line still counts them.</summary>
    public bool HidePassingRuns { get; set; }

    /// <summary>Only show runs on these branches, for example "main" and "release/*". * matches any text. Empty: all branches.</summary>
    public List<string> BranchFilter { get; set; } = new();

    /// <summary>Only show runs started by the signed-in user.</summary>
    public bool OnlyMyRuns { get; set; }

    /// <summary>Repositories whose runs come first in the list. Nothing is hidden.</summary>
    public List<string> PinnedRepos { get; set; } = new();

    /// <summary>Show "My pull requests" in the panel: the checks of my pull requests and the ones that wait for my review.</summary>
    public bool ShowPullRequests { get; set; } = true;

    /// <summary>Notify when my pull request's checks fail or turn green, and when someone asks for my review.</summary>
    public bool NotifyPullRequests { get; set; } = true;

    /// <summary>The "My pull requests" section of the panel is closed.</summary>
    public bool PullRequestsCollapsed { get; set; }

    /// <summary>Global shortcut that opens or closes the panel, for example "Ctrl+Alt+Shift+R". Empty: off.</summary>
    public string Hotkey { get; set; } = GlobalHotkey.Default;

    /// <summary>Panel colours: "system" follows the Windows app mode, "light" or "dark". High contrast mode always wins.</summary>
    public string Theme { get; set; } = ThemeModes.System;

    /// <summary>Headers in the Recent runs list: "none", "repository" or "status".</summary>
    public string GroupRunsBy { get; set; } = RunGroupings.None;

    /// <summary>Smaller rows: one line per run.</summary>
    public bool CompactRows { get; set; }

    /// <summary>Refresh interval while nothing is running. Runs in progress refresh every 15 seconds.</summary>
    public int RefreshSeconds { get; set; } = 60;

    /// <summary>Show the organization's self-hosted runners (needs organization admin access).</summary>
    public bool ShowSelfHostedRunners { get; set; } = true;

    /// <summary>Only show self-hosted runners whose name contains this text. Empty: all.</summary>
    public string RunnerNameFilter { get; set; } = "";

    /// <summary>
    /// Docker label of runner containers on this machine, for example "ci-job=build-box".
    /// When set, the popup shows which repository and job each local container is running.
    /// </summary>
    public string DockerJobLabel { get; set; } = "";

    /// <summary>Runner work folder inside those containers.</summary>
    public string DockerWorkDir { get; set; } = "/actions-runner/_work";

    /// <summary>Alert when a self-hosted runner that was online is offline for more than RunnerOfflineMinutes.</summary>
    public bool AlertRunnerOffline { get; set; } = true;

    public int RunnerOfflineMinutes { get; set; } = 5;

    /// <summary>Alert when a run waits for a runner for more than JobWaitingMinutes.</summary>
    public bool AlertJobWaiting { get; set; } = true;

    public int JobWaitingMinutes { get; set; } = 10;

    /// <summary>Alert when a runner container on this PC stops while it runs a job.</summary>
    public bool AlertContainerStopped { get; set; } = true;

    public bool NotifyOnFailure { get; set; } = true;

    public bool NotifyOnSuccess { get; set; }

    /// <summary>Notify when a run starts.</summary>
    public bool NotifyOnStart { get; set; }

    /// <summary>Notify when a workflow passes after it failed on the same branch.</summary>
    public bool NotifyOnFixed { get; set; } = true;

    /// <summary>Notify when a workflow fails again after a failure. Needs NotifyOnFailure.</summary>
    public bool NotifyStillFailing { get; set; } = true;

    /// <summary>No notifications for these: "repo", "owner/repo" or "repo/Workflow name". Case does not matter.</summary>
    public List<string> MutedWorkflows { get; set; } = new();

    /// <summary>No run notifications until this time. Null: not paused.</summary>
    public DateTimeOffset? NotificationsPausedUntil { get; set; }

    /// <summary>No notifications for runs started by these GitHub logins. Case does not matter. Their runs still show.</summary>
    public List<string> MutedActors { get; set; } = new();

    /// <summary>No notifications for runs started by bot accounts (logins that end in "[bot]").</summary>
    public bool MuteBots { get; set; }

    /// <summary>Run events that notify: push, pull_request, schedule, workflow_dispatch and other. Default: all.</summary>
    public List<string> NotifyEvents { get; set; } = NotificationPolicy.EventGroups.ToList();

    /// <summary>
    /// Notifications per workflow: a pattern ("owner/repo/Workflow", "repo/Workflow", "*/Workflow", "owner/repo"
    /// or "repo") and "default", "all", "failures" or "off". The most specific pattern wins. See <see cref="RunnerTray.WorkflowRules"/>.
    /// </summary>
    public List<WorkflowRule> WorkflowRules { get; set; } = new();

    /// <summary>Play the Windows notification sound with a notification.</summary>
    public bool PlaySound { get; set; }

    /// <summary>Download and install new versions automatically (installed version only).</summary>
    public bool AutoUpdate { get; set; } = true;

    /// <summary>Update channel: "stable", or "beta" to also get GitHub pre-releases (installed version only).</summary>
    public string UpdateChannel { get; set; } = UpdateChannels.Stable;

    /// <summary>Serve the status as a CCTray feed on http://127.0.0.1:FeedPort/cctray.xml (this PC only).</summary>
    public bool ShareCcTrayFeed { get; set; }

    /// <summary>Port of the CCTray feed on 127.0.0.1.</summary>
    public int FeedPort { get; set; } = DefaultFeedPort;

    /// <summary>The display for the team screen, as Windows names it (for example DISPLAY2). Empty: the main display.</summary>
    public string TeamScreenMonitor { get; set; } = "";

    public const int DefaultFeedPort = 8452;

    /// <summary>Lowest feed port. Lower ports are often used by Windows services.</summary>
    public const int MinFeedPort = 1024;

    public const int MaxFeedPort = 65535;

    /// <summary>Longest limit for runner alerts: one day.</summary>
    public const int MaxAlertMinutes = 1440;

    /// <summary>Most repositories in <see cref="Repos"/>: each costs one request per refresh.</summary>
    public const int MaxRepos = 100;

    /// <summary>Most entries in <see cref="MutedWorkflows"/>.</summary>
    public const int MaxMutedWorkflows = 100;

    /// <summary>Most entries in the other lists: branches, pinned repositories, muted actors.</summary>
    public const int MaxListItems = 50;

    public static string Dir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RunnerTray");

    public static string FilePath => Path.Combine(Dir, "config.json");

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>The problem found when the file was last loaded, or null.</summary>
    [JsonIgnore]
    public string? LoadError { get; private set; }

    /// <summary>The organization's policies applied to these settings (<see cref="ApplyPolicy"/>).</summary>
    [JsonIgnore]
    public PolicySettings Policy { get; private set; } = PolicySettings.None;

    /// <summary>The user's own values of the settings a policy overrides, so <see cref="Save"/> keeps them in the file.</summary>
    private Dictionary<string, JsonNode?> _ownValues = new(StringComparer.Ordinal);

    /// <summary>
    /// Reads the file, then applies the policies. A missing file is created with defaults; a broken file gives
    /// defaults and LoadError.
    /// </summary>
    public static AppConfig Load(string? path = null, PolicySettings? policy = null)
    {
        var config = LoadFile(path ?? FilePath);
        config.ApplyPolicy(policy ?? PolicySettings.None);
        return config;
    }

    private static AppConfig LoadFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var config = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(path), Options) ?? new AppConfig();
                config.Normalize();
                return config;
            }
        }
        catch (JsonException ex)
        {
            // Keep the broken file so the user can fix it; tell them where the problem is.
            var where = ex.LineNumber is { } line ? $" on line {line + 1}" : "";
            Log.Warn($"config.json has an error{where}: {ex.Message}");
            return new AppConfig { LoadError = $"The settings file has an error{where}. Default settings are used until it is fixed." };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Could not read config.json: {ex.Message}");
            return new AppConfig { LoadError = "The settings file could not be read. Default settings are used." };
        }
        catch (Exception ex)
        {
            // Any other problem in the file (a value of an unexpected kind) must not stop RunnerTray from starting.
            Log.Error("config.json could not be used", ex);
            return new AppConfig { LoadError = "The settings file has a value RunnerTray cannot use. Default settings are used until it is fixed." };
        }

        var created = new AppConfig();
        created.Save(path);
        return created;
    }

    /// <summary>
    /// Saves like <see cref="Save"/>, but never throws. False when nothing was saved: the file has an error
    /// (<see cref="LoadError"/>; it is kept for the user to fix) or it cannot be written.
    /// </summary>
    public bool TrySave(string? path = null)
    {
        if (LoadError is not null)
        {
            return false;
        }

        try
        {
            Save(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Puts the policy values over these settings (after <see cref="Normalize"/>). The user's own values are kept
    /// for <see cref="Save"/>, so the file keeps them and they come back when the policy is removed. A setting
    /// that a new policy no longer sets gets the user's value back.
    /// </summary>
    public void ApplyPolicy(PolicySettings policy)
    {
        var enforced = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        if (policy.Owner is { } owner) enforced["owner"] = owner;
        if (policy.Repos is { } repos) enforced["repos"] = new JsonArray(repos.Select(r => (JsonNode?)r).ToArray());
        if (policy.AutoUpdate is { } update) enforced["autoUpdate"] = update;
        if (policy.UpdateChannel is { } channel) enforced["updateChannel"] = channel;
        if (policy.Hotkey is { } hotkey) enforced["hotkey"] = hotkey;
        if (policy.FeedAllowed == false) enforced["shareCcTrayFeed"] = false; // allowed: the user still chooses

        var node = JsonSerializer.SerializeToNode(this, Options)!.AsObject();
        foreach (var name in _ownValues.Keys.Where(k => !enforced.ContainsKey(k)).ToList())
        {
            node[name] = _ownValues[name]?.DeepClone();
            _ownValues.Remove(name);
        }

        foreach (var (name, value) in enforced)
        {
            _ownValues.TryAdd(name, node[name]?.DeepClone());
            node[name] = value?.DeepClone();
        }

        var applied = node.Deserialize<AppConfig>(Options)!;
        Owner = applied.Owner;
        Repos = applied.Repos;
        AutoUpdate = applied.AutoUpdate;
        UpdateChannel = applied.UpdateChannel;
        Hotkey = applied.Hotkey;
        ShareCcTrayFeed = applied.ShareCcTrayFeed;
        Policy = policy;
    }

    /// <summary>The settings as written to config.json: a setting a policy overrides keeps the user's own value.</summary>
    private string ToFileJson()
    {
        if (_ownValues.Count == 0)
        {
            return JsonSerializer.Serialize(this, Options);
        }

        var node = JsonSerializer.SerializeToNode(this, Options)!.AsObject();
        foreach (var (name, value) in _ownValues)
        {
            node[name] = value?.DeepClone();
        }

        return node.ToJsonString(Options);
    }

    /// <summary>Writes the file atomically (temporary file, then rename).</summary>
    public void Save(string? path = null)
    {
        path ??= FilePath;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, ToFileJson());
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Could not save config.json", ex);
            throw;
        }
    }

    /// <summary>Keeps every value in a safe range.</summary>
    public void Normalize()
    {
        Owner = (Owner ?? "").Trim();
        Repos = CleanList(Repos, MaxRepos);
        LookbackDays = Math.Clamp(LookbackDays, 1, 90);
        RunCount = Math.Clamp(RunCount, 5, 50);
        BranchFilter = CleanList(BranchFilter, MaxListItems);
        PinnedRepos = CleanList(PinnedRepos, MaxListItems);
        RefreshSeconds = Math.Clamp(RefreshSeconds, 30, 900);
        RunnerNameFilter = (RunnerNameFilter ?? "").Trim();
        DockerJobLabel = (DockerJobLabel ?? "").Trim();
        DockerWorkDir = string.IsNullOrWhiteSpace(DockerWorkDir) ? "/actions-runner/_work" : DockerWorkDir.Trim();
        RunnerOfflineMinutes = Math.Clamp(RunnerOfflineMinutes, 1, MaxAlertMinutes);
        JobWaitingMinutes = Math.Clamp(JobWaitingMinutes, 1, MaxAlertMinutes);
        MutedWorkflows = CleanList((MutedWorkflows ?? new List<string>()).Select(m => (m ?? "").Trim().Trim('/')).ToList(), MaxMutedWorkflows);
        if (NotificationsPausedUntil is { } until && until > DateTimeOffset.Now.AddDays(7))
        {
            NotificationsPausedUntil = DateTimeOffset.Now.AddDays(7); // a hand-edited pause cannot hide notifications for ever
        }

        MutedActors = CleanList((MutedActors ?? new List<string>()).Select(a => (a ?? "").Trim().TrimStart('@')).ToList(), MaxListItems);
        NotifyEvents = NotifyEvents is null
            ? NotificationPolicy.EventGroups.ToList()
            : NotificationPolicy.EventGroups.Where(g => NotifyEvents.Any(e => g.Equals((e ?? "").Trim(), StringComparison.OrdinalIgnoreCase))).ToList();
        WorkflowRules = RunnerTray.WorkflowRules.Clean(WorkflowRules);

        UpdateChannel = UpdateChannels.Normalize(UpdateChannel);
        Theme = ThemeModes.Normalize(Theme);
        GroupRunsBy = RunGroupings.Normalize(GroupRunsBy);
        FeedPort = Math.Clamp(FeedPort, MinFeedPort, MaxFeedPort);
        TeamScreenMonitor = (TeamScreenMonitor ?? "").Trim();

        // A shortcut that cannot be read is kept as written, so the app can say which text is wrong.
        Hotkey = string.IsNullOrWhiteSpace(Hotkey) ? ""
            : GlobalHotkey.TryParse(Hotkey, out var hotkey) ? hotkey.ToString()
            : Hotkey.Trim();
    }

    /// <summary>Trimmed, non-empty (null entries dropped), no duplicates (case-insensitive), at most <paramref name="max"/> entries.</summary>
    private static List<string> CleanList(List<string>? items, int max) => (items ?? new List<string>())
        .Select(i => (i ?? "").Trim()).Where(i => i.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(max).ToList();

    /// <summary>A copy, with the same policies and the user's own values of the settings they override.</summary>
    public AppConfig Clone()
    {
        var copy = JsonSerializer.Deserialize<AppConfig>(JsonSerializer.Serialize(this, Options), Options)!;
        copy.Policy = Policy;
        copy._ownValues = _ownValues.ToDictionary(p => p.Key, p => p.Value?.DeepClone(), StringComparer.Ordinal);
        return copy;
    }
}

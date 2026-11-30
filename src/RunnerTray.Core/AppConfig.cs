using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace RunnerTray;

/// <summary>Settings in %APPDATA%\RunnerTray\config.json.</summary>
public sealed class AppConfig
{
    /// <summary>
    /// The GitHub accounts to watch, at most <see cref="MaxAccounts"/>, in the order of the panel sections.
    /// <see cref="Normalize"/> makes one github.com account from the settings of older versions.
    /// </summary>
    public List<AccountConfig> Accounts { get; set; } = new();

    // The five watch settings below were top-level before 1.3. They are read from older files (Normalize moves
    // them into the first account) and are not written once Accounts has an account. After Normalize they hold
    // the first account's values: change Accounts instead. ForAccount sets them for one account.

    /// <summary>GitHub user or organization to watch. Empty: the signed-in user. See <see cref="Accounts"/>.</summary>
    public string Owner { get; set; } = "";

    /// <summary>Repositories to watch. Empty: every repository pushed in the last LookbackDays. See <see cref="Accounts"/>.</summary>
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

    /// <summary>
    /// Show "My pull requests" in the panel: the checks of my pull requests and the ones that wait for my review.
    /// Off by default: it needs the "Pull requests: read" and "Checks: read" permissions, which the GitHub App of an
    /// earlier sign-in may not have yet. A file that has the setting keeps its value.
    /// </summary>
    public bool ShowPullRequests { get; set; }

    /// <summary>Notify when my pull request's checks fail or turn green, and when someone asks for my review. Off by default, like ShowPullRequests.</summary>
    public bool NotifyPullRequests { get; set; }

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

    /// <summary>
    /// Language of the user interface: "system" follows the Windows display language, or "en", "de", "es", "fr", "ja".
    /// "qps-ploc" is pseudo-localization for layout tests. Applies when RunnerTray starts.
    /// </summary>
    public string Language { get; set; } = Lang.System;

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

    /// <summary>
    /// True once RunnerTray offered Start with Windows: the welcome window closed, or the offer after an update
    /// showed (see <see cref="StartupOffer"/>). It is offered only once. A setting of this PC: never exported.
    /// </summary>
    public bool StartupOffered { get; set; }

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

    /// <summary>Most accounts in <see cref="Accounts"/>: they are refreshed one after another.</summary>
    public const int MaxAccounts = 5;

    /// <summary>Names of the watch settings that were top-level before 1.3 (camelCase, as in config.json).</summary>
    internal static readonly string[] LegacyWatchNames = { "owner", "repos", "branchFilter", "onlyMyRuns", "pinnedRepos" };

    public static string Dir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RunnerTray");

    public static string FilePath => Path.Combine(Dir, "config.json");

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { SkipLegacyWatchSettings } },
    };

    /// <summary>The JSON names and rules of config.json, also used by <see cref="SettingsTransfer"/>.</summary>
    internal static JsonSerializerOptions JsonOptions => Options;

    /// <summary>The old top-level watch settings are read, but written only while there is no account (the new shape).</summary>
    private static void SkipLegacyWatchSettings(JsonTypeInfo info)
    {
        if (info.Type != typeof(AppConfig))
        {
            return;
        }

        foreach (var property in info.Properties.Where(p => LegacyWatchNames.Contains(p.Name, StringComparer.Ordinal)))
        {
            property.ShouldSerialize = (config, _) => ((AppConfig)config).Accounts is not { Count: > 0 };
        }
    }

    /// <summary>
    /// The Language setting of the file, read before the first window opens. Changes nothing: a missing or broken
    /// file gives "system".
    /// </summary>
    public static string ReadLanguage(string? path = null)
    {
        try
        {
            path ??= FilePath;
            if (!File.Exists(path))
            {
                return Lang.System;
            }

            var node = JsonNode.Parse(File.ReadAllText(path), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            return node is JsonObject file && file["language"] is JsonValue value && value.TryGetValue<string>(out var language)
                ? Lang.Normalize(language)
                : Lang.System;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return Lang.System;
        }
    }

    /// <summary>
    /// The problem found when the file was last loaded, or null. While it is set, the file on disk is not these
    /// settings: <see cref="TrySave"/> writes nothing, and <see cref="Save"/> first keeps a copy of the file.
    /// </summary>
    [JsonIgnore]
    public string? LoadError { get; private set; }

    /// <summary>
    /// False when the settings file had no shortcut: it is from a version without the shortcut, so the user never chose
    /// one. True for new settings and for a file that has the setting.
    /// </summary>
    [JsonIgnore]
    public bool HotkeyInFile { get; private set; } = true;

    /// <summary>
    /// True when RunnerTray tells the user that Windows refused the shortcut. Not for the default shortcut of an older
    /// settings file: the user never turned it on, so a warning about it is noise (it is logged instead).
    /// </summary>
    [JsonIgnore]
    public bool ReportHotkeyProblems =>
        HotkeyInFile || Policy.Hotkey is not null || !string.Equals(Hotkey, GlobalHotkey.Default, StringComparison.Ordinal);

    /// <summary>
    /// How many repositories <see cref="Normalize"/> left out because an account listed more than <see cref="MaxRepos"/>.
    /// Diagnostics shows it. Zero after the settings are saved, because the file then has the repositories that are kept.
    /// </summary>
    [JsonIgnore]
    public int DroppedRepos { get; private set; }

    /// <summary>The settings come from a file that failed to load, like <paramref name="loaded"/> (an import keeps this).</summary>
    internal void KeepLoadError(AppConfig loaded) => LoadError ??= loaded.LoadError;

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
                var text = File.ReadAllText(path);
                var config = JsonSerializer.Deserialize<AppConfig>(text, Options) ?? new AppConfig();
                var names = TopLevelNames(text);
                config.HotkeyInFile = names.Contains("hotkey");
                config.QuietNewNotifications(names);
                config.Normalize();
                if (config.DroppedRepos > 0)
                {
                    Log.Warn($"config.json lists more than {MaxRepos} repositories for an account; {config.DroppedRepos} were left out. Only the first {MaxRepos} are watched.");
                }

                if (config._generatedIds.Count > 0 && !config.TrySave(path))
                {
                    Log.Warn("New account IDs could not be saved in config.json.");
                }

                return config;
            }
        }
        catch (JsonException ex)
        {
            // Keep the broken file so the user can fix it; tell them where the problem is.
            var where = ex.LineNumber is { } line ? $" on line {line + 1}" : "";
            Log.Warn($"config.json has an error{where}: {ex.Message}");
            return Broken(ex.LineNumber is { } shown ? Lang.Format(Strings.ConfigErrorOnLine, shown + 1) : Strings.ConfigError);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Could not read config.json: {ex.Message}");
            return Broken(Strings.ConfigUnreadable);
        }
        catch (Exception ex)
        {
            // Any other problem in the file (a value of an unexpected kind) must not stop RunnerTray from starting.
            Log.Error("config.json could not be used", ex);
            return Broken(Strings.ConfigBadValue);
        }

        var created = new AppConfig();
        created.Normalize();
        try
        {
            created.Save(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // For example %APPDATA% is read-only: RunnerTray runs with the defaults and says so.
            return Broken(Strings.ConfigNotCreated);
        }

        return created;
    }

    /// <summary>
    /// Settings files from before 1.3 (no "accounts") knew only two notifications: failures and successes. When the user
    /// turned both off, the notifications added later are turned off too, so an update does not start notifying them.
    /// A value the file sets is kept. This is done here and not in <see cref="Normalize"/>, because presets and imports
    /// also come without accounts and say what they want.
    /// </summary>
    private void QuietNewNotifications(HashSet<string> names)
    {
        if (names.Contains("accounts") || NotifyOnFailure || NotifyOnSuccess)
        {
            return;
        }

        if (!names.Contains("notifyOnFixed")) NotifyOnFixed = false;
        if (!names.Contains("notifyStillFailing")) NotifyStillFailing = false;
        if (!names.Contains("notifyOnStart")) NotifyOnStart = false;
        if (!names.Contains("alertRunnerOffline")) AlertRunnerOffline = false;
        if (!names.Contains("alertJobWaiting")) AlertJobWaiting = false;
        if (!names.Contains("alertContainerStopped")) AlertContainerStopped = false;
        if (!names.Contains("notifyPullRequests")) NotifyPullRequests = false;
        Log.Info("Settings from an older version with notifications off: the new notification kinds are off too.");
    }

    /// <summary>The names of the top-level settings in a JSON file, as written (camelCase in config.json).</summary>
    internal static HashSet<string> TopLevelNames(string json)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var reader = new Utf8JsonReader(System.Text.Encoding.UTF8.GetBytes(json), new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.PropertyName && reader.CurrentDepth == 1)
            {
                names.Add(reader.GetString()!);
            }
            else if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray && reader.CurrentDepth > 0)
            {
                reader.Skip(); // the names inside an account or a list are not top-level settings
            }
        }

        return names;
    }

    /// <summary>Default settings (with one account) and the problem with the file.</summary>
    private static AppConfig Broken(string error)
    {
        var config = new AppConfig { LoadError = error };
        config.Normalize();
        return config;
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
        // With accounts (after Normalize), Owner and Repos set the first github.com account: ApplyAccountPolicy.
        var accounts = Accounts is { Count: > 0 };
        var enforced = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        if (!accounts && policy.Owner is { } owner) enforced["owner"] = owner;
        if (!accounts && policy.Repos is { } repos) enforced["repos"] = new JsonArray(repos.Select(r => (JsonNode?)r).ToArray());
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
        if (!accounts)
        {
            Owner = applied.Owner;
            Repos = applied.Repos;
        }

        AutoUpdate = applied.AutoUpdate;
        UpdateChannel = applied.UpdateChannel;
        Hotkey = applied.Hotkey;
        ShareCcTrayFeed = applied.ShareCcTrayFeed;
        Policy = policy;
        if (accounts) ApplyAccountPolicy(policy);
    }

    /// <summary>The settings as written to config.json: a setting a policy overrides keeps the user's own value.</summary>
    private string ToFileJson()
    {
        if (_ownValues.Count == 0 && _own is null)
        {
            return JsonSerializer.Serialize(this, Options);
        }

        var node = JsonSerializer.SerializeToNode(this, Options)!.AsObject();
        foreach (var (name, value) in _ownValues)
        {
            node[name] = value?.DeepClone();
        }

        WriteOwnAccountValues(node);

        return node.ToJsonString(Options);
    }

    /// <summary>
    /// Writes the file atomically (temporary file, then rename). When the file failed to load (<see cref="LoadError"/>),
    /// it is first copied to "config.json.broken-TIME", so nothing the user wrote is lost, and LoadError is cleared.
    /// Returns the path of that copy, or null when no copy was made. Throws when the copy or the file cannot be written.
    /// </summary>
    public string? Save(string? path = null)
    {
        path ??= FilePath;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var backup = LoadError is null ? null : KeepBrokenFile(path, DateTime.Now);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, ToFileJson());
            File.Move(tmp, path, overwrite: true);
            _generatedIds.Clear();
            LoadError = null; // the file now holds these settings
            return backup;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Could not save config.json", ex);
            throw;
        }
    }

    /// <summary>
    /// Copies the file that failed to load to "NAME.broken-yyyyMMdd-HHmmss" next to it. Null when there is no file.
    /// A copy that fails throws, so the file is never replaced without its copy.
    /// </summary>
    private static string? KeepBrokenFile(string path, DateTime now)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        var backup = $"{path}.broken-{now:yyyyMMdd-HHmmss}";
        for (var i = 2; File.Exists(backup); i++)
        {
            backup = $"{path}.broken-{now:yyyyMMdd-HHmmss}-{i}";
        }

        File.Copy(path, backup);
        Log.Warn($"config.json had an error and is replaced; the old file is kept as {Path.GetFileName(backup)}.");
        return backup;
    }

    /// <summary>Keeps every value in a safe range.</summary>
    public void Normalize()
    {
        NormalizeAccounts();
        LookbackDays = Math.Clamp(LookbackDays, 1, 90);
        RunCount = Math.Clamp(RunCount, 5, 50);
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
        Language = Lang.Normalize(Language);
        FeedPort = Math.Clamp(FeedPort, MinFeedPort, MaxFeedPort);
        TeamScreenMonitor = (TeamScreenMonitor ?? "").Trim();

        // A shortcut that cannot be read is kept as written, so the app can say which text is wrong.
        Hotkey = string.IsNullOrWhiteSpace(Hotkey) ? ""
            : GlobalHotkey.TryParse(Hotkey, out var hotkey) ? hotkey.ToString()
            : Hotkey.Trim();
    }

    /// <summary>
    /// Settings from before 1.3 (no accounts) become one github.com account that keeps the old sign-in.
    /// Every account is cleaned, IDs are made unique, and at most <see cref="MaxAccounts"/> are kept.
    /// </summary>
    private void NormalizeAccounts()
    {
        var accounts = (Accounts ?? new List<AccountConfig>()).Where(a => a is not null).ToList();
        if (accounts.Count == 0)
        {
            accounts.Add(new AccountConfig
            {
                Id = AccountConfig.DefaultId,
                Host = GitHubHosts.DotCom,
                Owner = Owner ?? "",
                Repos = Repos ?? new List<string>(),
                BranchFilter = BranchFilter ?? new List<string>(),
                OnlyMyRuns = OnlyMyRuns,
                PinnedRepos = PinnedRepos ?? new List<string>(),
            });
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        DroppedRepos = 0;
        foreach (var account in accounts)
        {
            var listed = CleanList(account.Repos, int.MaxValue).Count;
            account.Normalize();
            DroppedRepos += listed - account.Repos.Count; // more than MaxRepos: RunnerTray 0.9.9 had no limit
            while (account.Id.Length == 0 || !ids.Add(account.Id))
            {
                account.Id = AccountConfig.NewId();
                _generatedIds.Add(account.Id); // saved right after loading, so the account keeps its sign-in
            }
        }

        Accounts = accounts.Take(MaxAccounts).ToList();
        MirrorFirstAccount();
    }

    private HashSet<string> _generatedIds = new(StringComparer.Ordinal);

    /// <summary>
    /// Account IDs that <see cref="Normalize"/> made (the file had none, or the same one twice) and that are not in
    /// the file yet. A sign-in is never removed because such an ID changed.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyCollection<string> UnsavedIds => _generatedIds;

    /// <summary>The old top-level watch settings show the first account, for code and files that know one account.</summary>
    private void MirrorFirstAccount()
    {
        if (Accounts is not { Count: > 0 })
        {
            return;
        }

        var first = Accounts[0];
        Owner = first.Owner;
        Repos = first.Repos.ToList();
        BranchFilter = first.BranchFilter.ToList();
        OnlyMyRuns = first.OnlyMyRuns;
        PinnedRepos = first.PinnedRepos.ToList();
    }

    /// <summary>
    /// The settings as one account sees them: its owner, repositories and filters in the top-level watch settings,
    /// and only that account in <see cref="Accounts"/>. Shares the other lists with this object: read it, do not change it.
    /// </summary>
    public AppConfig ForAccount(AccountConfig account)
    {
        var view = (AppConfig)MemberwiseClone();
        view.Accounts = new List<AccountConfig> { account };
        view.Owner = account.Owner;
        view.Repos = account.Repos;
        view.BranchFilter = account.BranchFilter;
        view.OnlyMyRuns = account.OnlyMyRuns;
        view.PinnedRepos = account.PinnedRepos;
        return view;
    }

    /// <summary>Trimmed, non-empty (null entries dropped), no duplicates (case-insensitive), at most <paramref name="max"/> entries.</summary>
    internal static List<string> CleanList(List<string>? items, int max) => (items ?? new List<string>())
        .Select(i => (i ?? "").Trim()).Where(i => i.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(max).ToList();

    /// <summary>A copy, with the same policies, the user's own values of the settings they override, and the same <see cref="LoadError"/>.</summary>
    public AppConfig Clone()
    {
        var copy = JsonSerializer.Deserialize<AppConfig>(JsonSerializer.Serialize(this, Options), Options)!;
        copy.LoadError = LoadError; // a copy of settings from a broken file must not overwrite it without a backup
        copy.Policy = Policy;
        copy._ownValues = _ownValues.ToDictionary(p => p.Key, p => p.Value?.DeepClone(), StringComparer.Ordinal);
        copy._own = _own is null ? null : _own with { Repos = _own.Repos?.ToList() };
        copy._generatedIds = new HashSet<string>(_generatedIds, StringComparer.Ordinal);
        copy.MirrorFirstAccount();
        return copy;
    }

    // ---------- policies for accounts ----------

    /// <summary>The user's own owner and repositories of the account an Owner or Repos policy sets, for <see cref="Save"/>.</summary>
    private sealed record OwnAccountValues(string AccountId, string? Owner, List<string>? Repos);

    private OwnAccountValues? _own;

    /// <summary>
    /// The account the Owner and Repos policies set: the first github.com account (the account of RunnerTray 1.2).
    /// Null when there is none. Other accounts and GitHub Enterprise Server accounts are the user's.
    /// </summary>
    [JsonIgnore]
    public AccountConfig? PolicyAccount => Accounts.FirstOrDefault(a => a.IsDotCom);

    /// <summary>
    /// Puts the Owner and Repos policies on <see cref="PolicyAccount"/>. The user's own values are kept for the file
    /// and come back when the policy is removed, or when another account becomes the first github.com account.
    /// </summary>
    private void ApplyAccountPolicy(PolicySettings policy)
    {
        var account = PolicyAccount;
        if (_own is { } own && (account is null || account.Id != own.AccountId || (policy.Owner is null && own.Owner is not null) || (policy.Repos is null && own.Repos is not null)))
        {
            // Give back what no policy sets any more, to the account it was taken from.
            var previous = Accounts.FirstOrDefault(a => a.Id == own.AccountId);
            var moved = account is null || account.Id != own.AccountId;
            if (previous is not null && own.Owner is not null && (moved || policy.Owner is null)) previous.Owner = own.Owner;
            if (previous is not null && own.Repos is not null && (moved || policy.Repos is null)) previous.Repos = own.Repos.ToList();
            _own = moved ? null : own with
            {
                Owner = policy.Owner is null ? null : own.Owner,
                Repos = policy.Repos is null ? null : own.Repos,
            };
        }

        if (account is not null && (policy.Owner is not null || policy.Repos is not null))
        {
            _own ??= new OwnAccountValues(account.Id, null, null);
            if (policy.Owner is { } owner)
            {
                _own = _own with { Owner = _own.Owner ?? account.Owner };
                account.Owner = owner.Trim();
            }

            if (policy.Repos is { } repos)
            {
                _own = _own with { Repos = _own.Repos ?? account.Repos.ToList() };
                account.Repos = CleanList(repos.ToList(), MaxRepos);
            }
        }

        if (_own is { Owner: null, Repos: null }) _own = null;
        MirrorFirstAccount();
    }

    /// <summary>The user's own owner and repositories, in place of the policy values, in the JSON of the file.</summary>
    private void WriteOwnAccountValues(JsonObject node)
    {
        if (_own is not { } own || node["accounts"] is not JsonArray accounts)
        {
            return;
        }

        var index = Accounts.FindIndex(a => a.Id == own.AccountId);
        if (index < 0 || index >= accounts.Count || accounts[index] is not JsonObject account)
        {
            return;
        }

        if (own.Owner is not null) account["owner"] = own.Owner;
        if (own.Repos is not null) account["repos"] = new JsonArray(own.Repos.Select(r => (JsonNode?)r).ToArray());
    }

    /// <summary>
    /// "Set by your organization: only these servers are allowed: github.com, ghe.contoso.com." Null when the
    /// AllowedHosts policy allows the server.
    /// </summary>
    public static string? HostRefused(PolicySettings policy, string host) => policy.IsHostAllowed(host)
        ? null
        : Lang.Format(Strings.HostRefused, string.Join(", ", policy.AllowedHosts ?? Array.Empty<string>()));
}

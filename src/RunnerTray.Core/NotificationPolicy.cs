namespace RunnerTray;

/// <summary>Kinds of run notification, from most to least important.</summary>
public enum NotificationKind { Failed, StillFailing, Fixed, Passed, Started }

/// <summary>One run event to tell the user about.</summary>
public sealed record RunNotification(NotificationKind Kind, RunInfo Run);

/// <summary>Text for one notification. Url is the page to open when the user clicks it.</summary>
public sealed record NotificationMessage(string Title, string Text, bool IsError, string? Url)
{
    /// <summary>The run that the buttons act on (Open run, Open logs). Null for app messages: no buttons.</summary>
    public RunInfo? Run { get; init; }

    /// <summary>Pattern that "Mute workflow" adds to the mute list. Null when the message is about more than one workflow.</summary>
    public string? MutePattern { get; init; }
}

/// <summary>The latest finished result of one workflow on one branch.</summary>
public sealed record WorkflowResult(RunState State, DateTimeOffset Created);

/// <summary>What the policy remembers between refreshes. Start with <see cref="Empty"/>.</summary>
public sealed record NotificationMemory(
    IReadOnlyDictionary<long, RunState> Runs,
    IReadOnlyDictionary<(string Repo, string Workflow, string Branch), WorkflowResult> Results,
    bool Loaded)
{
    public static readonly NotificationMemory Empty = new(
        new Dictionary<long, RunState>(),
        new Dictionary<(string, string, string), WorkflowResult>(),
        false);

    /// <summary>
    /// Runs that left the newest runs, with their last state and when they left. Kept for
    /// <see cref="NotificationPolicy.GoneRunMemory"/>, so a run that comes back into the list is not told again.
    /// </summary>
    public IReadOnlyDictionary<long, (RunState State, DateTimeOffset Left)> Gone { get; init; } =
        new Dictionary<long, (RunState, DateTimeOffset)>();
}

/// <summary>The new memory and the run events the user must see now.</summary>
public sealed record NotificationResult(NotificationMemory Memory, IReadOnlyList<RunNotification> Notifications);

/// <summary>
/// Decides which run notifications to show after a refresh: started, failed, fixed, still failing and
/// passed. Applies the settings, the rules per workflow, the mute rules (workflows, people, bots, events),
/// the pause and Windows "do not disturb". No UI.
/// </summary>
public static class NotificationPolicy
{
    /// <summary>The run event groups a user can choose in <see cref="AppConfig.NotifyEvents"/>.</summary>
    public static readonly IReadOnlyList<string> EventGroups = new[] { "push", "pull_request", "schedule", "workflow_dispatch", "other" };

    /// <summary>Most results to remember. Above this, results for runs no longer listed are forgotten.</summary>
    public const int MaxResults = 1000;

    /// <summary>Most runs named in a combined balloon. The rest are counted.</summary>
    public const int MaxLines = 3;

    /// <summary>Hour of the day that "Pause until tomorrow" ends.</summary>
    public const int MorningHour = 8;

    /// <summary>How long a run that left the newest runs is remembered (<see cref="NotificationMemory.Gone"/>).</summary>
    public static readonly TimeSpan GoneRunMemory = TimeSpan.FromHours(24);

    /// <summary>Compares the new snapshot with the memory and returns the events to show.</summary>
    /// <param name="previous">Memory from the last refresh, or <see cref="NotificationMemory.Empty"/>.</param>
    /// <param name="snapshot">A successful refresh.</param>
    /// <param name="config">Which events to show, the mute list and the pause.</param>
    /// <param name="now">Current time.</param>
    /// <param name="windowsQuiet">True while a full-screen app or a presentation runs.</param>
    public static NotificationResult Evaluate(
        NotificationMemory previous, Snapshot snapshot, AppConfig config, DateTimeOffset now, bool windowsQuiet)
    {
        var runs = new Dictionary<long, RunState>();
        var results = new Dictionary<(string, string, string), WorkflowResult>(previous.Results);
        var events = new List<RunNotification>();

        // Oldest first, so two results of one workflow in one refresh are compared in order.
        foreach (var run in snapshot.Runs.OrderBy(r => r.Created).ThenBy(r => r.Id))
        {
            runs[run.Id] = run.State;
            // A run that left the newest runs and comes back (for example when a newer run is deleted, or a
            // filter changes) is known: it is told again only when its state changed.
            var known = previous.Runs.TryGetValue(run.Id, out var before) || IsRecentlyGone(previous, run.Id, now, out before);
            var changed = !known || before != run.State;
            var key = (run.Repo, run.Workflow, run.Branch);
            var choice = WorkflowRules.Choice(run, snapshot.Owner, config);

            if (run.State is RunState.Success or RunState.Failure)
            {
                results.TryGetValue(key, out var last);
                var older = last is not null && run.Created < last.Created;
                if (!older)
                {
                    results[key] = new WorkflowResult(run.State, run.Created);
                }

                // An older run (for example a re-run, or a slow push that finishes last) is told as a
                // plain failed or passed: it cannot fix the workflow or keep it failing.
                if (previous.Loaded && changed && Kind(run.State, older ? null : last?.State, choice) is { } kind)
                {
                    events.Add(new RunNotification(kind, run));
                }
            }
            else if (run.State == RunState.Running && previous.Loaded && changed && choice.Started)
            {
                events.Add(new RunNotification(NotificationKind.Started, run));
            }
        }

        if (results.Count > MaxResults)
        {
            var listed = snapshot.Runs.Select(r => (r.Repo, r.Workflow, r.Branch)).ToHashSet();
            foreach (var key in results.Keys.Where(k => !listed.Contains(k)).ToList())
            {
                results.Remove(key);
            }
        }

        var memory = new NotificationMemory(runs, results, true) { Gone = RememberGone(previous, runs, now) };
        if (!CanNotifyNow(config, now, windowsQuiet))
        {
            return new NotificationResult(memory, Array.Empty<RunNotification>());
        }

        var shown = events.Where(e => Allows(e.Run, snapshot.Owner, config)).ToList();
        return new NotificationResult(memory, shown);
    }

    private static bool IsRecentlyGone(NotificationMemory previous, long id, DateTimeOffset now, out RunState state)
    {
        if (previous.Gone.TryGetValue(id, out var gone) && now - gone.Left < GoneRunMemory)
        {
            state = gone.State;
            return true;
        }

        state = default;
        return false;
    }

    /// <summary>The runs that left the list in the last <see cref="GoneRunMemory"/>, at most <see cref="MaxResults"/>.</summary>
    private static Dictionary<long, (RunState State, DateTimeOffset Left)> RememberGone(
        NotificationMemory previous, Dictionary<long, RunState> listed, DateTimeOffset now)
    {
        var gone = previous.Gone
            .Where(g => !listed.ContainsKey(g.Key) && now - g.Value.Left < GoneRunMemory)
            .ToDictionary(g => g.Key, g => g.Value);
        foreach (var (id, state) in previous.Runs.Where(r => !listed.ContainsKey(r.Key)))
        {
            gone[id] = (state, now);
        }

        return gone.Count <= MaxResults
            ? gone
            : gone.OrderByDescending(g => g.Value.Left).Take(MaxResults).ToDictionary(g => g.Key, g => g.Value);
    }

    /// <summary>
    /// True when any notification may be shown now: not paused, and no full-screen app or presentation runs.
    /// Use it for every notification about runs or runners.
    /// </summary>
    /// <param name="config">The settings with the pause.</param>
    /// <param name="now">Current time.</param>
    /// <param name="windowsQuiet">True while a full-screen app or a presentation runs.</param>
    public static bool CanNotifyNow(AppConfig config, DateTimeOffset now, bool windowsQuiet) =>
        !windowsQuiet && !IsPaused(config, now);

    /// <summary>
    /// True when the mute rules allow a notification about this run: workflow rules and mutes, people, bots
    /// and events. A rule per workflow never turns on a muted person, a bot or a run event that is off.
    /// </summary>
    public static bool Allows(RunInfo run, string owner, AppConfig config) =>
        WorkflowRules.For(run, owner, config.WorkflowRules, config.MutedWorkflows) != WorkflowNotify.Off
        && !IsMutedActor(run.Actor, config)
        && config.NotifyEvents.Contains(EventGroup(run.Event), StringComparer.OrdinalIgnoreCase);

    /// <summary>True when the login is in the muted people list, or is a bot and bots are muted. Case does not matter.</summary>
    public static bool IsMutedActor(string actor, AppConfig config)
    {
        var login = (actor ?? "").Trim();
        if (login.Length == 0)
        {
            return false;
        }

        return (config.MuteBots && login.EndsWith("[bot]", StringComparison.OrdinalIgnoreCase))
            || config.MutedActors.Any(a => a.Equals(login, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The group of a GitHub run event for <see cref="AppConfig.NotifyEvents"/>: push, pull_request (also
    /// pull_request_target), schedule, workflow_dispatch, or other for every other event.
    /// </summary>
    public static string EventGroup(string runEvent) => (runEvent ?? "").Trim().ToLowerInvariant() switch
    {
        "push" => "push",
        "pull_request" or "pull_request_target" => "pull_request",
        "schedule" => "schedule",
        "workflow_dispatch" => "workflow_dispatch",
        _ => "other",
    };

    /// <summary>The mute pattern for one workflow: "owner/repo/Workflow name", or "repo/Workflow name" without an owner.</summary>
    public static string MutePattern(RunInfo run, string owner) =>
        owner.Length > 0 ? $"{owner}/{run.Repo}/{run.Workflow}" : $"{run.Repo}/{run.Workflow}";

    /// <summary>
    /// Keeps the workflow mutes added while the Settings window was open ("Mute workflow" on a toast), so
    /// saving Settings does not remove them. A mute the user removed in Settings stays removed.
    /// </summary>
    /// <param name="atOpen">The mute list when Settings opened.</param>
    /// <param name="current">The mute list now, in the running app.</param>
    /// <param name="edited">The settings from the Settings window; the new mutes are added to it.</param>
    /// <returns>How many mutes were added.</returns>
    public static int KeepNewMutes(IEnumerable<string> atOpen, IEnumerable<string> current, AppConfig edited)
    {
        var before = atOpen.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return current.Where(p => !before.Contains(p)).Count(p => AddMute(edited, p));
    }

    /// <summary>
    /// One balloon for two messages shown within a few seconds of each other, so the second does not hide
    /// the first: the first title and click page, then the second message as a line. At most 255 characters
    /// of text (the balloon limit).
    /// </summary>
    public static NotificationMessage Combine(NotificationMessage first, NotificationMessage next)
    {
        var text = $"{first.Text}{Environment.NewLine}{next.Title}: {next.Text}";
        if (text.Length > BalloonTextMax)
        {
            text = text[..(BalloonTextMax - 1)] + "…";
        }

        return new NotificationMessage(first.Title, text, first.IsError || next.IsError, first.Url ?? next.Url)
        {
            Run = first.Run,
            MutePattern = first.MutePattern,
        };
    }

    /// <summary>Most characters Windows shows in a balloon's text.</summary>
    public const int BalloonTextMax = 255;

    /// <summary>Adds a pattern to the workflow mute list. False when the list has it already (case does not matter).</summary>
    public static bool AddMute(AppConfig config, string pattern)
    {
        var p = (pattern ?? "").Trim().Trim('/').Trim();
        if (p.Length == 0 || config.MutedWorkflows.Contains(p, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        config.MutedWorkflows.Add(p);
        return true;
    }

    /// <summary>The logs page for "Open logs": the first failed job, or the run page when no job failed or jobs are unknown.</summary>
    public static string LogsUrl(RunInfo run, JobsResult? jobs)
    {
        var failed = jobs?.Jobs.FirstOrDefault(j => j.State == RunState.Failure && !j.Skipped && j.Url.Length > 0);
        return failed?.Url ?? run.Url;
    }

    private static NotificationKind? Kind(RunState state, RunState? last, NotifyChoice choice)
    {
        if (state == RunState.Failure)
        {
            if (last == RunState.Failure)
            {
                return choice.StillFailing ? NotificationKind.StillFailing : null;
            }

            return choice.Failed ? NotificationKind.Failed : null;
        }

        if (last == RunState.Failure && choice.Fixed)
        {
            return NotificationKind.Fixed;
        }

        return choice.Passed ? NotificationKind.Passed : null;
    }

    /// <summary>True while the user paused notifications.</summary>
    public static bool IsPaused(AppConfig config, DateTimeOffset now) =>
        config.NotificationsPausedUntil is { } until && until > now;

    /// <summary>
    /// True when a mute pattern matches the run. A pattern is "repo", "owner/repo", "repo/Workflow name"
    /// or "owner/repo/Workflow name". Case does not matter.
    /// </summary>
    public static bool IsMuted(RunInfo run, string owner, IEnumerable<string> patterns)
    {
        var full = owner.Length > 0 ? $"{owner}/{run.Repo}" : run.Repo;
        foreach (var pattern in patterns)
        {
            var p = pattern.Trim().Trim('/');
            if (p.Equals(run.Repo, StringComparison.OrdinalIgnoreCase)
                || p.Equals(full, StringComparison.OrdinalIgnoreCase)
                || p.Equals($"{run.Repo}/{run.Workflow}", StringComparison.OrdinalIgnoreCase)
                || p.Equals($"{full}/{run.Workflow}", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// True when Windows' user notification state (SHQueryUserNotificationState) says a full-screen app
    /// or a presentation runs: QUNS_BUSY (2), QUNS_RUNNING_D3D_FULL_SCREEN (3) or
    /// QUNS_PRESENTATION_MODE (4). Do Not Disturb and Focus are left to Windows: it keeps the balloon in
    /// the notification centre. A failed query (null) does not block notifications.
    /// </summary>
    public static bool WindowsIsQuiet(int? userNotificationState) =>
        userNotificationState is 2 or 3 or 4;

    /// <summary>The next 08:00 in the given time zone, for "Pause until tomorrow".</summary>
    public static DateTimeOffset NextMorning(DateTimeOffset now, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(now, zone);
        var morning = local.Date.AddHours(MorningHour);
        if (morning <= local.DateTime)
        {
            morning = morning.AddDays(1);
        }

        return new DateTimeOffset(morning, zone.GetUtcOffset(morning));
    }

    /// <summary>"paused until 14:30" or "paused until tomorrow 08:00", or null when not paused.</summary>
    public static string? PauseText(AppConfig config, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (!IsPaused(config, now))
        {
            return null;
        }

        var until = TimeZoneInfo.ConvertTime(config.NotificationsPausedUntil!.Value, zone);
        var today = TimeZoneInfo.ConvertTime(now, zone).Date;
        var format = until.Date == today ? Strings.PausedUntil : until.Date == today.AddDays(1) ? Strings.PausedUntilTomorrow : Strings.PausedUntilDay;
        return Lang.Format(format, until);
    }

    /// <summary>One notification for the events of one refresh, or null when there are none.</summary>
    /// <param name="notifications">The events to tell.</param>
    /// <param name="owner">The watched owner, for the "Mute workflow" pattern. Empty: unknown.</param>
    public static NotificationMessage? Message(IReadOnlyList<RunNotification> notifications, string owner = "")
    {
        if (notifications.Count == 0)
        {
            return null;
        }

        var isError = notifications.Any(n => n.Kind is NotificationKind.Failed or NotificationKind.StillFailing);
        var latest = notifications.OrderByDescending(n => n.Run.Updated).ThenByDescending(n => n.Run.Created).First();
        if (notifications.Count == 1)
        {
            var run = notifications[0].Run;
            var text = notifications[0].Kind == NotificationKind.Passed
                ? Lang.Format(Strings.NotifyWorkflowOnBranch, run.Workflow, run.Branch)
                : Lang.Format(Strings.NotifyWorkflowOnBranchBy, run.Workflow, run.Branch, run.Actor);
            return new NotificationMessage(Lang.Format(TitleFormat(notifications[0].Kind), run.Repo), text, isError, run.Url)
            {
                Run = run,
                MutePattern = MutePattern(run, owner),
            };
        }

        var groups = notifications.GroupBy(n => n.Kind).OrderBy(g => g.Key).ToList();
        var title = groups.Count == 1
            ? Lang.Format(RunsFormat(groups[0].Key), notifications.Count)
            : string.Join(Strings.ListSeparator, groups.Select(g => Lang.Format(CountFormat(g.Key), g.Count())));

        var ordered = notifications.OrderBy(n => n.Kind).ThenByDescending(n => n.Run.Updated).ToList();
        var lines = ordered.Take(MaxLines).Select(n => groups.Count == 1
            ? Lang.Format(Strings.NotifyLineOnBranch, n.Run.Repo, n.Run.Workflow, n.Run.Branch)
            : Lang.Format(LineFormat(n.Kind), n.Run.Repo, n.Run.Workflow)).ToList();
        if (ordered.Count > MaxLines)
        {
            lines.Add(Lang.Format(Strings.NotifyAndMore, ordered.Count - MaxLines));
        }

        // "Mute workflow" only when every run is of the same workflow; otherwise it is not clear what it mutes.
        var oneWorkflow = notifications.Select(n => (n.Run.Repo, n.Run.Workflow)).Distinct().Count() == 1;
        return new NotificationMessage(title, string.Join(Environment.NewLine, lines), isError, latest.Run.Url)
        {
            Run = latest.Run,
            MutePattern = oneWorkflow ? MutePattern(latest.Run, owner) : null,
        };
    }

    /// <summary>"{0} failed": the title for one run of a repository.</summary>
    private static string TitleFormat(NotificationKind kind) => kind switch
    {
        NotificationKind.Failed => Strings.NotifyTitleFailed,
        NotificationKind.StillFailing => Strings.NotifyTitleStillFailing,
        NotificationKind.Fixed => Strings.NotifyTitleFixed,
        NotificationKind.Passed => Strings.NotifyTitlePassed,
        _ => Strings.NotifyTitleStarted,
    };

    /// <summary>"{0} runs failed": the title for several runs of one kind.</summary>
    private static string RunsFormat(NotificationKind kind) => kind switch
    {
        NotificationKind.Failed => Strings.NotifyRunsFailed,
        NotificationKind.StillFailing => Strings.NotifyRunsStillFailing,
        NotificationKind.Fixed => Strings.NotifyRunsFixed,
        NotificationKind.Passed => Strings.NotifyRunsPassed,
        _ => Strings.NotifyRunsStarted,
    };

    /// <summary>"{0} failed": one part of the title for runs of several kinds.</summary>
    private static string CountFormat(NotificationKind kind) => kind switch
    {
        NotificationKind.Failed => Strings.NotifyCountFailed,
        NotificationKind.StillFailing => Strings.NotifyCountStillFailing,
        NotificationKind.Fixed => Strings.NotifyCountFixed,
        NotificationKind.Passed => Strings.NotifyCountPassed,
        _ => Strings.NotifyCountStarted,
    };

    /// <summary>"{0}: {1} failed": one line for a workflow of a repository.</summary>
    private static string LineFormat(NotificationKind kind) => kind switch
    {
        NotificationKind.Failed => Strings.NotifyLineFailed,
        NotificationKind.StillFailing => Strings.NotifyLineStillFailing,
        NotificationKind.Fixed => Strings.NotifyLineFixed,
        NotificationKind.Passed => Strings.NotifyLinePassed,
        _ => Strings.NotifyLineStarted,
    };
}

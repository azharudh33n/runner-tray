namespace RunnerTray;

/// <summary>Kinds of run notification, from most to least important.</summary>
public enum NotificationKind { Failed, StillFailing, Fixed, Passed, Started }

/// <summary>One run event to tell the user about.</summary>
public sealed record RunNotification(NotificationKind Kind, RunInfo Run);

/// <summary>Text for one balloon. Url is the run to open when the user clicks it.</summary>
public sealed record NotificationMessage(string Title, string Text, bool IsError, string? Url);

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
}

/// <summary>The new memory and the run events the user must see now.</summary>
public sealed record NotificationResult(NotificationMemory Memory, IReadOnlyList<RunNotification> Notifications);

/// <summary>
/// Decides which run notifications to show after a refresh: started, failed, fixed, still failing and
/// passed. Applies the settings, the mute list, the pause and Windows "do not disturb". No UI.
/// </summary>
public static class NotificationPolicy
{
    /// <summary>Most results to remember. Above this, results for runs no longer listed are forgotten.</summary>
    public const int MaxResults = 1000;

    /// <summary>Most runs named in a combined balloon. The rest are counted.</summary>
    public const int MaxLines = 3;

    /// <summary>Hour of the day that "Pause until tomorrow" ends.</summary>
    public const int MorningHour = 8;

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
            var known = previous.Runs.TryGetValue(run.Id, out var before);
            var changed = !known || before != run.State;
            var key = (run.Repo, run.Workflow, run.Branch);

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
                if (previous.Loaded && changed && Kind(run.State, older ? null : last?.State, config) is { } kind)
                {
                    events.Add(new RunNotification(kind, run));
                }
            }
            else if (run.State == RunState.Running && previous.Loaded && changed && config.NotifyOnStart)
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

        var memory = new NotificationMemory(runs, results, true);
        if (windowsQuiet || IsPaused(config, now))
        {
            return new NotificationResult(memory, Array.Empty<RunNotification>());
        }

        var shown = events.Where(e => !IsMuted(e.Run, snapshot.Owner, config.MutedWorkflows)).ToList();
        return new NotificationResult(memory, shown);
    }

    private static NotificationKind? Kind(RunState state, RunState? last, AppConfig config)
    {
        if (state == RunState.Failure)
        {
            if (last == RunState.Failure)
            {
                return config.NotifyOnFailure && config.NotifyStillFailing ? NotificationKind.StillFailing : null;
            }

            return config.NotifyOnFailure ? NotificationKind.Failed : null;
        }

        if (last == RunState.Failure && config.NotifyOnFixed)
        {
            return NotificationKind.Fixed;
        }

        return config.NotifyOnSuccess ? NotificationKind.Passed : null;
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
        var day = until.Date == today ? "" : until.Date == today.AddDays(1) ? "tomorrow " : $"{until:d} ";
        return $"paused until {day}{until:t}";
    }

    /// <summary>One balloon for the events of one refresh, or null when there are none.</summary>
    public static NotificationMessage? Message(IReadOnlyList<RunNotification> notifications)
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
            var actor = notifications[0].Kind == NotificationKind.Passed ? "" : $" ({run.Actor})";
            return new NotificationMessage($"{run.Repo} {Verb(notifications[0].Kind)}", $"{run.Workflow} on {run.Branch}{actor}", isError, run.Url);
        }

        var groups = notifications.GroupBy(n => n.Kind).OrderBy(g => g.Key).ToList();
        var title = groups.Count == 1
            ? $"{notifications.Count} runs {Verb(groups[0].Key)}"
            : string.Join(", ", groups.Select(g => $"{g.Count()} {Verb(g.Key)}"));

        var ordered = notifications.OrderBy(n => n.Kind).ThenByDescending(n => n.Run.Updated).ToList();
        var lines = ordered.Take(MaxLines).Select(n => groups.Count == 1
            ? $"{n.Run.Repo}: {n.Run.Workflow} on {n.Run.Branch}"
            : $"{n.Run.Repo}: {n.Run.Workflow} {Verb(n.Kind)}").ToList();
        if (ordered.Count > MaxLines)
        {
            lines.Add($"and {ordered.Count - MaxLines} more");
        }

        return new NotificationMessage(title, string.Join(Environment.NewLine, lines), isError, latest.Run.Url);
    }

    private static string Verb(NotificationKind kind) => kind switch
    {
        NotificationKind.Failed => "failed",
        NotificationKind.StillFailing => "still failing",
        NotificationKind.Fixed => "fixed",
        NotificationKind.Passed => "passed",
        _ => "started",
    };
}

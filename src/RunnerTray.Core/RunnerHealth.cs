namespace RunnerTray;

/// <summary>Kinds of runner alert.</summary>
public enum RunnerAlertKind { Offline, BackOnline, JobWaiting, ContainerStopped }

/// <summary>
/// One runner problem to tell the user about. <paramref name="Name"/> is the runner, the container or the
/// repository. <paramref name="For"/> is how long the problem has lasted.
/// </summary>
public sealed record RunnerAlert(RunnerAlertKind Kind, string Name, TimeSpan For)
{
    /// <summary>The waiting run, for <see cref="RunnerAlertKind.JobWaiting"/>.</summary>
    public RunInfo? Run { get; init; }

    /// <summary>The job a stopped container was running, for <see cref="RunnerAlertKind.ContainerStopped"/>.</summary>
    public string Job { get; init; } = "";

    /// <summary>Runner labels: of the offline runner, or the labels the waiting jobs ask for. Can be empty.</summary>
    public IReadOnlyList<string> Labels { get; init; } = Array.Empty<string>();
}

/// <summary>Text for one balloon. Warning is false for good news (a runner is back online).</summary>
public sealed record RunnerHealthMessage(string Title, string Text, bool Warning, string? Url);

/// <summary>Counts of the self-hosted runners that share the same labels.</summary>
public sealed record RunnerGroup(string Label, int Busy, int Idle, int Offline)
{
    /// <summary>For example "linux-x64: 3 busy, 1 idle, 1 offline". Counts of zero are left out.</summary>
    public string Text
    {
        get
        {
            var parts = new List<string>();
            if (Busy > 0) parts.Add($"{Busy} busy");
            if (Idle > 0) parts.Add($"{Idle} idle");
            if (Offline > 0) parts.Add($"{Offline} offline");
            return $"{Label}: {string.Join(", ", parts)}";
        }
    }
}

/// <summary>What RunnerHealth knows about one self-hosted runner between refreshes.</summary>
/// <param name="WasOnline">Seen online since RunnerTray started.</param>
/// <param name="OfflineSince">When it was first seen offline in this incident. Null while online.</param>
/// <param name="Alerted">The offline alert of this incident was raised.</param>
/// <param name="Shown">The offline alert was shown (not paused or quiet), so "back online" is shown too.</param>
public sealed record RunnerTrack(bool WasOnline, DateTimeOffset? OfflineSince, bool Alerted, bool Shown);

/// <summary>What RunnerHealth remembers between refreshes. Start with <see cref="Empty"/>.</summary>
public sealed record RunnerHealthMemory(
    IReadOnlyDictionary<string, RunnerTrack> Runners,
    IReadOnlySet<long> WaitingAlerted,
    IReadOnlyDictionary<string, LocalJob> BusyContainers,
    bool Loaded)
{
    public static readonly RunnerHealthMemory Empty = new(
        new Dictionary<string, RunnerTrack>(StringComparer.OrdinalIgnoreCase),
        new HashSet<long>(),
        new Dictionary<string, LocalJob>(StringComparer.OrdinalIgnoreCase),
        false);
}

/// <summary>The new memory and the alerts the user must see now.</summary>
public sealed record RunnerHealthResult(RunnerHealthMemory Memory, IReadOnlyList<RunnerAlert> Alerts);

/// <summary>
/// Runner health: a summary per label, and alerts for runners offline too long, runs waiting too long for a
/// runner, and runner containers on this PC that stop during a job. Each alert comes once per incident and
/// never on the first load. No UI and no GitHub requests.
/// </summary>
public static class RunnerHealth
{
    /// <summary>Most alerts named in a combined balloon. The rest are counted.</summary>
    public const int MaxLines = 3;

    /// <summary>Label name for runners that have only GitHub's default labels.</summary>
    public const string DefaultGroup = "self-hosted";

    /// <summary>Compares the new data with the memory and returns the alerts to show.</summary>
    /// <param name="previous">Memory from the last refresh, or <see cref="RunnerHealthMemory.Empty"/>.</param>
    /// <param name="snapshot">A successful refresh.</param>
    /// <param name="local">Runner containers on this PC, or null when they could not be read (Docker off or not set up).</param>
    /// <param name="config">Which alerts are on, the limits in minutes and the pause.</param>
    /// <param name="now">Current time.</param>
    /// <param name="windowsQuiet">True while a full-screen app or a presentation runs.</param>
    public static RunnerHealthResult Evaluate(
        RunnerHealthMemory previous, Snapshot snapshot, IReadOnlyList<LocalJob>? local, AppConfig config, DateTimeOffset now, bool windowsQuiet)
    {
        var silent = !NotificationPolicy.CanNotifyNow(config, now, windowsQuiet);
        var alerts = new List<RunnerAlert>();

        // 1. Self-hosted runners: offline too long, then back online.
        var runners = new Dictionary<string, RunnerTrack>(StringComparer.OrdinalIgnoreCase);
        var offlineLimit = TimeSpan.FromMinutes(config.RunnerOfflineMinutes);
        foreach (var runner in snapshot.Runners)
        {
            previous.Runners.TryGetValue(runner.Name, out var before);
            if (runner.Online)
            {
                if (before is { Shown: true } && !silent)
                {
                    alerts.Add(new RunnerAlert(RunnerAlertKind.BackOnline, runner.Name, now - (before.OfflineSince ?? now)) { Labels = runner.Labels });
                }

                runners[runner.Name] = new RunnerTrack(true, null, false, false);
                continue;
            }

            // A runner offline since RunnerTray started was not "online before": no alert for it.
            var track = before is null
                ? new RunnerTrack(false, now, false, false)
                : before with { OfflineSince = before.OfflineSince ?? now };
            var offlineFor = now - track.OfflineSince!.Value;
            if (previous.Loaded && config.AlertRunnerOffline && track.WasOnline && !track.Alerted && offlineFor >= offlineLimit)
            {
                track = track with { Alerted = true, Shown = !silent };
                alerts.Add(new RunnerAlert(RunnerAlertKind.Offline, runner.Name, offlineFor) { Labels = runner.Labels });
            }

            runners[runner.Name] = track;
        }

        // 2. Runs waiting too long for a runner. Runs already waiting too long at the first load are only remembered.
        var waitingAlerted = new HashSet<long>();
        var waitLimit = TimeSpan.FromMinutes(config.JobWaitingMinutes);
        foreach (var run in snapshot.Runs.Where(WaitsForRunner).OrderBy(WaitingSince))
        {
            var waited = now - WaitingSince(run);
            if (previous.WaitingAlerted.Contains(run.Id))
            {
                waitingAlerted.Add(run.Id);
            }
            else if (waited >= waitLimit && (config.AlertJobWaiting || !previous.Loaded))
            {
                waitingAlerted.Add(run.Id);
                if (previous.Loaded)
                {
                    alerts.Add(new RunnerAlert(RunnerAlertKind.JobWaiting, run.Repo, waited) { Run = run });
                }
            }
        }

        // 3. Runner containers on this PC that were running a job and are gone now.
        var busy = new Dictionary<string, LocalJob>(StringComparer.OrdinalIgnoreCase);
        if (local is null)
        {
            foreach (var (name, job) in previous.BusyContainers) busy[name] = job; // unknown now: keep what was known
        }
        else
        {
            var present = local.Select(j => j.Container).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, job) in previous.BusyContainers.Where(c => !present.Contains(c.Key)).OrderBy(c => c.Key, StringComparer.OrdinalIgnoreCase))
            {
                if (previous.Loaded && config.AlertContainerStopped)
                {
                    var ran = job.Started is { } started ? now - started : TimeSpan.Zero;
                    alerts.Add(new RunnerAlert(RunnerAlertKind.ContainerStopped, name, ran) { Job = JobName(job) });
                }
            }

            foreach (var job in local.Where(j => j.Busy)) busy[job.Container] = job;
        }

        var memory = new RunnerHealthMemory(runners, waitingAlerted, busy, true);
        return new RunnerHealthResult(memory, silent ? Array.Empty<RunnerAlert>() : alerts);
    }

    /// <summary>
    /// True when a run waits for a runner: queued, not waiting for an approval ("waiting")
    /// or for another run of its concurrency group ("pending").
    /// </summary>
    public static bool WaitsForRunner(RunInfo run) =>
        run.State == RunState.Queued && run.Status is not ("waiting" or "pending");

    /// <summary>When the latest attempt of the run was queued.</summary>
    public static DateTimeOffset WaitingSince(RunInfo run) => run.Started ?? run.Created;

    /// <summary>Runs that wait for a runner for <paramref name="minutes"/> or longer, longest first.</summary>
    public static List<RunInfo> WaitingTooLong(IEnumerable<RunInfo> runs, int minutes, DateTimeOffset now) => runs
        .Where(r => WaitsForRunner(r) && now - WaitingSince(r) >= TimeSpan.FromMinutes(minutes))
        .OrderBy(WaitingSince)
        .ToList();

    /// <summary>
    /// Self-hosted runners counted per set of labels: busy, idle and offline. Runners with only GitHub's
    /// default labels are in <see cref="DefaultGroup"/>. Groups with offline runners come first.
    /// </summary>
    public static List<RunnerGroup> Summarize(IEnumerable<RunnerInfo> runners) => runners
        .GroupBy(r => r.Labels.Count == 0 ? DefaultGroup : string.Join(", ", r.Labels), StringComparer.OrdinalIgnoreCase)
        .Select(g => new RunnerGroup(
            g.Key,
            g.Count(r => r.Online && r.Busy),
            g.Count(r => r.Online && !r.Busy),
            g.Count(r => !r.Online)))
        .OrderByDescending(g => g.Offline > 0)
        .ThenBy(g => g.Label, StringComparer.OrdinalIgnoreCase)
        .ToList();

    /// <summary>The labels the waiting jobs of a run ask for, without GitHub's default labels when others are set.</summary>
    public static IReadOnlyList<string> WaitingLabels(JobsResult jobs)
    {
        var labels = jobs.Jobs
            .Where(j => j.State == RunState.Queued && !j.Skipped)
            .SelectMany(j => j.Labels)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var custom = labels.Where(l => !GitHubSource.DefaultLabels.Contains(l, StringComparer.OrdinalIgnoreCase)).ToList();
        return custom.Count > 0 ? custom : labels;
    }

    /// <summary>One balloon for all alerts of a refresh, or null when there are none.</summary>
    /// <param name="alerts">The alerts, as returned by <see cref="Evaluate"/>.</param>
    /// <param name="snapshot">For the organization's runner page link.</param>
    public static RunnerHealthMessage? Message(IReadOnlyList<RunnerAlert> alerts, Snapshot snapshot)
    {
        if (alerts.Count == 0)
        {
            return null;
        }

        var runnersUrl = snapshot.OwnerIsOrg ? $"https://github.com/organizations/{snapshot.Owner}/settings/actions/runners" : null;
        string? Url(RunnerAlert a) => a.Kind switch
        {
            RunnerAlertKind.JobWaiting => a.Run?.Url,
            RunnerAlertKind.ContainerStopped => null,
            _ => runnersUrl,
        };

        if (alerts.Count == 1)
        {
            var a = alerts[0];
            return new RunnerHealthMessage(Title(a), Line(a), a.Kind != RunnerAlertKind.BackOnline, Url(a));
        }

        var lines = alerts.Take(MaxLines).Select(Line).ToList();
        if (alerts.Count > MaxLines)
        {
            lines.Add($"And {alerts.Count - MaxLines} more.");
        }

        var first = alerts.FirstOrDefault(a => a.Kind != RunnerAlertKind.BackOnline) ?? alerts[0];
        return new RunnerHealthMessage(
            $"{alerts.Count} runner alerts",
            string.Join("\n", lines),
            alerts.Any(a => a.Kind != RunnerAlertKind.BackOnline),
            Url(first));
    }

    private static string Title(RunnerAlert a) => a.Kind switch
    {
        RunnerAlertKind.Offline => "Runner offline",
        RunnerAlertKind.BackOnline => "Runner back online",
        RunnerAlertKind.JobWaiting => "Job waiting for a runner",
        _ => "Runner container stopped",
    };

    /// <summary>One sentence about one alert.</summary>
    public static string Line(RunnerAlert a)
    {
        var labels = a.Labels.Count > 0 ? $" Labels: {string.Join(", ", a.Labels)}." : "";
        return a.Kind switch
        {
            RunnerAlertKind.Offline => $"{a.Name} has been offline for {Minutes(a.For)}.{labels}",
            RunnerAlertKind.BackOnline => $"{a.Name} is back online.",
            RunnerAlertKind.JobWaiting => $"{a.Name} · {a.Run?.Workflow} has waited {Minutes(a.For)} for a runner.{labels}",
            _ => a.Job.Length > 0
                ? $"{a.Name} on this PC stopped while running {a.Job}."
                : $"{a.Name} on this PC stopped while running a job.",
        };
    }

    /// <summary>"1 minute", "12 minutes", "2 hours 5 minutes".</summary>
    public static string Minutes(TimeSpan span)
    {
        var total = Math.Max(1, (int)span.TotalMinutes);
        var minutes = total % 60;
        var hours = total / 60;
        var m = $"{minutes} minute{(minutes == 1 ? "" : "s")}";
        if (hours == 0) return m;
        var h = $"{hours} hour{(hours == 1 ? "" : "s")}";
        return minutes == 0 ? h : $"{h} {m}";
    }

    private static string JobName(LocalJob job) => job.Repo is { Length: > 0 } repo ? $"{repo}: {job.Job}" : job.Job ?? "";
}

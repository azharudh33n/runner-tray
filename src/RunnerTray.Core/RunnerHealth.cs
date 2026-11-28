namespace RunnerTray;

/// <summary>Kinds of runner alert.</summary>
public enum RunnerAlertKind { Offline, BackOnline, JobWaiting, ContainerStopped }

/// <summary>
/// One runner problem to tell the user about. <paramref name="Name"/> is the runner, the container or the
/// repository. <paramref name="For"/> is how long the problem has lasted.
/// </summary>
public sealed record RunnerAlert(RunnerAlertKind Kind, string Name, TimeSpan For)
{
    /// <summary>The waiting run, or the run of a stopped container's job.</summary>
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
            if (Busy > 0) parts.Add(Lang.Format(Strings.RunnerGroupBusy, Busy));
            if (Idle > 0) parts.Add(Lang.Format(Strings.RunnerGroupIdle, Idle));
            if (Offline > 0) parts.Add(Lang.Format(Strings.RunnerGroupOffline, Offline));
            return Lang.Format(Strings.LabelAndText, Label, string.Join(Strings.ListSeparator, parts));
        }
    }
}

/// <summary>What RunnerHealth knows about one self-hosted runner between refreshes.</summary>
/// <param name="WasOnline">Seen online since RunnerTray started.</param>
/// <param name="OfflineSince">When it was first seen offline in this incident. Null while online.</param>
/// <param name="Alerted">The offline alert of this incident was raised.</param>
/// <param name="Shown">The offline alert was shown (not paused or quiet), so "back online" is shown too.</param>
public sealed record RunnerTrack(bool WasOnline, DateTimeOffset? OfflineSince, bool Alerted, bool Shown);

/// <summary>A runner container on this PC that stopped (or was replaced) while it ran a job. Checked on GitHub before any alert.</summary>
public sealed record StoppedContainer(LocalJob Job, DateTimeOffset StoppedAt);

/// <summary>What GitHub says about the job of a stopped container.</summary>
public enum StopVerdict
{
    /// <summary>The job finished (passed, failed at a step, or was cancelled): a normal exit, for example an ephemeral runner.</summary>
    Finished,

    /// <summary>The job is still queued or running, or failed with no failed step (runner lost): alert.</summary>
    Stopped,

    /// <summary>The run's state is not enough: read the run's jobs.</summary>
    NeedJobs,

    /// <summary>The job cannot be matched on GitHub: no alert.</summary>
    Unknown,
}

/// <summary>What RunnerHealth remembers between refreshes. Start with <see cref="Empty"/>.</summary>
public sealed record RunnerHealthMemory(
    IReadOnlyDictionary<string, RunnerTrack> Runners,
    IReadOnlySet<long> WaitingAlerted,
    IReadOnlyDictionary<string, LocalJob> BusyContainers,
    IReadOnlyList<StoppedContainer> Stopped,
    bool Loaded)
{
    public static readonly RunnerHealthMemory Empty = new(
        new Dictionary<string, RunnerTrack>(StringComparer.OrdinalIgnoreCase),
        new HashSet<long>(),
        new Dictionary<string, LocalJob>(StringComparer.OrdinalIgnoreCase),
        Array.Empty<StoppedContainer>(),
        false);

    /// <summary>
    /// The owner, Docker label and runner alert settings this memory was learned with. When they change,
    /// the memory is dropped and the next refresh is a first load: no alerts, only learning.
    /// </summary>
    public string Scope { get; init; } = "";
}

/// <summary>The new memory and the alerts the user must see now.</summary>
public sealed record RunnerHealthResult(RunnerHealthMemory Memory, IReadOnlyList<RunnerAlert> Alerts)
{
    /// <summary>True while notifications are paused or Windows is quiet: nothing is shown.</summary>
    public bool Silent { get; init; }
}

/// <summary>
/// Runner health: a summary per label, and alerts for runners offline too long, runs waiting too long for a
/// runner, and runner containers on this PC that stop before their job finished. Each alert comes once per
/// incident and never on the first load. No UI; GitHub is read only through the jobs reader it is given.
/// </summary>
public static class RunnerHealth
{
    /// <summary>Most alerts named in a combined balloon. The rest are counted.</summary>
    public const int MaxLines = 3;

    /// <summary>
    /// Time after a container stops before its job is checked on GitHub. A runner reports its job as finished
    /// before it exits, so this leaves GitHub time to show the result.
    /// </summary>
    public static readonly TimeSpan StopGrace = TimeSpan.FromSeconds(60);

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

        // Another owner, Docker label or alert setting: what was learned no longer applies.
        var scope = Scope(snapshot, config);
        if (previous.Scope != scope)
        {
            previous = RunnerHealthMemory.Empty;
        }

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

        // 3. Runner containers on this PC that ran a job and are gone, or were replaced by a new container with
        // the same name. Each one is checked on GitHub later (see TakeStopped); a job that finished gives no alert.
        var busy = new Dictionary<string, LocalJob>(StringComparer.OrdinalIgnoreCase);
        var stopped = config.AlertContainerStopped ? previous.Stopped.ToList() : new List<StoppedContainer>(); // turned off: forget pending checks
        if (local is null)
        {
            foreach (var (name, job) in previous.BusyContainers) busy[name] = job; // unknown now: keep what was known
        }
        else
        {
            var present = new Dictionary<string, LocalJob>(StringComparer.OrdinalIgnoreCase);
            foreach (var job in local) present[job.Container] = job;
            foreach (var (name, job) in previous.BusyContainers.OrderBy(c => c.Key, StringComparer.OrdinalIgnoreCase))
            {
                var alive = present.TryGetValue(name, out var current) && (job.Id.Length == 0 || current.Id.Length == 0 || job.Id == current.Id);
                if (!alive && previous.Loaded && config.AlertContainerStopped)
                {
                    stopped.Add(new StoppedContainer(job, now));
                }
            }

            foreach (var job in local.Where(j => j.Busy)) busy[job.Container] = job;
        }

        var memory = new RunnerHealthMemory(runners, waitingAlerted, busy, stopped, true) { Scope = scope };
        return new RunnerHealthResult(memory, silent ? Array.Empty<RunnerAlert>() : alerts) { Silent = silent };
    }

    /// <summary>The settings a memory depends on, as one text. See <see cref="RunnerHealthMemory.Scope"/>.</summary>
    public static string Scope(Snapshot snapshot, AppConfig config) => string.Join("|",
        snapshot.Owner.ToUpperInvariant(),
        config.DockerJobLabel,
        config.AlertRunnerOffline, config.RunnerOfflineMinutes,
        config.AlertJobWaiting, config.JobWaitingMinutes,
        config.AlertContainerStopped);

    /// <summary>
    /// Takes the stopped containers that are ready to be checked on GitHub (stopped at least
    /// <see cref="StopGrace"/> ago), at most <see cref="MaxLines"/>. Each one is taken once.
    /// </summary>
    public static (RunnerHealthMemory Memory, IReadOnlyList<StoppedContainer> Due) TakeStopped(RunnerHealthMemory memory, DateTimeOffset now)
    {
        var due = memory.Stopped.Where(s => now - s.StoppedAt >= StopGrace).Take(MaxLines).ToList();
        if (due.Count == 0)
        {
            return (memory, due);
        }

        return (memory with { Stopped = memory.Stopped.Except(due).ToList() }, due);
    }

    /// <summary>
    /// The run a container's job belongs to: same repository, queued before the job started, and not finished
    /// before it started. The newest such run. Null when the container did not say its repository or job.
    /// </summary>
    public static RunInfo? MatchRun(LocalJob job, IEnumerable<RunInfo> runs)
    {
        if (string.IsNullOrEmpty(job.Repo) || string.IsNullOrEmpty(job.Job))
        {
            return null;
        }

        var slack = TimeSpan.FromMinutes(2); // the runner log and GitHub's clock can differ a little
        return runs
            .Where(r => string.Equals(r.Repo, job.Repo, StringComparison.OrdinalIgnoreCase))
            .Where(r => job.Started is not { } started
                ? r.State is RunState.Queued or RunState.Running
                : WaitingSince(r) <= started + slack
                  && (r.State is RunState.Queued or RunState.Running || r.Updated >= started - slack))
            .OrderByDescending(r => r.Created)
            .FirstOrDefault();
    }

    /// <summary>
    /// Decides whether a stopped container is a problem. First call it without jobs: a run that passed or was
    /// cancelled is enough to stay silent. For a run that is still active or failed, read its jobs once and call it again.
    /// </summary>
    public static StopVerdict Check(StoppedContainer stopped, RunInfo? run, JobsResult? jobs)
    {
        if (run is null)
        {
            return StopVerdict.Unknown;
        }

        if (jobs is null)
        {
            return run.State is RunState.Queued or RunState.Running or RunState.Failure ? StopVerdict.NeedJobs : StopVerdict.Finished;
        }

        var matches = jobs.Jobs.Where(j => string.Equals(j.Name, stopped.Job.Job, StringComparison.Ordinal)).ToList();
        if (jobs.Error is not null || matches.Count != 1)
        {
            return StopVerdict.Unknown;
        }

        var job = matches[0];
        return job.State switch
        {
            RunState.Queued or RunState.Running => StopVerdict.Stopped,
            RunState.Failure when job.FailedStep.Length == 0 => StopVerdict.Stopped, // no step failed: the runner was lost
            _ => StopVerdict.Finished,
        };
    }

    /// <summary>
    /// Checks stopped containers on GitHub and returns an alert for each one whose job did not finish.
    /// Reads the jobs of at most one run per container, through <paramref name="readJobs"/>, and only when the
    /// run's state is not enough. A job that cannot be matched gives no alert and a line in the log.
    /// </summary>
    public static async Task<List<RunnerAlert>> ResolveStoppedAsync(
        IReadOnlyList<StoppedContainer> due, IReadOnlyList<RunInfo> runs, Func<RunInfo, Task<JobsResult>> readJobs, DateTimeOffset now)
    {
        var alerts = new List<RunnerAlert>();
        foreach (var stopped in due)
        {
            var run = MatchRun(stopped.Job, runs);
            var verdict = Check(stopped, run, null);
            if (verdict == StopVerdict.NeedJobs)
            {
                verdict = Check(stopped, run, await readJobs(run!));
            }

            var name = stopped.Job.Container;
            if (verdict == StopVerdict.Stopped)
            {
                var ran = stopped.Job.Started is { } started ? now - started : TimeSpan.Zero;
                alerts.Add(new RunnerAlert(RunnerAlertKind.ContainerStopped, name, ran) { Job = JobName(stopped.Job), Run = run });
            }
            else if (verdict == StopVerdict.Unknown)
            {
                Log.Info($"Runner container {name} stopped, but its job ({JobName(stopped.Job)}) was not found on GitHub. No alert.");
            }
        }

        return alerts;
    }

    /// <summary>
    /// True when a run waits for a runner: queued, not waiting for an approval ("waiting")
    /// or for another run of its concurrency group ("pending").
    /// </summary>
    public static bool WaitsForRunner(RunInfo run) =>
        run.State == RunState.Queued && run.Status is not ("waiting" or "pending");

    /// <summary>When the latest attempt of the run was queued.</summary>
    public static DateTimeOffset WaitingSince(RunInfo run) => run.Started ?? run.Created;

    /// <summary>How long a queued run has waited, for example "waiting 14 min". Empty for a run that is not queued.</summary>
    public static string WaitingText(RunInfo run, DateTimeOffset now)
    {
        if (run.State != RunState.Queued)
        {
            return "";
        }

        var minutes = Math.Max(0, (int)(now - WaitingSince(run)).TotalMinutes);
        return minutes < 60 ? Lang.Format(Strings.WaitingMinutes, minutes) : Lang.Format(Strings.WaitingHoursMinutes, minutes / 60, minutes % 60);
    }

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

        var runnersUrl = snapshot.OwnerIsOrg ? GitHubHosts.RunnersPage(snapshot.Host, snapshot.Owner) : null;
        string? Url(RunnerAlert a) => a.Kind switch
        {
            RunnerAlertKind.JobWaiting or RunnerAlertKind.ContainerStopped => a.Run?.Url,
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
            lines.Add(Lang.Format(Strings.HealthAndMore, alerts.Count - MaxLines));
        }

        var first = alerts.FirstOrDefault(a => a.Kind != RunnerAlertKind.BackOnline) ?? alerts[0];
        return new RunnerHealthMessage(
            Lang.Plural(alerts.Count, Strings.HealthAlertsOne, Strings.HealthAlertsOther),
            string.Join("\n", lines),
            alerts.Any(a => a.Kind != RunnerAlertKind.BackOnline),
            Url(first));
    }

    private static string Title(RunnerAlert a) => a.Kind switch
    {
        RunnerAlertKind.Offline => Strings.HealthTitleOffline,
        RunnerAlertKind.BackOnline => Strings.HealthTitleBackOnline,
        RunnerAlertKind.JobWaiting => Strings.HealthTitleJobWaiting,
        _ => Strings.HealthTitleContainerStopped,
    };

    /// <summary>One sentence about one alert.</summary>
    public static string Line(RunnerAlert a)
    {
        var labels = a.Labels.Count > 0 ? " " + Lang.Format(Strings.HealthLabels, string.Join(", ", a.Labels)) : "";
        return a.Kind switch
        {
            RunnerAlertKind.Offline => Lang.Format(Strings.HealthLineOffline, a.Name, Minutes(a.For)) + labels,
            RunnerAlertKind.BackOnline => Lang.Format(Strings.HealthLineBackOnline, a.Name),
            RunnerAlertKind.JobWaiting => Lang.Format(Strings.HealthLineJobWaiting, a.Name, a.Run?.Workflow, Minutes(a.For)) + labels,
            _ => Lang.Format(Strings.HealthLineContainerStopped, a.Name, a.Job),
        };
    }

    /// <summary>"1 minute", "12 minutes", "2 hours 5 minutes".</summary>
    public static string Minutes(TimeSpan span)
    {
        var total = Math.Max(1, (int)span.TotalMinutes);
        var minutes = total % 60;
        var hours = total / 60;
        var m = Lang.Plural(minutes, Strings.MinutesOne, Strings.MinutesOther);
        if (hours == 0) return m;
        var h = Lang.Plural(hours, Strings.HoursOne, Strings.HoursOther);
        return minutes == 0 ? h : Lang.Format(Strings.HoursAndMinutes, h, m);
    }

    private static string JobName(LocalJob job) => job.Repo is { Length: > 0 } repo ? $"{repo}: {job.Job}" : job.Job ?? Strings.AJob;
}

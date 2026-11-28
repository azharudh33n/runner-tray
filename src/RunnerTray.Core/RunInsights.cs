namespace RunnerTray;

/// <summary>How long one successful run took, kept to estimate the next run of the same workflow.</summary>
public sealed record RunSample(long Id, int Seconds);

/// <summary>
/// A workflow that fails now on a branch, and the first failing run after its last success.
/// </summary>
/// <param name="FirstFailure">The run that started the failures.</param>
/// <param name="AfterSuccess">
/// True when RunnerTray saw a passing run before it, so this run broke the workflow.
/// False when the failures go back further than the runs RunnerTray has seen.
/// </param>
public sealed record RunBreak(RunInfo FirstFailure, bool AfterSuccess)
{
    /// <summary>For example "Broken by jlee: Bump Gradle to 8.11".</summary>
    public string Describe()
    {
        var who = FirstFailure.Actor.Length > 0 ? FirstFailure.Actor : Strings.Someone;
        var format = (AfterSuccess, FirstFailure.Message.Length > 0) switch
        {
            (true, true) => Strings.BrokenByWithMessage,
            (true, false) => Strings.BrokenBy,
            (false, true) => Strings.FailingSinceWithMessage,
            _ => Strings.FailingSince,
        };
        return Lang.Format(format, who, FirstFailure.Message);
    }
}

/// <summary>Time left for a running run, from the typical duration of its workflow.</summary>
public sealed record RunEstimate(TimeSpan Typical, TimeSpan Elapsed)
{
    public TimeSpan Left => Typical - Elapsed;

    /// <summary>The run takes clearly longer than usual: a minute or a quarter of the typical time, whichever is more.</summary>
    public bool Overdue => Elapsed > Typical + TimeSpan.FromTicks(Math.Max(TimeSpan.FromMinutes(1).Ticks, Typical.Ticks / 4));

    /// <summary>Short text for the panel, for example "about 4 min left".</summary>
    public string Text => Overdue ? Strings.TakingLonger
        : Left.TotalMinutes >= 1.5 ? Lang.Format(Strings.AboutLeft, Amount(Left, Strings.ShortMinutes, Strings.ShortMinutes, Strings.ShortHours, Strings.ShortHours))
        : Strings.AlmostDone;

    /// <summary>The same in words for screen readers, for example "about 4 minutes left".</summary>
    public string Words => Overdue ? Strings.TakingLonger
        : Left.TotalMinutes >= 1.5 ? Lang.Format(Strings.AboutLeft, Amount(Left, Strings.MinutesOne, Strings.MinutesOther, Strings.HoursOne, Strings.HoursOther))
        : Strings.AlmostDone;

    private static string Amount(TimeSpan t, string minute, string minutes, string hour, string hours) => t.TotalMinutes < 90
        ? Lang.Plural((long)Math.Round(t.TotalMinutes, MidpointRounding.AwayFromZero), minute, minutes)
        : Lang.Plural((long)Math.Round(t.TotalHours, MidpointRounding.AwayFromZero), hour, hours);
}

/// <summary>
/// What RunnerTray learns from the runs it reads: how long each workflow usually takes, and who broke
/// each failing workflow. Immutable: <see cref="Learn"/> returns a new value. Small, so it is saved
/// with the last data. Needs no extra GitHub requests.
/// </summary>
public sealed record RunInsights
{
    /// <summary>Durations kept per repository and workflow.</summary>
    public const int SamplesPerWorkflow = 10;

    /// <summary>Fewer successful runs than this give no estimate.</summary>
    public const int MinSamples = 2;

    /// <summary>Most workflows remembered; the ones with the oldest runs are forgotten first.</summary>
    public const int MaxWorkflows = 200;

    private static readonly TimeSpan LongestRun = TimeSpan.FromDays(1);

    public static RunInsights Empty { get; } = new();

    /// <summary>Successful run durations per "repo/workflow", oldest first.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<RunSample>> Durations { get; init; } =
        new Dictionary<string, IReadOnlyList<RunSample>>();

    /// <summary>One entry for each repository, workflow and branch that fails now.</summary>
    public IReadOnlyList<RunBreak> Breaks { get; init; } = Array.Empty<RunBreak>();

    /// <summary>Add what the runs show. Runs seen before are not counted twice.</summary>
    public RunInsights Learn(IEnumerable<RunInfo> runs)
    {
        var list = runs.ToList();
        return this with { Durations = LearnDurations(Durations, list), Breaks = FindBreaks(list, Breaks) };
    }

    /// <summary>The median duration of recent successful runs of the workflow, or null with too few runs.</summary>
    public TimeSpan? Typical(string repo, string workflow)
    {
        if (!Durations.TryGetValue(Key(repo, workflow), out var samples) || samples.Count < MinSamples)
        {
            return null;
        }

        var sorted = samples.Select(s => s.Seconds).Order().ToList();
        var mid = sorted.Count / 2;
        var median = sorted.Count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2.0;
        return TimeSpan.FromSeconds(median);
    }

    /// <summary>Time left for a running run, or null when it is not running or its workflow has too few runs.</summary>
    public RunEstimate? Estimate(RunInfo run, DateTimeOffset now)
    {
        if (run.State != RunState.Running || Typical(run.Repo, run.Workflow) is not { } typical)
        {
            return null;
        }

        var elapsed = now - (run.Started ?? run.Created);
        return new RunEstimate(typical, elapsed < TimeSpan.Zero ? TimeSpan.Zero : elapsed);
    }

    /// <summary>Who broke the workflow of this run on its branch, or null when it does not fail now.</summary>
    public RunBreak? BrokenBy(RunInfo run) => Breaks.FirstOrDefault(b => SameWorkflow(b.FirstFailure, run));

    /// <summary>
    /// Short text for the summary line, for example "broken by jlee" or "broken by jlee and 2 others".
    /// Only breaks that follow a known success count. Null: none.
    /// </summary>
    public static string? Culprits(IEnumerable<RunBreak> breaks)
    {
        var actors = breaks
            .Where(b => b.AfterSuccess && b.FirstFailure.Actor.Length > 0)
            .Select(b => b.FirstFailure.Actor)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return actors.Count switch
        {
            0 => null,
            1 => Lang.Format(Strings.BrokenBySingle, actors[0]),
            2 => Lang.Format(Strings.BrokenByTwo, actors[0], actors[1]),
            _ => Lang.Plural(actors.Count - 1, Strings.BrokenByManyOne, Strings.BrokenByManyOther, actors[0]),
        };
    }

    private static string Key(string repo, string workflow) => $"{repo}/{workflow}";

    private static bool SameWorkflow(RunInfo a, RunInfo b) =>
        a.Repo == b.Repo && a.Workflow == b.Workflow && a.Branch == b.Branch;

    private static Dictionary<string, IReadOnlyList<RunSample>> LearnDurations(
        IReadOnlyDictionary<string, IReadOnlyList<RunSample>> before, List<RunInfo> runs)
    {
        var map = before.ToDictionary(kv => kv.Key, kv => kv.Value.ToList());
        foreach (var r in runs.Where(r => r.State == RunState.Success))
        {
            var duration = r.Updated - (r.Started ?? r.Created);
            if (duration <= TimeSpan.Zero || duration > LongestRun)
            {
                continue;
            }

            var key = Key(r.Repo, r.Workflow);
            if (!map.TryGetValue(key, out var samples))
            {
                map[key] = samples = new List<RunSample>();
            }

            if (samples.All(s => s.Id != r.Id))
            {
                samples.Add(new RunSample(r.Id, (int)Math.Round(duration.TotalSeconds)));
            }
        }

        // Run IDs grow over time: keep the newest runs of the most recently seen workflows.
        return map
            .Where(kv => kv.Value.Count > 0)
            .OrderByDescending(kv => kv.Value.Max(s => s.Id))
            .Take(MaxWorkflows)
            .ToDictionary(
                kv => kv.Key,
                kv => (IReadOnlyList<RunSample>)kv.Value.OrderBy(s => s.Id).TakeLast(SamplesPerWorkflow).ToList());
    }

    /// <summary>
    /// For each repository, workflow and branch whose latest finished run failed: the oldest failure
    /// since the last success. Cancelled and skipped runs neither break nor fix a workflow.
    /// When the success is no longer in the runs, an earlier answer for the same failures is kept.
    /// </summary>
    private static List<RunBreak> FindBreaks(List<RunInfo> runs, IReadOnlyList<RunBreak> before)
    {
        var result = new List<RunBreak>();
        var groups = runs
            .Where(r => r.State is RunState.Success or RunState.Failure)
            .GroupBy(r => (r.Repo, r.Workflow, r.Branch));
        foreach (var g in groups)
        {
            var newestFirst = g.OrderByDescending(r => r.Created).ThenByDescending(r => r.Id).ToList();
            if (newestFirst[0].State != RunState.Failure)
            {
                continue;
            }

            var success = newestFirst.FindIndex(r => r.State == RunState.Success);
            var first = success < 0 ? newestFirst[^1] : newestFirst[success - 1];
            var known = before.FirstOrDefault(b => SameWorkflow(b.FirstFailure, first));
            result.Add(success < 0 && known is not null && known.FirstFailure.Created <= first.Created
                ? known
                : new RunBreak(first, success >= 0));
        }

        return result;
    }
}

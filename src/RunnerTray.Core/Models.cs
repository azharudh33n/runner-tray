namespace RunnerTray;

public enum RunState { Queued, Running, Success, Failure, Cancelled, Other }

public sealed record RunInfo(
    long Id,
    string Repo,
    string Workflow,
    string Branch,
    string Event,
    string Actor,
    RunState State,
    DateTimeOffset Created,
    DateTimeOffset Updated,
    string Url)
{
    /// <summary>The pull request title or commit message headline GitHub shows for the run. Empty if unknown.</summary>
    public string Message { get; init; } = "";

    /// <summary>When the latest attempt of the run started. Null if unknown; then <see cref="Created"/> is used.</summary>
    public DateTimeOffset? Started { get; init; }

    /// <summary>GitHub's status word, for example "queued", or "waiting" for an approval. Empty if unknown.</summary>
    public string Status { get; init; } = "";

    /// <summary>The run number GitHub shows, for example 1234 in "CI #1234". 0 if unknown.</summary>
    public long Number { get; init; }
}

/// <summary>One job of a workflow run. <paramref name="FailedStep"/> is the name of the first failed step, or empty.</summary>
public sealed record JobInfo(long Id, string Name, RunState State, bool Skipped, string FailedStep, string Url)
{
    /// <summary>The runner labels the job asks for, for example "self-hosted" and "gpu". Empty if unknown.</summary>
    public IReadOnlyList<string> Labels { get; init; } = Array.Empty<string>();
}

/// <summary>The jobs of one run, or why they could not be read.</summary>
public sealed record JobsResult(IReadOnlyList<JobInfo> Jobs, string? Error)
{
    /// <summary>How many jobs GitHub has for the run. Can be more than <see cref="Jobs"/>: only the first page is read.</summary>
    public int Total { get; init; }

    public static JobsResult Failed(string error) => new(Array.Empty<JobInfo>(), error);
}

public sealed record RunnerInfo(string Name, bool Online, bool Busy, IReadOnlyList<string> Labels);

/// <summary>A runner container on this machine. Repo and Job are null while it waits for a job.</summary>
public sealed record LocalJob(string Container, string? Repo, string? Job, DateTimeOffset? Started)
{
    public bool Busy => Job is not null;

    /// <summary>Docker's container ID. A new container with the same name has another ID. Empty if unknown.</summary>
    public string Id { get; init; } = "";
}

/// <summary>What the app knows at one moment. Always complete: on errors it carries the last good data.</summary>
public sealed record Snapshot(
    string Owner,
    bool OwnerIsOrg,
    IReadOnlyList<RunInfo> Runs,
    IReadOnlyList<RunnerInfo> Runners,
    string? Error,
    DateTimeOffset At)
{
    /// <summary>Why the last refresh failed, or None.</summary>
    public FailureKind Failure { get; init; }

    /// <summary>When the runs and runners were last read successfully.</summary>
    public DateTimeOffset? DataAt { get; init; }

    /// <summary>For rate limits: when GitHub allows the next request.</summary>
    public DateTimeOffset? RetryAt { get; init; }

    /// <summary>Short information lines, for example "Runner list needs organization admin access".</summary>
    public IReadOnlyList<string> Notices { get; init; } = Array.Empty<string>();

    /// <summary>Link to install the RunnerTray GitHub App, when repositories are missing.</summary>
    public string? InstallUrl { get; init; }

    public TokenKind TokenKind { get; init; }

    /// <summary>Why some or all repositories cannot be seen (single sign-on, app installation, token permission), or null.</summary>
    public AccessProblem? Access { get; init; }

    /// <summary>Typical durations and who broke failing workflows, learned from the runs read so far.</summary>
    public RunInsights Insights { get; init; } = RunInsights.Empty;

    /// <summary>"github.com" or the GitHub Enterprise Server the data is from, for links to its pages.</summary>
    public string Host { get; init; } = GitHubHosts.DotCom;

    /// <summary>True for an account the organization does not allow (AllowedHosts policy): never read. <see cref="Error"/> says why.</summary>
    public bool Blocked { get; init; }

    /// <summary>True when the data is not from the latest refresh.</summary>
    public bool Stale => Failure != FailureKind.None;

    /// <summary>
    /// True for a placeholder before the first refresh of an account: nothing is known yet, so the panel says
    /// "Loading…" instead of "No runs yet".
    /// </summary>
    public bool Loading { get; init; }

    public static Snapshot Empty(string owner) =>
        new(owner, false, Array.Empty<RunInfo>(), Array.Empty<RunnerInfo>(), null, DateTimeOffset.Now);

    /// <summary>The placeholder of an account that has no data yet. See <see cref="Loading"/>.</summary>
    public static Snapshot Placeholder(string owner, string host) => Empty(owner) with { Loading = true, Host = host };
}

public interface IDataSource
{
    /// <summary>Workflow runs and self-hosted runners from GitHub. Never throws.</summary>
    Task<Snapshot> FetchAsync(CancellationToken ct);

    /// <summary>Runner containers on this machine (optional, fast to read). Never throws.</summary>
    Task<IReadOnlyList<LocalJob>> FetchLocalAsync(CancellationToken ct);

    /// <summary>The jobs of one run, read only when the user asks for them. Never throws.</summary>
    Task<JobsResult> FetchJobsAsync(RunInfo run, CancellationToken ct);
}

/// <summary>Logic shared by the tray icon and the panel.</summary>
public static class RunLogic
{
    /// <summary>Runs whose latest completed run for the same workflow and branch failed.</summary>
    public static List<RunInfo> Failing(IEnumerable<RunInfo> runs) => runs
        .Where(r => r.State is not RunState.Queued and not RunState.Running)
        .GroupBy(r => (r.Repo, r.Workflow, r.Branch))
        .Select(g => g.OrderByDescending(r => r.Created).First())
        .Where(r => r.State == RunState.Failure)
        .ToList();

    public static bool AnyActive(IEnumerable<RunInfo> runs) =>
        runs.Any(r => r.State is RunState.Running or RunState.Queued);

    /// <summary>The runs for the Recent runs list: all of them, or all but the passing ones.</summary>
    public static List<RunInfo> Visible(IEnumerable<RunInfo> runs, bool hidePassing) =>
        runs.Where(r => !hidePassing || r.State != RunState.Success).ToList();

    /// <summary>The first line of a commit message or title, shortened to at most <paramref name="max"/> characters.</summary>
    public static string Headline(string? text, int max = 80)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "";
        }

        var line = text.AsSpan();
        var end = line.IndexOfAny('\r', '\n');
        if (end >= 0)
        {
            line = line[..end];
        }

        line = line.Trim();
        return line.Length <= max ? line.ToString() : string.Concat(line[..(max - 1)].TrimEnd(), "…");
    }
}

/// <summary>Logic for the jobs shown under an expanded run.</summary>
public static class JobLogic
{
    /// <summary>The state of a job in words, so it never depends on colour alone.</summary>
    public static string Words(JobInfo job) => job.Skipped ? Strings.StateSkipped : job.State switch
    {
        RunState.Success => Strings.StatePassed,
        RunState.Failure => Strings.StateFailed,
        RunState.Running => Strings.StateRunning,
        RunState.Queued => Strings.StateQueued,
        RunState.Cancelled => Strings.StateCancelled,
        _ => Strings.StateFinished,
    };

    /// <summary>"{0} passed" and so on: the count of jobs in one state.</summary>
    private static string CountFormat(JobInfo job) => job.Skipped ? Strings.JobsCountSkipped : job.State switch
    {
        RunState.Success => Strings.JobsCountPassed,
        RunState.Failure => Strings.JobsCountFailed,
        RunState.Running => Strings.JobsCountRunning,
        RunState.Queued => Strings.JobsCountQueued,
        RunState.Cancelled => Strings.JobsCountCancelled,
        _ => Strings.JobsCountFinished,
    };

    /// <summary>
    /// True when the jobs read for a run are out of date: the run has a new state or was updated since.
    /// Then they are read again, once per change.
    /// </summary>
    public static bool Outdated(RunInfo readFor, RunInfo now) =>
        readFor.Id != now.Id || readFor.State != now.State || readFor.Updated != now.Updated;

    /// <summary>
    /// At most <paramref name="max"/> jobs in GitHub's order. When there are more, failed and running jobs
    /// are kept first. Also returns how many jobs are left out, counted from <paramref name="total"/>
    /// (GitHub's count, which can be larger than the jobs read).
    /// </summary>
    public static (List<JobInfo> Shown, int More) ForDisplay(IReadOnlyList<JobInfo> jobs, int max, int total = 0)
    {
        total = Math.Max(total, jobs.Count);
        if (jobs.Count <= max)
        {
            return (jobs.ToList(), total - jobs.Count);
        }

        var shown = jobs
            .Select((job, index) => (job, index))
            .OrderBy(x => x.job.State switch { RunState.Failure => 0, RunState.Running => 1, _ => 2 })
            .ThenBy(x => x.index)
            .Take(max)
            .OrderBy(x => x.index)
            .Select(x => x.job)
            .ToList();
        return (shown, total - max);
    }

    /// <summary>One sentence or two for screen readers, for example "3 jobs: 2 passed, 1 failed. Tests failed at step Run tests."</summary>
    public static string Summary(IReadOnlyList<JobInfo> jobs, int total = 0)
    {
        if (jobs.Count == 0)
        {
            return Strings.NoJobsYet;
        }

        var counts = jobs.GroupBy(Words).Select(g => Lang.Format(CountFormat(g.First()), g.Count()));
        var text = Lang.Plural(jobs.Count, Strings.JobsSummaryOne, Strings.JobsSummaryOther, string.Join(Strings.ListSeparator, counts));
        foreach (var failed in jobs.Where(j => j.State == RunState.Failure))
        {
            text += " " + (failed.FailedStep.Length > 0 ? Lang.Format(Strings.JobFailedAtStep, failed.Name, failed.FailedStep) : Lang.Format(Strings.JobFailed, failed.Name));
        }

        if (total > jobs.Count)
        {
            text += " " + Lang.Format(Strings.MoreJobsOnGitHub, total - jobs.Count);
        }

        return text;
    }
}

// ---------- pull requests ----------

/// <summary>The combined state of the checks on a pull request's head commit.</summary>
public enum ChecksState { None, Passing, Failing, Running }

/// <summary>One open pull request of the signed-in user, or one that waits for their review.</summary>
/// <param name="Repo">Full name, for example "acme/web".</param>
/// <param name="Number">The pull request number.</param>
/// <param name="Title">The title, shortened to one line.</param>
/// <param name="Url">The pull request page.</param>
/// <param name="Author">The author's login.</param>
/// <param name="IsDraft">True for a draft pull request.</param>
/// <param name="ReviewRequestedFromMe">True when the signed-in user is asked to review it.</param>
/// <param name="Checks">The checks state of the head commit. None for pull requests of other people.</param>
/// <param name="FailingCheck">Name of the first failing check, or empty.</param>
/// <param name="FailingCheckUrl">Page of the first failing check, or empty.</param>
/// <param name="Updated">When the pull request last changed.</param>
public sealed record PullRequestInfo(
    string Repo,
    int Number,
    string Title,
    string Url,
    string Author,
    bool IsDraft,
    bool ReviewRequestedFromMe,
    ChecksState Checks,
    string FailingCheck,
    string FailingCheckUrl,
    DateTimeOffset Updated)
{
    /// <summary>True when the checks were read. False until then: <see cref="Checks"/> is None but not known.</summary>
    public bool ChecksKnown { get; init; }

    /// <summary>The same pull request in another read: repository and number.</summary>
    public (string Repo, int Number) Key => (Repo.ToLowerInvariant(), Number);
}

/// <summary>The pull requests read in one refresh, or why they could not be read.</summary>
public sealed record PullRequestResult(IReadOnlyList<PullRequestInfo> PullRequests, string? Error)
{
    /// <summary>
    /// Set once, when GitHub answered that RunnerTray has no permission to read pull requests or checks.
    /// Polling then stops until the settings change.
    /// </summary>
    public AccessProblem? PermissionProblem { get; init; }

    /// <summary>Requests sent to GitHub in this refresh (also the ones answered from cache with 304).</summary>
    public int Requests { get; init; }

    public static readonly PullRequestResult Empty = new(Array.Empty<PullRequestInfo>(), null);
}

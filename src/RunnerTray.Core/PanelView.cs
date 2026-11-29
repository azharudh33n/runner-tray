namespace RunnerTray;

/// <summary>Values of <see cref="AppConfig.Theme"/>.</summary>
public static class ThemeModes
{
    /// <summary>Follow the Windows app mode (Settings > Personalization > Colors).</summary>
    public const string System = "system";

    public const string Light = "light";

    public const string Dark = "dark";

    /// <summary>A known value in lower case. Anything else: <see cref="System"/>.</summary>
    public static string Normalize(string? mode) => (mode ?? "").Trim().ToLowerInvariant() switch
    {
        Light => Light,
        Dark => Dark,
        _ => System,
    };

    /// <summary>
    /// True when the panel uses the light palette. <paramref name="windowsAppsLight"/> is the Windows app mode
    /// (AppsUseLightTheme); null when Windows does not say, which gives dark, as before light mode existed.
    /// </summary>
    public static bool UseLight(string? mode, bool? windowsAppsLight) => Normalize(mode) switch
    {
        Light => true,
        Dark => false,
        _ => windowsAppsLight == true,
    };
}

/// <summary>Values of <see cref="AppConfig.GroupRunsBy"/>.</summary>
public static class RunGroupings
{
    public const string None = "none";

    public const string Repository = "repository";

    public const string Status = "status";

    /// <summary>A known value in lower case. Anything else: <see cref="None"/>.</summary>
    public static string Normalize(string? by) => (by ?? "").Trim().ToLowerInvariant() switch
    {
        Repository => Repository,
        Status => Status,
        _ => None,
    };
}

/// <summary>A group of runs under a header in the panel.</summary>
/// <param name="Title">The visible header, for example "atlas-mobile" or "Failed".</param>
/// <param name="Spoken">What screen readers say for the header, for example "Repository atlas-mobile, 3 runs".</param>
public sealed record RunGroup(string Title, string Spoken, IReadOnlyList<RunInfo> Runs);

/// <summary>What Recent runs says for an account without runs.</summary>
public enum NoRunsLine
{
    /// <summary>Nothing: the refresh failed, so RunnerTray does not know whether there are runs. The banner says why.</summary>
    None,

    /// <summary>"Loading…": the first refresh of the account has not finished.</summary>
    Loading,

    /// <summary>"Runs show here after you sign in."</summary>
    SignIn,

    /// <summary>"No runs yet": the refresh worked and found no runs.</summary>
    NoRunsYet,
}

/// <summary>The status line in the panel header: short visible text and the complete text for screen readers.</summary>
public sealed record StatusLine(string Text, string Spoken);

/// <summary>Search, grouping and the status line for the panel.</summary>
public static class RunView
{
    /// <summary>
    /// True when every word of <paramref name="query"/> is found in the run's repository, workflow, branch,
    /// actor or commit message. Case does not matter. An empty query matches every run.
    /// </summary>
    public static bool Matches(RunInfo run, string? query)
    {
        var words = (query ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return true;
        }

        var fields = new[] { run.Repo, run.Workflow, run.Branch, run.Actor, run.Message };
        return words.All(w => fields.Any(f => f.Contains(w, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>The runs that match <paramref name="query"/>, in the same order.</summary>
    public static List<RunInfo> Search(IEnumerable<RunInfo> runs, string? query) =>
        runs.Where(r => Matches(r, query)).ToList();

    /// <summary>The sentence screen readers hear after the search text changes, for example "3 runs match".</summary>
    public static string MatchWords(int count) => count switch
    {
        0 => Strings.NoRunsMatch,
        _ => Lang.Plural(count, Strings.RunsMatchOne, Strings.RunsMatchOther),
    };

    /// <summary>
    /// Splits runs into groups, keeping their order inside each group.
    /// By repository: groups in the order their first run appears (pinned repositories stay first).
    /// By status: failed, running, queued, passed, cancelled, then other finished runs.
    /// <see cref="RunGroupings.None"/> (or an unknown value): one group with an empty title.
    /// </summary>
    public static List<RunGroup> Group(IReadOnlyList<RunInfo> runs, string? by)
    {
        switch (RunGroupings.Normalize(by))
        {
            case RunGroupings.Repository:
                return runs.GroupBy(r => r.Repo, StringComparer.OrdinalIgnoreCase)
                    .Select(g => new RunGroup(g.First().Repo, Lang.Format(Strings.GroupRepositoryTitle, g.First().Repo, Count(g.Count())), g.ToList()))
                    .ToList();
            case RunGroupings.Status:
                return runs.GroupBy(r => StatusOrder(r.State))
                    .OrderBy(g => g.Key)
                    .Select(g => new RunGroup(StatusTitle(g.First().State), Lang.Format(Strings.GroupStatusTitle, StatusTitle(g.First().State), Count(g.Count())), g.ToList()))
                    .ToList();
            default:
                return new List<RunGroup> { new("", "", runs.ToList()) };
        }
    }

    /// <summary>
    /// What Recent runs says when the account has no runs. "No runs yet" only when RunnerTray read the runs:
    /// not before the first refresh, not after a failed one, and not when repositories cannot be seen.
    /// </summary>
    public static NoRunsLine NoRuns(Snapshot snapshot)
    {
        if (snapshot.Loading) return NoRunsLine.Loading;
        if (snapshot.Failure == FailureKind.SignInRequired) return NoRunsLine.SignIn;
        if (snapshot.Failure != FailureKind.None || snapshot.Blocked || snapshot.InstallUrl is not null) return NoRunsLine.None;
        return snapshot.Access is { Kind: not AccessProblemKind.SomeRepositories } ? NoRunsLine.None : NoRunsLine.NoRunsYet;
    }

    /// <summary>All panel keys in words, for the tooltip and screen readers.</summary>
    public static string KeyHelp => Strings.KeyHelp;

    /// <summary>
    /// The status line under the panel title. <see cref="StatusLine.Text"/> fits on one line of the 480-pixel panel
    /// (the other keys are in the tooltip); <see cref="StatusLine.Spoken"/> has every key for screen readers.
    /// </summary>
    /// <param name="at">When the snapshot was made (local time).</param>
    /// <param name="staleDataAt">When the data shown was read, if the last refresh failed (local time). Null: fresh.</param>
    /// <param name="runs">How many recent runs there are.</param>
    public static StatusLine Status(DateTimeOffset at, DateTimeOffset? staleDataAt, int runs)
    {
        var when = staleDataAt is { } data ? Lang.Format(Strings.StatusShowingDataFrom, data) : Lang.Format(Strings.StatusUpdatedAt, at);
        var count = Lang.Plural(runs, Strings.RecentRunsOne, Strings.RecentRunsOther);
        return new StatusLine(Lang.Format(Strings.StatusLineText, when, count), Lang.Format(Strings.StatusLineSpoken, when, count, KeyHelp));
    }

    private static string Count(int n) => Lang.Plural(n, Strings.RunsOne, Strings.RunsOther);

    private static int StatusOrder(RunState s) => s switch
    {
        RunState.Failure => 0,
        RunState.Running => 1,
        RunState.Queued => 2,
        RunState.Success => 3,
        RunState.Cancelled => 4,
        _ => 5,
    };

    private static string StatusTitle(RunState s) => s switch
    {
        RunState.Failure => Strings.StateFailed,
        RunState.Running => Strings.StateRunning,
        RunState.Queued => Strings.StateQueued,
        RunState.Success => Strings.StatePassed,
        RunState.Cancelled => Strings.StateCancelled,
        _ => Strings.StateFinished,
    };
}

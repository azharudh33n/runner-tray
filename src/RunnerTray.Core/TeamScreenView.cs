namespace RunnerTray;

/// <summary>Where a tile goes on the team screen: failing first, then running, then passing, then the rest.</summary>
public enum TileCategory { Failing, Running, Passing, Other }

/// <summary>
/// The latest run of one workflow on one branch.
/// </summary>
/// <param name="Latest">The newest run, which can still be running.</param>
/// <param name="LastFinished">The newest finished run (it can be <paramref name="Latest"/>), or null when none finished yet.</param>
/// <param name="Primary">
/// True for the one branch that stands for the workflow: the default branch when it has runs, else the branch
/// with the newest run.
/// </param>
public sealed record WorkflowStatus(RunInfo Latest, RunInfo? LastFinished, bool Primary)
{
    public string Repo => Latest.Repo;

    public string Workflow => Latest.Workflow;

    public string Branch => Latest.Branch;
}

/// <summary>One tile on the team screen. Every text is ready to draw; <see cref="Spoken"/> is for screen readers.</summary>
/// <param name="Run">The newest run of the workflow on the branch.</param>
/// <param name="Category">The sort group; also gives the colour and the shape.</param>
/// <param name="Primary">True when this branch stands for the workflow (see <see cref="WorkflowStatus.Primary"/>).</param>
/// <param name="Status">The state in words, for example "Failed". Status never depends on colour alone.</param>
/// <param name="Title">The repository.</param>
/// <param name="Subtitle">The workflow and branch, for example "CI · main".</param>
/// <param name="Detail">"Broken by jlee", the commit headline, or who started it.</param>
/// <param name="Time">"12 min ago", or the elapsed time and time left of a running run.</param>
/// <param name="Spoken">All of it in one sentence for Narrator.</param>
public sealed record TeamTile(
    RunInfo Run, TileCategory Category, bool Primary, string Status, string Title, string Subtitle, string Detail, string Time, string Spoken);

/// <summary>The header of the team screen.</summary>
/// <param name="Counts">For example "1 failing · 2 running · 6 passing".</param>
/// <param name="Runners">For example "Runners: 2 busy, 3 idle, 1 offline". Empty when no self-hosted runners are shown.</param>
/// <param name="Updated">"Updated 14:05", or "Showing data from 13:50" when the last refresh failed.</param>
/// <param name="Hidden">"3 more not shown" when not every tile fits. Empty when all fit.</param>
/// <param name="Spoken">All of it for Narrator.</param>
public sealed record TeamHeader(string Counts, string Runners, string Updated, string Hidden, string Spoken)
{
    /// <summary>True when a self-hosted runner is offline: the header shows a warning shape.</summary>
    public bool RunnersOffline { get; init; }
}

/// <summary>How many tiles fit, and in how many columns and rows.</summary>
public sealed record TileGrid(int Columns, int Rows, int Shown);

/// <summary>
/// The tiles of the team screen and their order, from the snapshot the tray already has. No GitHub requests.
/// </summary>
public static class TeamScreenView
{
    /// <summary>A tile must be at least this many times as wide as it is high, so the names fit on one line.</summary>
    public const double MinAspect = 1.6;

    /// <summary>Branch names taken as a repository's default branch. GitHub's run list does not say which one it is.</summary>
    public static readonly IReadOnlyList<string> DefaultBranches = new[] { "main", "master", "trunk" };

    public static bool IsDefaultBranch(string branch) =>
        DefaultBranches.Contains(branch, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The newest run of every repository, workflow and branch, with the last finished run. One branch per
    /// workflow is <see cref="WorkflowStatus.Primary"/>. Order: repository, workflow, primary first, branch.
    /// </summary>
    public static List<WorkflowStatus> Latest(IEnumerable<RunInfo> runs)
    {
        var branches = runs
            .GroupBy(r => (r.Repo, r.Workflow, r.Branch))
            .Select(g =>
            {
                var newestFirst = g.OrderByDescending(r => r.Created).ThenByDescending(r => r.Id).ToList();
                return (Latest: newestFirst[0], LastFinished: newestFirst.FirstOrDefault(r => !IsActive(r.State)));
            })
            .ToList();

        var result = new List<WorkflowStatus>();
        foreach (var workflow in branches.GroupBy(b => (b.Latest.Repo, b.Latest.Workflow)))
        {
            var primary = workflow
                .OrderByDescending(b => IsDefaultBranch(b.Latest.Branch))
                .ThenByDescending(b => b.Latest.Created)
                .ThenByDescending(b => b.Latest.Id)
                .First();
            result.AddRange(workflow.Select(b => new WorkflowStatus(b.Latest, b.LastFinished, b == primary)));
        }

        return result
            .OrderBy(w => w.Repo, StringComparer.OrdinalIgnoreCase)
            .ThenBy(w => w.Workflow, StringComparer.OrdinalIgnoreCase)
            .ThenByDescending(w => w.Primary)
            .ThenBy(w => w.Branch, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static TileCategory Category(RunState state) => state switch
    {
        RunState.Failure => TileCategory.Failing,
        RunState.Running or RunState.Queued => TileCategory.Running,
        RunState.Success => TileCategory.Passing,
        _ => TileCategory.Other,
    };

    /// <summary>
    /// Every tile, in screen order: failing, running, passing, other; inside each group by repository,
    /// workflow, and the primary branch before the others.
    /// </summary>
    public static List<TeamTile> Tiles(Snapshot snapshot, DateTimeOffset now) => Latest(snapshot.Runs)
        .Select(w => Tile(w, snapshot.Insights, now))
        .OrderBy(t => t.Category)
        .ThenBy(t => t.Run.Repo, StringComparer.OrdinalIgnoreCase)
        .ThenBy(t => t.Run.Workflow, StringComparer.OrdinalIgnoreCase)
        .ThenByDescending(t => t.Primary)
        .ThenBy(t => t.Run.Branch, StringComparer.OrdinalIgnoreCase)
        .ToList();

    /// <summary>
    /// The tiles to show when only <paramref name="room"/> fit. Each workflow's primary branch comes first,
    /// failing ones before the others; other branches fill the rest. Screen order is kept.
    /// </summary>
    public static List<TeamTile> Fit(IReadOnlyList<TeamTile> ordered, int room)
    {
        if (room >= ordered.Count)
        {
            return ordered.ToList();
        }

        var keep = ordered
            .Select((tile, index) => (tile, index))
            .OrderByDescending(x => x.tile.Primary)
            .ThenBy(x => x.tile.Category)
            .ThenByDescending(x => x.tile.Run.Created)
            .Take(Math.Max(0, room))
            .Select(x => x.index)
            .ToHashSet();
        return ordered.Where((_, index) => keep.Contains(index)).ToList();
    }

    /// <summary>
    /// The grid for <paramref name="count"/> tiles in an area: as many tiles as fit at
    /// <paramref name="minTileHeight"/> or more, in the columns that make them biggest.
    /// </summary>
    public static TileGrid Layout(int width, int height, int count, int minTileHeight, int gap)
    {
        if (count <= 0 || width <= 0 || height <= 0)
        {
            return new TileGrid(0, 0, 0);
        }

        for (var shown = count; shown >= 1; shown--)
        {
            var best = (Columns: 1, Rows: shown, Size: 0.0);
            for (var columns = 1; columns <= shown; columns++)
            {
                var rows = (shown + columns - 1) / columns;
                var tileWidth = (width - ((double)gap * (columns - 1))) / columns;
                var tileHeight = (height - ((double)gap * (rows - 1))) / rows;
                var size = Math.Min(tileHeight, tileWidth / MinAspect);
                if (size > best.Size)
                {
                    best = (columns, rows, size);
                }
            }

            if (best.Size >= minTileHeight || shown == 1)
            {
                return new TileGrid(best.Columns, best.Rows, shown);
            }
        }

        return new TileGrid(0, 0, 0);
    }

    /// <summary>The header: counts of all tiles (also the ones not shown), the runners and the time of the data.</summary>
    public static TeamHeader Header(IReadOnlyList<TeamTile> all, IReadOnlyList<RunnerInfo> runners, Snapshot snapshot, int hidden)
    {
        var failing = all.Count(t => t.Category == TileCategory.Failing);
        var running = all.Count(t => t.Category == TileCategory.Running);
        var passing = all.Count(t => t.Category == TileCategory.Passing);
        var other = all.Count(t => t.Category == TileCategory.Other);
        var counts = Lang.Format(Strings.TeamCounts, failing, running, passing) + (other > 0 ? " · " + Lang.Format(Strings.TeamCountsOther, other) : "");

        var runnerText = "";
        var offline = runners.Count(r => !r.Online);
        if (runners.Count > 0)
        {
            var busy = runners.Count(r => r.Online && r.Busy);
            var idle = runners.Count(r => r.Online && !r.Busy);
            runnerText = Lang.Format(Strings.TeamRunners, busy, idle, offline);
        }

        var updated = snapshot.Stale && snapshot.DataAt is { } data
            ? Lang.Format(Strings.StatusShowingDataFrom, data.ToLocalTime())
            : snapshot.Stale ? Strings.NoDataYet : Lang.Format(Strings.TeamUpdatedAt, snapshot.At.ToLocalTime());
        var hiddenText = hidden > 0 ? Lang.Format(Strings.TeamMoreNotShown, hidden) : "";
        var spoken = string.Join(". ", new[] { counts.Replace(" · ", ", ", StringComparison.Ordinal), runnerText, updated, hiddenText }
            .Where(s => s.Length > 0)) + ".";
        return new TeamHeader(counts, runnerText, updated, hiddenText, spoken) { RunnersOffline = offline > 0 };
    }

    /// <summary>
    /// The state of a run in words, in the user interface language, or in English with
    /// <see cref="System.Globalization.CultureInfo.InvariantCulture"/> (for the CCTray feed).
    /// </summary>
    public static string Words(RunInfo run, System.Globalization.CultureInfo? culture = null) =>
        Strings.ResourceManager.GetString(run.State switch
        {
            RunState.Failure => nameof(Strings.StateFailed),
            RunState.Running => nameof(Strings.StateRunning),
            RunState.Queued when run.Status == "waiting" => nameof(Strings.StateWaiting),
            RunState.Queued => nameof(Strings.StateQueued),
            RunState.Success => nameof(Strings.StatePassed),
            RunState.Cancelled => nameof(Strings.StateCancelled),
            _ => nameof(Strings.StateFinished),
        }, culture ?? System.Globalization.CultureInfo.CurrentUICulture)!;

    /// <summary>"just now", "5 min ago", "3 h ago" or "2 days ago".</summary>
    public static string Ago(DateTimeOffset at, DateTimeOffset now)
    {
        var span = now - at;
        return span.TotalMinutes switch
        {
            < 1 => Strings.AgoJustNow,
            < 60 => Lang.Format(Strings.AgoMinutes, (int)span.TotalMinutes),
            < 60 * 24 => Lang.Format(Strings.AgoHours, (int)span.TotalHours),
            < 60 * 48 => Strings.AgoOneDay,
            _ => Lang.Format(Strings.AgoDays, (int)span.TotalDays),
        };
    }

    /// <summary>"3:07" or "1:02:03". Negative spans count as zero.</summary>
    public static string Clock(TimeSpan span)
    {
        if (span < TimeSpan.Zero) span = TimeSpan.Zero;
        return span.TotalHours >= 1 ? $"{(int)span.TotalHours}:{span.Minutes:00}:{span.Seconds:00}" : $"{(int)span.TotalMinutes}:{span.Seconds:00}";
    }

    private static TeamTile Tile(WorkflowStatus w, RunInsights insights, DateTimeOffset now)
    {
        var run = w.Latest;
        var status = Words(run);
        var category = Category(run.State);
        string time, timeWords;
        switch (run.State)
        {
            case RunState.Running:
                var elapsed = now - (run.Started ?? run.Created);
                var estimate = insights.Estimate(run, now);
                time = Clock(elapsed) + (estimate is null ? "" : $" · {estimate.Text}");
                timeWords = Lang.Format(Strings.RunningFor, Minutes(elapsed)) + (estimate is null ? "" : $", {estimate.Words}");
                break;
            case RunState.Queued:
                var waiting = now - (run.Started ?? run.Created);
                time = Lang.Format(Strings.WaitingMinutes, Math.Max(0, (int)waiting.TotalMinutes));
                timeWords = Lang.Format(Strings.WaitingFor, Minutes(waiting));
                break;
            default:
                time = Ago(run.Updated, now);
                timeWords = Lang.Format(Strings.FinishedAgo, time);
                break;
        }

        var detail = Detail(w, insights);
        var subtitle = $"{run.Workflow} · {run.Branch}";
        var spoken = $"{Lang.Format(Strings.TileSpoken, status, run.Repo, run.Workflow, run.Branch)} {(detail.Length > 0 ? detail + ". " : "")}{Capital(timeWords)}.";
        return new TeamTile(run, category, w.Primary, status, run.Repo, subtitle, detail, time, spoken);
    }

    /// <summary>Who broke a failing workflow (also while a new run of it runs), else the commit headline or who started it.</summary>
    private static string Detail(WorkflowStatus w, RunInsights insights)
    {
        var run = w.Latest;
        var lastFailed = w.LastFinished?.State == RunState.Failure;
        if (run.State == RunState.Failure || (IsActive(run.State) && lastFailed))
        {
            var prefix = run.State == RunState.Failure ? "" : Strings.LastRunFailed + ". ";
            if (insights.BrokenBy(run) is { } broken && broken.FirstFailure.Actor.Length > 0)
            {
                return prefix + Lang.Format(broken.AfterSuccess ? Strings.BrokenBy : Strings.FailingSince, broken.FirstFailure.Actor);
            }

            var failed = run.State == RunState.Failure ? run : w.LastFinished!;
            if (failed.Actor.Length > 0)
            {
                return prefix + Lang.Format(Strings.FailedInRunBy, failed.Actor);
            }

            return prefix.TrimEnd().TrimEnd('.');
        }

        if (run.Message.Length > 0)
        {
            return RunLogic.Headline(run.Message, 60);
        }

        return run.Actor.Length > 0 ? Lang.Format(Strings.StartedBy, run.Actor) : "";
    }

    private static string Minutes(TimeSpan span)
    {
        var minutes = Math.Max(0, (int)span.TotalMinutes);
        return Lang.Plural(minutes, Strings.MinutesOne, Strings.MinutesOther);
    }

    private static string Capital(string text) =>
        text.Length == 0 ? text : string.Concat(char.ToUpperInvariant(text[0]).ToString(), text[1..]);

    private static bool IsActive(RunState state) => state is RunState.Running or RunState.Queued;
}

namespace RunnerTray;

/// <summary>
/// Scope filters (branch, only my runs) and pinned repositories. The tray icon, notifications and the
/// panel all use the filtered runs. Runners are never filtered here.
/// </summary>
public static class RunFilter
{
    /// <summary>
    /// The snapshot with only the runs that match the branch filter and, when on and the login is known,
    /// the user's own runs. Runs of pinned repositories come first; the order is kept otherwise.
    /// </summary>
    public static Snapshot Apply(Snapshot snapshot, AppConfig config, string? viewerLogin)
    {
        var mine = OnlyMine(config, viewerLogin);
        IEnumerable<RunInfo> runs = snapshot.Runs.Where(r =>
            MatchesBranch(r.Branch, config.BranchFilter)
            && (!mine || string.Equals(r.Actor, viewerLogin, StringComparison.OrdinalIgnoreCase)));

        if (config.PinnedRepos.Count > 0)
        {
            runs = runs.OrderBy(r => IsPinned(r.Repo, config.PinnedRepos) ? 0 : 1); // OrderBy is stable
        }

        return snapshot with { Runs = runs.ToList() };
    }

    /// <summary>
    /// The line the panel shows when the filters hid runs, for example "Filtered: branch main, my runs".
    /// Null when no run was hidden.
    /// </summary>
    public static string? Note(Snapshot fetched, Snapshot filtered, AppConfig config, string? viewerLogin)
    {
        if (filtered.Runs.Count >= fetched.Runs.Count)
        {
            return null;
        }

        var parts = new List<string>();
        if (config.BranchFilter.Count > 0)
        {
            parts.Add($"branch {string.Join(" or ", config.BranchFilter)}");
        }

        if (OnlyMine(config, viewerLogin))
        {
            parts.Add("my runs");
        }

        return parts.Count == 0 ? null : $"Filtered: {string.Join(", ", parts)}";
    }

    /// <summary>True when the branch matches one of the patterns, or there are no patterns.</summary>
    public static bool MatchesBranch(string branch, IReadOnlyList<string> patterns) =>
        patterns.Count == 0 || patterns.Any(p => Matches(branch, p));

    /// <summary>True when the repository is pinned. A pin can be "name" or "owner/name".</summary>
    public static bool IsPinned(string repo, IReadOnlyList<string> pinned) =>
        pinned.Any(p => string.Equals(repo, p[(p.LastIndexOf('/') + 1)..], StringComparison.OrdinalIgnoreCase));

    /// <summary>Wildcard match, ignoring case: * matches any text, including none and including "/".</summary>
    public static bool Matches(string text, string pattern)
    {
        int t = 0, p = 0, star = -1, mark = 0;
        while (t < text.Length)
        {
            if (p < pattern.Length && pattern[p] == '*')
            {
                star = p++;
                mark = t;
            }
            else if (p < pattern.Length && char.ToUpperInvariant(pattern[p]) == char.ToUpperInvariant(text[t]))
            {
                p++;
                t++;
            }
            else if (star >= 0)
            {
                // Let the last * take one more character and try again.
                p = star + 1;
                t = ++mark;
            }
            else
            {
                return false;
            }
        }

        while (p < pattern.Length && pattern[p] == '*')
        {
            p++;
        }

        return p == pattern.Length;
    }

    private static bool OnlyMine(AppConfig config, string? viewerLogin) =>
        config.OnlyMyRuns && !string.IsNullOrEmpty(viewerLogin);
}

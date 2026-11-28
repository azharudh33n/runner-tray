namespace RunnerTray;

/// <summary>Values of <see cref="WorkflowRule.Notify"/>.</summary>
public static class WorkflowNotify
{
    /// <summary>Use the notification settings of the Notifications tab.</summary>
    public const string Default = "default";

    /// <summary>Every result: started, failed, still failing, fixed and passed.</summary>
    public const string All = "all";

    /// <summary>Only failed, still failing and fixed.</summary>
    public const string Failures = "failures";

    /// <summary>No notifications, like a muted workflow.</summary>
    public const string Off = "off";

    /// <summary>Every value, in the order Settings shows them.</summary>
    public static readonly IReadOnlyList<string> Values = new[] { Default, All, Failures, Off };

    /// <summary>A known value (case does not matter), or <see cref="Default"/>.</summary>
    public static string Normalize(string? value)
    {
        var v = (value ?? "").Trim().ToLowerInvariant();
        return Values.Contains(v, StringComparer.Ordinal) ? v : Default;
    }
}

/// <summary>Notification choice for the workflows that match <see cref="Pattern"/>.</summary>
public sealed class WorkflowRule
{
    /// <summary>"owner/repo/Workflow name", "repo/Workflow name", "*/Workflow name", "owner/repo" or "repo". Case does not matter.</summary>
    public string Pattern { get; set; } = "";

    /// <summary>"default", "all", "failures" or "off" (see <see cref="WorkflowNotify"/>).</summary>
    public string Notify { get; set; } = WorkflowNotify.Default;

    public WorkflowRule()
    {
    }

    public WorkflowRule(string pattern, string notify)
    {
        Pattern = pattern;
        Notify = notify;
    }
}

/// <summary>Which results of a run notify, after the rules per workflow.</summary>
/// <param name="Started">A run starts.</param>
/// <param name="Failed">A run fails.</param>
/// <param name="StillFailing">A run fails again after a failure.</param>
/// <param name="Fixed">A run passes after a failure.</param>
/// <param name="Passed">A run passes.</param>
public sealed record NotifyChoice(bool Started, bool Failed, bool StillFailing, bool Fixed, bool Passed)
{
    /// <summary>Nothing notifies.</summary>
    public static readonly NotifyChoice None = new(false, false, false, false, false);

    /// <summary>Every result notifies.</summary>
    public static readonly NotifyChoice Everything = new(true, true, true, true, true);

    /// <summary>Failed, still failing and fixed.</summary>
    public static readonly NotifyChoice FailuresOnly = new(false, true, true, true, false);

    /// <summary>The choice of the Notifications tab check boxes.</summary>
    public static NotifyChoice From(AppConfig config) => new(
        config.NotifyOnStart,
        config.NotifyOnFailure,
        config.NotifyOnFailure && config.NotifyStillFailing,
        config.NotifyOnFixed,
        config.NotifyOnSuccess);
}

/// <summary>
/// Matches workflow patterns and finds the rule for a run. The most specific pattern wins:
/// owner/repo/Workflow, then repo/Workflow, then owner/repo, then repo, then */Workflow.
/// Between equally specific patterns, a muted workflow wins, then the first rule in the list.
/// </summary>
public static class WorkflowRules
{
    /// <summary>Most rules kept.</summary>
    public const int Max = 100;

    /// <summary>
    /// How specific the pattern is for this run: 5 for owner/repo/Workflow, 4 for repo/Workflow, 3 for
    /// owner/repo, 2 for repo, 1 for */Workflow. Null when the pattern does not match the run.
    /// </summary>
    public static int? Specificity(string pattern, RunInfo run, string owner)
    {
        var p = (pattern ?? "").Trim().Trim('/').Trim();
        if (p.Length == 0)
        {
            return null;
        }

        var full = owner.Length > 0 ? $"{owner}/{run.Repo}" : null;
        bool Is(string text) => p.Equals(text, StringComparison.OrdinalIgnoreCase);
        if (full is not null && Is($"{full}/{run.Workflow}")) return 5;
        if (Is($"{run.Repo}/{run.Workflow}")) return 4;
        if (full is not null && Is(full)) return 3;
        if (Is(run.Repo)) return 2;
        if (Is($"*/{run.Workflow}")) return 1;
        return null;
    }

    /// <summary>
    /// The notify value for a run: the most specific matching rule or mute ("off"), or
    /// <see cref="WorkflowNotify.Default"/> when nothing matches.
    /// </summary>
    public static string For(RunInfo run, string owner, IEnumerable<WorkflowRule> rules, IEnumerable<string> mutedWorkflows)
    {
        var best = WorkflowNotify.Default;
        var bestScore = 0;
        foreach (var mute in mutedWorkflows)
        {
            if (Specificity(mute, run, owner) is { } score && score > bestScore)
            {
                (best, bestScore) = (WorkflowNotify.Off, score);
            }
        }

        foreach (var rule in rules)
        {
            // Strictly more specific only: a mute or an earlier rule of the same rank stays.
            if (Specificity(rule.Pattern, run, owner) is { } score && score > bestScore)
            {
                (best, bestScore) = (WorkflowNotify.Normalize(rule.Notify), score);
            }
        }

        return best;
    }

    /// <summary>Which results notify for a run, after the rules and mutes of <paramref name="config"/>.</summary>
    public static NotifyChoice Choice(RunInfo run, string owner, AppConfig config) =>
        For(run, owner, config.WorkflowRules, config.MutedWorkflows) switch
        {
            WorkflowNotify.All => NotifyChoice.Everything,
            WorkflowNotify.Failures => NotifyChoice.FailuresOnly,
            WorkflowNotify.Off => NotifyChoice.None,
            _ => NotifyChoice.From(config),
        };

    /// <summary>
    /// Trimmed patterns and known notify values; empty patterns dropped; one rule per pattern (the first,
    /// case does not matter); at most <see cref="Max"/>.
    /// </summary>
    public static List<WorkflowRule> Clean(IEnumerable<WorkflowRule?>? rules) => (rules ?? Array.Empty<WorkflowRule?>())
        .Where(r => r is not null)
        .Select(r => new WorkflowRule((r!.Pattern ?? "").Trim().Trim('/').Trim(), WorkflowNotify.Normalize(r.Notify)))
        .Where(r => r.Pattern.Length > 0)
        .DistinctBy(r => r.Pattern, StringComparer.OrdinalIgnoreCase)
        .Take(Max)
        .ToList();

    /// <summary>
    /// The rules with each muted workflow added as an "off" rule, for "Add muted workflows" in Settings.
    /// The new rules come first, so they still win over rules of the same rank, as the mutes did. A rule
    /// with the same pattern as a mute is replaced by the "off" rule, because the mute won over it.
    /// Notifications stay the same. The caller then clears the mute list.
    /// </summary>
    public static List<WorkflowRule> AddMutes(IEnumerable<WorkflowRule> rules, IEnumerable<string> mutedWorkflows)
    {
        var added = mutedWorkflows
            .Select(m => (m ?? "").Trim().Trim('/').Trim())
            .Where(p => p.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(p => new WorkflowRule(p, WorkflowNotify.Off))
            .ToList();
        var kept = rules
            .Where(r => !added.Any(a => a.Pattern.Equals((r.Pattern ?? "").Trim().Trim('/').Trim(), StringComparison.OrdinalIgnoreCase)))
            .Select(r => new WorkflowRule(r.Pattern, r.Notify));
        return added.Concat(kept).ToList();
    }

    /// <summary>"web/Deploy: all" for summaries.</summary>
    public static string Describe(WorkflowRule rule) => $"{rule.Pattern}: {WorkflowNotify.Normalize(rule.Notify)}";
}

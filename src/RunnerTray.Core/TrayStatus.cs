namespace RunnerTray;

/// <summary>What the tray icon shows, from good to bad: see <see cref="TrayStatus.Rank"/>.</summary>
public enum TrayState { Unknown, Idle, Busy, Failing, Error }

/// <summary>The tray icon's state and the words of its tooltip, for example "2 failing".</summary>
public sealed record TrayStatus(TrayState State, string Tip)
{
    /// <summary>An account the organization does not allow: it does not count for the icon.</summary>
    public bool Blocked { get; init; }

    /// <summary>The state of one account's last refresh. <paramref name="localBusy"/> adds busy runners on this PC.</summary>
    public static TrayStatus For(Snapshot? s, int localBusy = 0)
    {
        if (s is null)
        {
            return new(TrayState.Unknown, "loading…");
        }

        if (s.Blocked)
        {
            return new(TrayState.Unknown, "not used (set by your organization)") { Blocked = true };
        }

        switch (s.Failure)
        {
            case FailureKind.SignInRequired:
                return new(TrayState.Error, "sign in needed");
            case FailureKind.Offline:
                return new(TrayState.Unknown, "offline");
            case FailureKind.RateLimited:
                return new(TrayState.Error, "paused (rate limit)");
            case not FailureKind.None:
                return new(TrayState.Error, "GitHub problem");
        }

        var failing = RunLogic.Failing(s.Runs).Count;
        var running = s.Runs.Count(r => r.State == RunState.Running) + localBusy;
        return failing > 0 ? new(TrayState.Failing, $"{failing} failing")
            : running > 0 ? new(TrayState.Busy, $"{running} running")
            : new(TrayState.Idle, "all passing");
    }

    /// <summary>
    /// How bad a state is: Error, then Failing, then Busy, then Unknown (loading or offline), then Idle.
    /// A running build says more than "offline", and an unknown account must not look "all passing".
    /// </summary>
    public static int Rank(TrayState state) => state switch
    {
        TrayState.Error => 4,
        TrayState.Failing => 3,
        TrayState.Busy => 2,
        TrayState.Unknown => 1,
        _ => 0,
    };

    /// <summary>
    /// The worst state of several accounts. With one account its words as they are; with more, each account
    /// in words, worst first, for example "Work: 2 failing; Personal: all passing".
    /// </summary>
    public static TrayStatus Worst(IReadOnlyList<(string Name, TrayStatus Status)> accounts)
    {
        if (accounts.Count == 0)
        {
            return new(TrayState.Unknown, "no account");
        }

        if (accounts.Count == 1)
        {
            return accounts[0].Status;
        }

        // A blocked account is not a problem to fix: the icon shows the others; the tooltip names it last.
        var ordered = accounts.OrderBy(a => a.Status.Blocked).ThenByDescending(a => Rank(a.Status.State)).ToList();
        var state = ordered[0].Status.Blocked ? TrayState.Unknown : ordered[0].Status.State;
        return new(state, string.Join("; ", ordered.Select(a => $"{a.Name}: {a.Status.Tip}")));
    }
}

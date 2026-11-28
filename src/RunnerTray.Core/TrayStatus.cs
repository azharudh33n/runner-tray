namespace RunnerTray;

/// <summary>What the tray icon shows, from good to bad: see <see cref="TrayStatus.Rank"/>.</summary>
public enum TrayState { Unknown, Idle, Busy, Failing, Error }

/// <summary>The tray icon's state and the words of its tooltip, for example "2 failing".</summary>
public sealed record TrayStatus(TrayState State, string Tip)
{
    /// <summary>The state of one account's last refresh. <paramref name="localBusy"/> adds busy runners on this PC.</summary>
    public static TrayStatus For(Snapshot? s, int localBusy = 0)
    {
        if (s is null)
        {
            return new(TrayState.Unknown, "loading…");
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

        var ordered = accounts.OrderByDescending(a => Rank(a.Status.State)).ToList();
        return new(ordered[0].Status.State, string.Join("; ", ordered.Select(a => $"{a.Name}: {a.Status.Tip}")));
    }
}

namespace RunnerTray;

/// <summary>
/// Keeps a repeated background read in order: a timer tick is skipped while a read is still running, and the result
/// of a read that finishes after a newer read's result was used is thrown away. Not thread-safe: use it on one thread.
/// </summary>
public sealed class RefreshGate
{
    private long _started;
    private long _applied;
    private int _running;

    /// <summary>True while a read runs. A timer tick then does nothing.</summary>
    public bool Busy => _running > 0;

    /// <summary>A read starts. Returns its number, for <see cref="Finish"/>.</summary>
    public long Start()
    {
        _running++;
        return ++_started;
    }

    /// <summary>The read <paramref name="ticket"/> finished (or failed). True when its result is the newest one: use it.</summary>
    public bool Finish(long ticket)
    {
        _running = Math.Max(0, _running - 1);
        if (ticket <= _applied)
        {
            return false;
        }

        _applied = ticket;
        return true;
    }
}

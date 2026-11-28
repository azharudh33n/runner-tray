namespace RunnerTray;

/// <summary>
/// Passes clicks on notifications to one handler. Clicks that come before the handler is set (Windows can
/// start RunnerTray for a click and deliver it before the app is ready) are kept and given to the handler
/// when it is set, in order. Thread-safe: Windows delivers clicks on a background thread.
/// </summary>
public sealed class ClickInbox<T>
{
    /// <summary>Most clicks kept while there is no handler. Older ones are dropped.</summary>
    public const int MaxWaiting = 10;

    private readonly object _lock = new();
    private readonly Queue<T> _waiting = new();
    private Action<T>? _handler;

    /// <summary>Number of clicks waiting for a handler.</summary>
    public int Waiting
    {
        get
        {
            lock (_lock) return _waiting.Count;
        }
    }

    /// <summary>A click: given to the handler now, or kept until <see cref="SetHandler"/>.</summary>
    public void Post(T item)
    {
        Action<T>? handler;
        lock (_lock)
        {
            handler = _handler;
            if (handler is null)
            {
                if (_waiting.Count == MaxWaiting) _waiting.Dequeue();
                _waiting.Enqueue(item);
                return;
            }
        }

        handler(item);
    }

    /// <summary>Sets the handler and gives it the clicks that came before, oldest first.</summary>
    public void SetHandler(Action<T> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        T[] waiting;
        lock (_lock)
        {
            _handler = handler;
            waiting = _waiting.ToArray();
            _waiting.Clear();
        }

        foreach (var item in waiting) handler(item);
    }
}

using System.Net;
using System.Net.Sockets;
using System.Text;

namespace RunnerTray;

/// <summary>
/// Serves the status as a CCTray feed (cctray.xml) and as JSON (status.json) on 127.0.0.1 only.
/// A TcpListener on the loopback address: other PCs cannot connect, and Windows needs no URL reservation
/// or administrator rights. Each connection gets one short answer and is closed. The rules for a request
/// are in <see cref="FeedRoutes"/>. Never used in demo mode or UI tests.
/// </summary>
internal sealed class FeedServer : IDisposable
{
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(5);
    private const int MaxConnections = 8;

    private readonly object _gate = new(); // _listener, _stop and Port change on the UI thread and when the listener fails
    private int _open; // connections being answered
    private TcpListener? _listener;
    private CancellationTokenSource? _stop;
    private volatile Feed _feed = new("", "");
    private volatile string? _problem;

    private sealed record Feed(string Xml, string Json);

    /// <summary>The port it listens on, or 0 when stopped.</summary>
    public int Port { get; private set; }

    public bool Running
    {
        get
        {
            lock (_gate) return _listener is not null;
        }
    }

    /// <summary>Why the feed stopped by itself, in words for Diagnostics. Null while it runs or after a normal stop.</summary>
    public string? Problem => _problem;

    /// <summary>The feed for the next requests. Called on the UI thread after each refresh.</summary>
    public void Publish(Snapshot snapshot)
    {
        var projects = CcTrayWriter.Projects(snapshot);
        _feed = new Feed(CcTrayWriter.Xml(projects), CcTrayWriter.Json(snapshot, projects));
    }

    /// <summary>
    /// Starts listening on 127.0.0.1:<paramref name="port"/> (0: a free port, for the self-test).
    /// Null when it listens, else why not, in words for the user.
    /// </summary>
    public string? Start(int port)
    {
        Stop();
        try
        {
            var listener = new TcpListener(IPAddress.Loopback, port);
            listener.Server.ExclusiveAddressUse = true; // another app cannot take the same port while it is ours
            listener.Start();
            CancellationToken token;
            lock (_gate)
            {
                _listener = listener;
                Port = ((IPEndPoint)listener.LocalEndpoint).Port;
                _stop = new CancellationTokenSource();
                token = _stop.Token;
                _problem = null;
            }

            _ = Task.Run(() => AcceptAsync(listener, Port, token), CancellationToken.None); // off the UI thread: requests never wait for it
            Log.Info($"CCTray feed listening on {FeedRoutes.Url(Port)}.");
            return null;
        }
        catch (SocketException ex)
        {
            Log.Warn($"CCTray feed could not listen on port {port}: {ex.SocketErrorCode}.");
            Stop();
            return ex.SocketErrorCode == SocketError.AddressAlreadyInUse
                ? $"Port {port} is used by another app. Choose another port in Settings, General."
                : $"Port {port} cannot be used ({ex.SocketErrorCode}). Choose another port in Settings, General.";
        }
    }

    public void Stop()
    {
        _problem = null;
        StopListener(null);
    }

    /// <summary>Stops <paramref name="only"/> (null: whichever listens now). False when that one already stopped.</summary>
    private bool StopListener(TcpListener? only)
    {
        lock (_gate)
        {
            if (_listener is null || (only is not null && !ReferenceEquals(_listener, only)))
            {
                return false;
            }

            _stop?.Cancel();
            _listener.Stop();
            _listener = null;
            _stop?.Dispose();
            _stop = null;
            Port = 0;
        }

        Log.Info("CCTray feed stopped.");
        return true;
    }

    private async Task AcceptAsync(TcpListener listener, int port, CancellationToken ct)
    {
        Exception? failure;
        try
        {
            failure = await FeedAcceptLoop.RunAsync(token => listener.AcceptTcpClientAsync(token), client => Serve(client, listener, ct), ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            failure = ex; // never let the loop end unseen
        }

        if (failure is null)
        {
            return; // stopped on purpose
        }

        // The listener does not work any more: stop it, so Running and Diagnostics tell the truth.
        if (StopListener(listener))
        {
            _problem = $"Stopped after an error on port {port}: {failure.Message}";
            Log.Error("CCTray feed stopped after an error", failure);
        }
    }

    private void Serve(TcpClient client, TcpListener listener, CancellationToken ct)
    {
        if (Interlocked.Increment(ref _open) > MaxConnections)
        {
            Interlocked.Decrement(ref _open);
            client.Dispose(); // too many at once: a feed reader tries again at its next poll
            return;
        }

        _ = Task.Run(() => ServeAsync(client, listener, ct), CancellationToken.None);
    }

    private async Task ServeAsync(TcpClient client, TcpListener listener, CancellationToken ct)
    {
        try
        {
            using (client)
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                timeout.CancelAfter(ReadTimeout);
                var stream = client.GetStream();
                var head = await ReadHeadAsync(stream, timeout.Token).ConfigureAwait(false);
                var port = ((IPEndPoint)listener.LocalEndpoint).Port;
                var feed = _feed;
                var response = FeedRoutes.Handle(head is null ? null : FeedRoutes.Parse(head), port, () => feed.Xml, () => feed.Json);
                await stream.WriteAsync(FeedRoutes.Encode(response), timeout.Token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
            // A reader that is slow or hangs up early gets nothing; the feed keeps running.
        }
        catch (Exception ex)
        {
            // Never let one request stop the app.
            Log.Error("CCTray feed request failed", ex);
        }
        finally
        {
            Interlocked.Decrement(ref _open);
        }
    }

    /// <summary>The request line and headers, up to the blank line. Null when they are too long or the reader stops early.</summary>
    private static async Task<string?> ReadHeadAsync(NetworkStream stream, CancellationToken ct)
    {
        var buffer = new byte[FeedRoutes.MaxHeadBytes];
        var length = 0;
        while (length < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(length), ct).ConfigureAwait(false);
            if (read == 0)
            {
                return null;
            }

            length += read;
            var text = Encoding.ASCII.GetString(buffer, 0, length);
            var end = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            if (end < 0) end = text.IndexOf("\n\n", StringComparison.Ordinal);
            if (end >= 0)
            {
                return text[..end];
            }
        }

        return null;
    }

    public void Dispose() => Stop();
}

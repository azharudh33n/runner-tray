using System.Net.Sockets;

namespace RunnerTray;

/// <summary>
/// The accept loop of the local feed, without the network, so it can be tested. A problem with one
/// connection (a reader that hangs up before it is accepted) does not stop the loop. Only a problem of the
/// listener itself, or too many problems in a row, ends it.
/// </summary>
public static class FeedAcceptLoop
{
    /// <summary>Connection problems in a row after which the listener counts as broken.</summary>
    public const int MaxProblemsInRow = 50;

    /// <summary>
    /// Accepts connections until <paramref name="ct"/> is cancelled or the listener fails. Returns null when
    /// it was stopped, else the problem that ended it.
    /// </summary>
    /// <param name="accept">Waits for the next connection.</param>
    /// <param name="serve">Answers a connection. It must not wait for the answer to finish.</param>
    public static async Task<Exception?> RunAsync<T>(Func<CancellationToken, ValueTask<T>> accept, Action<T> serve, CancellationToken ct)
    {
        var problemsInRow = 0;
        while (!ct.IsCancellationRequested)
        {
            T connection;
            try
            {
                connection = await accept(ct).ConfigureAwait(false);
            }
            catch (Exception) when (ct.IsCancellationRequested)
            {
                return null; // stopped
            }
            catch (Exception ex) when (IsConnectionProblem(ex) && ++problemsInRow < MaxProblemsInRow)
            {
                continue;
            }
            catch (Exception ex) when (ex is SocketException or IOException or ObjectDisposedException or InvalidOperationException or OperationCanceledException)
            {
                return ex; // the listener is broken, or the same problem repeats
            }

            problemsInRow = 0;
            serve(connection);
        }

        return null;
    }

    /// <summary>True for a problem of one connection, after which the listener still works.</summary>
    public static bool IsConnectionProblem(Exception ex) => ex switch
    {
        SocketException s => s.SocketErrorCode is SocketError.ConnectionReset or SocketError.ConnectionAborted
            or SocketError.TimedOut or SocketError.NetworkReset or SocketError.Interrupted or SocketError.NoBufferSpaceAvailable
            or SocketError.TooManyOpenSockets,
        IOException => true,
        _ => false,
    };
}

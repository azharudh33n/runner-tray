using System.Net.Sockets;
using Xunit;

namespace RunnerTray.Tests;

/// <summary>The feed's accept loop with a fake listener: one bad connection never stops the feed unseen.</summary>
public class FeedAcceptLoopTests
{
    /// <summary>
    /// A fake listener that gives these results in turn (a number is a connection, an exception is thrown),
    /// then cancels the loop.
    /// </summary>
    private static Func<CancellationToken, ValueTask<int>> Listener(CancellationTokenSource stop, params object[] results)
    {
        var queue = new Queue<object>(results);
        return ct =>
        {
            if (queue.Count == 0)
            {
                stop.Cancel();
                throw new OperationCanceledException(ct);
            }

            return queue.Dequeue() switch
            {
                Exception ex => throw ex,
                int connection => ValueTask.FromResult(connection),
                _ => throw new InvalidOperationException("Bad test data."),
            };
        };
    }

    [Fact]
    public async Task A_client_that_resets_before_it_is_accepted_does_not_stop_the_loop()
    {
        using var stop = new CancellationTokenSource();
        var served = new List<int>();
        var accept = Listener(stop, 1, new SocketException((int)SocketError.ConnectionReset), new IOException("gone"), 2);

        var failure = await FeedAcceptLoop.RunAsync(accept, served.Add, stop.Token);

        Assert.Null(failure);
        Assert.Equal(new[] { 1, 2 }, served);
    }

    [Fact]
    public async Task A_broken_listener_ends_the_loop_and_says_why()
    {
        using var stop = new CancellationTokenSource();
        var served = new List<int>();
        var broken = new SocketException((int)SocketError.NotSocket);
        var accept = Listener(stop, 1, broken, 2);

        var failure = await FeedAcceptLoop.RunAsync(accept, served.Add, stop.Token);

        Assert.Same(broken, failure);
        Assert.Equal(new[] { 1 }, served);
    }

    [Fact]
    public async Task A_listener_that_was_closed_without_a_stop_is_a_failure()
    {
        using var stop = new CancellationTokenSource();
        var failure = await FeedAcceptLoop.RunAsync(Listener(stop, new ObjectDisposedException("Socket")), _ => { }, stop.Token);

        Assert.IsType<ObjectDisposedException>(failure);
    }

    [Fact]
    public async Task The_same_connection_problem_again_and_again_ends_the_loop()
    {
        using var stop = new CancellationTokenSource();
        var resets = Enumerable.Range(0, FeedAcceptLoop.MaxProblemsInRow).Select(_ => (object)new SocketException((int)SocketError.ConnectionReset)).ToArray();

        var failure = await FeedAcceptLoop.RunAsync(Listener(stop, resets), _ => { }, stop.Token);

        Assert.IsType<SocketException>(failure);
    }

    [Fact]
    public async Task A_good_connection_starts_the_count_of_problems_again()
    {
        using var stop = new CancellationTokenSource();
        var served = new List<int>();
        var results = new List<object>();
        for (var round = 0; round < 3; round++)
        {
            results.AddRange(Enumerable.Range(0, FeedAcceptLoop.MaxProblemsInRow - 1).Select(_ => (object)new IOException("reset")));
            results.Add(round);
        }

        var failure = await FeedAcceptLoop.RunAsync(Listener(stop, results.ToArray()), served.Add, stop.Token);

        Assert.Null(failure);
        Assert.Equal(new[] { 0, 1, 2 }, served);
    }

    [Fact]
    public async Task A_stop_while_waiting_is_not_a_failure()
    {
        using var stop = new CancellationTokenSource();
        var failure = await FeedAcceptLoop.RunAsync(Listener(stop), _ => { }, stop.Token);

        Assert.Null(failure);
    }
}

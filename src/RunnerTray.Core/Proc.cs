using System.ComponentModel;
using System.Diagnostics;

namespace RunnerTray;

/// <summary>Runs command-line tools without showing a console window.</summary>
public static class Proc
{
    public static async Task<(int ExitCode, string Output)> RunAsync(
        string file, IEnumerable<string> args, int timeoutMs, CancellationToken ct, bool includeStdErr = true)
    {
        var psi = new ProcessStartInfo(file)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        Process? p;
        try
        {
            p = Process.Start(psi);
        }
        catch (Win32Exception)
        {
            return (-1, ""); // tool not installed
        }

        if (p is null)
        {
            return (-1, "");
        }

        using (p)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeoutMs);
            var stdout = p.StandardOutput.ReadToEndAsync(cts.Token);
            var stderr = p.StandardError.ReadToEndAsync(cts.Token);
            try
            {
                await p.WaitForExitAsync(cts.Token);
                var output = await stdout;
                var errors = await stderr;
                return (p.ExitCode, includeStdErr ? output + errors : output);
            }
            catch (OperationCanceledException)
            {
                try
                {
                    p.Kill(true);
                }
                catch (InvalidOperationException)
                {
                    // Already exited.
                }

                return (-1, "");
            }
        }
    }

    /// <summary>Web sites RunnerTray links to besides GitHub servers: the GitHub status page.</summary>
    private static readonly string[] OtherPages = { "www.githubstatus.com" };

    /// <summary>The GitHub Enterprise Servers of the accounts now (set by the tray app). Their pages may be opened too.</summary>
    public static Func<IEnumerable<string>> PageHosts { get; set; } = Array.Empty<string>;

    /// <summary>
    /// True for a page RunnerTray may open: https on github.com, on one of <paramref name="hosts"/> (the
    /// configured GitHub Enterprise Servers) or on the GitHub status page. Never a file, a network share,
    /// another program's link (search-ms:) or another site, even when a server sends one.
    /// </summary>
    public static bool IsAllowedPage(string? url, IEnumerable<string>? hosts) =>
        GitHubHosts.IsPage(url, (hosts ?? Array.Empty<string>()).Concat(OtherPages));

    /// <summary>
    /// Opens a web page in the browser, only when <see cref="IsAllowedPage"/> allows it with <see cref="PageHosts"/>.
    /// Links from GitHub's answers (runs, pull requests, sign-in pages) go through here. Anything else is refused and logged.
    /// </summary>
    public static void OpenPage(string? url)
    {
        if (!IsAllowedPage(url, PageHosts()))
        {
            Log.Warn($"Did not open a link that is not a GitHub page: {url}");
            return;
        }

        Start(url!);
    }

    /// <summary>Opens a folder or file of RunnerTray on this PC (the log folder, the settings file). Never a share or a link.</summary>
    public static void OpenLocal(string path)
    {
        if (!IsLocalPath(path))
        {
            Log.Warn($"Did not open a path that is not on this PC: {path}");
            return;
        }

        Start(path);
    }

    /// <summary>True for a full path on a drive of this PC, for example C:\Users\me\x. Not a share, not a link.</summary>
    public static bool IsLocalPath(string? path) =>
        path is { Length: >= 3 } && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/'
        && !path.Contains("..", StringComparison.Ordinal);

    private static void Start(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();
        }
        catch (Win32Exception ex)
        {
            Log.Warn($"Could not open {target}: {ex.Message}");
        }
    }
}

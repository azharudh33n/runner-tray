using System.Runtime.CompilerServices;
using Xunit;

namespace RunnerTray.Tests;

/// <summary>
/// Tests never write to the user's real RunnerTray data. The log goes to a temporary folder, set before any test
/// runs. Other tests pass their own paths: settings files, cache folders and last data in temporary folders, and
/// registry keys under HKCU\Software\RunnerTray-Tests (never the real Run key), deleted after each test.
/// </summary>
internal static class TestIsolation
{
    /// <summary>The temporary log folder of this test run.</summary>
    public static readonly string LogDir = Path.Combine(Path.GetTempPath(), "runnertray-tests-logs-" + Guid.NewGuid().ToString("N"));

#pragma warning disable CA2255 // A module initializer in a test assembly moves the log before any test runs.
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void UseTemporaryLog()
    {
        Log.Dir = LogDir;
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try
            {
                if (Directory.Exists(LogDir)) Directory.Delete(LogDir, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A file still open: the temporary folder is cleaned by Windows later.
            }
        };
    }

    /// <summary>True on CI (GitHub Actions sets CI) or when RUNNERTRAY_SYSTEM_TESTS=1.</summary>
    public static bool SystemTestsAllowed => IsSet("CI") || IsSet("RUNNERTRAY_SYSTEM_TESTS");

    private static bool IsSet(string name) =>
        Environment.GetEnvironmentVariable(name) is { Length: > 0 } value
        && !value.Equals("0", StringComparison.Ordinal)
        && !value.Equals("false", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// A test that uses a real Windows store of the user, for example Credential Manager. It runs on CI only, or when
/// RUNNERTRAY_SYSTEM_TESTS=1, so a plain `dotnet test` on a developer's PC never adds entries to the user's own store.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class SystemFactAttribute : FactAttribute
{
    public SystemFactAttribute()
    {
        if (!TestIsolation.SystemTestsAllowed)
        {
            Skip = "Uses the user's real Windows store: runs on CI only. Set RUNNERTRAY_SYSTEM_TESTS=1 to run it on this PC.";
        }
    }
}

public class TestIsolationTests
{
    private static string RealDataFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), DataFolder.Name);

    [Fact]
    public void Tests_never_log_to_the_real_log_folder()
    {
        Assert.Equal(TestIsolation.LogDir, Log.Dir);
        Assert.False(
            Path.GetFullPath(Log.Dir).StartsWith(Path.GetFullPath(RealDataFolder), StringComparison.OrdinalIgnoreCase),
            $"Tests log to {Log.Dir}, the user's real log folder.");
        Assert.StartsWith(Path.GetFullPath(Path.GetTempPath()), Path.GetFullPath(Log.Dir), StringComparison.OrdinalIgnoreCase);
    }
}

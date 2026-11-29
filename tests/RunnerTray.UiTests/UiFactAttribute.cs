using Xunit;

namespace RunnerTray.UiTests;

/// <summary>
/// UI tests open real RunnerTray windows, move the focus and type keys. They run only where that is wanted:
/// on CI (the CI variable is set by GitHub Actions) or when RUNNERTRAY_UI_TESTS=1. On a developer's PC, a
/// plain `dotnet test` skips them, so nobody's desktop is taken over by accident.
/// </summary>
internal static class UiTestGate
{
    public static string? SkipReason =>
        IsSet("CI") || IsSet("RUNNERTRAY_UI_TESTS")
            ? null
            : "UI tests run on CI only. Set RUNNERTRAY_UI_TESTS=1 to run them on this PC; they take over the desktop.";

    private static bool IsSet(string name) =>
        Environment.GetEnvironmentVariable(name) is { Length: > 0 } value
        && !value.Equals("0", StringComparison.Ordinal)
        && !value.Equals("false", StringComparison.OrdinalIgnoreCase);
}

/// <summary>A UI test: skipped unless <see cref="UiTestGate"/> allows UI tests.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class UiFactAttribute : FactAttribute
{
    public UiFactAttribute()
    {
        Skip = UiTestGate.SkipReason;
    }
}

/// <summary>A UI test with data: skipped unless <see cref="UiTestGate"/> allows UI tests.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class UiTheoryAttribute : TheoryAttribute
{
    public UiTheoryAttribute()
    {
        Skip = UiTestGate.SkipReason;
    }
}

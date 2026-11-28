using System.Globalization;
using System.Runtime.CompilerServices;

namespace RunnerTray.Tests;

/// <summary>
/// Tests check the English text, so they run in English on every PC, whatever the Windows display language.
/// Tests of other languages set CultureInfo.CurrentUICulture for their own thread only.
/// </summary>
internal static class TestCulture
{
#pragma warning disable CA2255 // A module initializer in a test assembly sets the culture before any test runs.
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void UseEnglish()
    {
        var english = CultureInfo.GetCultureInfo("en-US");
        CultureInfo.DefaultThreadCurrentUICulture = english;
        CultureInfo.CurrentUICulture = english;
    }
}

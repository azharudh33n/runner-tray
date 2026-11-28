using System.Reflection;
using Velopack;

namespace RunnerTray;

/// <summary>
/// Command line:
///   (none)                      normal start
///   --demo                      made-up data, no GitHub account needed
///   --screenshot DIR [--live]   render README images and exit
///   --selftest                  create every window once and exit (exit code 0 = ok)
///   --test-ui [settings|signin|welcome|team-screen] for UI tests: open a window at start and keep the panel open
///   --team-screen               open the team screen at start (full screen on the display chosen in Settings)
///   --lang LANGUAGE             user interface language for this start: en, de, es, fr, ja, system, or qps-ploc
///                               (pseudo-localization). --test-ui, --screenshot and --selftest use English without it.
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // Velopack handles install, update and uninstall hooks first, then returns.
        // A first install turns Start with Windows on; updates keep the user's choice.
        var firstRun = false;
        VelopackApp.Build()
            .OnFirstRun(_ => firstRun = true)
            .OnAfterInstallFastCallback(_ => Uninstall.EnableStartupAfterInstall())
            .OnBeforeUninstallFastCallback(_ => Uninstall.CleanUp(keepSettings: true))
            .Run();

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Problems.Report(Strings.ProblemUnexpected, e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("Unhandled exception", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error("Unobserved task exception", e.Exception);
            e.SetObserved();
        };

        ApplicationConfiguration.Initialize();
        Lang.Apply(StartLanguage(args), typeof(Strings));

        var shot = Array.IndexOf(args, "--screenshot");
        if (shot >= 0)
        {
            var folder = shot + 1 < args.Length && !args[shot + 1].StartsWith("--", StringComparison.Ordinal) ? args[shot + 1] : ".";
            Screenshots.RenderAll(folder, live: args.Contains("--live"));
            return 0;
        }

        if (args.Contains("--selftest"))
        {
            return SelfTest.Run();
        }

        var testUi = Array.IndexOf(args, "--test-ui");
        var options = new StartOptions(
            Demo: args.Contains("--demo") || testUi >= 0,
            TestUi: testUi >= 0 ? (testUi + 1 < args.Length && !args[testUi + 1].StartsWith("--", StringComparison.Ordinal) ? args[testUi + 1] : "panel") : null)
        {
            FirstRun = firstRun,
            TeamScreen = args.Contains("--team-screen"),
        };

        using var mutex = new Mutex(true, SingleInstance.MutexName, out var firstInstance);
        if (!firstInstance && options.TestUi is null)
        {
            // The running copy opens its panel. A toast click reaches the running copy through Windows itself.
            if (options.TeamScreen) SingleInstance.SignalFirst(SingleInstance.TeamScreenEventName);
            else if (!Toasts.StartedByClick(args)) SingleInstance.SignalFirst();
            return 0;
        }

        Log.Info($"RunnerTray {AppVersion.Text} starting (demo: {options.Demo}).");
        Application.Run(new TrayApp(options));
        Log.Info("RunnerTray stopped.");
        return 0;
    }

    /// <summary>
    /// The user interface language: --lang, else English for tests and README images, else the Language setting
    /// (demo mode does not read the settings file and follows Windows).
    /// </summary>
    private static string StartLanguage(string[] args)
    {
        var lang = Array.IndexOf(args, "--lang");
        if (lang >= 0 && lang + 1 < args.Length)
        {
            return args[lang + 1];
        }

        if (args.Contains("--test-ui") || args.Contains("--screenshot") || args.Contains("--selftest"))
        {
            return "en";
        }

        return args.Contains("--demo") ? Lang.System : AppConfig.ReadLanguage();
    }
}

internal sealed record StartOptions(bool Demo, string? TestUi)
{
    /// <summary>True on the first start right after Setup.exe installed RunnerTray.</summary>
    public bool FirstRun { get; init; }

    /// <summary>True with --team-screen: open the team screen at start, for a PC that drives a team monitor.</summary>
    public bool TeamScreen { get; init; }
}

internal static class AppVersion
{
    /// <summary>The release version, for example 1.1.0 or 1.2.0-beta.1 (without build metadata).</summary>
    public static string Text =>
        ReleaseVersion.Clean(typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion)
        ?? typeof(Program).Assembly.GetName().Version?.ToString(3)
        ?? "0.0.0";
}

/// <summary>Reports unexpected errors: logged, and shown once as a notification without crashing.</summary>
internal static class Problems
{
    public static event EventHandler<string>? Raised;

    public static void Report(string what, Exception ex)
    {
        Log.Error(what, ex);
        Raised?.Invoke(null, Lang.Format(Strings.ProblemDetailsInLog, what));
    }
}

/// <summary>Starting RunnerTray again opens the panel of the running copy, or its team screen with --team-screen.</summary>
internal static class SingleInstance
{
    public const string MutexName = "RunnerTray.SingleInstance";
    private const string EventName = "RunnerTray.ShowPanel";

    /// <summary>The signal that opens the team screen of the running copy.</summary>
    public const string TeamScreenEventName = "RunnerTray.ShowTeamScreen";

    public static void SignalFirst(string eventName = EventName)
    {
        try
        {
            using var signal = EventWaitHandle.OpenExisting(eventName);
            signal.Set();
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            // The first copy is still starting; nothing to do.
        }
    }

    /// <summary>Calls <paramref name="onSignal"/> on the thread pool each time another copy starts.</summary>
    public static IDisposable Listen(Action onSignal, string eventName = EventName)
    {
        var signal = new EventWaitHandle(false, EventResetMode.AutoReset, eventName);
        var registration = ThreadPool.RegisterWaitForSingleObject(signal, (_, _) => onSignal(), null, Timeout.Infinite, executeOnlyOnce: false);
        return new Listener(signal, registration);
    }

    private sealed class Listener(EventWaitHandle signal, RegisteredWaitHandle registration) : IDisposable
    {
        public void Dispose()
        {
            registration.Unregister(null);
            signal.Dispose();
        }
    }
}

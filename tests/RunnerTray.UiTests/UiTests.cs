using System.Diagnostics;
using Axe.Windows.Automation;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using FlaUI.UIA3;
using Xunit;
using Xunit.Abstractions;

namespace RunnerTray.UiTests;

/// <summary>
/// Starts RunnerTray.exe with --test-ui (demo data, window opened at start) and checks it like a user
/// with a keyboard and a screen reader would, plus an Axe.Windows accessibility scan.
/// </summary>
public sealed class UiTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly UIA3Automation _automation = new();
    private Process? _process;

    public UiTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private static string ExePath()
    {
        var fromEnv = Environment.GetEnvironmentVariable("RUNNERTRAY_EXE");
        if (!string.IsNullOrEmpty(fromEnv)) return fromEnv;
        var dir = AppContext.BaseDirectory;
        var config = dir.Contains($"{Path.DirectorySeparatorChar}Debug{Path.DirectorySeparatorChar}", StringComparison.Ordinal) ? "Debug" : "Release";
        var root = Path.GetFullPath(Path.Combine(dir, "..", "..", "..", "..", ".."));
        return Path.Combine(root, "src", "RunnerTray", "bin", config, "net8.0-windows10.0.17763.0", "RunnerTray.exe");
    }

    /// <summary>The window to test. A window that closes while it is checked (a tooltip, a shadow) is skipped.</summary>
    private static bool IsTarget(Window w, string titleContains)
    {
        try
        {
            return w.Name.Contains(titleContains, StringComparison.Ordinal) && w.IsOffscreen == false
                && w.ClassName != "SysShadow" // the shadow of the tray menu is a window of its own
                && (titleContains.Length > 0 || w.ControlType == ControlType.Menu); // the menu has no title; its submenus are panes
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            return false;
        }
    }

    private Window Start(string window, string titleContains, string? policyJson = null, string? layoutReport = null)
    {
        var start = new ProcessStartInfo(ExePath(), $"--test-ui {window}") { UseShellExecute = false };
        if (policyJson is not null) start.Environment["RUNNERTRAY_TEST_POLICY"] = policyJson; // demo mode never reads the real registry
        if (layoutReport is not null) start.Environment["RUNNERTRAY_LAYOUT_REPORT"] = layoutReport; // the app reports text that does not fit
        _process = Process.Start(start)!;
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < deadline)
        {
            var desktop = _automation.GetDesktop();
            var found = desktop.FindAllChildren(cf => cf.ByProcessId(_process.Id))
                .Select(e => e.AsWindow())
                .FirstOrDefault(w => IsTarget(w, titleContains));
            if (found is not null)
            {
                Thread.Sleep(800); // let the first layout finish
                return found;
            }

            Thread.Sleep(250);
        }

        throw new TimeoutException($"Window '{titleContains}' did not appear.");
    }

    [UiFact]
    public void Panel_rows_have_names_with_status_in_words()
    {
        var panel = Start("panel", "RunnerTray");

        var rows = panel.FindAllDescendants(cf => cf.ByControlType(ControlType.Hyperlink).Or(cf.ByControlType(ControlType.Text)).Or(cf.ByControlType(ControlType.Button)));
        var names = rows.Select(r => r.Name).Where(n => n.Contains(". ", StringComparison.Ordinal)).ToList();
        foreach (var n in names) _output.WriteLine(n);

        Assert.True(names.Count >= 10, $"Expected at least 10 rows, found {names.Count}.");
        Assert.Contains(names, n => n.StartsWith("Running", StringComparison.Ordinal));
        Assert.Contains(names, n => n.StartsWith("Failed. atlas-mobile", StringComparison.Ordinal));
        Assert.Contains(names, n => n.StartsWith("Passed", StringComparison.Ordinal));
        Assert.Contains(names, n => n.StartsWith("Queued", StringComparison.Ordinal) && n.EndsWith(" min", StringComparison.Ordinal) && n.Contains("waiting ", StringComparison.Ordinal));
        Assert.All(names, n => Assert.False(string.IsNullOrWhiteSpace(n)));
        Assert.NotNull(panel.FindFirstDescendant(cf => cf.ByName("Refresh now").And(cf.ByControlType(ControlType.Button))));
    }

    [UiFact]
    public void Keyboard_moves_focus_through_runs()
    {
        var panel = Start("panel", "RunnerTray");
        panel.Focus();
        Thread.Sleep(300);

        var first = _automation.FocusedElement();
        Keyboard.Press(VirtualKeyShort.DOWN);
        Thread.Sleep(300);
        var second = _automation.FocusedElement();

        _output.WriteLine($"{first.Name} -> {second.Name}");
        Assert.False(string.IsNullOrEmpty(second.Name));
        Assert.NotEqual(first.Name, second.Name);
    }

    [UiFact]
    public void Failed_run_says_since_which_run_it_fails_and_expands_to_its_jobs()
    {
        var panel = Start("panel", "RunnerTray");

        var summary = panel.FindAllDescendants(cf => cf.ByControlType(ControlType.Text)).Select(e => e.Name)
            .FirstOrDefault(n => n.StartsWith("Summary:", StringComparison.Ordinal));
        _output.WriteLine(summary);
        Assert.Contains("1 failing since a run by m-santos", summary, StringComparison.Ordinal);

        var row = panel.FindAllDescendants(cf => cf.ByControlType(ControlType.Button))
            .First(e => e.Name.StartsWith("Failed. atlas-mobile", StringComparison.Ordinal));
        Assert.Contains("Failing since a run by m-santos", row.Patterns.LegacyIAccessible.Pattern.Description.Value, StringComparison.Ordinal);
        Assert.Contains("Ctrl+Enter to open the run on GitHub", row.HelpText, StringComparison.Ordinal);

        // Expand with Enter. When another window holds the focus (UI tests run side by side),
        // use the default action instead, as a screen reader would.
        panel.Focus();
        row.Focus();
        Thread.Sleep(300);
        if (_automation.FocusedElement().Name == row.Name)
        {
            Keyboard.Press(VirtualKeyShort.RETURN);
        }
        else
        {
            _output.WriteLine("Focus taken by another window; using the default action.");
            row.Patterns.LegacyIAccessible.Pattern.DoDefaultAction();
        }

        var deadline = DateTime.UtcNow.AddSeconds(10);
        AutomationElement? logs = null;
        while (logs is null && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(250);
            logs = panel.FindFirstDescendant(cf => cf.ByName("Open logs for Unit tests").And(cf.ByControlType(ControlType.Hyperlink)));
        }

        Assert.NotNull(logs);
        Assert.NotNull(panel.FindFirstDescendant(cf => cf.ByName("Failed step: Run Gradle unit tests")));

        var scanner = ScannerFactory.CreateScanner(Config.Builder.ForProcessId(_process!.Id).Build());
        var errors = scanner.Scan(null).WindowScanOutputs.SelectMany(w => w.Errors).ToList();
        foreach (var e in errors) _output.WriteLine($"{e.Rule.ID}: {e.Element.Properties?.GetValueOrDefault("Name")}");
        Assert.Empty(errors);
    }

    private static readonly string[] SettingsTabs = { "Accounts", "Runners", "Notifications", "General" };

    /// <summary>Selects a Settings tab; only the controls of the selected tab are on screen.</summary>
    private static void SelectTab(Window settings, string name)
    {
        var tab = settings.FindFirstDescendant(cf => cf.ByName(name).And(cf.ByControlType(ControlType.TabItem)));
        Assert.NotNull(tab);
        tab.AsTabItem().Select();
        Thread.Sleep(300);
    }

    private static AutomationElement? Find(Window settings, string name, ControlType type) =>
        settings.FindFirstDescendant(cf => cf.ByName(name).And(cf.ByControlType(type)));

    [UiFact]
    public void Settings_offers_hide_passing_runs_and_a_shortcut()
    {
        var settings = Start("settings", "Settings - RunnerTray");

        SelectTab(settings, "Accounts");
        Assert.NotNull(Find(settings, "Hide passing runs", ControlType.CheckBox));
        SelectTab(settings, "General");
        Assert.NotNull(Find(settings, "Shortcut key", ControlType.ComboBox));
    }

    /// <summary>Settings, Accounts: selects the first account and opens its edit dialog.</summary>
    private static Window EditFirstAccount(Window settings)
    {
        SelectTab(settings, "Accounts");
        var list = Find(settings, "Accounts", ControlType.List)!.AsListBox();
        list.Select(0);
        Find(settings, "Edit…", ControlType.Button)!.AsButton().Invoke(); // the dialog opens after the click returns
        Window? dialog = null;
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (dialog is null && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(250);
            dialog = settings.ModalWindows.FirstOrDefault(w => w.Name == "Edit account - RunnerTray");
        }

        Assert.NotNull(dialog);
        return dialog;
    }

    [UiFact]
    public void Settings_offers_branch_my_runs_and_pinned_filters()
    {
        var settings = Start("settings", "Settings - RunnerTray");

        var account = EditFirstAccount(settings);
        Assert.NotNull(Find(account, "Branches", ControlType.Edit));
        Assert.NotNull(Find(account, "Only my runs", ControlType.CheckBox));
        Assert.NotNull(Find(account, "Pinned repositories", ControlType.Edit));
        Assert.Equal("github.com", Find(account, "Server", ControlType.Edit)!.AsTextBox().Text);
        Find(account, "Cancel", ControlType.Button)!.AsButton().Invoke();
    }

    [UiFact]
    public void New_filters_apply_as_soon_as_settings_are_saved()
    {
        var settings = Start("settings-then-panel", "Settings - RunnerTray");

        var account = EditFirstAccount(settings);
        Find(account, "Branches", ControlType.Edit)!.AsTextBox().Text = "main";
        Find(account, "OK", ControlType.Button)!.AsButton().Invoke();
        Thread.Sleep(300);
        settings.FindFirstDescendant(cf => cf.ByName("Save").And(cf.ByControlType(ControlType.Button)))!.AsButton().Invoke();

        // Demo mode refreshes at once. The next poll is 15 seconds away (demo runs are running), so wait less.
        var deadline = DateTime.UtcNow.AddSeconds(5);
        AutomationElement? note = null;
        while (note is null && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(250);
            note = _automation.GetDesktop().FindAllChildren(cf => cf.ByProcessId(_process!.Id))
                .Where(w => IsRunnerTrayWindow(w))
                .Select(w => w.FindFirstDescendant(cf => cf.ByName("Filtered: branch main")))
                .FirstOrDefault(e => e is not null);
        }

        Assert.NotNull(note);
    }

    [UiFact]
    public void Settings_offers_notification_events_and_a_mute_list()
    {
        var settings = Start("settings", "Settings - RunnerTray");

        SelectTab(settings, "Notifications");
        foreach (var name in new[] { "Notify when a run fails", "Notify when a run starts", "Notify when a failing workflow is fixed", "Notify when a workflow fails again" })
        {
            Assert.NotNull(Find(settings, name, ControlType.CheckBox));
        }

        Assert.NotNull(Find(settings, "Mute workflows", ControlType.Edit));
    }

    [UiFact]
    public void Settings_offers_noise_control_and_sound()
    {
        var settings = Start("settings", "Settings - RunnerTray");

        SelectTab(settings, "Notifications");
        Assert.NotNull(Find(settings, "Run events", ControlType.Group));
        foreach (var name in new[] { "Push", "Pull request", "Schedule", "Manual", "Other" })
        {
            var box = Find(settings, name, ControlType.CheckBox);
            Assert.NotNull(box);
            Assert.Equal(ToggleState.On, box.Patterns.Toggle.Pattern.ToggleState.Value); // every event notifies by default
        }

        var sound = Find(settings, "Play a sound", ControlType.CheckBox);
        Assert.NotNull(sound);
        Assert.Equal(ToggleState.Off, sound.Patterns.Toggle.Pattern.ToggleState.Value);
        Assert.NotNull(Find(settings, "Mute people", ControlType.Edit));
        var bots = Find(settings, "Mute bots", ControlType.CheckBox);
        Assert.NotNull(bots);
        Assert.Contains("[bot]", bots.Patterns.LegacyIAccessible.Pattern.Description.Value, StringComparison.Ordinal);

        // The window must fit a 768-pixel-high screen: at most 700 pixels at 100 % scaling.
        var height = settings.BoundingRectangle.Height / (settings.Properties.NativeWindowHandle.IsSupported ? Dpi(settings.Properties.NativeWindowHandle.Value) / 96.0 : 1.0);
        _output.WriteLine($"Settings height at 100 %: {height:F0} px");
        Assert.True(height <= 700, $"Settings is {height:F0} px high at 100 % scaling.");
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    private static uint Dpi(IntPtr hwnd) => Math.Max(96u, GetDpiForWindow(hwnd));

    [UiFact]
    public void Settings_offers_runner_options()
    {
        var settings = Start("settings", "Settings - RunnerTray");

        SelectTab(settings, "Runners");
        Assert.NotNull(Find(settings, "Show the organization's self-hosted runners", ControlType.CheckBox));
        Assert.NotNull(Find(settings, "Runner name contains", ControlType.Edit));
        Assert.NotNull(Find(settings, "Docker label on this PC", ControlType.Edit));
        Assert.NotNull(Find(settings, "Runner work folder", ControlType.Edit));
    }

    [UiFact]
    public void Settings_offers_runner_health_alerts()
    {
        var settings = Start("settings", "Settings - RunnerTray");

        SelectTab(settings, "Runners");
        var offline = Find(settings, "Alert when a runner is offline for more than", ControlType.CheckBox);
        Assert.NotNull(offline);
        Assert.Equal(ToggleState.On, offline.Patterns.Toggle.Pattern.ToggleState.Value);
        Assert.NotNull(Find(settings, "Alert when a job waits for a runner more than", ControlType.CheckBox));
        Assert.NotNull(Find(settings, "Alert when a runner container on this PC stops", ControlType.CheckBox));
        var minutes = settings.FindFirstDescendant(cf => cf.ByName("Minutes offline before an alert"));
        Assert.NotNull(minutes);
        Assert.NotNull(settings.FindFirstDescendant(cf => cf.ByName("Minutes waiting before an alert")));

        // Turning the alert off turns its minutes off too.
        offline.Patterns.Toggle.Pattern.Toggle();
        FlaUI.Core.Tools.Retry.WhileTrue(() => minutes.IsEnabled, TimeSpan.FromSeconds(3));
        Assert.False(minutes.IsEnabled);
    }

    [UiFact]
    public void Panel_shows_runner_health_per_label_in_words()
    {
        var panel = Start("panel", "RunnerTray");

        var summary = panel.FindAllDescendants(cf => cf.ByControlType(ControlType.Text)).Select(e => e.Name)
            .FirstOrDefault(n => n.StartsWith("Runner summary:", StringComparison.Ordinal));
        _output.WriteLine(summary);
        Assert.NotNull(summary);
        Assert.Contains("xcode-16: 1 offline", summary, StringComparison.Ordinal);
        Assert.Contains("linux-large, docker: 2 busy, 2 idle", summary, StringComparison.Ordinal);
        Assert.Contains("1 run waits for a runner for more than 10 minutes", summary, StringComparison.Ordinal);

        var scanner = ScannerFactory.CreateScanner(Config.Builder.ForProcessId(_process!.Id).Build());
        var errors = scanner.Scan(null).WindowScanOutputs.SelectMany(w => w.Errors).ToList();
        foreach (var e in errors) _output.WriteLine($"{e.Rule.ID}: {e.Element.Properties?.GetValueOrDefault("Name")}");
        Assert.Empty(errors);
    }

    // ---------- pull requests ----------

    [UiFact]
    public void Panel_shows_my_pull_requests_with_checks_in_words_and_hides_them()
    {
        var panel = Start("panel", "RunnerTray");

        var header = panel.FindFirstDescendant(cf => cf.ByControlType(ControlType.Button).And(cf.ByName(
            "My pull requests. 1 failing, 1 running, 1 waits for your review")));
        Assert.NotNull(header);
        var rows = panel.FindAllDescendants(cf => cf.ByControlType(ControlType.Hyperlink)).Select(e => e).Where(e => e.Name.Contains(". #", StringComparison.Ordinal)).ToList();
        foreach (var r in rows) _output.WriteLine($"{r.Name} | {r.HelpText}");
        Assert.Equal(3, rows.Count);
        var failing = rows.Single(r => r.Name.StartsWith("Checks failing. #482", StringComparison.Ordinal));
        Assert.Contains("Integration tests (Postgres 17) failed", failing.Name, StringComparison.Ordinal);
        Assert.Contains("Ctrl+Enter to open the failing check", failing.HelpText, StringComparison.Ordinal);
        Assert.Contains(rows, r => r.Name.StartsWith("Checks running. #1290", StringComparison.Ordinal));
        Assert.Contains(rows, r => r.Name.StartsWith("Review requested. #377", StringComparison.Ordinal) && r.Name.Contains("waiting for your review", StringComparison.Ordinal));

        var scanner = ScannerFactory.CreateScanner(Config.Builder.ForProcessId(_process!.Id).Build());
        var errors = scanner.Scan(null).WindowScanOutputs.SelectMany(w => w.Errors).ToList();
        foreach (var e in errors) _output.WriteLine($"{e.Rule.ID}: {e.Element.Properties?.GetValueOrDefault("Name")}");
        Assert.Empty(errors);

        // The header hides the rows, as a screen reader's default action would (demo mode does not save it).
        header.Patterns.LegacyIAccessible.Pattern.DoDefaultAction();
        var deadline = DateTime.UtcNow.AddSeconds(5);
        var left = rows.Count;
        while (left > 0 && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(250);
            left = panel.FindAllDescendants(cf => cf.ByControlType(ControlType.Hyperlink)).Count(e => e.Name.Contains(". #", StringComparison.Ordinal));
        }

        Assert.Equal(0, left);
        Assert.NotNull(panel.FindFirstDescendant(cf => cf.ByControlType(ControlType.Button).And(cf.ByName(
            "My pull requests. 1 failing, 1 running, 1 waits for your review"))));
    }

    [UiFact]
    public void Settings_offers_my_pull_requests_on_the_accounts_tab()
    {
        var settings = Start("settings", "Settings - RunnerTray");

        SelectTab(settings, "Accounts");
        var show = Find(settings, "Show my pull requests", ControlType.CheckBox);
        var notify = Find(settings, "Notify me about my pull requests", ControlType.CheckBox);
        Assert.NotNull(show);
        Assert.NotNull(notify);
        Assert.Equal(ToggleState.On, show.Patterns.Toggle.Pattern.ToggleState.Value);
        Assert.Equal(ToggleState.On, notify.Patterns.Toggle.Pattern.ToggleState.Value);

        show.Patterns.Toggle.Pattern.Toggle();
        Thread.Sleep(300);
        Assert.False(notify.IsEnabled); // notifications need the section

        var height = settings.BoundingRectangle.Height / (settings.Properties.NativeWindowHandle.IsSupported ? Dpi(settings.Properties.NativeWindowHandle.Value) / 96.0 : 1.0);
        _output.WriteLine($"Settings height at 100 %: {height:F0} px");
        Assert.True(height <= 700, $"Settings is {height:F0} px high at 100 % scaling.");
    }

    // ---------- accounts ----------

    [UiFact]
    public void Panel_shows_one_section_per_account_with_its_name_owner_and_server()
    {
        var panel = Start("panel", "RunnerTray");

        var texts = panel.FindAllDescendants(cf => cf.ByControlType(ControlType.Text)).Select(e => e.Name).ToList();
        foreach (var t in texts.Where(t => t.StartsWith("Account ", StringComparison.Ordinal) || t.StartsWith("Summary:", StringComparison.Ordinal))) _output.WriteLine(t);

        var personal = texts.FindIndex(t => t == "Account Personal, northwind-labs");
        var work = texts.FindIndex(t => t == "Account Work, contoso, ghes.contoso.example");
        Assert.True(personal >= 0, "The personal account has no section header.");
        Assert.True(work > personal, "The work account's section must come after the personal one.");
        Assert.Equal(2, texts.Count(t => t.StartsWith("Summary:", StringComparison.Ordinal))); // one summary per account
        Assert.Contains(RunRows(panel), n => n.StartsWith("Failed. billing-core", StringComparison.Ordinal));
        Assert.NotNull(panel.FindFirstDescendant(cf => cf.ByName("RunnerTray").And(cf.ByControlType(ControlType.Text))));

        // Several accounts: the runners on this PC come after the account sections, so each summary stays at the top
        // of its section; the panel's description has every account's summary for screen readers.
        var thisPc = texts.FindIndex(t => t.StartsWith("THIS PC", StringComparison.Ordinal));
        Assert.True(thisPc > work, "THIS PC must come after the account sections.");
        var description = panel.Patterns.LegacyIAccessible.Pattern.Description.Value;
        _output.WriteLine(description);
        Assert.Contains("Personal: ", description, StringComparison.Ordinal);
        Assert.Contains("Work: ", description, StringComparison.Ordinal);
    }

    [UiFact]
    public void Every_row_takes_the_keyboard_focus_also_notes_and_idle_runners()
    {
        var panel = Start("panel", "RunnerTray");

        var idle = panel.FindAllDescendants(cf => cf.ByControlType(ControlType.Text))
            .FirstOrDefault(e => e.Name.StartsWith("Idle. 2 idle", StringComparison.Ordinal));
        Assert.NotNull(idle);
        Assert.True(idle.Properties.IsKeyboardFocusable.ValueOrDefault, "Rows without an action must be reachable with the keyboard.");
        var summaries = panel.FindAllDescendants(cf => cf.ByControlType(ControlType.Text)).Where(e => e.Name.StartsWith("Summary:", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(summaries);
        Assert.All(summaries, s => Assert.True(s.Properties.IsKeyboardFocusable.ValueOrDefault, "The summary must be reachable with the keyboard."));
        Assert.Empty(AxeErrors());
    }

    [UiFact]
    public void A_refresh_keeps_the_focus_on_the_same_row()
    {
        var panel = Start("panel", "RunnerTray");
        panel.Focus();
        Thread.Sleep(300);
        var row = RunRowElements(panel).First(e => e.Name.StartsWith("Failed. atlas-mobile", StringComparison.Ordinal));
        row.Focus();
        Thread.Sleep(300);
        var before = _automation.FocusedElement();
        if (before.Name != row.Name)
        {
            _output.WriteLine("Focus taken by another window; test skipped.");
            return;
        }

        var handle = before.Properties.NativeWindowHandle.ValueOrDefault;
        Keyboard.Press(VirtualKeyShort.F5); // refresh: the focused row stays the same control
        Thread.Sleep(1500);
        var after = _automation.FocusedElement();
        Assert.Equal(row.Name, after.Name);
        Assert.Equal(handle, after.Properties.NativeWindowHandle.ValueOrDefault);
    }

    [UiFact]
    public void Settings_lists_accounts_with_add_edit_remove_and_move()
    {
        var settings = Start("settings", "Settings - RunnerTray");

        SelectTab(settings, "Accounts");
        var list = Find(settings, "Accounts", ControlType.List)!.AsListBox();
        var items = list.Items.Select(i => i.Name).ToList();
        foreach (var i in items) _output.WriteLine(i);
        Assert.Equal(new[] { "Personal: northwind-labs on github.com", "Work: contoso on ghes.contoso.example" }, items);
        foreach (var name in new[] { "Add…", "Edit…", "Remove", "Move up", "Move down" })
        {
            Assert.NotNull(Find(settings, name, ControlType.Button));
        }

        list.Select(1);
        Thread.Sleep(200);
        Find(settings, "Move up", ControlType.Button)!.AsButton().Invoke();
        Thread.Sleep(300);
        Assert.Equal("Work: contoso on ghes.contoso.example", list.Items[0].Name);
        Assert.False(Find(settings, "Move up", ControlType.Button)!.IsEnabled);
    }

    [UiFact]
    public void Account_window_access_keys_are_unique()
    {
        var window = Start("account", "Edit account - RunnerTray");

        var keys = window.FindAllDescendants().Select(e => (e.Name, Key: e.Properties.AccessKey.ValueOrDefault ?? ""))
            .Where(k => k.Key.Length > 0).ToList();
        foreach (var (name, key) in keys) _output.WriteLine($"{name}: {key}");

        Assert.True(keys.Count >= 7, "Expected access keys on the account fields.");
        // A label and its field share the key ("Name:" and "Name"): count each field once.
        Assert.Empty(keys.GroupBy(k => k.Key, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Select(k => k.Name.TrimEnd(':')).Distinct(StringComparer.Ordinal).Count() > 1).Select(g => g.Key));
    }

    [UiFact]
    public void Welcome_window_offers_a_github_enterprise_server_account()
    {
        var welcome = Start("welcome", "Welcome to RunnerTray");

        var link = welcome.FindFirstDescendant(cf => cf.ByName("Add a GitHub Enterprise Server account"));
        Assert.NotNull(link);
    }

    [UiFact]
    public void Enterprise_sign_in_lists_the_read_only_token_permissions()
    {
        var window = Start("enterprise-signin", "Sign in to GitHub Enterprise Server - RunnerTray");

        var token = Find(window, "Personal access token", ControlType.Edit);
        Assert.NotNull(token);
        Assert.True(token.Properties.IsPassword.ValueOrDefault, "The token box must hide the token.");
        Assert.Contains("Actions (read)", token.HelpText + token.Patterns.LegacyIAccessible.Pattern.Description.ValueOrDefault, StringComparison.Ordinal);
        Assert.Contains("Pull requests (read) and Checks (read)", token.HelpText + token.Patterns.LegacyIAccessible.Pattern.Description.ValueOrDefault, StringComparison.Ordinal);
        Assert.NotNull(Find(window, "Copy the command", ControlType.Button));
        Assert.False(Find(window, "Sign in with GitHub…", ControlType.Button)!.IsEnabled); // no client ID in the demo account
    }

    [UiFact]
    public void Settings_offers_an_update_channel()
    {
        var settings = Start("settings", "Settings - RunnerTray");

        // Demo mode is not an installed copy, so the channel is shown but cannot be changed.
        SelectTab(settings, "General");
        var channel = Find(settings, "Get updates from", ControlType.ComboBox);
        Assert.NotNull(channel);
        Assert.False(channel.IsEnabled);
    }

    [UiFact]
    public void Settings_tabs_keep_save_and_cancel_and_move_with_ctrl_tab()
    {
        var settings = Start("settings", "Settings - RunnerTray");

        var tabs = settings.FindFirstDescendant(cf => cf.ByControlType(ControlType.Tab))?.AsTab();
        Assert.NotNull(tabs);
        Assert.Equal(SettingsTabs, tabs.TabItems.Select(t => t.Name).ToArray());
        foreach (var name in SettingsTabs)
        {
            SelectTab(settings, name);
            Assert.NotNull(Find(settings, "Save", ControlType.Button));
            Assert.NotNull(Find(settings, "Cancel", ControlType.Button));
        }

        // Ctrl+Tab and Ctrl+Page Down move to the next tab. Skip the keys when another window holds the focus.
        SelectTab(settings, "Accounts");
        var owner = Find(settings, "Accounts", ControlType.List)!;
        settings.Focus();
        owner.Focus();
        Thread.Sleep(300);
        if (_automation.FocusedElement().Name != "Accounts" && _automation.FocusedElement().Parent?.Name != "Accounts")
        {
            _output.WriteLine("Focus taken by another window; keyboard part skipped.");
            return;
        }

        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.TAB);
        Assert.Equal("Runners", WaitForTab(tabs, "Runners"));
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.NEXT);
        Assert.Equal("Notifications", WaitForTab(tabs, "Notifications"));
    }

    private static string? WaitForTab(Tab tabs, string expected)
    {
        var deadline = DateTime.UtcNow.AddSeconds(3);
        string? selected;
        do
        {
            Thread.Sleep(200);
            selected = tabs.SelectedTabItem?.Name;
        }
        while (selected != expected && DateTime.UtcNow < deadline);
        return selected;
    }

    [UiFact]
    public void Settings_tabs_have_no_accessibility_errors()
    {
        var settings = Start("settings", "Settings - RunnerTray");

        var scanner = ScannerFactory.CreateScanner(Config.Builder.ForProcessId(_process!.Id).Build());
        var errors = new List<string>();
        foreach (var name in SettingsTabs)
        {
            SelectTab(settings, name);
            foreach (var e in scanner.Scan(null).WindowScanOutputs.SelectMany(w => w.Errors))
            {
                errors.Add($"{name}: {e.Rule.ID}: {e.Rule.Description} | element: {e.Element.Properties?.GetValueOrDefault("Name")} ({e.Element.Properties?.GetValueOrDefault("ControlType")})");
            }
        }

        foreach (var e in errors) _output.WriteLine(e);
        Assert.Empty(errors);
    }

    [UiFact]
    public void Tray_menu_access_keys_are_unique()
    {
        var menu = Start("menu", "");

        var items = menu.FindAllDescendants(cf => cf.ByControlType(ControlType.MenuItem));
        var keys = items.Select(i => (i.Name, Key: i.Properties.AccessKey.ValueOrDefault ?? "")).ToList();
        foreach (var (name, key) in keys) _output.WriteLine($"{name}: {key}");

        Assert.Contains(keys, k => k.Name.StartsWith("Accounts", StringComparison.Ordinal)); // demo has two accounts: sign in or out for each
        Assert.Contains(keys, k => k.Name.StartsWith("Notifications", StringComparison.Ordinal));
        var duplicates = keys.Where(k => k.Key.Length > 0).GroupBy(k => k.Key, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Assert.True(keys.Count(k => k.Key.Length > 0) >= 8, "Expected access keys on the menu items.");
        Assert.Empty(duplicates);
    }

    [UiFact]
    public void Start_with_Windows_shows_its_state_and_keeps_the_menu_open()
    {
        var menu = Start("menu", "");
        // Demo mode shows a new install: Setup.exe turned Start with Windows on.
        var item = menu.FindFirstDescendant(cf => cf.ByName("Start with Windows: on").And(cf.ByControlType(ControlType.MenuItem)));
        Assert.NotNull(item);
        Assert.Equal(ToggleState.On, item.Patterns.Toggle.Pattern.ToggleState.Value);

        item.Patterns.Invoke.Pattern.Invoke(); // demo mode: never touches the real registry
        FlaUI.Core.Tools.Retry.WhileFalse(() => item.Patterns.Toggle.Pattern.ToggleState.Value == ToggleState.Off, TimeSpan.FromSeconds(3));

        Assert.Equal(ToggleState.Off, item.Patterns.Toggle.Pattern.ToggleState.Value);
        Assert.Equal("Start with Windows: off", item.Name); // the state in words, not only a check mark
        Assert.False(menu.IsOffscreen, "The menu closed, so the user cannot see the new state.");
    }

    /// <summary>Names of the run rows (expandable buttons whose name starts with the state in words).</summary>
    private static List<AutomationElement> RunRowElements(AutomationElement panel) => panel
        .FindAllDescendants(cf => cf.ByControlType(ControlType.Button)).Where(e => e.Name.Contains(". ", StringComparison.Ordinal)).ToList();

    private static List<string> RunRows(AutomationElement panel) => panel
        .FindAllDescendants(cf => cf.ByControlType(ControlType.Button))
        .Select(e => e.Name)
        .Where(n => new[] { "Passed. ", "Failed. ", "Running. ", "Queued. ", "Cancelled. " }.Any(p => n.StartsWith(p, StringComparison.Ordinal)))
        .ToList();

    [UiFact]
    public void Status_line_stays_on_one_line_and_screen_readers_hear_every_key()
    {
        var panel = Start("panel", "RunnerTray");

        var texts = panel.FindAllDescendants(cf => cf.ByControlType(ControlType.Text));
        var status = texts.First(e => e.Name.StartsWith("Updated ", StringComparison.Ordinal));
        var section = texts.First(e => e.Name.StartsWith("RECENT RUNS", StringComparison.Ordinal));
        _output.WriteLine($"{status.Name} ({status.BoundingRectangle.Height} px; section {section.BoundingRectangle.Height} px)");

        Assert.EndsWith("Keys: Ctrl+F search, F5 refresh, Esc close.", status.Name, StringComparison.Ordinal);
        // One line of small text is lower than a section header (30 logical pixels); two lines are taller.
        Assert.True(status.BoundingRectangle.Height < section.BoundingRectangle.Height,
            $"The status line wraps: {status.BoundingRectangle.Height} px high.");
    }

    [UiFact]
    public void Search_filters_runs_and_esc_clears_it_then_closes_the_panel()
    {
        var panel = Start("panel", "RunnerTray");
        var before = RunRows(panel);
        Assert.Contains(before, n => !n.Contains("atlas-mobile", StringComparison.Ordinal));

        // Ctrl+F when the panel has the focus; otherwise the search button, as a mouse or screen reader user would.
        panel.Focus();
        Thread.Sleep(300);
        var usedKeys = _automation.FocusedElement().Properties.ProcessId.ValueOrDefault == _process!.Id;
        if (usedKeys)
        {
            Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_F);
        }
        else
        {
            _output.WriteLine("Focus taken by another window; using the search button.");
            panel.FindFirstDescendant(cf => cf.ByName("Search runs (Ctrl+F)").And(cf.ByControlType(ControlType.Button)))!.AsButton().Invoke();
        }

        AutomationElement? box = null;
        FlaUI.Core.Tools.Retry.WhileNull(() => box = panel.FindFirstDescendant(cf => cf.ByName("Search runs").And(cf.ByControlType(ControlType.Edit))), TimeSpan.FromSeconds(3));
        Assert.NotNull(box);
        box.AsTextBox().Text = "atlas";
        Thread.Sleep(500);

        var after = RunRows(panel);
        foreach (var n in after) _output.WriteLine(n);
        Assert.NotEmpty(after);
        Assert.True(after.Count < before.Count, "The search should hide runs of other repositories.");
        Assert.All(after, n => Assert.Contains("atlas-mobile", n, StringComparison.Ordinal));
        // Each account counts its own matches: the demo's atlas-mobile runs are all in the first account.
        var counts = panel.FindAllDescendants(cf => cf.ByControlType(ControlType.Text)).Select(e => e.Name)
            .Where(n => n.StartsWith("RECENT RUNS   ", StringComparison.Ordinal) && n.EndsWith(" match", StringComparison.Ordinal)).ToList();
        foreach (var c in counts) _output.WriteLine(c);
        Assert.Contains($"RECENT RUNS   {after.Count} of 10 match", counts);
        Assert.Contains("RECENT RUNS   0 of 3 match", counts);

        var scanner = ScannerFactory.CreateScanner(Config.Builder.ForProcessId(_process.Id).Build());
        var errors = scanner.Scan(null).WindowScanOutputs.SelectMany(w => w.Errors).ToList();
        foreach (var e in errors) _output.WriteLine($"{e.Rule.ID}: {e.Element.Properties?.GetValueOrDefault("Name")}");
        Assert.Empty(errors);

        box.Focus();
        Thread.Sleep(300);
        if (_automation.FocusedElement().Properties.ProcessId.ValueOrDefault != _process.Id)
        {
            _output.WriteLine("Focus taken by another window; Esc part skipped.");
            return;
        }

        Keyboard.Press(VirtualKeyShort.ESCAPE);
        Thread.Sleep(500);
        Assert.Null(panel.FindFirstDescendant(cf => cf.ByName("Search runs").And(cf.ByControlType(ControlType.Edit))));
        Assert.Equal(before.Count, RunRows(panel).Count);
        Assert.False(panel.IsOffscreen, "The first Esc only clears the search.");

        if (_automation.FocusedElement().Properties.ProcessId.ValueOrDefault != _process.Id)
        {
            _output.WriteLine("Focus taken by another window; second Esc skipped.");
            return;
        }

        Keyboard.Press(VirtualKeyShort.ESCAPE);
        bool PanelShown()
        {
            try
            {
                return _automation.GetDesktop().FindAllChildren(cf => cf.ByProcessId(_process.Id))
                    .Any(w => IsShownRunnerTrayWindow(w));
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                return true; // the window is going away while it is read: ask again
            }
        }

        FlaUI.Core.Tools.Retry.WhileTrue(PanelShown, TimeSpan.FromSeconds(3));
        Assert.False(PanelShown(), "The second Esc closes the panel.");
    }

    [UiFact]
    public void Appearance_settings_group_runs_and_switch_to_light_theme()
    {
        var settings = Start("settings-then-panel", "Settings - RunnerTray");

        SelectTab(settings, "General");
        Assert.NotNull(Find(settings, "Appearance", ControlType.Group));
        Assert.NotNull(Find(settings, "Compact rows (one line per run)", ControlType.CheckBox));

        // Pick Light and Repository with the Down key, as a keyboard user would. Combo boxes in WinForms do not let
        // UI Automation select an item, so skip the rest when another window holds the focus (UI tests run side by side).
        foreach (var name in new[] { "Theme", "Group runs by" })
        {
            var combo = Find(settings, name, ControlType.ComboBox)!;
            settings.Focus();
            combo.Focus();
            Thread.Sleep(300);
            if (_automation.FocusedElement().Name != name)
            {
                _output.WriteLine("Focus taken by another window; keyboard part skipped.");
                return;
            }

            Keyboard.Press(VirtualKeyShort.DOWN);
            Thread.Sleep(200);
        }

        Find(settings, "Save", ControlType.Button)!.AsButton().Invoke();

        Window? panel = null;
        AutomationElement? header = null;
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (header is null && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(250);
            panel = _automation.GetDesktop().FindAllChildren(cf => cf.ByProcessId(_process!.Id))
                .Select(w => w.AsWindow()).FirstOrDefault(w => IsRunnerTrayWindow(w));
            header = panel?.FindAllDescendants(cf => cf.ByControlType(ControlType.Text))
                .FirstOrDefault(e => e.Name.StartsWith("Repository atlas-mobile, ", StringComparison.Ordinal));
        }

        Assert.NotNull(header);
        Assert.False(header.Properties.IsKeyboardFocusable.ValueOrDefault, "Group headers are read, not focused.");

        // The panel background is light now: its most common colour (the background) is bright.
        // PrintWindow draws the panel itself, so other windows on top of it (other UI tests) do not matter.
        using var bitmap = PrintWindow(panel!);
        var pixel = Enumerable.Range(0, bitmap.Width / 4).SelectMany(x => Enumerable.Range(0, bitmap.Height / 4).Select(y => bitmap.GetPixel(x * 4, y * 4)))
            .GroupBy(c => c.ToArgb()).OrderByDescending(g => g.Count()).First().First();
        _output.WriteLine($"Background {pixel}");
        Assert.True(pixel.GetBrightness() > 0.8f, $"Expected a light background, got {pixel}.");

        Thread.Sleep(1500); // let the refresh that follows Save finish, so the scan does not see rows that are being replaced
        var scanner = ScannerFactory.CreateScanner(Config.Builder.ForProcessId(_process!.Id).Build());
        var errors = scanner.Scan(null).WindowScanOutputs.SelectMany(w => w.Errors).ToList();
        foreach (var e in errors) _output.WriteLine($"{e.Rule.ID}: {string.Join("; ", e.Element.Properties?.Select(kv => $"{kv.Key}={kv.Value}") ?? Array.Empty<string>())} | parent: {e.Element.Parent?.Properties?.GetValueOrDefault("Name")} {e.Element.Parent?.Properties?.GetValueOrDefault("ControlType")}");
        Assert.Empty(errors);
    }

    /// <summary>An image of a window drawn by the window itself, even when other windows cover it.</summary>
    private static System.Drawing.Bitmap PrintWindow(AutomationElement window)
    {
        var r = window.BoundingRectangle;
        var bitmap = new System.Drawing.Bitmap(r.Width, r.Height);
        using var g = System.Drawing.Graphics.FromImage(bitmap);
        var hdc = g.GetHdc();
        try
        {
            NativeMethods.PrintWindow(window.Properties.NativeWindowHandle.Value, hdc, 2); // PW_RENDERFULLCONTENT
        }
        finally
        {
            g.ReleaseHdc(hdc);
        }

        return bitmap;
    }

    private static class NativeMethods
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
        public static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
    }

    [UiTheory]
    [InlineData("panel", "RunnerTray")]
    [InlineData("signin", "Sign in with GitHub")]
    [InlineData("diagnostics", "Diagnostics - RunnerTray")]
    [InlineData("uninstall", "Uninstall RunnerTray")]
    [InlineData("welcome", "Welcome to RunnerTray")]
    [InlineData("account", "Edit account - RunnerTray")]
    [InlineData("enterprise-signin", "Sign in to GitHub Enterprise Server - RunnerTray")]
    [InlineData("team-screen", "Team screen - RunnerTray")]
    [InlineData("workflow-rules", "Rules per workflow - RunnerTray")]
    public void Window_has_no_accessibility_errors(string window, string title)
    {
        Start(window, title);

        var scanner = ScannerFactory.CreateScanner(Config.Builder.ForProcessId(_process!.Id).Build());
        var output = scanner.Scan(null);
        var errors = output.WindowScanOutputs.SelectMany(w => w.Errors).ToList();
        foreach (var e in errors)
        {
            _output.WriteLine($"{e.Rule.ID}: {e.Rule.Description} | element: {e.Element.Properties?.GetValueOrDefault("Name")} ({e.Element.Properties?.GetValueOrDefault("ControlType")})");
        }

        Assert.Empty(errors);
    }

    [UiFact]
    public void Settings_general_tab_offers_export_and_import()
    {
        var settings = Start("settings", "Settings - RunnerTray");

        SelectTab(settings, "General");
        Assert.NotNull(Find(settings, "Export settings…", ControlType.Button));
        Assert.NotNull(Find(settings, "Import settings…", ControlType.Button));
        Assert.NotNull(Find(settings, "Include Docker settings when exporting", ControlType.CheckBox));
    }

    [UiFact]
    public void Settings_general_tab_offers_the_team_screen_and_the_cctray_feed()
    {
        var settings = Start("settings", "Settings - RunnerTray");

        SelectTab(settings, "General");
        Assert.NotNull(Find(settings, "Team screen monitor", ControlType.ComboBox));
        var share = Find(settings, "Share status as a CCTray feed on this PC", ControlType.CheckBox);
        Assert.NotNull(share);
        Assert.Equal(ToggleState.Off, share.Patterns.Toggle.Pattern.ToggleState.Value); // off by default
        var port = Find(settings, "Port", ControlType.Spinner) ?? Find(settings, "Port", ControlType.Edit);
        Assert.NotNull(port);
        Assert.False(port.IsEnabled);
        var link = settings.FindFirstDescendant(cf => cf.ByName("Copy feed address http://127.0.0.1:8452/cctray.xml"));
        Assert.NotNull(link);

        share.AsCheckBox().Toggle();
        FlaUI.Core.Tools.Retry.WhileFalse(() => port.IsEnabled, TimeSpan.FromSeconds(3));
        Assert.True(port.IsEnabled);
    }

    [UiFact]
    public void Team_screen_shows_failing_tiles_first_with_status_in_words()
    {
        var team = Start("team-screen", "Team screen - RunnerTray");

        var summary = team.FindFirstDescendant(cf => cf.ByControlType(ControlType.Text).And(cf.ByName("Team screen summary", FlaUI.Core.Definitions.PropertyConditionFlags.MatchSubstring)));
        Assert.NotNull(summary);
        _output.WriteLine(summary.Name);
        Assert.Contains("failing", summary.Name, StringComparison.Ordinal);
        Assert.Contains("Runners:", summary.Name, StringComparison.Ordinal);

        var tiles = team.FindAllDescendants(cf => cf.ByControlType(ControlType.Button))
            .Where(b => b.Name.Contains(", branch ", StringComparison.Ordinal))
            .OrderBy(b => b.BoundingRectangle.Top).ThenBy(b => b.BoundingRectangle.Left)
            .ToList();
        foreach (var tile in tiles) _output.WriteLine(tile.Name);
        Assert.NotEmpty(tiles);
        Assert.StartsWith("Failed.", tiles[0].Name, StringComparison.Ordinal);
        Assert.All(tiles, t => Assert.Matches(@"^(Failed|Running|Queued|Waiting|Passed|Cancelled|Finished)\. ", t.Name));
        Assert.Contains("Enter opens", tiles[0].Patterns.LegacyIAccessible.Pattern.Description.Value, StringComparison.Ordinal);

        // F11 fills the display, Esc goes back to a window. Skipped when another window holds the focus.
        team.Focus();
        Thread.Sleep(300);
        if (_automation.FocusedElement().Properties.ProcessId.ValueOrDefault == _process!.Id)
        {
            var windowed = team.BoundingRectangle;
            Keyboard.Press(VirtualKeyShort.F11);
            FlaUI.Core.Tools.Retry.WhileTrue(() => team.BoundingRectangle == windowed, TimeSpan.FromSeconds(3));
            Assert.NotEqual(windowed, team.BoundingRectangle);
            Keyboard.Press(VirtualKeyShort.ESCAPE);
            FlaUI.Core.Tools.Retry.WhileFalse(() => team.BoundingRectangle == windowed, TimeSpan.FromSeconds(3));
            Assert.Equal(windowed, team.BoundingRectangle);
        }
        else
        {
            _output.WriteLine("Focus taken by another window; keyboard part skipped.");
        }
    }

    [UiFact]
    public void Tray_menu_opens_the_team_screen_after_diagnostics()
    {
        var menu = Start("menu", "");

        var names = menu.FindAllDescendants(cf => cf.ByControlType(ControlType.MenuItem)).Select(i => i.Name).ToList();
        var diagnostics = names.FindIndex(n => n.StartsWith("Diagnostics", StringComparison.Ordinal));
        Assert.True(diagnostics >= 0);
        Assert.Equal("Team screen", names[diagnostics + 1]);
    }

    [UiFact]
    public void Welcome_window_signs_in_chooses_an_owner_and_opens_the_panel()
    {
        var welcome = Start("welcome", "Welcome to RunnerTray");

        Assert.NotNull(Find(welcome, "Sign in with GitHub…", ControlType.Button));
        Assert.NotNull(Find(welcome, "Repositories (optional)", ControlType.Edit));
        Assert.NotNull(Find(welcome, "Skip", ControlType.Button));

        // Start with Windows: on after a new install, and it can be changed before the sign-in. Demo mode never
        // touches the real setting.
        var startup = Find(welcome, StartupBox, ControlType.CheckBox);
        Assert.NotNull(startup);
        Assert.True(startup.IsEnabled);
        Assert.Equal(ToggleState.On, startup.Patterns.Toggle.Pattern.ToggleState.Value);
        startup.AsCheckBox().Toggle();
        FlaUI.Core.Tools.Retry.WhileFalse(() => startup.Patterns.Toggle.Pattern.ToggleState.Value == ToggleState.Off, TimeSpan.FromSeconds(3));
        startup.AsCheckBox().Toggle();
        FlaUI.Core.Tools.Retry.WhileFalse(() => startup.Patterns.Toggle.Pattern.ToggleState.Value == ToggleState.On, TimeSpan.FromSeconds(3));
        Assert.Equal(ToggleState.On, startup.Patterns.Toggle.Pattern.ToggleState.Value);

        // Demo mode: the GitHub CLI is signed in. Until the user uses it, step 2 and Done are off; Skip works.
        var useCli = FlaUI.Core.Tools.Retry.WhileNull(() => Find(welcome, "Use the GitHub CLI sign-in", ControlType.Button), TimeSpan.FromSeconds(5)).Result;
        Assert.NotNull(useCli);
        var watch = Find(welcome, "Watch", ControlType.ComboBox)!.AsComboBox();
        Assert.False(Find(welcome, "Done", ControlType.Button)!.IsEnabled, "Done must wait for a sign-in.");
        Assert.False(watch.IsEnabled, "What to watch must wait for a sign-in.");
        Assert.True(Find(welcome, "Skip", ControlType.Button)!.IsEnabled);
        useCli.AsButton().Invoke();
        FlaUI.Core.Tools.Retry.WhileFalse(() => watch.IsEnabled && watch.Value.StartsWith("Your account (octo-dev", StringComparison.Ordinal), TimeSpan.FromSeconds(5));
        Assert.Equal("Your account (octo-dev, RunnerTray not installed)", watch.Value);
        Assert.NotNull(welcome.FindFirstDescendant(cf => cf.ByName("Signed in as octo-dev. Choose your account or your organization.")));
        Assert.True(Find(welcome, "Done", ControlType.Button)!.IsEnabled);

        // Down arrow picks the organization. Skip the key when another window holds the focus (UI tests run side by side).
        welcome.Focus();
        watch.Focus();
        Thread.Sleep(300);
        if (_automation.FocusedElement().Name == "Watch")
        {
            Keyboard.Press(VirtualKeyShort.DOWN);
            FlaUI.Core.Tools.Retry.WhileFalse(() => watch.Value.StartsWith("northwind-labs", StringComparison.Ordinal), TimeSpan.FromSeconds(3));
            Assert.Equal("northwind-labs (organization, RunnerTray installed)", watch.Value);
        }
        else
        {
            _output.WriteLine("Focus taken by another window; keyboard part skipped.");
        }

        Find(welcome, "Done", ControlType.Button)!.AsButton().Invoke();
        var deadline = DateTime.UtcNow.AddSeconds(10);
        AutomationElement? panel = null;
        while (panel is null && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(250);
            panel = _automation.GetDesktop().FindAllChildren(cf => cf.ByProcessId(_process!.Id))
                .FirstOrDefault(w => IsShownRunnerTrayWindow(w));
        }

        Assert.NotNull(panel);
    }

    /// <summary>The Start with Windows check box of the welcome window.</summary>
    private const string StartupBox = "Start RunnerTray when I sign in to Windows (recommended)";

    /// <summary>
    /// The welcome window is the setup step of the install: Start with Windows is the first choice there, on by
    /// default (demo mode shows a new install), with a note, usable before the sign-in. Skip keeps it as it is, or
    /// applies the user's change; Settings (General) then shows the state.
    /// </summary>
    [UiTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Welcome_window_start_with_windows_is_on_and_skip_keeps_the_choice(bool turnOff)
    {
        var welcome = Start("welcome-then-settings", "Welcome to RunnerTray");

        var startup = Find(welcome, StartupBox, ControlType.CheckBox);
        Assert.NotNull(startup);
        Assert.Equal(ToggleState.On, startup.Patterns.Toggle.Pattern.ToggleState.Value);
        Assert.True(startup.IsEnabled, "Start with Windows must work before the sign-in.");
        Assert.False(Find(welcome, "Done", ControlType.Button)!.IsEnabled); // not signed in yet
        Assert.Equal("You can change this later in the tray menu or Settings.", startup.Patterns.LegacyIAccessible.Pattern.Description.Value);
        Assert.NotNull(welcome.FindFirstDescendant(cf => cf.ByName("You can change this later in the tray menu or Settings.").And(cf.ByControlType(ControlType.Text))));
        Assert.Empty(AxeErrors());

        if (turnOff)
        {
            startup.AsCheckBox().Toggle();
            FlaUI.Core.Tools.Retry.WhileFalse(() => startup.Patterns.Toggle.Pattern.ToggleState.Value == ToggleState.Off, TimeSpan.FromSeconds(3));
        }

        Find(welcome, "Skip", ControlType.Button)!.AsButton().Invoke();
        var settings = WaitForWindow("Settings - RunnerTray");
        Assert.NotNull(settings);

        // Settings opens on the General tab, as from the offer after an update.
        var box = Find(settings, "Start with Windows", ControlType.CheckBox);
        Assert.NotNull(box);
        Assert.True(box.IsEnabled);
        Assert.Equal(turnOff ? ToggleState.Off : ToggleState.On, box.Patterns.Toggle.Pattern.ToggleState.Value);
    }

    [UiFact]
    public void Welcome_window_shows_a_start_with_windows_policy_that_cannot_be_changed()
    {
        var welcome = Start("welcome", "Welcome to RunnerTray", "{\"DisableStartWithWindows\":1}");

        var startup = Find(welcome, StartupBox, ControlType.CheckBox);
        Assert.NotNull(startup);
        Assert.False(startup.IsEnabled);
        Assert.Equal(ToggleState.Off, startup.Patterns.Toggle.Pattern.ToggleState.Value);
        Assert.Equal(PolicyNote, startup.Patterns.LegacyIAccessible.Pattern.Description.Value);
        Assert.Empty(AxeErrors());
    }

    /// <summary>
    /// True for a RunnerTray window. A window that closes while the test reads it (for example the welcome
    /// window handing over to the panel) throws a COM or "not available" error; it is not the window wanted.
    /// </summary>
    private static bool IsRunnerTrayWindow(AutomationElement w)
    {
        try
        {
            return w.Name.StartsWith("RunnerTray", StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or FlaUI.Core.Exceptions.ElementNotAvailableException)
        {
            return false;
        }
    }

    private static bool IsShownRunnerTrayWindow(AutomationElement w)
    {
        try
        {
            return IsRunnerTrayWindow(w) && !w.IsOffscreen;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or FlaUI.Core.Exceptions.ElementNotAvailableException)
        {
            return false;
        }
    }

    /// <summary>A window of RunnerTray whose title has the text, or null after 5 seconds.</summary>
    private Window? WaitForWindow(string titleContains)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            // A dialog is a top-level window or, with an owner, a child of its owner's window.
            var tops = _automation.GetDesktop().FindAllChildren(cf => cf.ByProcessId(_process!.Id));
            var found = tops.Concat(tops.SelectMany(t => t.FindAllChildren(cf => cf.ByControlType(ControlType.Window))))
                .Select(e => e.AsWindow())
                .FirstOrDefault(w => w.Name.Contains(titleContains, StringComparison.Ordinal) && !w.IsOffscreen);
            if (found is not null)
            {
                Thread.Sleep(500);
                return found;
            }

            Thread.Sleep(250);
        }

        return null;
    }

    private List<string> AxeErrors()
    {
        var scanner = ScannerFactory.CreateScanner(Config.Builder.ForProcessId(_process!.Id).Build());
        var errors = scanner.Scan(null).WindowScanOutputs.SelectMany(w => w.Errors)
            .Select(e => $"{e.Rule.ID}: {e.Rule.Description} | element: {e.Element.Properties?.GetValueOrDefault("Name")} ({e.Element.Properties?.GetValueOrDefault("ControlType")})")
            .ToList();
        foreach (var e in errors) _output.WriteLine(e);
        return errors;
    }

    private static List<string> ListItems(AutomationElement list) =>
        list.FindAllChildren(cf => cf.ByControlType(ControlType.ListItem)).Select(i => i.Name).ToList();

    [UiFact]
    public void Rules_per_workflow_edit_the_list_and_have_no_accessibility_errors()
    {
        var settings = Start("settings", "Settings - RunnerTray");
        SelectTab(settings, "Notifications");
        var open = Find(settings, "Rules per workflow…", ControlType.Button);
        Assert.NotNull(open);
        Assert.NotNull(settings.FindFirstDescendant(cf => cf.ByName("3 rules"))); // the demo rules

        // Invoke waits for the click to finish, and the click shows a modal dialog, which blocks UI Automation.
        // A posted click returns at once.
        Assert.True(PostMessage(open.Properties.NativeWindowHandle.Value, BmClick, IntPtr.Zero, IntPtr.Zero));
        var rules = WaitForWindow("Rules per workflow - RunnerTray");
        Assert.NotNull(rules);

        // The demo rules in list order; the first is selected and its choice is in words.
        var list = rules.FindFirstDescendant(cf => cf.ByName("Rules").And(cf.ByControlType(ControlType.List)));
        Assert.NotNull(list);
        Assert.Equal(new[] { "atlas-mobile/Android release", "payments-api", "*/Link check" }, ListItems(list));
        var notify = rules.FindFirstDescendant(cf => cf.ByName("Notify").And(cf.ByControlType(ControlType.ComboBox)))!.AsComboBox();
        Assert.Equal("Every result", notify.Value);

        // Add a rule, type its pattern and choose Failures only: the list shows it at once.
        Find(rules, "Add", ControlType.Button)!.AsButton().Invoke();
        var pattern = rules.FindFirstDescendant(cf => cf.ByName("Pattern").And(cf.ByControlType(ControlType.Edit)))!.AsTextBox();
        FlaUI.Core.Tools.Retry.WhileFalse(() => pattern.IsEnabled, TimeSpan.FromSeconds(3));
        pattern.Text = "storefront-web/CI";
        notify.Select("Failures only");
        FlaUI.Core.Tools.Retry.WhileFalse(() => ListItems(list).Contains("storefront-web/CI"), TimeSpan.FromSeconds(3));
        Assert.Equal("storefront-web/CI", ListItems(list)[^1]);

        // Move it to the top: the place decides between equally specific patterns.
        var up = Find(rules, "Move up", ControlType.Button)!.AsButton();
        for (var i = 0; i < 3 && up.IsEnabled; i++)
        {
            up.Invoke();
            Thread.Sleep(200);
        }

        FlaUI.Core.Tools.Retry.WhileFalse(() => ListItems(list)[0] == "storefront-web/CI", TimeSpan.FromSeconds(3));
        Assert.Equal("storefront-web/CI", ListItems(list)[0]);
        Assert.False(up.IsEnabled, "Move up stays on at the top of the list.");

        Assert.Empty(AxeErrors());

        Find(rules, "OK", ControlType.Button)!.AsButton().Invoke();
        FlaUI.Core.Tools.Retry.WhileNull(() => settings.FindFirstDescendant(cf => cf.ByName("4 rules")), TimeSpan.FromSeconds(3));
        Assert.NotNull(settings.FindFirstDescendant(cf => cf.ByName("4 rules")));
    }

    private const string PolicyNote = "Set by your organization.";

    private const uint BmClick = 0x00F5;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    // Demo mode reads these instead of HKLM\Software\Policies\RunnerTray.
    private const string TestPolicy =
        "{\"Owner\":\"northwind-labs\",\"Repos\":\"storefront-web, payments-api\",\"Hotkey\":\"\","
        + "\"ForceStartWithWindows\":1,\"AutoUpdate\":0,\"UpdateChannel\":\"stable\",\"FeedAllowed\":0}";

    [UiFact]
    public void Settings_set_by_the_organization_are_turned_off_with_a_note()
    {
        var settings = Start("settings", "Settings - RunnerTray", TestPolicy);

        // Owner and Repos set the first github.com account: its Edit window.
        var account = EditFirstAccount(settings);
        var owner = Find(account, "Owner", ControlType.Edit);
        Assert.NotNull(owner);
        Assert.False(owner.IsEnabled, "Owner can be changed although a policy sets it.");
        Assert.Equal("northwind-labs", owner.AsTextBox().Text);
        Assert.Equal(PolicyNote, owner.Patterns.LegacyIAccessible.Pattern.Description.Value);
        Assert.False(Find(account, "Repositories", ControlType.Edit)!.IsEnabled);
        Assert.NotNull(account.FindFirstDescendant(cf => cf.ByName(PolicyNote).And(cf.ByControlType(ControlType.Text))));
        Assert.True(Find(account, "Branches", ControlType.Edit)!.IsEnabled, "A setting without a policy stays on.");
        Find(account, "Cancel", ControlType.Button)!.AsButton().Invoke();
        FlaUI.Core.Tools.Retry.WhileTrue(() => settings.ModalWindows.Length > 0, TimeSpan.FromSeconds(5)); // closed before the scans

        SelectTab(settings, "General");
        var hotkey = Find(settings, "Shortcut key", ControlType.ComboBox);
        Assert.NotNull(hotkey);
        Assert.False(hotkey.IsEnabled);
        Assert.Equal("Off", hotkey.AsComboBox().Value);
        var startup = Find(settings, "Start with Windows", ControlType.CheckBox);
        Assert.NotNull(startup);
        Assert.False(startup.IsEnabled);
        Assert.Equal(ToggleState.On, startup.Patterns.Toggle.Pattern.ToggleState.Value);
        Assert.Equal(PolicyNote, startup.Patterns.LegacyIAccessible.Pattern.Description.Value);
        Assert.False(Find(settings, "Get updates from", ControlType.ComboBox)!.IsEnabled);
        var feed = Find(settings, "Share status as a CCTray feed on this PC", ControlType.CheckBox);
        Assert.NotNull(feed);
        Assert.False(feed.IsEnabled);
        Assert.Equal(PolicyNote, feed.Patterns.LegacyIAccessible.Pattern.Description.Value);

        // The notes still fit a 768-pixel-high screen.
        var height = settings.BoundingRectangle.Height / (settings.Properties.NativeWindowHandle.IsSupported ? Dpi(settings.Properties.NativeWindowHandle.Value) / 96.0 : 1.0);
        _output.WriteLine($"Settings height at 100 % with policies: {height:F0} px");
        Assert.True(height <= 700, $"Settings is {height:F0} px high at 100 % scaling.");

        // Turned-off controls with a note pass the accessibility scan on every tab.
        foreach (var name in SettingsTabs)
        {
            SelectTab(settings, name);
            Assert.Empty(AxeErrors());
        }
    }

    [UiFact]
    public void Account_on_a_server_the_organization_does_not_allow_is_not_used_and_says_why()
    {
        var panel = Start("panel", "RunnerTray", "{\"AllowedHosts\":[\"github.com\"]}");

        var names = panel.FindAllDescendants().Select(e => e.Name).Where(n => !string.IsNullOrEmpty(n)).ToList();
        // Said in the work account's own section, not as a problem banner; the icon is not red for it.
        Assert.Contains(names, n => n.StartsWith("Not used. Set by your organization: only these servers are allowed: github.com.", StringComparison.Ordinal));
        Assert.Contains("Account Work, contoso, ghes.contoso.example", names);
        Assert.DoesNotContain(names, n => n.StartsWith("Work: Set by your organization", StringComparison.Ordinal));
        Assert.DoesNotContain(RunRows(panel), n => n.Contains("billing-core", StringComparison.Ordinal)); // nothing read from the server
        Assert.Contains(RunRows(panel), n => n.StartsWith("Failed. atlas-mobile", StringComparison.Ordinal)); // github.com still works
    }

    [UiFact]
    public void Diagnostics_lists_the_policies_set_by_the_organization()
    {
        var diagnostics = Start("diagnostics", "Diagnostics - RunnerTray", TestPolicy);

        var report = diagnostics.FindFirstDescendant(cf => cf.ByName("Diagnostics report"))!.AsTextBox().Text;
        _output.WriteLine(report);
        Assert.Contains("Policies:            7 set by your organization", report, StringComparison.Ordinal);
        Assert.Contains("  CCTray feed allowed: no", report, StringComparison.Ordinal);
        Assert.Contains("  Owner: northwind-labs", report, StringComparison.Ordinal);
        Assert.Contains("  Shortcut key: off", report, StringComparison.Ordinal);
        Assert.Contains("  Start with Windows: on", report, StringComparison.Ordinal);
    }

    // ---------- translations ----------

    /// <summary>Waits for the layout report the app writes after its window is shown (see LayoutCheck), then deletes it.</summary>
    private List<string> LayoutReport(string path)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (!File.Exists(path) && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(250);
        }

        Thread.Sleep(300); // the last line is written
        Assert.True(File.Exists(path), "The app wrote no layout report.");
        var lines = File.ReadAllLines(path).ToList();
        File.Delete(path);
        foreach (var line in lines) _output.WriteLine(line);
        return lines;
    }

    [UiTheory]
    [InlineData("de", "Einstellungen - RunnerTray")]
    [InlineData("qps-ploc", "[Šéţţîñĝš")] // pseudo-localization: English 40 % longer, with accents
    public void Settings_fit_in_a_longer_language_with_no_clipped_text(string language, string title)
    {
        var report = Path.Combine(Path.GetTempPath(), $"runnertray-layout-{Guid.NewGuid():N}.txt");
        var settings = Start($"settings --lang {language}", title, layoutReport: report);

        // The app checked every tab: no label, button, check box or list item wider or taller than its control.
        Assert.Equal(new[] { "Settings: ok" }, LayoutReport(report));

        var tabs = settings.FindFirstDescendant(cf => cf.ByControlType(ControlType.Tab))?.AsTab();
        Assert.NotNull(tabs);
        Assert.Equal(4, tabs.TabItems.Length);
        var scanner = ScannerFactory.CreateScanner(Config.Builder.ForProcessId(_process!.Id).Build());
        var errors = new List<string>();
        foreach (var tab in tabs.TabItems)
        {
            tab.Select();
            Thread.Sleep(300);

            // The window must fit a 768-pixel-high screen in every language: at most 700 pixels at 100 % scaling.
            var height = settings.BoundingRectangle.Height / (settings.Properties.NativeWindowHandle.IsSupported ? Dpi(settings.Properties.NativeWindowHandle.Value) / 96.0 : 1.0);
            _output.WriteLine($"{tab.Name}: {height:F0} px at 100 %");
            Assert.True(height <= 700, $"Settings is {height:F0} px high at 100 % scaling in {language}.");

            errors.AddRange(scanner.Scan(null).WindowScanOutputs.SelectMany(w => w.Errors)
                .Select(e => $"{tab.Name}: {e.Rule.ID}: {e.Rule.Description} | element: {e.Element.Properties?.GetValueOrDefault("Name")}"));
        }

        foreach (var e in errors) _output.WriteLine(e);
        Assert.Empty(errors);
    }

    [UiTheory]
    [InlineData("de", "RunnerTray", "Aktualisiert")]
    [InlineData("qps-ploc", "ŔûññéŕŢŕàý", "[Ûþðàţéð")] // the panel's accessible name is pseudo-localized too
    public void Panel_speaks_a_longer_language_with_no_clipped_text(string language, string title, string statusStart)
    {
        var report = Path.Combine(Path.GetTempPath(), $"runnertray-layout-{Guid.NewGuid():N}.txt");
        var panel = Start($"panel --lang {language}", title, layoutReport: report);

        Assert.Equal(new[] { "Panel: ok" }, LayoutReport(report));
        Assert.NotNull(panel.FindFirstDescendant(cf => cf.ByControlType(ControlType.Text)
            .And(new FlaUI.Core.Conditions.PropertyCondition(_automation.PropertyLibrary.Element.Name, statusStart, FlaUI.Core.Definitions.PropertyConditionFlags.MatchSubstring))));
        Assert.Empty(AxeErrors());
    }

    public void Dispose()
    {
        try
        {
            if (_process is { HasExited: false })
            {
                _process.Kill(entireProcessTree: true);
                _process.WaitForExit(5000);
            }
        }
        catch (InvalidOperationException)
        {
        }

        _process?.Dispose();
        _automation.Dispose();
    }
}

using System.Diagnostics;

namespace RunnerTray;

/// <summary>
/// Install location, Start with Windows, and removing RunnerTray completely.
///
/// Installed (Setup.exe, Velopack): %LOCALAPPDATA%\RunnerTray\
///   RunnerTray.exe   stable launcher (survives updates)  ← used for Start with Windows
///   Update.exe       installer, updater and uninstaller
///   current\         the running version
/// Portable: wherever the user extracted the zip.
///
/// Outside the install folder RunnerTray creates: the sign-in in Windows Credential Manager,
/// the Start with Windows registry values (<see cref="StartupEntry"/>), %LOCALAPPDATA%\RunnerTray-data (cache, logs, last data),
/// %APPDATA%\RunnerTray (settings) and the toast notification registration (<see cref="ToastRegistration"/>).
/// <see cref="CleanUp"/> removes them.
/// </summary>
internal static class Uninstall
{
    /// <summary>Folder with Update.exe when installed with Setup.exe, otherwise null.</summary>
    public static string? InstallRoot
    {
        get
        {
            var current = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
            var root = current.Parent;
            return current.Name.Equals("current", StringComparison.OrdinalIgnoreCase)
                   && root is not null
                   && File.Exists(Path.Combine(root.FullName, "Update.exe"))
                ? root.FullName
                : null;
        }
    }

    public static bool Installed => InstallRoot is not null;

    /// <summary>The folder with RunnerTray's programs: the install folder, or the portable folder.</summary>
    public static string AppFolder => InstallRoot ?? AppContext.BaseDirectory;

    /// <summary>The program Start with Windows should run: the stable launcher when installed.</summary>
    public static string LaunchPath =>
        InstallRoot is { } root && File.Exists(Path.Combine(root, "RunnerTray.exe"))
            ? Path.Combine(root, "RunnerTray.exe")
            : Environment.ProcessPath ?? Application.ExecutablePath;

    /// <summary>
    /// Turns Start with Windows on after Setup.exe installs RunnerTray for a new user. Setup.exe over an existing copy,
    /// or a reinstall that kept the settings, keeps the user's choice and the Task Manager mark.
    /// </summary>
    public static void EnableStartupAfterInstall()
    {
        if (StartupEntry.CurrentUser.TurnOnAfterInstall(LaunchPath, File.Exists(AppConfig.FilePath)))
        {
            Log.Info($"Installed: Start with Windows turned on ({LaunchPath}).");
        }
    }

    /// <summary>
    /// If Start with Windows runs a copy that is gone (moved folder) or an old version of this install, point it at
    /// this copy. Another copy that still exists keeps it: a portable or development copy never takes it over.
    /// </summary>
    public static void RepairStartup() => StartupEntry.CurrentUser.Repair(LaunchPath, InstallRoot);

    /// <summary>
    /// Removes everything RunnerTray created outside its install folder. Never throws.
    /// Called by the uninstaller (Settings > Apps) with keepSettings = true, and by the tray menu.
    /// </summary>
    public static void CleanUp(bool keepSettings)
    {
        Try(StartupEntry.CurrentUser.Remove);
        Try(() => AccountSecrets.DeleteAll(new CredentialManagerStore())); // every account's sign-in, also of removed accounts
        Try(() => Toasts.Uninstall(AppFolder));
        Try(() =>
        {
            if (Directory.Exists(DataFolder.Path)) Directory.Delete(DataFolder.Path, recursive: true);
        });
        if (!keepSettings)
        {
            Try(() =>
            {
                if (Directory.Exists(AppConfig.Dir)) Directory.Delete(AppConfig.Dir, recursive: true);
            });
        }
    }

    /// <summary>Asks, cleans up, and starts the uninstaller (installed) or explains the last step (portable).</summary>
    public static void Run()
    {
        using var dialog = new UninstallForm(Installed);
        if (dialog.ShowDialog() != DialogResult.OK)
        {
            return;
        }

        Log.Info($"Uninstall requested from the menu (installed: {Installed}, keep settings: {dialog.KeepSettings}).");
        Log.Enabled = false; // the log folder is about to be deleted
        CleanUp(dialog.KeepSettings);

        if (InstallRoot is { } root)
        {
            // Update.exe stops RunnerTray, removes the app, its shortcuts and its Settings > Apps entry.
            Process.Start(new ProcessStartInfo(Path.Combine(root, "Update.exe"), "--uninstall --silent") { UseShellExecute = false })?.Dispose();
        }
        else
        {
            var folder = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
            MessageBox.Show(
                (dialog.KeepSettings ? Strings.RemovedData : Strings.RemovedDataAndSettings) + "\n\n" +
                Lang.Format(Strings.DeleteFolder, folder),
                Strings.RemovedTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true })?.Dispose();
        }

        Application.Exit();
    }

    private static void Try(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            // Clean-up continues with the next item; leftovers are harmless.
            Log.Warn($"Clean-up step failed: {ex.Message}");
        }
    }
}

/// <summary>Confirms uninstalling, with a choice to keep settings. Standard controls: keyboard and screen reader friendly.</summary>
internal sealed class UninstallForm : Form
{
    private readonly CheckBox _keep = new() { Text = Strings.KeepSettings, AutoSize = true, Checked = true };

    public UninstallForm(bool installed)
    {
        Text = installed ? Strings.UninstallTitle : Strings.RemoveTitle;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Font = new Font(Theme.UiFont, 10f * Theme.TextScale);
        Padding = new Padding(20);
        Icon = AppIcon.Value;

        var text = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(Theme.Scaled(440), 0),
            Text = (installed
                       ? Strings.UninstallText
                       : Strings.RemoveText)
                   + "\n\n" + Strings.AlsoRemoves,
        };
        var revoke = new LinkLabel { AutoSize = true, Text = Strings.RevokeText, MaximumSize = new Size(Theme.Scaled(440), 0), Margin = new Padding(0, 10, 0, 6) };
        var link = revoke.Text.IndexOf(Strings.RevokeLink, StringComparison.Ordinal);
        revoke.LinkArea = link < 0 ? new LinkArea(0, revoke.Text.Length) : new LinkArea(link, Strings.RevokeLink.Length);
        revoke.LinkClicked += (_, _) => Proc.OpenPage("https://github.com/settings/apps/authorizations");
        _keep.Margin = new Padding(0, 8, 0, 8);

        var ok = new Button { Text = installed ? Strings.UninstallButton : Strings.RemoveButtonUninstall, AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = Strings.Cancel, AutoSize = true, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, Margin = new Padding(0, 10, 0, 0) };
        buttons.Controls.AddRange(new Control[] { cancel, ok });
        AcceptButton = ok;
        CancelButton = cancel;

        var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };
        layout.Controls.AddRange(new Control[] { text, revoke, _keep, buttons });
        Controls.Add(layout);
        Shown += (_, _) => cancel.Focus(); // safe default for a destructive action
    }

    public bool KeepSettings => _keep.Checked;
}

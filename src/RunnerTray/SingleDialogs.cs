namespace RunnerTray;

/// <summary>
/// One window of each kind at a time (Settings, Diagnostics, Welcome, sign-in). The tray menu, the panel banner
/// and notifications still work while a dialog is open; a second request brings the open window to the front
/// instead of opening another copy over it.
/// </summary>
internal sealed class SingleDialogs
{
    private readonly Dictionary<string, Form> _open = new(StringComparer.Ordinal);

    /// <summary>True when a window of <paramref name="kind"/> is open; it is brought to the front.</summary>
    public bool BringToFront(string kind)
    {
        if (!_open.TryGetValue(kind, out var form) || form.IsDisposed)
        {
            return false;
        }

        // A dialog opened over it (for example Rules per workflow over Settings) has the keyboard: bring that one.
        var top = Application.OpenForms.Cast<Form>().LastOrDefault(f => f.Modal && f.Visible && f.Enabled) ?? form;
        if (top.WindowState == FormWindowState.Minimized)
        {
            top.WindowState = FormWindowState.Normal;
        }

        top.Activate();
        return true;
    }

    /// <summary>Shows <paramref name="form"/> as the window of <paramref name="kind"/> until it closes.</summary>
    public DialogResult Show(string kind, Form form, IWin32Window? owner = null)
    {
        _open[kind] = form;
        try
        {
            return owner is null ? form.ShowDialog() : form.ShowDialog(owner);
        }
        finally
        {
            _open.Remove(kind);
        }
    }
}

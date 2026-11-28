namespace RunnerTray;

/// <summary>
/// Finds text that does not fit its control: a label, button or check box smaller than its preferred size, a
/// combo box item wider than the box, or a control outside its parent. UI tests set RUNNERTRAY_LAYOUT_REPORT to a
/// file path; the panel and Settings then write what they find there (one line per problem, "ok" when none), so
/// a longer language (German, pseudo-localization) is checked on every Settings tab.
/// </summary>
internal static class LayoutCheck
{
    private const string Variable = "RUNNERTRAY_LAYOUT_REPORT";

    /// <summary>The report file, or null when no UI test asked for one.</summary>
    public static string? ReportPath => Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } path ? path : null;

    /// <summary>The problems of <paramref name="root"/> and every visible control in it, as "window: control: problem".</summary>
    public static List<string> Problems(string window, Control root)
    {
        var problems = new List<string>();
        Check(window, root, problems);
        return problems;
    }

    /// <summary>Adds the problems of one window to the report file.</summary>
    public static void Write(string window, IEnumerable<string> problems)
    {
        if (ReportPath is not { } path)
        {
            return;
        }

        var lines = problems.ToList();
        try
        {
            File.AppendAllLines(path, lines.Count == 0 ? new[] { $"{window}: ok" } : lines);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Layout report not written: {ex.Message}");
        }
    }

    private static void Check(string window, Control control, List<string> problems)
    {
        foreach (Control child in control.Controls)
        {
            if (!child.Visible)
            {
                continue;
            }

            if (Problem(child) is { } problem)
            {
                problems.Add($"{window}: {child.GetType().Name} \"{child.Text}\": {problem}");
            }

            Check(window, child, problems);
        }
    }

    private static string? Problem(Control c)
    {
        if (c is not (Label or ButtonBase or ComboBox or TextBoxBase))
        {
            return null; // containers, lists and painted rows: only the text controls in them are checked
        }

        if (c.Parent is { } parent && parent is not ScrollableControl { AutoScroll: true } && parent.ClientSize.Width > 0
            && (c.Right > parent.ClientSize.Width + 1 || c.Bottom > parent.ClientSize.Height + 1))
        {
            return $"outside its parent ({c.Bounds} in {parent.ClientSize})";
        }

        switch (c)
        {
            case Label { AutoEllipsis: true } ellipsis when ellipsis.Text.Length > 0:
                // One line that ends with "…" when it is too long.
                var line = TextRenderer.MeasureText(ellipsis.Text, ellipsis.Font).Width + ellipsis.Padding.Horizontal;
                return line > ellipsis.Width + 1 ? $"text needs {line} px, has {ellipsis.Width} px" : null;
            case Label or ButtonBase when c.Text.Length > 0:
                // Text that wraps (a maximum width, or a fixed size) must fit in height at its width; other text in both.
                var wraps = c.MaximumSize.Width > 0 || c is Label { AutoSize: false };
                var preferred = c.GetPreferredSize(wraps ? new Size(c.Width, 0) : Size.Empty);
                return (!wraps && preferred.Width > c.Width + 1) || preferred.Height > c.Height + 1
                    ? $"text needs {preferred.Width}×{preferred.Height}, has {c.Width}×{c.Height}"
                    : null;
            case ComboBox combo:
                var room = combo.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 4;
                var widest = combo.Items.Cast<object>().Select(i => TextRenderer.MeasureText(combo.GetItemText(i), combo.Font).Width).DefaultIfEmpty(0).Max();
                return widest > room ? $"an item needs {widest} px, the box has {room} px" : null;
            default:
                return null;
        }
    }
}

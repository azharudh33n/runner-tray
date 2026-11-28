namespace RunnerTray;

/// <summary>
/// Rules per workflow: a list of patterns, each with "Use my settings", "Every result", "Failures only" or
/// "Off". The fields under the list edit the selected rule. Standard controls with system colours, so keyboard,
/// Narrator and high contrast work as in any Windows dialog.
/// </summary>
internal sealed class WorkflowRulesForm : Form
{
    // Words in the list and the combo box, in the order of WorkflowNotify.Values.
    private static readonly string[] NotifyWords = { "Use my settings", "Every result", "Failures only", "Off" };

    private readonly ListView _list = new()
    {
        View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false,
        HeaderStyle = ColumnHeaderStyle.Nonclickable, AccessibleName = "Rules",
    };
    private readonly TextBox _pattern = new() { AccessibleName = "Pattern" };
    private readonly ComboBox _notify = new() { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Notify" };
    private readonly Button _add = new() { Text = "&Add", AutoSize = true };
    private readonly Button _remove = new() { Text = "&Remove", AutoSize = true };
    private readonly Button _up = new() { Text = "Move &up", AutoSize = true };
    private readonly Button _down = new() { Text = "Move &down", AutoSize = true };
    private readonly Button _addMutes = new() { AutoSize = true };
    private readonly Label _status = new() { AutoSize = true, ForeColor = SystemColors.GrayText, AccessibleRole = AccessibleRole.StaticText };
    private readonly List<string> _mutes;
    private bool _syncing;

    /// <param name="rules">The rules now.</param>
    /// <param name="mutedWorkflows">The Mute workflows list now; "Add muted workflows as rules" moves them into the rules.</param>
    public WorkflowRulesForm(IEnumerable<WorkflowRule> rules, IEnumerable<string> mutedWorkflows)
    {
        _mutes = mutedWorkflows.ToList();
        Text = "Rules per workflow - RunnerTray";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Font = new Font("Segoe UI", 9.5f * Theme.TextScale);
        Padding = new Padding(16);
        Icon = AppIcon.Value;

        var intro = new Label
        {
            Text = "Choose which results notify for a workflow or repository. The most specific pattern wins; "
                + "for equal patterns, the first in the list. Mute people, Mute bots, Run events, pause and quiet still apply.",
            AutoSize = true, MaximumSize = new Size(Theme.Scaled(520), 0), Margin = new Padding(0, 0, 0, 8),
        };

        _list.Columns.Add("Pattern", Theme.Scaled(330));
        _list.Columns.Add("Notify", Theme.Scaled(170));
        _list.Size = new Size(Theme.Scaled(520), Theme.Scaled(200));
        _list.AccessibleDescription = "Select a rule to change it with the fields below.";
        foreach (var rule in WorkflowRules.Clean(rules))
        {
            _list.Items.Add(Item(rule));
        }

        _notify.Items.AddRange(NotifyWords);
        var fields = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 8, 0, 0) };
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Theme.Scaled(400)));
        void Field(string label, Control field)
        {
            fields.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 12, 6) });
            field.Dock = DockStyle.Fill;
            fields.Controls.Add(field);
        }

        Field("&Pattern:", _pattern);
        Field("&Notify:", _notify);
        _pattern.AccessibleDescription = "owner/repo/Workflow name, repo/Workflow name, */Workflow name, owner/repo or repo. Case does not matter.";
        _notify.AccessibleDescription = "Every result: started, failed, failed again, fixed and passed. Failures only: failed, failed again and fixed.";
        var hint = new Label
        {
            Text = "Pattern: owner/repo/Workflow name, repo/Workflow name, */Workflow name, owner/repo or repo.\n"
                + "Every result: started, failed, failed again, fixed, passed. Failures only: failed, failed again, fixed.",
            AutoSize = true, ForeColor = SystemColors.GrayText, MaximumSize = new Size(Theme.Scaled(520), 0), Margin = new Padding(0, 2, 0, 6),
        };

        var edit = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 4, 0, 0) };
        edit.Controls.AddRange(new Control[] { _add, _remove, _up, _down });
        _add.AccessibleDescription = "Adds a rule and moves to its pattern.";
        _add.Click += (_, _) => AddRule();
        _remove.Click += (_, _) => RemoveRule();
        _up.Click += (_, _) => MoveRule(-1);
        _down.Click += (_, _) => MoveRule(1);

        var panel = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };
        panel.Controls.Add(intro);
        panel.Controls.Add(_list);
        panel.Controls.Add(edit);
        panel.Controls.Add(fields);
        panel.Controls.Add(hint);

        if (_mutes.Count > 0)
        {
            _addMutes.Text = $"Add &muted workflows as rules ({_mutes.Count})";
            _addMutes.AccessibleDescription = "Each muted workflow becomes an Off rule and the Mute workflows list is emptied. Notifications stay the same.";
            _addMutes.Margin = new Padding(0, 6, 0, 0);
            _addMutes.Click += (_, _) => AddMutes();
            panel.Controls.Add(_addMutes);
        }

        panel.Controls.Add(_status);

        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, Margin = new Padding(0, 12, 0, 0) };
        var ok = new Button { Text = "OK", AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        buttons.Controls.AddRange(new Control[] { cancel, ok });
        panel.Controls.Add(buttons);
        AcceptButton = ok;
        CancelButton = cancel;
        Controls.Add(panel);

        _list.SelectedIndexChanged += (_, _) => ShowSelected();
        _list.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Delete)
            {
                RemoveRule();
                e.Handled = true;
            }
        };
        _pattern.TextChanged += (_, _) => EditSelected();
        _notify.SelectedIndexChanged += (_, _) => EditSelected();

        if (_list.Items.Count > 0)
        {
            _list.Items[0].Selected = true;
            _list.Items[0].Focused = true;
        }

        ShowSelected();
        ActiveControl = _list.Items.Count > 0 ? _list : _add;
    }

    /// <summary>True when "Add muted workflows as rules" was used: the caller empties the Mute workflows list.</summary>
    public bool MutesAdded { get; private set; }

    /// <summary>The rules in list order, cleaned (no empty patterns, one rule per pattern).</summary>
    public List<WorkflowRule> Rules => WorkflowRules.Clean(_list.Items.Cast<ListViewItem>().Select(i => (WorkflowRule)i.Tag!));

    private static ListViewItem Item(WorkflowRule rule)
    {
        var item = new ListViewItem(new[] { rule.Pattern, Words(rule.Notify) }) { Tag = rule };
        return item;
    }

    private static string Words(string notify) => NotifyWords[Math.Max(0, WorkflowNotify.Values.ToList().IndexOf(WorkflowNotify.Normalize(notify)))];

    private ListViewItem? Selected => _list.SelectedItems.Count > 0 ? _list.SelectedItems[0] : null;

    /// <summary>Puts the selected rule in the fields and turns the buttons on or off.</summary>
    private void ShowSelected()
    {
        _syncing = true;
        var item = Selected;
        var rule = item?.Tag as WorkflowRule;
        _pattern.Text = rule?.Pattern ?? "";
        _notify.SelectedIndex = rule is null ? -1 : WorkflowNotify.Values.ToList().IndexOf(WorkflowNotify.Normalize(rule.Notify));
        _pattern.Enabled = _notify.Enabled = _remove.Enabled = item is not null;
        _up.Enabled = item is not null && item.Index > 0;
        _down.Enabled = item is not null && item.Index < _list.Items.Count - 1;
        _status.Text = _list.Items.Count == 0
            ? "No rules. Every workflow uses your settings on the Notifications tab."
            : $"{_list.Items.Count} rule{(_list.Items.Count == 1 ? "" : "s")}.";
        _syncing = false;
    }

    /// <summary>The fields change the selected rule as the user types.</summary>
    private void EditSelected()
    {
        if (_syncing || Selected is not { Tag: WorkflowRule rule } item)
        {
            return;
        }

        rule.Pattern = _pattern.Text.Trim();
        rule.Notify = WorkflowNotify.Values[Math.Max(0, _notify.SelectedIndex)];
        item.SubItems[0].Text = rule.Pattern;
        item.SubItems[1].Text = Words(rule.Notify);
    }

    private void AddRule()
    {
        if (_list.Items.Count >= WorkflowRules.Max)
        {
            _status.Text = $"At most {WorkflowRules.Max} rules.";
            return;
        }

        var item = Item(new WorkflowRule("", WorkflowNotify.All));
        _list.Items.Add(item);
        Select(item);
        _pattern.Focus();
    }

    private void RemoveRule()
    {
        if (Selected is not { } item)
        {
            return;
        }

        var index = item.Index;
        _list.Items.Remove(item);
        if (_list.Items.Count > 0)
        {
            Select(_list.Items[Math.Min(index, _list.Items.Count - 1)]);
            _list.Focus();
        }
        else
        {
            ShowSelected();
            _add.Focus();
        }
    }

    private void MoveRule(int step)
    {
        if (Selected is not { } item)
        {
            return;
        }

        var index = item.Index + step;
        if (index < 0 || index >= _list.Items.Count)
        {
            return;
        }

        var focused = ActiveControl;
        _list.Items.Remove(item);
        _list.Items.Insert(index, item);
        Select(item);

        // At the first or last place the button turns off; keep the focus on a button that works.
        if (focused is Button { Enabled: false })
        {
            (step < 0 ? _down : _up).Focus();
        }
    }

    private void AddMutes()
    {
        var rules = WorkflowRules.AddMutes(_list.Items.Cast<ListViewItem>().Select(i => (WorkflowRule)i.Tag!), _mutes);
        _list.Items.Clear();
        foreach (var rule in WorkflowRules.Clean(rules))
        {
            _list.Items.Add(Item(rule));
        }

        MutesAdded = true;
        _addMutes.Enabled = false;
        if (_list.Items.Count > 0) Select(_list.Items[0]);
        _list.Focus();
        _status.Text = $"{_mutes.Count} muted workflow{(_mutes.Count == 1 ? " is" : "s are")} now Off rules. Select OK, then Save.";
    }

    private void Select(ListViewItem item)
    {
        _list.SelectedItems.Clear();
        item.Selected = true;
        item.Focused = true;
        item.EnsureVisible();
        ShowSelected();
    }
}

namespace Backdrop.Host;

/// <summary>Settings → "Usage limits" tab: a list of rules and an editor for the selected one.
/// Edits a working copy; nothing changes until Save.</summary>
internal sealed partial class SettingsForm
{
    private readonly List<UsageRule> _rules = [];
    private ListView _ruleList = null!;
    private TableLayoutPanel _ruleEditor = null!;
    private ComboBox _ruleApp = null!;
    private ComboBox _ruleKind = null!;
    private NumericUpDown _ruleMinutes = null!;
    private CheckBox[] _ruleDays = null!;
    private DateTimePicker _ruleStart = null!;
    private DateTimePicker _ruleEnd = null!;
    private CheckBox _ruleEnabled = null!;
    private Control[] _limitRow = null!;
    private Control[] _scheduleRows = null!;
    private bool _loadingRule;

    private static readonly string[] s_kindNames = ["Daily time limit", "Blocked during hours", "Always blocked"];

    private Control BuildRulesPanel(IEnumerable<UsageRule> rules, IReadOnlyList<(string Exe, string DisplayName)> knownApps)
    {
        _rules.AddRange(rules.Select(r => r.Clone()));

        _ruleList = new ListView
        {
            View = View.Details,
            FullRowSelect = true,
            MultiSelect = false,
            HideSelection = false,
            Width = 540,
            Height = 170,
        };
        _ruleList.Columns.Add("App", 170);
        _ruleList.Columns.Add("Rule", 150);
        _ruleList.Columns.Add("Details", 190);
        _ruleList.SelectedIndexChanged += (_, _) => LoadRuleEditor();

        var add = new Button { Text = "Add rule", AutoSize = true };
        var remove = new Button { Text = "Remove", AutoSize = true };
        add.Click += (_, _) => AddRule();
        remove.Click += (_, _) => RemoveRule();
        var listButtons = new FlowLayoutPanel { AutoSize = true };
        listButtons.Controls.AddRange([add, remove]);

        // Editable combo: pick an app seen recently or type any exe name.
        _ruleApp = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, Width = 300 };
        foreach (var (exe, name) in knownApps.Where(a => !ProcessIdentity.IsProtected(a.Exe)))
        {
            _ruleApp.Items.Add(exe);
        }

        _tips.SetToolTip(_ruleApp, "Executable name, e.g. steam.exe. The list shows apps Backdrop has seen recently.");
        _ruleKind = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
        _ruleKind.Items.AddRange(s_kindNames);
        _ruleMinutes = new NumericUpDown { Minimum = 1, Maximum = 24 * 60, Width = 90 };
        _ruleDays = Enumerable.Range(1, 7)
            .Select(i => (DayOfWeek)(i % 7)) // Monday first
            .Select(d => new CheckBox
            {
                Text = System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.AbbreviatedDayNames[(int)d],
                Tag = d,
                AutoSize = true,
            })
            .ToArray();
        _ruleStart = TimePicker();
        _ruleEnd = TimePicker();
        _ruleEnabled = new CheckBox { Text = "Enabled", AutoSize = true };

        var days = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty };
        days.Controls.AddRange(_ruleDays);
        var hours = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty };
        hours.Controls.AddRange([_ruleStart, new Label { Text = "to", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(6, 6, 6, 0) }, _ruleEnd]);

        _ruleEditor = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Margin = new Padding(0, 8, 0, 0) };
        Control[] Row(string label, Control editor)
        {
            var l = new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left };
            _ruleEditor.Controls.Add(l);
            _ruleEditor.Controls.Add(editor);
            return [l, editor];
        }

        Row("App:", _ruleApp);
        Row("Rule:", _ruleKind);
        _limitRow = Row("Minutes per day:", _ruleMinutes);
        _scheduleRows = [.. Row("Days:", days), .. Row("Hours:", hours)];
        Row("", _ruleEnabled);

        _ruleApp.TextChanged += (_, _) => EditRule(r => r.Exe = _ruleApp.Text.Trim());
        _ruleKind.SelectedIndexChanged += (_, _) => EditRule(r => r.Kind = (RuleKind)_ruleKind.SelectedIndex);
        _ruleMinutes.ValueChanged += (_, _) => EditRule(r => r.DailyMinutes = (int)_ruleMinutes.Value);
        foreach (var box in _ruleDays)
        {
            box.CheckedChanged += (_, _) => EditRule(r =>
                r.Days = _ruleDays.Where(b => b.Checked).Select(b => (DayOfWeek)b.Tag!).ToList());
        }

        _ruleStart.ValueChanged += (_, _) => EditRule(r => r.Start = _ruleStart.Value.ToString("HH:mm"));
        _ruleEnd.ValueChanged += (_, _) => EditRule(r => r.End = _ruleEnd.Value.ToString("HH:mm"));
        _ruleEnabled.CheckedChanged += (_, _) => EditRule(r => r.Enabled = _ruleEnabled.Checked);

        var panel = new TableLayoutPanel { ColumnCount = 1, AutoSize = true };
        panel.Controls.Add(new Label
        {
            Text = "Limit or block apps. When a rule is broken: a notification, then the app is minimized " +
                   $"after {Enforcer.Grace.TotalSeconds:0} s, then a block screen for the rest of the day. " +
                   "System processes (Explorer etc.) can't be blocked.",
            AutoSize = true,
            MaximumSize = new Size(540, 0),
            Margin = new Padding(3, 3, 3, 8),
        });
        panel.Controls.Add(_ruleList);
        panel.Controls.Add(listButtons);
        panel.Controls.Add(_ruleEditor);

        RefreshRuleList();
        LoadRuleEditor();
        return panel;
    }

    private static DateTimePicker TimePicker() => new()
    {
        Format = DateTimePickerFormat.Custom,
        CustomFormat = "HH:mm",
        ShowUpDown = true,
        Width = 80,
    };

    private UsageRule? SelectedRule =>
        _ruleList.SelectedIndices.Count == 1 ? _rules[_ruleList.SelectedIndices[0]] : null;

    private void AddRule()
    {
        _rules.Add(new UsageRule());
        RefreshRuleList();
        _ruleList.Items[^1].Selected = true;
        _ruleApp.Focus();
    }

    private void RemoveRule()
    {
        if (_ruleList.SelectedIndices.Count == 1)
        {
            _rules.RemoveAt(_ruleList.SelectedIndices[0]);
            RefreshRuleList();
            LoadRuleEditor();
        }
    }

    private void RefreshRuleList()
    {
        int selected = _ruleList.SelectedIndices.Count == 1 ? _ruleList.SelectedIndices[0] : -1;
        _ruleList.BeginUpdate();
        _ruleList.Items.Clear();
        foreach (var r in _rules)
        {
            var item = new ListViewItem([r.Exe.Length > 0 ? r.Exe : "(choose an app)", s_kindNames[(int)r.Kind], r.Describe()]);
            if (!r.Enabled)
            {
                item.ForeColor = SystemColors.GrayText;
            }

            _ruleList.Items.Add(item);
        }

        if (selected >= 0 && selected < _ruleList.Items.Count)
        {
            _ruleList.Items[selected].Selected = true;
        }

        _ruleList.EndUpdate();
    }

    private void LoadRuleEditor()
    {
        var rule = SelectedRule;
        _ruleEditor.Enabled = rule is not null;
        rule ??= new UsageRule();

        _loadingRule = true;
        _ruleApp.Text = rule.Exe;
        _ruleKind.SelectedIndex = (int)rule.Kind;
        _ruleMinutes.Value = Math.Clamp(rule.DailyMinutes, (int)_ruleMinutes.Minimum, (int)_ruleMinutes.Maximum);
        foreach (var box in _ruleDays)
        {
            box.Checked = rule.Days.Contains((DayOfWeek)box.Tag!);
        }

        _ruleStart.Value = DateTime.Today + (RulesEngine.TryParse(rule.Start, out var s) ? s : TimeSpan.FromHours(9));
        _ruleEnd.Value = DateTime.Today + (RulesEngine.TryParse(rule.End, out var e) ? e : TimeSpan.FromHours(17));
        _ruleEnabled.Checked = rule.Enabled;
        _loadingRule = false;
        ShowRuleFields(rule.Kind);
    }

    private void EditRule(Action<UsageRule> change)
    {
        if (_loadingRule || SelectedRule is not { } rule)
        {
            return;
        }

        change(rule);
        ShowRuleFields(rule.Kind);
        // Update the row text in place (rebuilding the list would steal focus from the editor).
        var item = _ruleList.Items[_ruleList.SelectedIndices[0]];
        item.SubItems[0].Text = rule.Exe.Length > 0 ? rule.Exe : "(choose an app)";
        item.SubItems[1].Text = s_kindNames[(int)rule.Kind];
        item.SubItems[2].Text = rule.Describe();
        item.ForeColor = rule.Enabled ? SystemColors.WindowText : SystemColors.GrayText;
    }

    private void ShowRuleFields(RuleKind kind)
    {
        foreach (var c in _limitRow)
        {
            c.Visible = kind == RuleKind.Limit;
        }

        foreach (var c in _scheduleRows)
        {
            c.Visible = kind == RuleKind.Schedule;
        }
    }

    /// <summary>Validates and normalises the working rules; reports the first problem.</summary>
    private bool TryCollectRules(out List<UsageRule> rules)
    {
        rules = [];
        for (int i = 0; i < _rules.Count; i++)
        {
            var r = _rules[i].Clone();
            string exe = r.Exe.Trim().ToLowerInvariant();
            // Accept "steam" as well as "steam.exe"; a path is reduced to its file name.
            exe = Path.GetFileName(exe);
            if (exe.Length > 0 && !exe.EndsWith(".exe", StringComparison.Ordinal))
            {
                exe += ".exe";
            }

            string? problem = exe.Length == 0 ? "Choose an app for every rule (or remove the empty one)."
                : ProcessIdentity.IsProtected(exe) ? $"{exe} is a system process and can't be limited or blocked."
                : r.Kind == RuleKind.Schedule && r.Days.Count == 0 ? $"Pick at least one day for the {exe} schedule."
                : r.Kind == RuleKind.Schedule && r.Start == r.End ? $"The {exe} schedule needs different start and end times."
                : null;
            if (problem is not null)
            {
                _ruleList.Items[i].Selected = true;
                MessageBox.Show(this, problem, "Backdrop", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }

            r.Exe = exe;
            rules.Add(r);
        }

        return true;
    }
}

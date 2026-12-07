namespace Backdrop.Host;

/// <summary>
/// Settings window. Unlike every other Backdrop window this is a normal top-level window (taskbar
/// button, Alt-Tab) while open. Phase 2: monitor selection only.
/// </summary>
internal sealed class SettingsForm : Form
{
    private readonly AppConfig _config;
    private readonly RadioButton _allRadio;
    private readonly RadioButton _selectedRadio;
    private readonly CheckedListBox _monitorList;

    public SettingsForm(AppConfig config, IReadOnlyList<MonitorInfo> monitors)
    {
        _config = config;
        Text = "Backdrop Settings";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        // Normal (non-wallpaper) window: let WinForms scale it with the monitor's DPI.
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);

        _allRadio = new RadioButton { Text = "All monitors", AutoSize = true };
        _selectedRadio = new RadioButton { Text = "Only these monitors:", AutoSize = true };
        _monitorList = new CheckedListBox
        {
            CheckOnClick = true,
            IntegralHeight = false,
            Width = 520,
            Height = 120,
            Margin = new Padding(20, 3, 3, 3),
        };
        _selectedRadio.CheckedChanged += (_, _) => _monitorList.Enabled = _selectedRadio.Checked;

        var save = new Button { Text = "Save", AutoSize = true, DialogResult = DialogResult.None };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        save.Click += (_, _) => SaveAndClose();
        cancel.Click += (_, _) => Close();
        AcceptButton = save;
        CancelButton = cancel;

        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 12, 0, 0),
        };
        buttons.Controls.AddRange([cancel, save]);

        var layout = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, Dock = DockStyle.Fill };
        layout.Controls.Add(new Label { Text = "Show the Backdrop wallpaper on:", AutoSize = true, Margin = new Padding(3, 3, 3, 8) });
        layout.Controls.Add(_allRadio);
        layout.Controls.Add(_selectedRadio);
        layout.Controls.Add(_monitorList);
        layout.Controls.Add(new Label
        {
            Text = $"Open this window: {config.Hotkey}  (change \"hotkey\" in {ConfigStore.FilePath})",
            AutoSize = true,
            MaximumSize = new Size(540, 0),
            Margin = new Padding(3, 12, 3, 3),
            ForeColor = SystemColors.GrayText,
        });
        layout.Controls.Add(buttons);
        Controls.Add(layout);

        bool all = config.Monitors.Mode == MonitorMode.All;
        _allRadio.Checked = all;
        _selectedRadio.Checked = !all;
        _monitorList.Enabled = !all;

        // In "all" mode with nothing selected yet, pre-tick every monitor so switching to
        // "only these" starts from what the user currently sees.
        var initial = all && config.Monitors.Selected.Count == 0
            ? monitors.Select(m => m.Id)
            : config.Monitors.Selected;
        Populate(monitors, new HashSet<string>(initial, StringComparer.OrdinalIgnoreCase));
    }

    public event EventHandler<AppConfig>? Saved;

    /// <summary>Called after a display change while the window is open; keeps the user's ticks.</summary>
    public void RefreshMonitors(IReadOnlyList<MonitorInfo> monitors)
    {
        if (IsDisposed)
        {
            return;
        }

        Populate(monitors, CheckedIds());
    }

    private void Populate(IReadOnlyList<MonitorInfo> monitors, HashSet<string> checkedIds)
    {
        _monitorList.BeginUpdate();
        _monitorList.Items.Clear();
        foreach (var m in monitors)
        {
            _monitorList.Items.Add(new Entry(m.Id, m.Describe()), checkedIds.Contains(m.Id));
        }

        // Selected monitors that aren't plugged in right now stay listed (and selected), so the
        // choice survives undocking.
        foreach (string id in checkedIds.Where(id => monitors.All(m => !string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase))))
        {
            _monitorList.Items.Add(new Entry(id, $"(disconnected) {ShortId(id)}"), true);
        }

        _monitorList.EndUpdate();
    }

    private HashSet<string> CheckedIds() =>
        new(_monitorList.CheckedItems.Cast<Entry>().Select(e => e.Id), StringComparer.OrdinalIgnoreCase);

    private void SaveAndClose()
    {
        var updated = new AppConfig
        {
            Version = _config.Version,
            Hotkey = _config.Hotkey,
            Monitors = new MonitorSelection
            {
                Mode = _allRadio.Checked ? MonitorMode.All : MonitorMode.Selected,
                Selected = CheckedIds().ToList(),
            },
        };
        Saved?.Invoke(this, updated);
        Close();
    }

    // Device-interface paths are long (\\?\DISPLAY#GSM5B09#5&2a…#{guid}); show the model part.
    private static string ShortId(string id)
    {
        var parts = id.Split('#');
        return parts.Length > 1 ? parts[1] : id;
    }

    private sealed record Entry(string Id, string Text)
    {
        public override string ToString() => Text;
    }
}

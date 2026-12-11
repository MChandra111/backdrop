using System.Text.Json;

namespace Backdrop.Host;

/// <summary>One widget enabled on a monitor, with its edited settings.</summary>
internal sealed record WidgetChoice(string WidgetId, Dictionary<string, JsonElement> Settings);

/// <summary>What the Settings dialog changed. Widgets: monitor id → enabled widgets.</summary>
internal sealed record SettingsResult(
    MonitorSelection Monitors, Dictionary<string, List<WidgetChoice>> Widgets, List<UsageRule> Rules,
    BreakSettings Breaks, AppearanceSettings Appearance, List<FolderSlot> Folders,
    StargazingSettings Stargazing);

/// <summary>
/// Settings window. Unlike every other Backdrop window this is a normal top-level window (taskbar
/// button, Alt-Tab) while open. Section "Wallpaper": monitor selection + per-monitor widgets and their
/// settings. Section "Usage limits": per-app rules (SettingsForm.Rules.cs). Sections are picked from
/// a side nav rather than a TabControl, whose tab strip can't be drawn dark on Windows 10.
/// </summary>
internal sealed partial class SettingsForm : Form
{
    private readonly AppConfig _config;
    private readonly RadioButton _allRadio;
    private readonly RadioButton _selectedRadio;
    private readonly CheckedListBox _monitorList;
    private readonly WidgetCatalog _catalog;
    private readonly ComboBox _widgetMonitor;
    private readonly CheckedListBox _widgetList;
    private readonly TableLayoutPanel _widgetSettings;
    // Working copy edited by the dialog: monitor id → (widget id → settings). Applied on Save only.
    private readonly Dictionary<string, Dictionary<string, Dictionary<string, JsonElement>>> _widgets =
        new(StringComparer.OrdinalIgnoreCase);
    private bool _populatingWidgets;
    private readonly ToolTip _tips = new();

    public SettingsForm(AppConfig config, WidgetCatalog catalog, IReadOnlyList<MonitorInfo> monitors,
        IReadOnlyList<(string Exe, string DisplayName)> knownApps)
    {
        _config = config;
        _catalog = catalog;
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
        Theme.Primary(save);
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

        var layout = new TableLayoutPanel { ColumnCount = 1, AutoSize = true };
        layout.Controls.Add(new Label { Text = "Show the Backdrop wallpaper on:", AutoSize = true, Margin = new Padding(3, 3, 3, 8) });
        layout.Controls.Add(_allRadio);
        layout.Controls.Add(_selectedRadio);
        layout.Controls.Add(_monitorList);
        _widgetMonitor = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 520 };
        _widgetList = new CheckedListBox { CheckOnClick = true, IntegralHeight = false, Width = 520, Height = 100 };
        _widgetSettings = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Width = 520 };
        _widgetMonitor.SelectedIndexChanged += (_, _) => ShowWidgetsForMonitor();
        _widgetList.ItemCheck += OnWidgetChecked;
        _widgetList.SelectedIndexChanged += (_, _) => ShowWidgetSettings();

        layout.Controls.Add(new Label { Text = "Widgets on:", AutoSize = true, Margin = new Padding(3, 16, 3, 4) });
        layout.Controls.Add(_widgetMonitor);
        layout.Controls.Add(_widgetList);
        layout.Controls.Add(new Label
        {
            Text = "Select a widget to edit its settings. Move/resize widgets with \"Edit layout\" on the wallpaper.",
            AutoSize = true,
            MaximumSize = new Size(540, 0),
            ForeColor = SystemColors.GrayText,
        });
        layout.Controls.Add(_widgetSettings);
        layout.Controls.Add(new Label
        {
            Text = $"Open this window: {config.Hotkey}  (change \"hotkey\" in {ConfigStore.FilePath})",
            AutoSize = true,
            MaximumSize = new Size(540, 0),
            Margin = new Padding(3, 12, 3, 3),
            ForeColor = SystemColors.GrayText,
        });

        // Pages share one fixed-size host (they can't auto-size to each other); each scrolls.
        var pages = new Panel { Size = new Size(600, 660), Margin = Padding.Empty };
        var wallpaperPage = new Panel { AutoScroll = true, Padding = new Padding(8), Dock = DockStyle.Fill };
        wallpaperPage.Controls.Add(layout);
        var rulesPage = new Panel { AutoScroll = true, Padding = new Padding(8), Dock = DockStyle.Fill, Visible = false };
        rulesPage.Controls.Add(BuildRulesPanel(config.Rules, knownApps));
        var breaksPage = new Panel { AutoScroll = true, Padding = new Padding(8), Dock = DockStyle.Fill, Visible = false };
        breaksPage.Controls.Add(BuildBreaksPanel(config.Breaks));
        var lookPage = new Panel { AutoScroll = true, Padding = new Padding(8), Dock = DockStyle.Fill, Visible = false };
        lookPage.Controls.Add(BuildLookPanel(config.Appearance));
        var foldersPage = new Panel { AutoScroll = true, Padding = new Padding(8), Dock = DockStyle.Fill, Visible = false };
        foldersPage.Controls.Add(BuildFoldersPanel(config.Folders));
        var skyPage = new Panel { AutoScroll = true, Padding = new Padding(8), Dock = DockStyle.Fill, Visible = false };
        skyPage.Controls.Add(BuildStargazingPanel(config.Stargazing));
        pages.Controls.AddRange([wallpaperPage, foldersPage, rulesPage, breaksPage, skyPage, lookPage]);

        var nav = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 12, 0) };
        nav.Controls.Add(new Label { Text = "Backdrop", AutoSize = true, Font = Theme.Ui(13f, FontStyle.Bold), ForeColor = Theme.Accent, Margin = new Padding(4, 6, 3, 14) });
        nav.Controls.Add(NavButton("Wallpaper", wallpaperPage, selected: true));
        nav.Controls.Add(NavButton("Folders", foldersPage, selected: false));
        nav.Controls.Add(NavButton("Usage limits", rulesPage, selected: false));
        nav.Controls.Add(NavButton("Breaks", breaksPage, selected: false));
        nav.Controls.Add(NavButton("Stargazing", skyPage, selected: false));
        nav.Controls.Add(NavButton("Look", lookPage, selected: false));

        var outer = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill };
        outer.Controls.Add(nav, 0, 0);
        outer.Controls.Add(pages, 1, 0);
        outer.Controls.Add(buttons, 0, 1);
        outer.SetColumnSpan(buttons, 2);
        Controls.Add(outer);
        Theme.ApplyWindow(this);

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
        PopulateWidgetMonitors(monitors);
    }

    public event EventHandler<SettingsResult>? Saved;

    /// <summary>The mood changed while this window is open (Auto crossed day/dusk): recolour it.</summary>
    public void Retheme()
    {
        if (!IsDisposed)
        {
            Theme.Retheme(this);
        }
    }

    /// <summary>Called after a display change while the window is open; keeps the user's ticks.</summary>
    public void RefreshMonitors(IReadOnlyList<MonitorInfo> monitors)
    {
        if (IsDisposed)
        {
            return;
        }

        Populate(monitors, CheckedIds());
        PopulateWidgetMonitors(monitors);
    }

    private void PopulateWidgetMonitors(IReadOnlyList<MonitorInfo> monitors)
    {
        string? current = (_widgetMonitor.SelectedItem as Entry)?.Id;
        _widgetMonitor.Items.Clear();
        foreach (var m in monitors)
        {
            if (!_widgets.ContainsKey(m.Id))
            {
                // Start from the saved layout (or what the monitor would get by default).
                var layout = _config.FindLayout(m.Id) ?? _catalog.DefaultLayout();
                _widgets[m.Id] = layout.Widgets
                    .Where(p => _catalog.Find(p.WidgetId) is not null)
                    .GroupBy(p => p.WidgetId)
                    .ToDictionary(g => g.Key, g => new Dictionary<string, JsonElement>(g.First().Settings), StringComparer.Ordinal);
            }

            _widgetMonitor.Items.Add(new Entry(m.Id, m.Describe()));
        }

        int index = _widgetMonitor.Items.Cast<Entry>().ToList().FindIndex(e => e.Id == current);
        if (_widgetMonitor.Items.Count > 0)
        {
            _widgetMonitor.SelectedIndex = Math.Max(index, 0);
        }
    }

    private Dictionary<string, Dictionary<string, JsonElement>>? CurrentWidgets =>
        _widgetMonitor.SelectedItem is Entry e ? _widgets[e.Id] : null;

    private void ShowWidgetsForMonitor()
    {
        if (CurrentWidgets is not { } enabled)
        {
            return;
        }

        _populatingWidgets = true;
        _widgetList.BeginUpdate();
        _widgetList.Items.Clear();
        foreach (var m in _catalog.All.OrderBy(m => m.Name, StringComparer.CurrentCulture))
        {
            _widgetList.Items.Add(new Entry(m.Id, m.Name), enabled.ContainsKey(m.Id));
        }

        _widgetList.EndUpdate();
        _populatingWidgets = false;
        ShowWidgetSettings();
    }

    private void OnWidgetChecked(object? sender, ItemCheckEventArgs e)
    {
        if (_populatingWidgets || CurrentWidgets is not { } enabled || _widgetList.Items[e.Index] is not Entry entry)
        {
            return;
        }

        if (e.NewValue == CheckState.Checked)
        {
            enabled.TryAdd(entry.Id, []);
        }
        else
        {
            enabled.Remove(entry.Id);
        }

        // ItemCheck fires before the check state changes; rebuild the editor afterwards.
        BeginInvoke(ShowWidgetSettings);
    }

    /// <summary>Builds a simple editor from the selected widget's manifest settings schema.</summary>
    private void ShowWidgetSettings()
    {
        _widgetSettings.SuspendLayout();
        foreach (Control c in _widgetSettings.Controls.Cast<Control>().ToList())
        {
            c.Dispose();
        }

        _widgetSettings.Controls.Clear();
        _widgetSettings.RowCount = 0;

        if (_widgetList.SelectedItem is Entry entry && _catalog.Find(entry.Id) is { } manifest
            && CurrentWidgets is { } enabled && enabled.TryGetValue(entry.Id, out var values))
        {
            foreach (var spec in manifest.Settings)
            {
                JsonElement value = values.TryGetValue(spec.Key, out var v) ? v : spec.Default;
                var label = new Label { Text = spec.Label.Length > 0 ? spec.Label : spec.Key, AutoSize = true, Anchor = AnchorStyles.Left };
                Control editor = CreateEditor(spec, value, newValue => values[spec.Key] = newValue);
                if (spec.Help is { Length: > 0 } help)
                {
                    _tips.SetToolTip(editor, help);
                }

                _widgetSettings.Controls.Add(label);
                _widgetSettings.Controls.Add(editor);
            }

            if (manifest.Settings.Count == 0)
            {
                _widgetSettings.Controls.Add(new Label { Text = $"{manifest.Name} has no settings.", AutoSize = true, ForeColor = SystemColors.GrayText });
            }
        }

        _widgetSettings.ResumeLayout();
    }

    private static Control CreateEditor(WidgetSettingSpec spec, JsonElement value, Action<JsonElement> changed)
    {
        switch (spec.Type)
        {
            case "boolean":
            {
                var box = new CheckBox { Checked = value.ValueKind == JsonValueKind.True, AutoSize = true };
                box.CheckedChanged += (_, _) => changed(JsonSerializer.SerializeToElement(box.Checked));
                return box;
            }

            case "number":
            {
                var num = new NumericUpDown { Minimum = -1_000_000, Maximum = 1_000_000, DecimalPlaces = 0, Width = 120 };
                num.Value = value.ValueKind == JsonValueKind.Number ? Math.Clamp(value.GetDecimal(), num.Minimum, num.Maximum) : 0;
                num.ValueChanged += (_, _) => changed(JsonSerializer.SerializeToElement(num.Value));
                return num;
            }

            default:
            {
                var text = new TextBox { Text = value.ValueKind == JsonValueKind.String ? value.GetString() : "", Width = 360 };
                text.TextChanged += (_, _) => changed(JsonSerializer.SerializeToElement(text.Text));
                return text;
            }
        }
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

    /// <summary>
    /// A section button in the side nav: radio buttons in one container are mutually exclusive, and
    /// Appearance.Button draws them as flat toggles. The checked one gets an accent bar.
    /// </summary>
    private static RadioButton NavButton(string text, Control page, bool selected)
    {
        var button = new RadioButton
        {
            Text = text,
            Tag = Theme.NavTag,
            Appearance = Appearance.Button,
            FlatStyle = FlatStyle.Flat,
            TextAlign = ContentAlignment.MiddleLeft,
            Size = new Size(150, 34),
            Padding = new Padding(12, 0, 0, 0),
            Margin = new Padding(0, 0, 0, 2),
            Font = Theme.Ui(10f),
            Cursor = Cursors.Hand,
            BackColor = Theme.Bg,
            ForeColor = Theme.Ink2,
        };
        button.FlatAppearance.BorderSize = 0;
        button.CheckedChanged += (_, _) =>
        {
            page.Visible = button.Checked;
            button.Invalidate();
        };
        button.MouseEnter += (_, _) => button.Invalidate();
        button.MouseLeave += (_, _) => button.Invalidate();
        // Painted over the flat toggle: a rounded pill, tinted when selected (WinForms can't round).
        button.Paint += (_, e) =>
        {
            var p = Theme.Current;
            bool hover = button.ClientRectangle.Contains(button.PointToClient(Cursor.Position));
            e.Graphics.Clear(button.Parent?.BackColor ?? p.Bg);
            if (button.Checked || hover)
            {
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using var path = Theme.RoundedRect(new RectangleF(0, 0, button.Width - 1, button.Height - 1), button.Height / 2f);
                using var fill = new SolidBrush(button.Checked ? p.AccentSoft : p.Hover);
                e.Graphics.FillPath(fill, path);
            }

            var text = new Rectangle(button.Padding.Left, 0, button.Width - button.Padding.Left, button.Height);
            TextRenderer.DrawText(e.Graphics, button.Text, button.Font, text, button.Checked ? p.Ink : p.Ink2,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine);
        };
        button.Checked = selected;
        return button;
    }

    private HashSet<string> CheckedIds() =>
        new(_monitorList.CheckedItems.Cast<Entry>().Select(e => e.Id), StringComparer.OrdinalIgnoreCase);

    private void SaveAndClose()
    {
        if (!TryCollectRules(out var rules))
        {
            return; // an invalid rule was reported to the user; keep the dialog open
        }

        if (!TryCollectStargazing(out var stargazing))
        {
            return; // same for a home or spot position that can't be read
        }

        var monitors = new MonitorSelection
        {
            Mode = _allRadio.Checked ? MonitorMode.All : MonitorMode.Selected,
            Selected = CheckedIds().ToList(),
        };
        var widgets = _widgets.ToDictionary(
            kv => kv.Key,
            kv => kv.Value.Select(w => new WidgetChoice(w.Key, w.Value)).ToList(),
            StringComparer.OrdinalIgnoreCase);
        Saved?.Invoke(this, new SettingsResult(monitors, widgets, rules, CollectBreaks(), CollectAppearance(), CollectFolders(), stargazing));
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

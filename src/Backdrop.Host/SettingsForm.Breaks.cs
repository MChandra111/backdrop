namespace Backdrop.Host;

/// <summary>Settings section "Breaks": the break nudge (BreakNudge.cs).</summary>
internal sealed partial class SettingsForm
{
    private CheckBox _breaksEnabled = null!;
    private NumericUpDown _breaksAfter = null!;
    private NumericUpDown _breaksRepeat = null!;
    private NumericUpDown _breaksAway = null!;

    /// <summary>"Send a test notification" clicked; the host owns the Notifier.</summary>
    public event EventHandler? TestNotificationRequested;

    private Control BuildBreaksPanel(BreakSettings breaks)
    {
        _breaksEnabled = new CheckBox { Text = "Remind me to take a break", AutoSize = true, Checked = breaks.Enabled };
        _breaksAfter = Minutes(breaks.AfterMinutes, 1, 480);
        _breaksRepeat = Minutes(breaks.RepeatMinutes, 1, 240);
        _breaksAway = Minutes(breaks.AwayMinutes, 1, 60);

        var grid = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Margin = new Padding(20, 8, 3, 3) };
        AddRow(grid, "First reminder after (minutes at the screen)", _breaksAfter);
        AddRow(grid, "Then again every (minutes)", _breaksRepeat);
        AddRow(grid, "A break is at least (minutes away)", _breaksAway);
        _breaksEnabled.CheckedChanged += (_, _) => grid.Enabled = _breaksEnabled.Checked;
        grid.Enabled = breaks.Enabled;

        var layout = new TableLayoutPanel { ColumnCount = 1, AutoSize = true };
        layout.Controls.Add(_breaksEnabled);
        layout.Controls.Add(grid);
        layout.Controls.Add(new Label
        {
            Text = "A Windows notification that stays until you dismiss it; it never takes focus. " +
                   "Away = locked, asleep or no input. " +
                   "Time in a fullscreen game or video counts, but a reminder due then waits until you leave fullscreen.",
            AutoSize = true,
            MaximumSize = new Size(540, 0),
            Margin = new Padding(3, 12, 3, 3),
            ForeColor = SystemColors.GrayText,
        });

        // Applies to every Backdrop notification (Pomodoro, wrap-up, limits), not just breaks;
        // lives here because this is the section about being notified.
        var test = new Button { Text = "Send a test notification", AutoSize = true, Margin = new Padding(3, 12, 3, 3) };
        test.Click += (_, _) => TestNotificationRequested?.Invoke(this, EventArgs.Empty);
        layout.Controls.Add(test);
        return layout;

        static NumericUpDown Minutes(int value, int min, int max) =>
            new() { Minimum = min, Maximum = max, Value = Math.Clamp(value, min, max), Width = 90 };

        static void AddRow(TableLayoutPanel grid, string label, Control input)
        {
            grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 12, 3) });
            grid.Controls.Add(input);
        }
    }

    private BreakSettings CollectBreaks() => new BreakSettings
    {
        Enabled = _breaksEnabled.Checked,
        AfterMinutes = (int)_breaksAfter.Value,
        RepeatMinutes = (int)_breaksRepeat.Value,
        AwayMinutes = (int)_breaksAway.Value,
    }.Normalized();
}

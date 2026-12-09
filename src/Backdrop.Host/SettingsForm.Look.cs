namespace Backdrop.Host;

/// <summary>Settings section "Look": mood (Sunroom / Dusk / Auto) and motion level (Look.cs).</summary>
internal sealed partial class SettingsForm
{
    private AppearanceSettings _appearance = new();
    private RadioButton _moodAuto = null!;
    private RadioButton _moodSunroom = null!;
    private RadioButton _moodDusk = null!;
    private RadioButton _motionStill = null!;
    private RadioButton _motionGentle = null!;
    private RadioButton _motionLively = null!;
    private CheckBox _sounds = null!;
    private TrackBar _volume = null!;

    /// <summary>A preview button was clicked: play this cue at this volume (0–100), even unsaved.</summary>
    public event EventHandler<(Cue Cue, int Volume)>? PreviewSoundRequested;

    private Control BuildLookPanel(AppearanceSettings appearance)
    {
        _appearance = appearance;
        _moodAuto = Choice($"Auto: Sunroom {appearance.DayStarts}–{appearance.DuskStarts}, Dusk otherwise", appearance.Mood == Mood.Auto);
        _moodSunroom = Choice("Sunroom: cream and teal, a soft sun", appearance.Mood == Mood.Sunroom);
        _moodDusk = Choice("Dusk: deep teal, lamp light, fireflies", appearance.Mood == Mood.Dusk);
        _motionStill = Choice("Still: nothing moves (lightest)", appearance.Motion == Motion.Still);
        _motionGentle = Choice("Gentle: drifting clouds, a few motes", appearance.Motion == Motion.Gentle);
        _motionLively = Choice("Lively: more motes, cards bob slowly", appearance.Motion == Motion.Lively);

        var layout = new TableLayoutPanel { ColumnCount = 1, AutoSize = true };
        // Radio buttons are exclusive per container, so each group gets its own panel.
        layout.Controls.Add(Group("Mood", _moodAuto, _moodSunroom, _moodDusk));
        layout.Controls.Add(Group("Motion", _motionStill, _motionGentle, _motionLively));
        layout.Controls.Add(BuildSoundsGroup(appearance));
        layout.Controls.Add(new Label
        {
            Text = "Motion always stops under battery saver and while a fullscreen app covers the monitor. " +
                   $"Auto times can be changed in {ConfigStore.FilePath} (\"appearance\").",
            AutoSize = true,
            MaximumSize = new Size(540, 0),
            Margin = new Padding(3, 12, 3, 3),
            ForeColor = SystemColors.GrayText,
        });
        return layout;

        static RadioButton Choice(string text, bool selected) =>
            new() { Text = text, AutoSize = true, Checked = selected, Margin = new Padding(16, 3, 3, 3) };

        static Control Group(string title, params RadioButton[] choices)
        {
            var group = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = new Padding(3, 3, 3, 12) };
            group.Controls.Add(new Label { Text = title, AutoSize = true, Font = Theme.Ui(10.5f, FontStyle.Bold), Margin = new Padding(3, 3, 3, 4) });
            group.Controls.AddRange(choices);
            return group;
        }
    }

    private Control BuildSoundsGroup(AppearanceSettings appearance)
    {
        _sounds = new CheckBox
        {
            Text = "Play sounds: Kanban done, Pomodoro phase ends, break reminders",
            AutoSize = true,
            Checked = appearance.Sounds,
            Margin = new Padding(16, 3, 3, 3),
        };
        _volume = new TrackBar
        {
            Minimum = 0,
            Maximum = 100,
            TickFrequency = 10,
            SmallChange = 5,
            LargeChange = 10,
            Value = appearance.Volume,
            Width = 220,
            Enabled = appearance.Sounds,
        };
        _sounds.CheckedChanged += (_, _) => _volume.Enabled = _sounds.Checked;

        var volumeRow = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, WrapContents = false, Margin = new Padding(16, 0, 3, 3) };
        volumeRow.Controls.Add(new Label { Text = "Volume", AutoSize = true, Margin = new Padding(3, 8, 6, 3) });
        volumeRow.Controls.Add(_volume);

        var group = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = new Padding(3, 3, 3, 12) };
        group.Controls.Add(new Label { Text = "Sounds", AutoSize = true, Font = Theme.Ui(10.5f, FontStyle.Bold), Margin = new Padding(3, 3, 3, 4) });
        group.Controls.Add(_sounds);
        group.Controls.Add(volumeRow);

        var previews = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, WrapContents = false, Margin = new Padding(16, 3, 3, 3) };
        previews.Controls.Add(new Label { Text = "Listen", AutoSize = true, Margin = new Padding(3, 8, 6, 3) });
        foreach (var (text, cue) in new[] { ("Kanban done", Cue.Done), ("Pomodoro over", Cue.FocusEnd), ("Break over", Cue.BreakEnd), ("Break reminder", Cue.Break) })
        {
            var button = new Button { Text = text, AutoSize = true };
            button.Click += (_, _) => PreviewSoundRequested?.Invoke(this, (cue, _volume.Value));
            previews.Controls.Add(button);
        }

        group.Controls.Add(previews);
        return group;
    }

    private AppearanceSettings CollectAppearance() => new AppearanceSettings
    {
        Mood = _moodDusk.Checked ? Mood.Dusk : _moodSunroom.Checked ? Mood.Sunroom : Mood.Auto,
        Motion = _motionStill.Checked ? Motion.Still : _motionLively.Checked ? Motion.Lively : Motion.Gentle,
        Sounds = _sounds.Checked,
        Volume = _volume.Value,
        DayStarts = _appearance.DayStarts,
        DuskStarts = _appearance.DuskStarts,
    }.Normalized();
}

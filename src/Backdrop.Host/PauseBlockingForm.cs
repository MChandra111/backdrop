namespace Backdrop.Host;

/// <summary>
/// Deliberate friction before turning blocking off: the Pause button only unlocks after a visible
/// 30-second countdown, so pausing is a decision rather than a reflex. Normal (taskbar) window like
/// Settings, because the user is actively working with it.
/// </summary>
internal sealed class PauseBlockingForm : Form
{
    private const int CountdownSeconds = 30;

    private readonly System.Windows.Forms.Timer _tick = new() { Interval = 1000 };
    private readonly Button _pause;
    private readonly Label _status;
    private readonly Meter _meter;
    private int _left = CountdownSeconds;

    public PauseBlockingForm()
    {
        Text = "Pause blocking";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(16);

        _status = new Label { AutoSize = true, Font = Theme.Ui(10.5f), ForeColor = Theme.Ink2, Margin = new Padding(3, 3, 3, 12) };
        _meter = new Meter { Height = 4, Dock = DockStyle.Fill, Margin = new Padding(3, 6, 3, 10) };
        _pause = new Button { AutoSize = true, Enabled = false, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        CancelButton = cancel;
        // DialogResult on a button closes only a modal form; this one is modeless (Show()).
        _pause.Click += (_, _) => { DialogResult = DialogResult.OK; Close(); };
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };

        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
        buttons.Controls.AddRange([cancel, _pause]);

        var layout = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, Dock = DockStyle.Fill };
        layout.Controls.Add(new Label { AutoSize = true, Text = "Pause all blocking?", Font = Theme.Ui(13f, FontStyle.Bold), Margin = new Padding(3, 3, 3, 8) });
        layout.Controls.Add(new Label
        {
            AutoSize = true,
            MaximumSize = new Size(380, 0),
            Text = "Pausing turns off all app blocking for 1 hour (or until you choose Resume blocking " +
                   "in the tray). Usage is still recorded.",
        });
        layout.Controls.Add(_meter);
        layout.Controls.Add(_status);
        layout.Controls.Add(buttons);
        Controls.Add(layout);
        Theme.Primary(_pause);
        Theme.ApplyWindow(this);

        // A UI timer only while this dialog is open — not a background poll.
        _tick.Tick += (_, _) => Count();
        UpdateText();
        _tick.Start();
    }

    private void Count()
    {
        _left--;
        if (_left <= 0)
        {
            _tick.Stop();
            _pause.Enabled = true;
        }

        UpdateText();
    }

    private void UpdateText()
    {
        _status.Text = _left > 0 ? $"Still want to pause? You can confirm in {_left} s." : "You can pause now.";
        _pause.Text = _left > 0 ? $"Pause ({_left})" : "Pause for 1 hour";
        _meter.Fraction = 1f - (float)_left / CountdownSeconds;
    }

    /// <summary>
    /// Thin countdown bar in the accent colour. The stock ProgressBar can't be recoloured while
    /// visual styles are on, so this paints itself (only when the value changes, once a second).
    /// </summary>
    private sealed class Meter : Control
    {
        private float _fraction;

        public Meter() => SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);

        public float Fraction
        {
            get => _fraction;
            set { _fraction = Math.Clamp(value, 0f, 1f); Invalidate(); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            using var rail = new SolidBrush(Theme.Edge);
            using var fill = new SolidBrush(Theme.Accent);
            // Rounded bar (the cozy look has no square edges); clear first: the corners show the form.
            e.Graphics.Clear(Parent?.BackColor ?? Theme.Bg);
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var railPath = Theme.RoundedRect(new RectangleF(0, 0, Width - 1, Height - 1), Height / 2f);
            e.Graphics.FillPath(rail, railPath);
            if (_fraction > 0)
            {
                using var fillPath = Theme.RoundedRect(new RectangleF(0, 0, Math.Max(Height, (Width - 1) * _fraction), Height - 1), Height / 2f);
                e.Graphics.FillPath(fill, fillPath);
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tick.Dispose();
        }

        base.Dispose(disposing);
    }
}

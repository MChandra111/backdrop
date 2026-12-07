namespace Backdrop.Host;

/// <summary>Phase 0 placeholder window. Removed in Phase 1 (tray + wallpaper windows replace it).</summary>
internal sealed class HelloForm : Form
{
    private readonly Label _label;

    public HelloForm()
    {
        Text = "Backdrop (scaffold)";
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(360, 120);

        _label = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter };
        Controls.Add(_label);
        UpdateText();
    }

    // Fires when the window moves to a monitor with a different DPI (PerMonitorV2).
    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        UpdateText();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UpdateText();
    }

    private void UpdateText() =>
        _label.Text = $"Backdrop host scaffold — OK\n.NET {Environment.Version}\nDPI: {DeviceDpi}";
}

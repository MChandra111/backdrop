using Windows.Win32;
using Windows.Win32.Foundation;

namespace Backdrop.Host;

/// <summary>
/// One-line text input on behalf of a widget (ctx.prompt). Keyboard input is never forwarded to
/// the wallpaper, so a widget that needs text asks the host, which shows this small normal window
/// (taskbar entry, takes focus) and posts the result back. Result is null on Cancel / close.
/// </summary>
internal sealed class PromptForm : Form
{
    public const int MaxLength = 200;

    private readonly TextBox _input;

    /// <summary>The entered text (trimmed), or null if cancelled or left empty.</summary>
    public string? Result { get; private set; }

    public PromptForm(string title, string placeholder)
    {
        Text = string.IsNullOrWhiteSpace(title) ? "Backdrop" : title;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);
        // Opened from a click on the wallpaper, i.e. while Explorer's desktop is in front: keep it
        // above other windows so it can't open hidden behind them.
        TopMost = true;

        _input = new TextBox
        {
            Width = 360,
            MaxLength = MaxLength,
            PlaceholderText = placeholder,
            Font = new Font(Font.FontFamily, 11f),
            Margin = new Padding(3, 3, 3, 10),
        };

        var ok = new Button { Text = "OK", AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        AcceptButton = ok;    // Enter
        CancelButton = cancel; // Esc

        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
        buttons.Controls.AddRange([cancel, ok]);

        var layout = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, Dock = DockStyle.Fill };
        layout.Controls.Add(new Label { Text = Text, AutoSize = true, MaximumSize = new Size(360, 0), Margin = new Padding(3, 3, 3, 6) });
        layout.Controls.Add(_input);
        layout.Controls.Add(buttons);
        Controls.Add(layout);

        FormClosing += (_, _) =>
        {
            string text = _input.Text.Trim();
            Result = DialogResult == DialogResult.OK && text.Length > 0 ? text : null;
        };
    }

    /// <summary>Show and take keyboard focus.</summary>
    public void ShowAndFocus()
    {
        Show();
        BringToFront();
        Activate();
        ForceForeground((HWND)Handle);
        _input.Focus();
    }

    /// <summary>
    /// Windows' foreground lock only lets the process that owns the foreground window (here
    /// Explorer's desktop, which received the click) hand the foreground to someone else, so a
    /// plain Activate() may just flash the taskbar button. Temporarily attaching our input queue
    /// to the foreground thread makes us share its "may set foreground" right for this one call.
    /// </summary>
    private static unsafe void ForceForeground(HWND hwnd)
    {
        HWND foreground = PInvoke.GetForegroundWindow();
        if (foreground == hwnd || foreground.IsNull)
        {
            return;
        }

        uint pid;
        uint foregroundThread = PInvoke.GetWindowThreadProcessId(foreground, &pid);
        uint ourThread = PInvoke.GetCurrentThreadId();
        bool attached = foregroundThread != ourThread && PInvoke.AttachThreadInput(ourThread, foregroundThread, true);
        try
        {
            PInvoke.BringWindowToTop(hwnd);
            PInvoke.SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attached)
            {
                PInvoke.AttachThreadInput(ourThread, foregroundThread, false);
            }
        }
    }
}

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
            Font = Theme.Ui(11f),
            Margin = new Padding(3, 3, 3, 10),
        };

        var ok = new Button { Text = "OK", AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        AcceptButton = ok;    // Enter
        CancelButton = cancel; // Esc
        // A button's DialogResult closes only a *modal* form (ShowDialog); this one is shown
        // modeless so the wallpaper keeps running, so close explicitly.
        ok.Click += (_, _) => { DialogResult = DialogResult.OK; Close(); };
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };

        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
        buttons.Controls.AddRange([cancel, ok]);

        var layout = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, Dock = DockStyle.Fill };
        layout.Controls.Add(new Label { Text = Text, AutoSize = true, MaximumSize = new Size(360, 0), Margin = new Padding(3, 3, 3, 6) });
        layout.Controls.Add(_input);
        layout.Controls.Add(buttons);
        Controls.Add(layout);
        Theme.Primary(ok);
        Theme.ApplyWindow(this);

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

        // Explorer can take the foreground back while it finishes processing the click that
        // opened us (seen on Win10). Check once shortly after; one-shot, not a poll.
        var recheck = new System.Windows.Forms.Timer { Interval = 250 };
        recheck.Tick += (_, _) =>
        {
            recheck.Dispose();
            if (IsDisposed)
            {
                return;
            }

            HWND foreground = PInvoke.GetForegroundWindow();
            if (foreground != (HWND)Handle)
            {
                Log.Info($"Prompt lost the foreground to {Win32Text.ClassName(foreground)}; taking it back.");
                ForceForeground((HWND)Handle, tapAlt: true);
                _input.Focus();
            }
        };
        recheck.Start();
    }

    /// <summary>
    /// Windows' foreground lock only lets the process that owns the foreground window (here
    /// Explorer's desktop, which received the click) hand the foreground to someone else, so a
    /// plain Activate() may just flash the taskbar button. Temporarily attaching our input queue
    /// to the foreground thread makes us share its "may set foreground" right for this one call.
    /// </summary>
    private static unsafe void ForceForeground(HWND hwnd, bool tapAlt = false)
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
            if (tapAlt || !PInvoke.SetForegroundWindow(hwnd))
            {
                // Still refused (seen on Win10 when the click came through the wallpaper: Explorer
                // got the real input, we only forwarded it). A process that generated the last
                // input event may take the foreground, so tap Alt — no character is typed and, with
                // the desktop in front, no menu opens — then ask again.
                const byte VK_MENU = 0x12;
                PInvoke.keybd_event(VK_MENU, 0, 0, 0);
                PInvoke.keybd_event(VK_MENU, 0, Windows.Win32.UI.Input.KeyboardAndMouse.KEYBD_EVENT_FLAGS.KEYEVENTF_KEYUP, 0);
                bool ok = PInvoke.SetForegroundWindow(hwnd);
                Log.Info($"Prompt: foreground after Alt tap = {ok}.");
            }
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

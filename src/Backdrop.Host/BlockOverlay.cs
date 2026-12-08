using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Backdrop.Host;

/// <summary>
/// Last enforcement step: a topmost screen over the monitor of a blocked app. It never kills
/// anything: "Close app" asks the window to close (the app may still prompt to save), "Minimize"
/// gets it out of the way. Hidden again as soon as another app comes to the front.
/// </summary>
internal sealed class BlockOverlay : Form
{
    private const uint WM_CLOSE = 0x0010;

    private readonly Label _title;
    private readonly Label _reason;
    private HWND _target;

    public BlockOverlay()
    {
        Text = "Backdrop";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = Color.FromArgb(24, 24, 28);
        ForeColor = Color.White;
        Opacity = 0.96;
        AutoScaleMode = AutoScaleMode.Dpi;

        _title = new Label { AutoSize = true, Font = new Font("Segoe UI", 28f, FontStyle.Bold), Margin = new Padding(0, 0, 0, 8) };
        _reason = new Label { AutoSize = true, Font = new Font("Segoe UI", 14f), ForeColor = Color.Gainsboro, Margin = new Padding(0, 0, 0, 24) };

        var close = MakeButton("Close app");
        var minimize = MakeButton("Minimize app");
        close.Click += (_, _) => Act(close: true);
        minimize.Click += (_, _) => Act(close: false);

        var buttons = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.None };
        buttons.Controls.AddRange([close, minimize]);

        var stack = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Anchor = AnchorStyles.None };
        stack.Controls.Add(_title);
        stack.Controls.Add(_reason);
        stack.Controls.Add(buttons);
        stack.Controls.Add(new Label
        {
            AutoSize = true,
            ForeColor = Color.Gray,
            Margin = new Padding(0, 24, 0, 0),
            Text = "Need it anyway? Tray icon → Pause blocking (30-second countdown).",
        });

        // A 1×1 table centres the stack whatever the monitor size.
        var center = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 1 };
        center.Controls.Add(stack);
        Controls.Add(center);
    }

    /// <summary>The blocked app's window currently covered (null when hidden).</summary>
    public HWND Target => Visible ? _target : HWND.Null;

    // Not WS_EX_APPWINDOW (convention: only Settings is a normal window); TOOLWINDOW keeps the
    // overlay out of Alt-Tab, so Alt-Tab moves to *another* app — which hides it.
    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= (int)WINDOW_EX_STYLE.WS_EX_TOOLWINDOW;
            return cp;
        }
    }

    public void ShowFor(AppInfo app, HWND target, string reason)
    {
        _target = target;
        _title.Text = $"{app.DisplayName} is blocked";
        _reason.Text = reason;
        // Cover the monitor the app is on (physical pixels; we're PerMonitorV2).
        Bounds = Screen.FromHandle((nint)target.Value).Bounds;
        if (!Visible)
        {
            Show();
        }

        // Windows may refuse to give us the foreground (we didn't receive the last input); the
        // overlay is topmost either way, so it still covers the app.
        Activate();
    }

    public void HideOverlay()
    {
        _target = HWND.Null;
        if (Visible)
        {
            Hide();
        }
    }

    private void Act(bool close)
    {
        HWND target = _target;
        HideOverlay();
        if (target.IsNull || !PInvoke.IsWindow(target))
        {
            return;
        }

        // Both can be refused silently for an elevated app (UIPI: a normal-integrity process can't
        // send input/messages up); the overlay comes back on the next activation in that case.
        bool ok = close
            ? PInvoke.PostMessage(target, WM_CLOSE, default, default)
            : PInvoke.ShowWindow(target, SHOW_WINDOW_CMD.SW_MINIMIZE);
        Log.Info($"Overlay: {(close ? "close" : "minimize")} requested (ok={ok}).");
    }

    private static Button MakeButton(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Padding = new Padding(16, 8, 16, 8),
        FlatStyle = FlatStyle.Flat,
        BackColor = Color.FromArgb(50, 50, 58),
        ForeColor = Color.White,
        Font = new Font("Segoe UI", 12f),
        Margin = new Padding(0, 0, 12, 0),
    };
}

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
        // The mood's paper colour; slight see-through so it reads as "over" the app.
        BackColor = Theme.Bg;
        ForeColor = Theme.Ink;
        Opacity = 0.96;
        AutoScaleMode = AutoScaleMode.Dpi;

        var label = new Label { AutoSize = true, Text = "Backdrop · limit reached", Font = Theme.Num(12f), ForeColor = Theme.Accent, Margin = new Padding(0, 0, 0, 10) };
        _title = new Label { AutoSize = true, Font = Theme.Ui(30f, FontStyle.Bold), Margin = new Padding(0, 0, 0, 10) };
        _reason = new Label { AutoSize = true, Font = Theme.Ui(14f), ForeColor = Theme.Ink2, Margin = new Padding(0, 0, 0, 28) };

        var close = MakeButton("Close app");
        var minimize = MakeButton("Minimize app");
        Theme.Primary(close);
        close.Click += (_, _) => Act(close: true);
        minimize.Click += (_, _) => Act(close: false);

        var buttons = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.None };
        buttons.Controls.AddRange([close, minimize]);

        var stack = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Anchor = AnchorStyles.None };
        stack.Controls.Add(label);
        stack.Controls.Add(_title);
        stack.Controls.Add(_reason);
        stack.Controls.Add(buttons);
        stack.Controls.Add(new Label
        {
            AutoSize = true,
            ForeColor = Theme.Ink3,
            Font = Theme.Ui(10.5f),
            Margin = new Padding(0, 28, 0, 0),
            Text = "Need it anyway? Tray icon → Pause blocking (30-second countdown).",
        });

        // A 1×1 table centres the stack whatever the monitor size.
        var center = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 1 };
        center.Controls.Add(stack);
        Controls.Add(center);
        Theme.Apply(this);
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
        Theme.Retheme(this); // created once at startup; follow a mood change since then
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

    // Colours come from Theme.Apply; only size and spacing here.
    private static Button MakeButton(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Font = Theme.Ui(12f),
        Margin = new Padding(0, 0, 12, 0),
    };
}

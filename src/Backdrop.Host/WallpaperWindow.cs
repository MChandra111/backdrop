using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Backdrop.Host;

/// <summary>
/// Borderless window hosting one WebView2 for ONE monitor, re-parented into the desktop so it
/// renders behind the icons. Discarded and rebuilt on Explorer restart.
/// </summary>
internal sealed class WallpaperWindow : Form
{
    // Virtual host for local content: an https origin served from disk by WebView2 itself, so the
    // page gets normal web semantics (no file:// restrictions) and nothing goes over the network.
    // .invalid is a reserved TLD (RFC 2606) that can never resolve to a real site.
    private const string VirtualHost = "backdrop.invalid";

    private readonly DesktopTarget _target;
    private readonly Task<CoreWebView2Environment> _environment;
    private MonitorInfo _monitor;
    private CoreWebView2Controller? _controller;
    private bool _pageLoaded;
    private bool _paused;
    private bool _powerSaver;
    private int _pingCount;
    private HWND _renderWidget;
    private bool _mouseInside;
    private object? _layout;

    public WallpaperWindow(DesktopTarget target, MonitorInfo monitor, Task<CoreWebView2Environment> environment)
    {
        _target = target;
        _monitor = monitor;
        _environment = environment;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.Black;
        Text = $"Backdrop Wallpaper ({monitor.DeviceName})";

        // We size ourselves in raw physical pixels per monitor; WinForms must never rescale us
        // (its DPI logic would use the DPI of Explorer's parent window, which is the wrong monitor).
        AutoScaleMode = AutoScaleMode.None;
    }

    public MonitorInfo Monitor => _monitor;

    /// <summary>Page → host messages the window doesn't handle itself (layout saves, alarms, …).
    /// Raised on the UI thread; Root is a detached copy, safe to keep.</summary>
    public event EventHandler<PageMessage>? PageMessage;

    /// <summary>Widget layout for this monitor (already serialisable). Sent now and after every reload.</summary>
    public void SetLayout(object layout)
    {
        _layout = layout;
        if (_layout is not null)
        {
            Post(_layout);
        }
    }

    // Shown windows normally take focus; a wallpaper must never steal it from the user's app.
    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;

            // TOOLWINDOW keeps us out of Alt-Tab/taskbar even before we're re-parented;
            // NOACTIVATE stops clicks from activating us.
            cp.ExStyle |= (int)(WINDOW_EX_STYLE.WS_EX_TOOLWINDOW | WINDOW_EX_STYLE.WS_EX_NOACTIVATE);

            // We live inside another process's window, so we must be a child, not a popup:
            // children are clipped to and move with their parent and are never top-level.
            // Declared here (not only via SetWindowLong) because WinForms re-applies CreateParams
            // whenever it recomputes styles, which would otherwise silently revert us to a popup.
            cp.Style = (int)(((WINDOW_STYLE)cp.Style & ~WINDOW_STYLE.WS_POPUP) | WINDOW_STYLE.WS_CHILD);
            // No cp.Parent here: for a WS_CHILD Form with no WinForms parent control, WinForms
            // creates the HWND under its hidden "parking window" regardless of cp.Parent.
            // AttachAndShow() moves it into the desktop with SetParent afterwards.

            if (_target.Layout == DesktopLayout.Raised)
            {
                // 24H2+: Progman has WS_EX_NOREDIRECTIONBITMAP (it composes via DirectComposition),
                // and a non-layered child of it is never drawn. Layered + alpha 255 = fully opaque.
                cp.ExStyle |= (int)WINDOW_EX_STYLE.WS_EX_LAYERED;
            }

            return cp;
        }
    }

    public bool AttachAndShow()
    {
        // Creates the native window (hidden, WS_CHILD, parked under WinForms' parking window).
        var hwnd = (HWND)Handle;

        if (_target.Layout == DesktopLayout.Raised)
        {
            // A layered window draws nothing until its attributes are set once.
            PInvoke.SetLayeredWindowAttributes(hwnd, default, 255, LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA);
        }

        // Cross-process re-parenting — the whole trick: as a child of the desktop's WorkerW
        // (classic) or Progman (24H2+), Explorer's own z-order keeps us above the wallpaper and
        // under the icons.
        if (PInvoke.SetParent(hwnd, _target.Parent).IsNull)
        {
            Log.Error($"SetParent failed for {_monitor.DeviceName}", new System.ComponentModel.Win32Exception());
            return false;
        }

        PositionOverMonitor(hwnd);
        Show();
        Log.Info($"Attached {_monitor.DeviceName}: hwnd=0x{(nint)hwnd.Value:X}, parent=0x{(nint)PInvoke.GetParent(hwnd).Value:X}.");
        _ = InitializeWebViewAsync();
        return true;
    }

    /// <summary>Re-applies position/size/scale after a display change (the parent WorkerW's
    /// origin can move even when this monitor didn't).</summary>
    public void Reposition(MonitorInfo monitor)
    {
        bool scaleChanged = monitor.Dpi != _monitor.Dpi;
        _monitor = monitor;
        PositionOverMonitor((HWND)Handle);
        if (_controller is not null && scaleChanged)
        {
            _controller.RasterizationScale = monitor.Scale;
        }

        PostMonitorInfoToPage();
    }

    /// <summary>
    /// Paused = a fullscreen app covers this monitor, nobody can see us. Hide the WebView (stops
    /// rendering) and suspend it (stops script timers, trims memory). Showing it again auto-resumes.
    /// </summary>
    public void SetPaused(bool paused)
    {
        if (paused == _paused)
        {
            return;
        }

        _paused = paused;
        Log.Info($"{_monitor.DeviceName} {(paused ? "paused" : "resumed")}.");
        ApplyPaused();
    }

    /// <summary>Battery saver on/off: the page throttles itself (stays visible, unlike pause).</summary>
    public void SetPowerSaver(bool saver)
    {
        if (saver == _powerSaver)
        {
            return;
        }

        _powerSaver = saver;
        PostPowerStateToPage();
    }

    /// <summary>
    /// Re-posts a mouse event that the icon list view received to the WebView2's input window.
    /// <paramref name="screen"/> is in physical screen pixels.
    /// </summary>
    public void ForwardMouse(uint msg, Point screen, bool leftDown)
    {
        if (_paused || _controller is null || IsDisposed)
        {
            return;
        }

        HWND widget = RenderWidget();
        if (widget.IsNull)
        {
            return;
        }

        // Client coordinates of Chromium's input window (it sits at our 0,0, but ScreenToClient
        // doesn't rely on that).
        Span<Point> pt = [screen];
        PInvoke.ScreenToClient(widget, ref pt[0]);

        const nuint MK_LBUTTON = 0x0001;
        nuint keys = leftDown ? MK_LBUTTON : 0;
        nint lParam = (nint)((pt[0].Y & 0xFFFF) << 16 | (pt[0].X & 0xFFFF)); // MAKELPARAM(x, y)

        // PostMessage (not Send): the render widget belongs to WebView2's browser process; posting
        // never blocks our hook callback. Chromium handles these like real mouse input.
        PInvoke.PostMessage(widget, msg, new WPARAM(keys), new LPARAM(lParam));
        _mouseInside = true;
    }

    /// <summary>The cursor left the desktop (onto a window/taskbar): clear hover state in the page.</summary>
    public void ForwardMouseLeave()
    {
        if (!_mouseInside || IsDisposed)
        {
            return;
        }

        _mouseInside = false;
        HWND widget = RenderWidget();
        if (!widget.IsNull)
        {
            const uint WM_MOUSELEAVE = 0x02A3;
            PInvoke.PostMessage(widget, WM_MOUSELEAVE, default, default);
        }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (_controller is not null)
        {
            // BoundsMode=UseRawPixels: Bounds are physical pixels, same units as our client rect.
            _controller.Bounds = ClientRectangle;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && _controller is not null)
        {
            // Closes the WebView (its renderer process exits); the shared environment stays alive.
            var c = _controller;
            _controller = null;
            c.Close();
        }

        base.Dispose(disposing);
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        // Expected on quit, deselection, unplug, and when Explorer dies (destroying its windows
        // destroys our child too).
        Log.Info($"Wallpaper window for {_monitor.DeviceName} destroyed (disposing={Disposing}).");
        base.OnHandleDestroyed(e);
    }

    private void PositionOverMonitor(HWND hwnd)
    {
        // Monitor bounds are virtual-screen physical pixels. The parent spans the whole virtual
        // screen, whose origin can be negative (a monitor left of or above the primary), so
        // convert screen → parent-client coords instead of assuming the parent starts at 0,0.
        var bounds = _monitor.Bounds;
        Span<System.Drawing.Point> corner = [new System.Drawing.Point(bounds.Left, bounds.Top)];
        PInvoke.MapWindowPoints(HWND.Null, _target.Parent, corner);

        var flags = SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE;
        HWND insertAfter = _target.InsertAfter;
        if (insertAfter.IsNull)
        {
            flags |= SET_WINDOW_POS_FLAGS.SWP_NOZORDER; // classic: WorkerW holds only our windows
        }

        // Raised layout: "insert after DefView" = directly below the icons, above the wallpaper WorkerW.
        PInvoke.SetWindowPos(hwnd, insertAfter, corner[0].X, corner[0].Y, bounds.Width, bounds.Height, flags);
        Log.Info($"{_monitor.DeviceName}: parent-client ({corner[0].X},{corner[0].Y}) size {bounds.Width}x{bounds.Height}, scale {_monitor.Scale:P0}.");
    }

    private async Task InitializeWebViewAsync()
    {
        try
        {
            var env = await _environment;
            if (IsDisposed)
            {
                return;
            }

            // Raw controller instead of the WinForms WebView2 control: we're a child of Explorer's
            // WorkerW, which spans every monitor, so Windows hands us the parent's DPI — not the
            // DPI of the monitor we cover. The controller lets us switch off automatic detection
            // and set the correct scale ourselves; the WinForms control doesn't expose that.
            var controller = await env.CreateCoreWebView2ControllerAsync(Handle);
            if (IsDisposed)
            {
                controller.Close();
                return;
            }

            _controller = controller;
            controller.DefaultBackgroundColor = Color.Black; // avoids a white flash before the page paints
            controller.ShouldDetectMonitorScaleChanges = false;
            controller.BoundsMode = CoreWebView2BoundsMode.UseRawPixels;
            controller.RasterizationScale = _monitor.Scale;
            controller.Bounds = ClientRectangle;
            controller.IsVisible = true;

            var core = controller.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
#if !DEBUG
            core.Settings.AreDevToolsEnabled = false;
#endif
            core.SetVirtualHostNameToFolderMapping(
                VirtualHost, Path.Combine(AppContext.BaseDirectory, "wwwroot"), CoreWebView2HostResourceAccessKind.Deny);
            core.WebMessageReceived += OnWebMessage;
            core.NavigationCompleted += (_, _) =>
            {
                _pageLoaded = true;
                _renderWidget = HWND.Null; // Chromium may have recreated its input window
                PostMonitorInfoToPage();
                PostPowerStateToPage();
                if (_layout is not null)
                {
                    Post(_layout);
                }

                if (_paused)
                {
                    ApplyPaused();
                }
            };
            core.Navigate($"https://{VirtualHost}/index.html");
            Log.Info($"WebView2 ready on {_monitor.DeviceName} (runtime {env.BrowserVersionString}).");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Includes ObjectDisposedException if Explorer restarted / monitor removed mid-init.
            Log.Error($"WebView2 initialisation failed on {_monitor.DeviceName}", ex);
        }
    }

    private void PostMonitorInfoToPage()
    {
        if (!_pageLoaded || _controller is null)
        {
            return;
        }

        Post(new { type = "monitor", display = _monitor.Number, scale = _monitor.Scale });
    }

    private void PostPowerStateToPage() => Post(new { type = "power", saver = _powerSaver });

    private void Post(object message)
    {
        if (!_pageLoaded || _controller is null)
        {
            return;
        }

        _controller.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(message));
    }

    private async void ApplyPaused()
    {
        // async void is acceptable here: it's a fire-and-forget UI-thread handler and every
        // exception is caught below.
        var controller = _controller;
        if (controller is null)
        {
            return; // InitializeWebViewAsync applies the state once the page has loaded
        }

        try
        {
            if (!_paused)
            {
                controller.IsVisible = true; // also resumes a suspended WebView
                return;
            }

            controller.IsVisible = false; // TrySuspendAsync requires the WebView to be hidden
            bool suspended = await controller.CoreWebView2.TrySuspendAsync();
            if (!suspended && _paused)
            {
                Log.Info($"{_monitor.DeviceName}: WebView2 declined to suspend (hidden only).");
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Disposed mid-await (monitor removed / Explorer restart) or resumed meanwhile.
            Log.Error($"{_monitor.DeviceName}: pause/resume failed", ex);
        }
    }

    /// <summary>Messages from the page (window.chrome.webview.postMessage).</summary>
    private void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        // Only trust our own local content. Today nothing else can load, but widgets may embed
        // third-party frames later; this keeps them from driving the host.
        if (!e.Source.StartsWith($"https://{VirtualHost}/", StringComparison.OrdinalIgnoreCase))
        {
            Log.Error($"Ignored web message from unexpected origin {e.Source}.");
            return;
        }

        string type;
        JsonElement root;
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            root = doc.RootElement.Clone(); // outlives the JsonDocument
            type = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("type", out var t)
                   && t.ValueKind == JsonValueKind.String ? t.GetString()! : "";
        }
        catch (JsonException)
        {
            Log.Error("Ignored malformed web message.");
            return;
        }

        switch (type)
        {
            case "ping":
                _pingCount++;
                Log.Info($"{_monitor.DeviceName}: ping #{_pingCount} from page.");
                Post(new { type = "pong", count = _pingCount, display = _monitor.Number });
                break;
            default:
                PageMessage?.Invoke(this, new PageMessage(this, type, root));
                break;
        }
    }

    /// <summary>Chromium's input window inside our WebView ("Chrome_RenderWidgetHostHWND").</summary>
    private HWND RenderWidget()
    {
        if (!_renderWidget.IsNull && PInvoke.IsWindow(_renderWidget))
        {
            return _renderWidget;
        }

        // The WebView2 controller creates a small tree of child windows (owned by its browser
        // process) under our HWND; the render widget is a descendant, so search recursively.
        HWND found = HWND.Null;
        PInvoke.EnumChildWindows((HWND)Handle, (hwnd, _) =>
        {
            if (Win32Text.ClassName(hwnd) == "Chrome_RenderWidgetHostHWND")
            {
                found = hwnd;
                return false;
            }

            return true;
        }, default);

        _renderWidget = found;
        if (found.IsNull)
        {
            Log.Info($"{_monitor.DeviceName}: render widget window not found yet.");
        }

        return found;
    }
}

/// <summary>A message posted by the page (window.chrome.webview.postMessage) with its "type".</summary>
internal sealed record PageMessage(WallpaperWindow Source, string Type, JsonElement Root);

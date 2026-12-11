using System.Runtime.InteropServices;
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
    // Composition ("visual hosting") controller: the WebView draws into _composition's visual and
    // gets input only through SendMouseInput. It derives from CoreWebView2Controller, so bounds,
    // scale, visibility and suspend work exactly as with a normal controller.
    private CoreWebView2CompositionController? _controller;
    private CompositionHost? _composition;
    private WebViewHelperWindows? _helperWindows;
    private bool _pageLoaded;
    private bool _paused;
    private bool _powerSaver;
    private object? _scene;          // last "scene" message (weather hints), re-sent after a reload
    private object? _look;           // last "look" message (mood + motion), re-sent after a reload
    private Color _pageBackground = Color.FromArgb(247, 236, 207); // pre-paint fill, follows the mood
    private int _pingCount;
    private bool _mouseInside;
    private Point _lastMovePoint = new(int.MinValue, int.MinValue);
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
                // UNTESTED with composition hosting: DComp targets do accept layered windows, but
                // if Win11 shows a black wallpaper, dropping WS_EX_LAYERED here (our content now
                // comes from a DComp visual, not the redirection bitmap) is the first thing to try.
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

        // Visual hosting can't see our window move by itself; tell it so popups and its idea of
        // screen position stay correct.
        _controller?.NotifyParentWindowPositionChanged();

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

    /// <summary>Mood/motion changed: the page swaps its tokens and animation level.</summary>
    public void SetLook(object message, Color pageBackground)
    {
        _look = message;
        _pageBackground = pageBackground;
        if (_controller is not null)
        {
            // Shown before the page paints (first load, after a resume); match the mood so a
            // rebuild doesn't flash black behind a cream page.
            _controller.DefaultBackgroundColor = pageBackground;
        }

        Post(message);
    }

    /// <summary>Weather hints behind the widgets: the page adds clouds, drops, … to its scene.</summary>
    public void SetScene(object message)
    {
        _scene = message;
        Post(message);
    }

    /// <summary>
    /// Hands a mouse event that Explorer's icon list view received to the WebView.
    /// <paramref name="screen"/> is in physical screen pixels; <paramref name="wheelDelta"/> is the
    /// signed wheel delta (multiples of 120) for Wheel events, else 0.
    /// </summary>
    public void ForwardMouse(CoreWebView2MouseEventKind kind, Point screen, bool leftDown, int wheelDelta = 0)
    {
        if (_paused || _controller is null || IsDisposed)
        {
            return;
        }

        // SendMouseInput wants WebView client coordinates. The WebView fills our client area
        // (Bounds = 0,0,w,h in raw pixels), so our own client coordinates are exactly that.
        Span<Point> pt = [screen];
        PInvoke.ScreenToClient((HWND)Handle, ref pt[0]);

        // virtualKeys mirrors the MK_* flags of a real WM_MOUSEMOVE: "left button held" is what
        // makes a move a drag (Edit layout move/resize).
        var keys = leftDown ? CoreWebView2MouseEventVirtualKeys.LeftButton : CoreWebView2MouseEventVirtualKeys.None;
        try
        {
            // A press must never be the first thing the page hears about the pointer: the hook is
            // off while other apps are focused (and we send Leave then), so right after Win+D the
            // first event can be a button-down at a spot the page never saw a move to. Send the
            // move first so Chromium has a hover target before the press.
            if (kind != CoreWebView2MouseEventKind.Move && (!_mouseInside || pt[0] != _lastMovePoint))
            {
                _controller.SendMouseInput(CoreWebView2MouseEventKind.Move, keys, 0, pt[0]);
            }

            _controller.SendMouseInput(kind, keys, unchecked((uint)wheelDelta), pt[0]);
            _lastMovePoint = pt[0];
            _mouseInside = true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Expected only while Explorer restarts (controller closed underneath us); anything
            // else is a real bug, so log it. Never let it escape: we're inside the mouse hook.
            Log.Error($"{_monitor.DeviceName}: SendMouseInput({kind}) failed", ex);
        }
    }

    /// <summary>The cursor left the desktop (onto a window/taskbar): clear hover state in the page.</summary>
    public void ForwardMouseLeave()
    {
        if (!_mouseInside || _controller is null || IsDisposed)
        {
            return;
        }

        _mouseInside = false;
        try
        {
            // Explicit leave: in visual hosting nothing else ever tells the page the mouse is gone.
            _controller.SendMouseInput(CoreWebView2MouseEventKind.Leave, CoreWebView2MouseEventVirtualKeys.None, 0, Point.Empty);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ObjectDisposedException)
        {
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
        if (disposing)
        {
            // Teardown order matters for visual hosting: detach the WebView from our visual, close
            // it (its renderer process exits; the shared environment stays alive), then release
            // our DirectComposition objects. After an Explorer restart our HWND is already gone and
            // each step may throw — that's expected, so each is guarded on its own.
            var c = _controller;
            _controller = null;
            if (c is not null)
            {
                try
                {
                    c.RootVisualTarget = null;
                }
                catch (Exception ex) when (ex is COMException or InvalidOperationException)
                {
                }

                c.Close();
            }

            _helperWindows?.Dispose();
            _helperWindows = null;
            _composition?.Dispose();
            _composition = null;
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
            // Visual hosting: the WebView renders into a DirectComposition visual on our window
            // and receives input only via SendMouseInput (see CompositionHost for why).
            var controller = await env.CreateCoreWebView2CompositionControllerAsync(Handle);
            if (IsDisposed)
            {
                controller.Close();
                return;
            }

            _composition = new CompositionHost((HWND)Handle);
            controller.RootVisualTarget = _composition.Visual;
            _composition.Commit(); // DirectComposition shows nothing until committed
            _controller = controller;
            controller.DefaultBackgroundColor = _pageBackground; // avoids a white/black flash before the page paints
            controller.ShouldDetectMonitorScaleChanges = false;
            controller.BoundsMode = CoreWebView2BoundsMode.UseRawPixels;
            controller.RasterizationScale = _monitor.Scale;
            controller.Bounds = ClientRectangle;
            controller.IsVisible = true;

            var core = controller.CoreWebView2;
            // The browser process's invisible helper window would otherwise swallow real clicks
            // meant for the desktop (see WebViewHelperWindows).
            _helperWindows = new WebViewHelperWindows(core.BrowserProcessId);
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
                _helperWindows?.ApplyAll();
                PostMonitorInfoToPage();
                PostPowerStateToPage();
                if (_look is not null)
                {
                    Post(_look); // before the layout, so widgets mount with the right mood
                }

                if (_scene is not null)
                {
                    Post(_scene);
                }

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

    /// <summary>Host → page message (serialised as JSON); dropped until the page has loaded.</summary>
    public void PostToPage(object message) => Post(message);

    private void Post(object message)
    {
        if (!_pageLoaded || _controller is null)
        {
            return;
        }

        try
        {
            _controller.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(message));
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            // When Explorer restarts, WorkerW dies and takes this WebView2 with it before our
            // TaskbarCreated rebuild runs; a foreground change in that gap (e.g. a usage push) would
            // otherwise crash the app. Drop the message — the rebuilt window gets fresh state.
            Log.Info($"Post to page skipped ({ex.GetType().Name}); WebView2 is gone, rebuild pending.");
        }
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
                _helperWindows?.ApplyAll();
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
}

/// <summary>A message posted by the page (window.chrome.webview.postMessage) with its "type".</summary>
internal sealed record PageMessage(WallpaperWindow Source, string Type, JsonElement Root);

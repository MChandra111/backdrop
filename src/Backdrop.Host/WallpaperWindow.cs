using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Backdrop.Host;

/// <summary>
/// Borderless window hosting one WebView2, re-parented into the desktop so it renders behind the
/// icons. Phase 1: primary monitor only. One instance per attach; discarded on Explorer restart.
/// </summary>
internal sealed class WallpaperWindow : Form
{
    // Virtual host for local content: an https origin served from disk by WebView2 itself, so the
    // page gets normal web semantics (no file:// restrictions) and nothing goes over the network.
    // .invalid is a reserved TLD (RFC 2606) that can never resolve to a real site.
    private const string VirtualHost = "backdrop.invalid";

    private readonly DesktopTarget _target;
    private readonly WebView2 _webView;

    public WallpaperWindow(DesktopTarget target)
    {
        _target = target;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.Black;
        Text = "Backdrop Wallpaper";

        _webView = new WebView2
        {
            Dock = DockStyle.Fill,
            DefaultBackgroundColor = Color.Black, // avoids a white flash before the page paints
        };
        Controls.Add(_webView);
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

    public void AttachAndShow()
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
            Log.Error("SetParent failed", new System.ComponentModel.Win32Exception());
            return;
        }

        PositionOverPrimaryMonitor(hwnd);
        Show();
        Log.Info($"Attached: hwnd=0x{(nint)hwnd.Value:X}, parent=0x{(nint)PInvoke.GetParent(hwnd).Value:X}.");
        _ = InitializeWebViewAsync();
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        // Expected on quit and when Explorer dies (destroying its windows destroys our child too).
        Log.Info($"Wallpaper window destroyed (disposing={Disposing}).");
        base.OnHandleDestroyed(e);
    }

    private void PositionOverPrimaryMonitor(HWND hwnd)
    {
        // Screen.Bounds is in virtual-screen pixels (physical, since we're PerMonitorV2). The
        // parent spans the whole virtual screen, whose origin can be negative (a monitor left of
        // or above the primary), so convert screen → parent-client coords instead of assuming 0,0.
        var bounds = Screen.PrimaryScreen!.Bounds;
        Span<System.Drawing.Point> corner = [new System.Drawing.Point(bounds.Left, bounds.Top)];
        PInvoke.MapWindowPoints(HWND.Null, _target.Parent, corner);

        var flags = SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE;
        HWND insertAfter = _target.InsertAfter;
        if (insertAfter.IsNull)
        {
            flags |= SET_WINDOW_POS_FLAGS.SWP_NOZORDER; // classic: we're the WorkerW's only child
        }

        // Raised layout: "insert after DefView" = directly below the icons, above the wallpaper WorkerW.
        PInvoke.SetWindowPos(hwnd, insertAfter, corner[0].X, corner[0].Y, bounds.Width, bounds.Height, flags);
        Log.Info($"Positioned at parent-client ({corner[0].X},{corner[0].Y}) size {bounds.Width}x{bounds.Height}.");
    }

    private async Task InitializeWebViewAsync()
    {
        try
        {
            // Explicit user-data folder: the default is next to the exe, which breaks if the app
            // is ever installed under Program Files (not writable without admin).
            string userData = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Backdrop", "WebView2");
            var env = await CoreWebView2Environment.CreateAsync(browserExecutableFolder: null, userDataFolder: userData);
            await _webView.EnsureCoreWebView2Async(env);

            var core = _webView.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
#if !DEBUG
            core.Settings.AreDevToolsEnabled = false;
#endif
            core.SetVirtualHostNameToFolderMapping(
                VirtualHost, Path.Combine(AppContext.BaseDirectory, "wwwroot"), CoreWebView2HostResourceAccessKind.Deny);
            core.Navigate($"https://{VirtualHost}/index.html");
            Log.Info($"WebView2 ready (runtime {env.BrowserVersionString}).");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Includes ObjectDisposedException if Explorer restarted mid-initialisation.
            Log.Error("WebView2 initialisation failed", ex);
        }
    }
}

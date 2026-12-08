using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Backdrop.Host;

/// <summary>
/// Makes the wallpaper clickable. Explorer's icon list view covers our window and receives all
/// mouse input, so we watch the mouse with a low-level hook and hand the events to the WebView2
/// under the cursor (CoreWebView2CompositionController.SendMouseInput). The hook only exists while the desktop is the foreground window.
/// </summary>
internal sealed class DesktopInput : IDisposable
{
    private const uint WM_MOUSEMOVE = 0x0200;
    private const uint WM_LBUTTONDOWN = 0x0201;
    private const uint WM_LBUTTONUP = 0x0202;
    private const uint WM_MOUSEWHEEL = 0x020A;

    private readonly Func<Point, WallpaperWindow?> _windowAt;
    // Hook delegate kept in a field: Windows calls it for every mouse event, so it must never be GC'd.
    private readonly HOOKPROC _proc;
    private UnhookWindowsHookExSafeHandle? _hook;
    private HWND _iconListView;
    private WallpaperWindow? _lastTarget;
    private bool _leftDown;

    public DesktopInput(Func<Point, WallpaperWindow?> windowAt)
    {
        _windowAt = windowAt;
        _proc = HookProc;
    }

    /// <summary>Install (true) or remove (false) the mouse hook. Cheap to call repeatedly.</summary>
    public bool Enabled
    {
        get => _hook is not null;
        set
        {
            if (value == Enabled)
            {
                return;
            }

            if (value)
            {
                Install();
            }
            else
            {
                Uninstall();
            }
        }
    }

    public void Dispose() => Uninstall();

    private void Install()
    {
        _iconListView = DesktopAttacher.FindIconListView();

        // WH_MOUSE_LL runs the callback on THIS thread (via its message loop) for every mouse event
        // system-wide, before the target window gets it. Windows requires a module handle even
        // though nothing is injected; our exe's own handle (GetModuleHandle(null)) is fine.
        // The callback must return quickly: Windows drops hooks that exceed LowLevelHooksTimeout.
        var module = PInvoke.GetModuleHandle((string?)null);
        _hook = PInvoke.SetWindowsHookEx(WINDOWS_HOOK_ID.WH_MOUSE_LL, _proc, module, 0);
        if (_hook.IsInvalid)
        {
            Log.Error("SetWindowsHookEx(WH_MOUSE_LL) failed; wallpaper won't be clickable", new System.ComponentModel.Win32Exception());
            _hook = null;
            return;
        }

        Log.Info($"Mouse hook installed (icon list view 0x{(nint)_iconListView.Value:X}).");
    }

    private void Uninstall()
    {
        if (_hook is null)
        {
            return;
        }

        _hook.Dispose(); // UnhookWindowsHookEx
        _hook = null;
        LeaveCurrent();
        _leftDown = false;
        Log.Info("Mouse hook removed.");
    }

    private LRESULT HookProc(int code, WPARAM wParam, LPARAM lParam)
    {
        // code < 0: Windows says "don't process, just pass on".
        if (code >= 0)
        {
            try
            {
                uint msg = (uint)wParam.Value;
                if (msg is WM_MOUSEMOVE or WM_LBUTTONDOWN or WM_LBUTTONUP or WM_MOUSEWHEEL)
                {
                    var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                    // For WM_MOUSEWHEEL the high word of mouseData is the signed wheel delta
                    // (+120 per notch away from the user).
                    int wheel = msg == WM_MOUSEWHEEL ? (short)(info.mouseData >> 16) : 0;
                    Forward(msg, info.pt, wheel);
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // An exception escaping into Windows' hook chain would crash the process.
                Log.Error("Mouse forwarding failed", ex);
            }
        }

        // Always pass the event on (never swallow): Explorer still selects icons, drags, etc.
        return PInvoke.CallNextHookEx(null, code, wParam, lParam);
    }

    private void Forward(uint msg, Point screen, int wheelDelta)
    {
        if (msg == WM_LBUTTONDOWN)
        {
            _leftDown = true;
        }
        else if (msg == WM_LBUTTONUP)
        {
            _leftDown = false;
        }

        // Only forward where the desktop is actually visible: if another window (or the taskbar)
        // is under the cursor, the click belongs to it, not to the wallpaper behind it.
        if (!IsOverDesktop(screen))
        {
            if (msg == WM_LBUTTONDOWN)
            {
                Log.Info($"Click at {screen} not forwarded: window under cursor isn't the desktop icon view.");
            }

            LeaveCurrent();
            return;
        }

        var target = _windowAt(screen);
        if (!ReferenceEquals(target, _lastTarget))
        {
            LeaveCurrent();
            _lastTarget = target;
        }

        var kind = msg switch
        {
            WM_LBUTTONDOWN => CoreWebView2MouseEventKind.LeftButtonDown,
            WM_LBUTTONUP => CoreWebView2MouseEventKind.LeftButtonUp,
            WM_MOUSEWHEEL => CoreWebView2MouseEventKind.Wheel,
            _ => CoreWebView2MouseEventKind.Move,
        };
        target?.ForwardMouse(kind, screen, _leftDown, wheelDelta);
    }

    private bool IsOverDesktop(Point screen)
    {
        HWND under = PInvoke.WindowFromPoint(screen);
        if (under == _iconListView)
        {
            return true;
        }

        // Explorer may have recreated the list view (e.g. icon refresh); re-find once if stale.
        if (!PInvoke.IsWindow(_iconListView))
        {
            _iconListView = DesktopAttacher.FindIconListView();
            return under == _iconListView;
        }

        return false;
    }

    private void LeaveCurrent()
    {
        // Tell the page the mouse left so hover styles don't stick when the cursor moves onto a window.
        _lastTarget?.ForwardMouseLeave();
        _lastTarget = null;
    }
}

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Backdrop.Host;

/// <summary>
/// Makes WebView2's hidden helper window click-through.
/// </summary>
/// <remarks>
/// In visual (composition) hosting, the WebView2 browser process still creates one invisible
/// top-level popup per WebView ("Chrome_WidgetWin_1", WS_EX_NOACTIVATE | WS_EX_LAYERED |
/// WS_EX_NOREDIRECTIONBITMAP) covering the WebView's screen area, with Chromium's input window
/// inside it (used for IME/accessibility). It draws nothing, but it IS hit-testable — and for a
/// wallpaper it ends up just above Explorer's desktop windows: real clicks land on it instead of
/// the icon list view, so the desktop can't take focus, icons can't be clicked and our mouse hook
/// never turns on. WS_EX_TRANSPARENT on a layered window makes hit-testing skip it (and its
/// children) entirely. We never want real input there: all input goes through SendMouseInput.
/// Changing another process's GWL_EXSTYLE is allowed (same user, same integrity level).
/// </remarks>
internal sealed class WebViewHelperWindows : IDisposable
{
    private const uint EVENT_OBJECT_SHOW = 0x8002;
    private const int OBJID_WINDOW = 0;

    private const WINDOW_EX_STYLE HelperStyle =
        WINDOW_EX_STYLE.WS_EX_NOACTIVATE | WINDOW_EX_STYLE.WS_EX_LAYERED | WINDOW_EX_STYLE.WS_EX_NOREDIRECTIONBITMAP;

    private readonly uint _browserPid;
    // Delegate kept in a field so the GC can't collect it while Windows still calls it.
    private readonly WINEVENTPROC _callback;
    private readonly UnhookWinEventSafeHandle? _hook;

    public WebViewHelperWindows(uint browserPid)
    {
        _browserPid = browserPid;
        _callback = OnWinEvent;

        // Chromium may (re)create or re-show the helper later (navigation, show after pause), so
        // re-check whenever a window of the browser process is shown. Scoped to that one process
        // and delivered on our thread (OUTOFCONTEXT): a handful of events, no polling.
        _hook = PInvoke.SetWinEventHook(EVENT_OBJECT_SHOW, EVENT_OBJECT_SHOW,
            null, _callback, browserPid, 0, PInvoke.WINEVENT_OUTOFCONTEXT);
        if (_hook is null || _hook.IsInvalid)
        {
            Log.Error("SetWinEventHook(SHOW) for WebView2 helper windows failed.");
        }

        ApplyAll();
    }

    public void Dispose() => _hook?.Dispose();

    /// <summary>Checks every top-level window of the browser process (cheap; a few dozen windows).</summary>
    public void ApplyAll()
    {
        PInvoke.EnumWindows((hwnd, _) =>
        {
            MakeClickThrough(hwnd);
            return true;
        }, default);
    }

    private void OnWinEvent(HWINEVENTHOOK hook, uint evt, HWND hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (idObject == OBJID_WINDOW && idChild == 0)
        {
            MakeClickThrough(hwnd);
        }
    }

    private unsafe void MakeClickThrough(HWND hwnd)
    {
        uint pid = 0;
        PInvoke.GetWindowThreadProcessId(hwnd, &pid);
        if (pid != _browserPid || Win32Text.ClassName(hwnd) != "Chrome_WidgetWin_1")
        {
            return;
        }

        var ex = (WINDOW_EX_STYLE)PInvoke.GetWindowLong(hwnd, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
        if ((ex & HelperStyle) != HelperStyle || (ex & WINDOW_EX_STYLE.WS_EX_TRANSPARENT) != 0)
        {
            return; // not the helper (e.g. a real popup), or already done
        }

        PInvoke.SetWindowLong(hwnd, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE, (int)(ex | WINDOW_EX_STYLE.WS_EX_TRANSPARENT));
        Log.Info($"WebView2 helper window 0x{(nint)hwnd.Value:X} made click-through.");
    }
}

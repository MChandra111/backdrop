using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.Accessibility;

namespace Backdrop.Host;

/// <summary>What the foreground window means for us.</summary>
/// <param name="DesktopForeground">The desktop itself is the active window (user clicked it).</param>
/// <param name="FullscreenMonitor">Bounds of the monitor fully covered by the foreground window, or null.</param>
internal readonly record struct ForegroundState(bool DesktopForeground, Rectangle? FullscreenMonitor);

/// <summary>
/// Tracks the foreground window with WinEvent hooks (no polling) and reports whether the desktop is
/// active and whether a fullscreen app covers a monitor.
/// </summary>
internal sealed class ForegroundWatcher : IDisposable
{
    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    private const uint EVENT_SYSTEM_MINIMIZESTART = 0x0016;
    private const uint EVENT_SYSTEM_MINIMIZEEND = 0x0017;
    private const uint EVENT_OBJECT_LOCATIONCHANGE = 0x800B;
    private const uint EVENT_OBJECT_FOCUS = 0x8005;
    private const int OBJID_WINDOW = 0;

    // Full-monitor shell surfaces that are not "an app the user is watching": pausing under them
    // would make the wallpaper blink (Task View / Alt-Tab draw a live desktop behind themselves).
    private static readonly HashSet<string> s_shellClasses = new(StringComparer.Ordinal)
    {
        "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "MultitaskingViewFrame", "ForegroundStaging",
        "XamlExplorerHostIslandWindow", "Windows.UI.Core.CoreWindow", "TaskSwitcherWnd",
    };

    // Delegates referenced from fields so the GC can't collect them while Windows still calls them.
    private readonly WINEVENTPROC _foregroundProc;
    private readonly WINEVENTPROC _locationProc;
    private readonly WINEVENTPROC _desktopFocusProc;
    private UnhookWinEventSafeHandle? _desktopFocusHook;
    private HWND _desktopFocusTarget; // icon list view the focus hook was scoped for
    private readonly UnhookWinEventSafeHandle? _foregroundHook;
    private UnhookWinEventSafeHandle? _locationHook;
    private uint _locationThread;
    private HWND _foreground;
    private ForegroundState _state;

    public ForegroundWatcher()
    {
        _foregroundProc = OnForegroundEvent;
        _locationProc = OnLocationEvent;
        _desktopFocusProc = OnDesktopFocusEvent;

        // Global (all processes), out-of-context: delivered through our own message loop, nothing
        // injected anywhere. Foreground changes are rare (a few per second at most while Alt-Tabbing).
        // MINIMIZEEND too: restoring a window doesn't always re-send FOREGROUND for it.
        // Own process NOT skipped: when our Settings window is active the desktop isn't.
        _foregroundHook = PInvoke.SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_MINIMIZEEND,
            null, _foregroundProc, 0, 0, PInvoke.WINEVENT_OUTOFCONTEXT);
        if (_foregroundHook is null || _foregroundHook.IsInvalid)
        {
            Log.Error("SetWinEventHook(FOREGROUND) failed; interactivity and fullscreen pause disabled.");
        }

        WatchDesktopFocus();
        Track(PInvoke.GetForegroundWindow());
    }

    /// <summary>Raised on the UI thread when <see cref="State"/> changes.</summary>
    public event EventHandler<ForegroundState>? Changed;

    public ForegroundState State => _state;

    /// <summary>The foreground window as last seen (may be null during transitions).</summary>
    public HWND Window => _foreground;

    /// <summary>Raised on the UI thread when <see cref="Window"/> changes (usage tracking).</summary>
    public event EventHandler? WindowChanged;

    public void Dispose()
    {
        _locationHook?.Dispose();
        _desktopFocusHook?.Dispose();
        _foregroundHook?.Dispose();
    }

    private void OnForegroundEvent(HWINEVENTHOOK hook, uint evt, HWND hwnd, int idObject, int idChild, uint thread, uint time)
    {
        // The FOREGROUND..MINIMIZEEND range also contains menu/drag/scroll events we don't want;
        // whatever fired, the truth is GetForegroundWindow().
        if (evt == EVENT_SYSTEM_MINIMIZESTART && hwnd == _foreground && idObject == OBJID_WINDOW)
        {
            // A window minimized by another process (our Enforcer) can stay "foreground" with
            // nothing activated in its place; it is not in use any more, so stop tracking it.
            Track(HWND.Null);
            return;
        }

        if (evt is EVENT_SYSTEM_FOREGROUND or EVENT_SYSTEM_MINIMIZEEND)
        {
            // During some transitions (Win+D minimising a window) GetForegroundWindow() is briefly
            // NULL when the event is processed; the event's own window is then the best answer.
            HWND fg = PInvoke.GetForegroundWindow();
            if (fg.IsNull && evt == EVENT_SYSTEM_FOREGROUND)
            {
                fg = hwnd;
            }

            WatchDesktopFocus(); // Explorer may have restarted: re-scope the focus hook if needed
            Track(fg);
        }
    }

    /// <summary>
    /// Second, independent signal for "the desktop became active": Win+D doesn't reliably deliver
    /// a usable EVENT_SYSTEM_FOREGROUND for the desktop (seen after minimising a window and
    /// pressing Win+D again), but activating the desktop always moves keyboard focus to the icon
    /// list view. Scoped to Explorer's desktop thread, so only a handful of events arrive.
    /// </summary>
    private unsafe void WatchDesktopFocus()
    {
        if (_desktopFocusHook is not null && PInvoke.IsWindow(_desktopFocusTarget))
        {
            return;
        }

        _desktopFocusHook?.Dispose();
        _desktopFocusHook = null;
        _desktopFocusTarget = DesktopAttacher.FindIconListView();
        if (_desktopFocusTarget.IsNull)
        {
            return; // desktop not there yet (Explorer starting); retried on the next foreground event
        }

        uint pid = 0;
        uint thread = PInvoke.GetWindowThreadProcessId(_desktopFocusTarget, &pid);
        _desktopFocusHook = PInvoke.SetWinEventHook(EVENT_OBJECT_FOCUS, EVENT_OBJECT_FOCUS,
            null, _desktopFocusProc, pid, thread, PInvoke.WINEVENT_OUTOFCONTEXT);
    }

    private void OnDesktopFocusEvent(HWINEVENTHOOK hook, uint evt, HWND hwnd, int idObject, int idChild, uint thread, uint time)
    {
        HWND fg = PInvoke.GetForegroundWindow();
        if (fg != _foreground)
        {
            Log.Info($"Foreground change seen via desktop focus event (class {Win32Text.ClassName(fg)}).");
            Track(fg);
        }
    }

    private void OnLocationEvent(HWINEVENTHOOK hook, uint evt, HWND hwnd, int idObject, int idChild, uint thread, uint time)
    {
        // F11 in a browser / a game switching to fullscreen changes size without changing focus.
        if (hwnd == _foreground && idObject == OBJID_WINDOW)
        {
            Evaluate();
        }
    }

    private unsafe void Track(HWND foreground)
    {
        bool changed = foreground != _foreground;
        _foreground = foreground;

        // Watch size changes of the foreground window only: scope the LOCATIONCHANGE hook to its
        // thread (re-scoped on every foreground change) so we don't see every window moving and
        // the cursor's own location events system-wide.
        uint pid = 0;
        uint thread = foreground.IsNull ? 0 : PInvoke.GetWindowThreadProcessId(foreground, &pid);
        if (thread != _locationThread)
        {
            _locationHook?.Dispose();
            _locationHook = null;
            _locationThread = thread;
            if (thread != 0)
            {
                _locationHook = PInvoke.SetWinEventHook(EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_LOCATIONCHANGE,
                    null, _locationProc, pid, thread, PInvoke.WINEVENT_OUTOFCONTEXT);
            }
        }

        Evaluate();
        if (changed)
        {
            WindowChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void Evaluate()
    {
        HWND fg = _foreground;
        bool desktop = DesktopAttacher.IsDesktopWindow(fg);
        Rectangle? fullscreen = desktop ? null : FullscreenMonitorOf(fg);

        var state = new ForegroundState(desktop, fullscreen);
        if (state != _state)
        {
            _state = state;
            Log.Info($"Foreground: desktop={desktop}, fullscreen={(fullscreen is { } r ? r.ToString() : "none")} " +
                     $"(class {Win32Text.ClassName(fg)}).");
            Changed?.Invoke(this, state);
        }
    }

    private static Rectangle? FullscreenMonitorOf(HWND hwnd)
    {
        if (hwnd.IsNull || !PInvoke.IsWindowVisible(hwnd) || PInvoke.IsIconic(hwnd)
            || s_shellClasses.Contains(Win32Text.ClassName(hwnd)))
        {
            return null;
        }

        if (!PInvoke.GetWindowRect(hwnd, out RECT w))
        {
            return null;
        }

        // Physical pixels on both sides (we're PerMonitorV2-aware).
        var info = new MONITORINFO { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        HMONITOR monitor = PInvoke.MonitorFromWindow(hwnd, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONULL);
        if (monitor.Value == default || !PInvoke.GetMonitorInfo(monitor, ref info))
        {
            return null;
        }

        RECT m = info.rcMonitor;
        // ">=" not "==": fullscreen games/borderless windows often overhang by a few pixels.
        bool covers = w.left <= m.left && w.top <= m.top && w.right >= m.right && w.bottom >= m.bottom;
        return covers ? Rectangle.FromLTRB(m.left, m.top, m.right, m.bottom) : null;
    }
}

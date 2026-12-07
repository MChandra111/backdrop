using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Accessibility;

namespace Backdrop.Host;

/// <summary>
/// Tells us when Explorer moves or resizes the window our wallpapers are parented to. After a
/// display change Explorer resizes WorkerW to the new virtual screen *after* WM_DISPLAYCHANGE, and
/// our children (positioned in parent-client coordinates) shift with it — so we must re-place them
/// when that happens. Event-driven via a WinEvent hook; no polling.
/// </summary>
internal sealed class ParentWatcher : IDisposable
{
    private const uint EVENT_OBJECT_LOCATIONCHANGE = 0x800B;
    private const int OBJID_WINDOW = 0;

    private readonly HWND _parent;
    // The callback delegate must outlive the hook: if the GC collected it, Windows would call
    // into freed memory. Holding it in a field keeps it alive as long as this object.
    private readonly WINEVENTPROC _callback;
    private readonly UnhookWinEventSafeHandle? _hook;

    public ParentWatcher(HWND parent)
    {
        _parent = parent;
        _callback = OnWinEvent;

        uint thread;
        uint pid;
        unsafe
        {
            thread = PInvoke.GetWindowThreadProcessId(parent, &pid);
        }

        // OUTOFCONTEXT: events are delivered to *our* thread's message loop (no DLL injected into
        // Explorer). Scoping to Explorer's desktop thread keeps the event rate tiny.
        _hook = PInvoke.SetWinEventHook(EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_LOCATIONCHANGE,
            null, _callback, pid, thread, PInvoke.WINEVENT_OUTOFCONTEXT | PInvoke.WINEVENT_SKIPOWNPROCESS);
        if (_hook is null || _hook.IsInvalid)
        {
            Log.Error("SetWinEventHook(LOCATIONCHANGE) failed; wallpapers may drift after display changes.");
        }
    }

    /// <summary>Raised on the UI thread when the parent window moved or was resized.</summary>
    public event EventHandler? ParentMoved;

    public void Dispose() => _hook?.Dispose(); // UnhookWinEvent

    private void OnWinEvent(HWINEVENTHOOK hook, uint evt, HWND hwnd, int idObject, int idChild, uint thread, uint time)
    {
        // The hook reports every window on that thread; we only care about the parent itself.
        if (hwnd == _parent && idObject == OBJID_WINDOW)
        {
            ParentMoved?.Invoke(this, EventArgs.Empty);
        }
    }
}

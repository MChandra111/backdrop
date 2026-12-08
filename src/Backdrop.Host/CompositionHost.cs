using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.DirectComposition;

namespace Backdrop.Host;

/// <summary>
/// The DirectComposition objects that let WebView2 draw into one of our windows in "visual
/// hosting" mode: a device, a target bound to the HWND, and one root visual. WebView2 attaches its
/// own content visual under ours; the desktop window manager (DWM) composes the result.
/// </summary>
/// <remarks>
/// Why composition instead of plain HWND hosting: with an HWND controller, Chromium creates its
/// own input window and tracks the mouse itself (TrackMouseEvent, SetCursor). On the desktop the
/// icon list view is the real window under the cursor, so Chromium immediately sees "mouse left"
/// and both processes fight over the cursor → flicker. In visual mode the WebView has no input
/// window at all; we hand it every mouse event explicitly (SendMouseInput).
/// </remarks>
internal sealed class CompositionHost : IDisposable
{
    private IDCompositionDevice? _device;
    private IDCompositionTarget? _target;
    private IDCompositionVisual? _visual;

    public CompositionHost(HWND hwnd)
    {
        // Null rendering device: we never draw anything ourselves (no CreateSurface), WebView2
        // renders with its own GPU device. Microsoft's WebView2 sample does exactly this.
        PInvoke.DCompositionCreateDevice2(null, typeof(IDCompositionDevice).GUID, out object device).ThrowOnFailure();
        _device = (IDCompositionDevice)device;

        // topmost: our visual tree draws above the window's own (GDI) content — the black
        // background WinForms paints, which only shows until the page's first frame.
        // Works for child windows too; the one rule is that WE own the HWND (its parent being
        // Explorer's WorkerW doesn't matter).
        _device.CreateTargetForHwnd(hwnd, true, out _target);
        _device.CreateVisual(out _visual);
        _target.SetRoot(_visual);
        // We never set an offset/clip on the visual: it stays at 0,0 and the WebView's Bounds do
        // the sizing. (The overloaded SetOffsetX/SetClip methods are also an interop trap.)
        Commit();
    }

    /// <summary>The root visual; give it to CoreWebView2CompositionController.RootVisualTarget.</summary>
    public object Visual => _visual ?? throw new ObjectDisposedException(nameof(CompositionHost));

    /// <summary>DirectComposition batches changes until Commit (like a transaction).</summary>
    public void Commit() => _device?.Commit();

    public void Dispose()
    {
        // Explorer may already have destroyed our HWND (restart), so any of these can fail; the
        // objects are released regardless.
        try
        {
            _target?.SetRoot(null!);
            Commit();
        }
        catch (Exception ex) when (ex is COMException or InvalidComObjectException)
        {
        }

        Release(ref _visual);
        Release(ref _target);
        Release(ref _device);
    }

    private static void Release<T>(ref T? comObject)
        where T : class
    {
        if (comObject is not null && Marshal.IsComObject(comObject))
        {
            // Release now rather than waiting for the GC finaliser: these hold GPU/DWM resources.
            Marshal.FinalReleaseComObject(comObject);
        }

        comObject = null;
    }
}

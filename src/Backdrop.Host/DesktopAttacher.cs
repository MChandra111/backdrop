using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Backdrop.Host;

/// <summary>Which desktop window hierarchy Explorer is using.</summary>
internal enum DesktopLayout
{
    /// <summary>Win10 / Win11 ≤ 23H2: icons live in a top-level WorkerW; a second, empty top-level
    /// WorkerW behind it paints the wallpaper and is where we parent.</summary>
    Classic,

    /// <summary>Win11 24H2+: Progman itself hosts SHELLDLL_DefView (icons) and a child WorkerW
    /// (wallpaper). We become a child of Progman, z-ordered between the two.</summary>
    Raised,
}

/// <param name="Parent">Window to SetParent() our wallpaper into.</param>
/// <param name="InsertAfter">Sibling to z-order directly below (Raised layout), or null.</param>
internal readonly record struct DesktopTarget(HWND Parent, HWND InsertAfter, DesktopLayout Layout);

/// <summary>
/// Finds where a wallpaper window must be parented so it draws above the wallpaper but below the
/// desktop icons. Pure discovery: it never touches our own window (WallpaperWindow does that).
/// </summary>
internal static class DesktopAttacher
{
    // Undocumented but long-stable Progman message: asks Explorer to split the desktop into an
    // icon layer and a separate WorkerW wallpaper layer behind it (the same thing it does for the
    // wallpaper slideshow fade). Without it there is no window "between" wallpaper and icons.
    private const uint WM_SPAWN_WORKERW = 0x052C;

    public static DesktopTarget? FindTarget()
    {
        HWND progman = PInvoke.FindWindow("Progman", null);
        if (progman.IsNull)
        {
            return null; // Explorer not running (yet).
        }

        SpawnWorkerW(progman);

        // Structural detection, not OS build numbers: Insider builds and future updates move the
        // boundary around, but "who is the parent of SHELLDLL_DefView" is what actually matters.
        HWND defViewHost = FindDefViewHost();
        if (defViewHost.IsNull)
        {
            return null;
        }

        if (defViewHost != progman)
        {
            // Classic: defViewHost is a top-level WorkerW. The wallpaper WorkerW is the next
            // top-level window after it (FindWindowEx with a null parent walks top-level windows).
            HWND workerW = PInvoke.FindWindowEx(HWND.Null, defViewHost, "WorkerW", null);
            return workerW.IsNull ? null : new DesktopTarget(workerW, HWND.Null, DesktopLayout.Classic);
        }

        // Icons are still inside Progman. On 24H2+ that's normal and Progman also has a child
        // WorkerW for the wallpaper. On Win10 it means the 0x052C split hasn't happened yet →
        // return null and let the caller retry.
        HWND defView = PInvoke.FindWindowEx(progman, HWND.Null, "SHELLDLL_DefView", null);
        HWND childWorkerW = PInvoke.FindWindowEx(progman, HWND.Null, "WorkerW", null);
        if (!defView.IsNull && !childWorkerW.IsNull)
        {
            return new DesktopTarget(progman, defView, DesktopLayout.Raised);
        }

        return null;
    }

    /// <summary>
    /// Re-applies the current wallpaper so Explorer repaints the desktop after we leave; otherwise
    /// the last frame of our window can linger until something else invalidates the desktop.
    /// </summary>
    public static unsafe void RefreshWallpaper()
    {
        const int MaxPath = 260;
        char* path = stackalloc char[MaxPath];
        if (!PInvoke.SystemParametersInfo(SYSTEM_PARAMETERS_INFO_ACTION.SPI_GETDESKWALLPAPER, MaxPath, path, 0))
        {
            return;
        }

        // No SPIF_UPDATEINIFILE: we only want a repaint, not to write the user's profile.
        // Never pass a null path here — that would reset the user's wallpaper to the default.
        PInvoke.SystemParametersInfo(SYSTEM_PARAMETERS_INFO_ACTION.SPI_SETDESKWALLPAPER, 0, path, 0);
    }

    private static unsafe void SpawnWorkerW(HWND progman)
    {
        // SendMessageTimeout (not SendMessage) so a hung Explorer can't hang us.
        // 0xD/1 is the form newer Windows builds expect; 0/0 is the classic form. Both are
        // harmless no-ops if the desktop is already split. Result pointer null: we don't need it.
        PInvoke.SendMessageTimeout(progman, WM_SPAWN_WORKERW, new WPARAM(0xD), new LPARAM(1),
            SEND_MESSAGE_TIMEOUT_FLAGS.SMTO_NORMAL, 1000, null);
        PInvoke.SendMessageTimeout(progman, WM_SPAWN_WORKERW, new WPARAM(0), new LPARAM(0),
            SEND_MESSAGE_TIMEOUT_FLAGS.SMTO_NORMAL, 1000, null);
    }

    /// <summary>
    /// True if <paramref name="hwnd"/> is the desktop itself (the top-level window hosting the
    /// icons). Clicking empty desktop makes this window the foreground window.
    /// </summary>
    public static bool IsDesktopWindow(HWND hwnd)
    {
        if (hwnd.IsNull)
        {
            return false;
        }

        string cls = Win32Text.ClassName(hwnd);
        return (cls == "Progman" || cls == "WorkerW")
               && !PInvoke.FindWindowEx(hwnd, HWND.Null, "SHELLDLL_DefView", null).IsNull;
    }

    /// <summary>The icon list view (SysListView32 inside SHELLDLL_DefView): the window that is
    /// actually under the cursor wherever the desktop is visible.</summary>
    public static HWND FindIconListView()
    {
        HWND host = FindDefViewHost();
        if (host.IsNull)
        {
            return HWND.Null;
        }

        HWND defView = PInvoke.FindWindowEx(host, HWND.Null, "SHELLDLL_DefView", null);
        return defView.IsNull ? HWND.Null : PInvoke.FindWindowEx(defView, HWND.Null, "SysListView32", null);
    }

    /// <summary>Returns the top-level window whose direct child is SHELLDLL_DefView.</summary>
    private static HWND FindDefViewHost()
    {
        HWND host = HWND.Null;
        PInvoke.EnumWindows((hwnd, _) =>
        {
            if (!PInvoke.FindWindowEx(hwnd, HWND.Null, "SHELLDLL_DefView", null).IsNull)
            {
                host = hwnd;
                return false; // stop enumerating
            }

            return true;
        }, default);
        return host;
    }
}

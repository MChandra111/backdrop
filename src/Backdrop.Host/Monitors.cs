using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.HiDpi;

namespace Backdrop.Host;

/// <param name="Id">Stable identity of the physical monitor (device-interface path), used in config.</param>
/// <param name="DeviceName">GDI name like \\.\DISPLAY2 — can be renumbered across reboots/docking.</param>
/// <param name="Bounds">Monitor rect in virtual-screen physical pixels (may be negative).</param>
/// <param name="Dpi">Effective DPI (96 = 100% scale).</param>
internal sealed record MonitorInfo(string Id, string DeviceName, Rectangle Bounds, bool IsPrimary, uint Dpi)
{
    /// <summary>The "n" of \\.\DISPLAYn, used as a human label (usually matches Windows Settings).</summary>
    public int Number => int.TryParse(new string(DeviceName.Where(char.IsDigit).ToArray()), out int n) ? n : 0;

    public double Scale => Dpi / 96.0;

    public string Describe() =>
        $"Display {Number} — {Bounds.Width}×{Bounds.Height} at ({Bounds.X}, {Bounds.Y}) · {Scale:P0}{(IsPrimary ? "  [primary]" : "")}";
}

/// <summary>
/// Monitor enumeration straight from Win32. We don't use WinForms' Screen.AllScreens: it is cached
/// and its refresh after WM_DISPLAYCHANGE isn't guaranteed, and it gives neither DPI nor a stable id.
/// </summary>
internal static class Monitors
{
    // EnumDisplayDevices flag: return the monitor's device-interface path in DeviceID
    // (\\?\DISPLAY#GSM5B09#...#{guid}) instead of the generic "MONITOR\GSM5B09\{...}" string.
    private const uint EDD_GET_DEVICE_INTERFACE_NAME = 0x1;

    public static unsafe IReadOnlyList<MonitorInfo> Enumerate()
    {
        var result = new List<MonitorInfo>();
        PInvoke.EnumDisplayMonitors(default(HDC),(RECT?)null, (hmon, _, _, _) =>
        {
            var mi = new MONITORINFOEXW();
            mi.monitorInfo.cbSize = (uint)sizeof(MONITORINFOEXW);
            // The EX struct starts with MONITORINFO; cbSize tells Windows to also fill szDevice.
            if (!PInvoke.GetMonitorInfo(hmon, (MONITORINFO*)&mi))
            {
                return true; // monitor vanished mid-enumeration; skip it
            }

            string device = mi.szDevice.ToString();
            RECT r = mi.monitorInfo.rcMonitor;
            // MDT_EFFECTIVE_DPI = the user's scale setting for that monitor. Because we're
            // PerMonitorV2-aware, Windows reports the real per-monitor value, not a virtualised 96.
            uint dpi = PInvoke.GetDpiForMonitor(hmon, MONITOR_DPI_TYPE.MDT_EFFECTIVE_DPI, out uint dpiX, out _).Succeeded
                ? dpiX
                : 96;
            bool primary = (mi.monitorInfo.dwFlags & PInvoke.MONITORINFOF_PRIMARY) != 0;

            result.Add(new MonitorInfo(StableId(device), device,
                Rectangle.FromLTRB(r.left, r.top, r.right, r.bottom), primary, dpi));
            return true;
        }, default);

        // Deterministic order: primary first, then left-to-right, top-to-bottom.
        return result
            .OrderByDescending(m => m.IsPrimary)
            .ThenBy(m => m.Bounds.X)
            .ThenBy(m => m.Bounds.Y)
            .ToList();
    }

    private static unsafe string StableId(string gdiDeviceName)
    {
        // An adapter output (\\.\DISPLAYn) lists every monitor that has been driven by it, not
        // just the current one — e.g. after Win+P "PC screen only" index 0 can be a now-inactive
        // monitor. Pick the entry flagged ACTIVE; fall back to the first one.
        const uint DISPLAY_DEVICE_ACTIVE = 0x1;
        string? first = null;
        for (uint i = 0; ; i++)
        {
            var dd = new DISPLAY_DEVICEW { cb = (uint)sizeof(DISPLAY_DEVICEW) };
            if (!PInvoke.EnumDisplayDevices(gdiDeviceName, i, ref dd, EDD_GET_DEVICE_INTERFACE_NAME))
            {
                break;
            }

            string id = dd.DeviceID.ToString();
            if (string.IsNullOrEmpty(id))
            {
                continue;
            }

            if (((uint)dd.StateFlags & DISPLAY_DEVICE_ACTIVE) != 0)
            {
                return id;
            }

            first ??= id;
        }

        return first ?? gdiDeviceName; // fallback (e.g. some virtual/remote displays have no interface path)
    }
}

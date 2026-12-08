using System.Diagnostics;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Threading;

namespace Backdrop.Host;

/// <summary>The app behind a window. Exe is the lower-case file name ("notepad.exe") — the key
/// used for usage history and rules.</summary>
internal sealed record AppInfo(string Exe, string DisplayName, uint ProcessId);

/// <summary>
/// Maps a window to its process, and holds the hardcoded list of processes enforcement must never
/// touch. Only the executable name is ever recorded — never window titles.
/// </summary>
internal static class ProcessIdentity
{
    // Never minimized, covered or closed, whatever the rules say: shell, session and security
    // processes (breaking them can lock the user out of their own desktop), plus ourselves.
    private static readonly HashSet<string> s_protected = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer.exe", "csrss.exe", "dwm.exe", "winlogon.exe", "lsass.exe", "services.exe",
        "smss.exe", "svchost.exe", "wininit.exe", "sihost.exe", "ctfmon.exe", "fontdrvhost.exe",
        "ShellExperienceHost.exe", "StartMenuExperienceHost.exe", "SearchHost.exe", "SearchApp.exe",
        "SearchUI.exe", "LockApp.exe", "LogonUI.exe", "Taskmgr.exe", "consent.exe", "RuntimeBroker.exe",
        "ApplicationFrameHost.exe", "TextInputHost.exe", "SystemSettings.exe", "SecurityHealthSystray.exe",
        "SecHealthUI.exe", "UserOOBEBroker.exe", "dllhost.exe", "conhost.exe", "audiodg.exe",
        "Backdrop.Host.exe",
    };

    private static readonly Dictionary<string, string> s_displayNames = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Processes rules are never enforced on (shown to the user when they try).</summary>
    public static bool IsProtected(string exe) => s_protected.Contains(exe);

    /// <summary>App that owns <paramref name="hwnd"/>, or null if it can't be determined.</summary>
    public static unsafe AppInfo? FromWindow(HWND hwnd)
    {
        if (hwnd.IsNull)
        {
            return null;
        }

        uint pid = 0;
        PInvoke.GetWindowThreadProcessId(hwnd, &pid);
        if (pid == 0)
        {
            return null;
        }

        string? path = ImagePath(pid);
        if (path is null)
        {
            return null;
        }

        // UWP apps (Calculator, Settings, Store apps…) are drawn inside a frame window owned by
        // ApplicationFrameHost.exe; the real app is the process owning the CoreWindow child.
        if (Path.GetFileName(path).Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
        {
            HWND core = PInvoke.FindWindowEx(hwnd, HWND.Null, "Windows.UI.Core.CoreWindow", null);
            uint corePid = 0;
            if (!core.IsNull)
            {
                PInvoke.GetWindowThreadProcessId(core, &corePid);
            }

            if (corePid != 0 && corePid != pid && ImagePath(corePid) is { } corePath)
            {
                pid = corePid;
                path = corePath;
            }
        }

        string exe = Path.GetFileName(path).ToLowerInvariant();
        return new AppInfo(exe, DisplayName(exe, path), pid);
    }

    /// <summary>Full image path of a process. PROCESS_QUERY_LIMITED_INFORMATION is the one access
    /// right granted even for most elevated/protected processes, and no admin is needed.</summary>
    private static unsafe string? ImagePath(uint pid)
    {
        HANDLE process = PInvoke.OpenProcess(PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (process.IsNull)
        {
            return null;
        }

        try
        {
            const int Max = 1024;
            char* buffer = stackalloc char[Max];
            uint size = Max;
            return PInvoke.QueryFullProcessImageName(process, PROCESS_NAME_FORMAT.PROCESS_NAME_WIN32, new PWSTR(buffer), &size)
                ? new string(buffer, 0, (int)size)
                : null;
        }
        finally
        {
            PInvoke.CloseHandle(process);
        }
    }

    /// <summary>"Google Chrome" for chrome.exe (the exe's version-info description), cached.</summary>
    private static string DisplayName(string exe, string path)
    {
        if (s_displayNames.TryGetValue(exe, out string? name))
        {
            return name;
        }

        try
        {
            name = FileVersionInfo.GetVersionInfo(path).FileDescription;
        }
        catch (Exception ex) when (ex is FileNotFoundException or UnauthorizedAccessException or IOException)
        {
            name = null;
        }

        name = string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(exe) : name.Trim();
        s_displayNames[exe] = name;
        return name;
    }
}

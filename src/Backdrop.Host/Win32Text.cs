using Windows.Win32;
using Windows.Win32.Foundation;

namespace Backdrop.Host;

/// <summary>Small string helpers over Win32 APIs that fill caller-provided buffers.</summary>
internal static class Win32Text
{
    /// <summary>Window class name (e.g. "Progman", "Chrome_RenderWidgetHostHWND"), or "".</summary>
    public static unsafe string ClassName(HWND hwnd)
    {
        // Class names are limited to 256 chars; a stack buffer avoids any allocation besides the result.
        const int Max = 257;
        char* buffer = stackalloc char[Max];
        int len = PInvoke.GetClassName(hwnd, new PWSTR(buffer), Max);
        return len > 0 ? new string(buffer, 0, len) : "";
    }
}

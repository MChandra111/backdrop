using Windows.Win32;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Backdrop.Host;

/// <summary>
/// Hidden window that tells us when Explorer (re)starts, so the wallpaper can re-attach.
/// When Explorer dies, the WorkerW/Progman we were parented to is destroyed, taking our window
/// with it; the new Explorer broadcasts "TaskbarCreated" once its taskbar is up.
/// </summary>
internal sealed class ShellWatcher : NativeWindow, IDisposable
{
    private readonly uint _taskbarCreatedMsg;

    public ShellWatcher()
    {
        // Registered messages get a system-wide ID shared by every process using the same name.
        _taskbarCreatedMsg = PInvoke.RegisterWindowMessage("TaskbarCreated");

        // Must be a TOP-LEVEL window: TaskbarCreated is broadcast (HWND_BROADCAST) only to
        // top-level windows, and message-only (HWND_MESSAGE) windows never receive broadcasts.
        // It is never shown; TOOLWINDOW keeps it out of Alt-Tab regardless.
        CreateHandle(new CreateParams
        {
            Caption = "Backdrop.ShellWatcher",
            ExStyle = (int)WINDOW_EX_STYLE.WS_EX_TOOLWINDOW,
        });
    }

    public event EventHandler? ExplorerRestarted;

    protected override void WndProc(ref Message m)
    {
        if ((uint)m.Msg == _taskbarCreatedMsg)
        {
            ExplorerRestarted?.Invoke(this, EventArgs.Empty);
        }

        base.WndProc(ref m);
    }

    public void Dispose() => DestroyHandle();
}

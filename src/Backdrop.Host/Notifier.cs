using System.Security;
using Microsoft.Win32;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;
using Windows.Win32;

namespace Backdrop.Host;

internal enum NotifyKind
{
    /// <summary>A normal toast: slides in, times out into Action Center.</summary>
    Info,
    /// <summary>Stays on screen until dismissed (Pomodoro phase end, wrap-up, break nudge).</summary>
    Reminder,
}

/// <summary>
/// Every user-facing notification goes through here: a real Windows toast attributed to "Backdrop",
/// or the tray balloon if toasts are unavailable (turned off for us, policy, or an API failure).
/// </summary>
internal sealed class Notifier
{
    // Our AppUserModelID: the identity Windows files our toasts (and their on/off switch) under.
    private const string AppId = "Backdrop.Host";
    private const string AppName = "Backdrop";

    private readonly NotifyIcon _tray;
    private ToastNotifier? _toasts;
    private bool _loggedFallback;

    public Notifier(NotifyIcon tray)
    {
        _tray = tray;
        try
        {
            _toasts = ToastNotificationManager.CreateToastNotifier(AppId);
        }
        catch (Exception ex)
        {
            Log.Error($"Toasts unavailable, using tray balloons: {ex.Message}");
        }
    }

    /// <summary>
    /// Give this unpackaged exe a toast identity. Windows only shows toasts for a registered
    /// AppUserModelID; packaged apps get one from their manifest, classic apps normally need a
    /// Start-menu shortcut carrying it. The HKCU "AppUserModelId" key below is the shortcut-free
    /// registration (the same one the Windows Community Toolkit uses): per user, no admin.
    /// Must run before any window exists, because the process-wide ID is read when windows are created.
    /// </summary>
    public static void RegisterIdentity()
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey($@"Software\Classes\AppUserModelId\{AppId}");
            key.SetValue("DisplayName", AppName);
            // Also stamps our windows with the same ID (taskbar grouping) — harmless, and it makes
            // Windows attribute the toasts to this process rather than "Windows Explorer".
            var hr = PInvoke.SetCurrentProcessExplicitAppUserModelID(AppId);
            Log.Info(hr.Succeeded
                ? $"Toast identity '{AppId}' registered."
                : $"SetCurrentProcessExplicitAppUserModelID failed (0x{hr.Value:X8}); toasts may be attributed oddly.");
        }
        catch (Exception ex)
        {
            Log.Error($"Toast identity registration failed: {ex.Message}");
        }
    }

    /// <param name="tag">Optional: a later toast with the same tag replaces this one (e.g. break nudges).</param>
    public void Show(string text, NotifyKind kind = NotifyKind.Info, string? tag = null)
    {
        if (TryToast(text, kind, tag))
        {
            return;
        }

        _tray.ShowBalloonTip(kind == NotifyKind.Reminder ? 10000 : 8000, AppName, text, ToolTipIcon.Info);
    }

    private bool TryToast(string text, NotifyKind kind, string? tag)
    {
        if (_toasts is null)
        {
            return false;
        }

        try
        {
            // Checked every time: the user can switch Backdrop off in Windows Settings while we run.
            if (_toasts.Setting != NotificationSetting.Enabled)
            {
                LogFallbackOnce($"toasts are switched off ({_toasts.Setting})");
                return false;
            }

            // scenario="reminder" keeps the toast on screen until dismissed; Windows requires at
            // least one button for it, so add the system-handled (localized) Dismiss button.
            string scenario = kind == NotifyKind.Reminder ? " scenario=\"reminder\"" : "";
            string actions = kind == NotifyKind.Reminder
                ? "<actions><action activationType=\"system\" arguments=\"dismiss\" content=\"\"/></actions>"
                : "";
            var xml = new XmlDocument();
            xml.LoadXml($"<toast{scenario}><visual><binding template=\"ToastGeneric\">" +
                        $"<text>{SecurityElement.Escape(text)}</text></binding></visual>{actions}</toast>");

            var toast = new ToastNotification(xml);
            if (!string.IsNullOrEmpty(tag))
            {
                toast.Tag = tag.Length > 64 ? tag[..64] : tag; // Windows limit: 64 chars
            }

            toast.Failed += (_, e) => Log.Error($"Toast failed: 0x{e.ErrorCode.HResult:X8}");
            _toasts.Show(toast);
            Log.Info($"Toast shown ({kind}).");
            return true;
        }
        catch (Exception ex)
        {
            LogFallbackOnce(ex.Message);
            return false;
        }
    }

    private void LogFallbackOnce(string why)
    {
        if (!_loggedFallback)
        {
            _loggedFallback = true;
            Log.Info($"Using tray balloon instead of a toast: {why}.");
        }
    }
}

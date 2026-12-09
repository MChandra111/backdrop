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
    /// Give this unpackaged exe a toast identity. Windows only shows toasts for an AppUserModelID it
    /// knows; packaged apps get one from their manifest, classic exes from a Start-menu shortcut
    /// that carries the ID. (A shortcut-free HKCU "AppUserModelId" key was tried first: on Windows 10
    /// 22H2 the notifier then reports "element not found" / DisabledForUser and drops every toast.)
    /// Per user, no admin. Must run before any window exists: the process-wide ID is read when
    /// windows are created.
    /// </summary>
    public static void RegisterIdentity()
    {
        try
        {
            // Rewritten every start (one small file) so it always points at the exe that's running,
            // whether that's bin\Debug during development or a published copy.
            string lnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), $"{AppName}.lnk");
            WriteShortcut(lnk, Environment.ProcessPath ?? Application.ExecutablePath);
            RemoveOldRegistryIdentity();

            // Also stamps our windows with the same ID (taskbar grouping) — harmless, and it ties
            // the toasts to this process and to the shortcut above.
            var hr = PInvoke.SetCurrentProcessExplicitAppUserModelID(AppId);
            Log.Info(hr.Succeeded
                ? $"Toast identity '{AppId}' registered via Start-menu shortcut."
                : $"SetCurrentProcessExplicitAppUserModelID failed (0x{hr.Value:X8}); toasts may be attributed oddly.");
        }
        catch (Exception ex)
        {
            Log.Error($"Toast identity registration failed: {ex.GetType().Name} 0x{ex.HResult:X8} {ex.Message}");
        }
    }

    /// <summary>Create the .lnk via the shell's COM ShellLink object; the AppUserModelID is a property
    /// on the link's property store (System.AppUserModel.ID), which is what the toast platform reads.</summary>
    private static unsafe void WriteShortcut(string lnkPath, string exePath)
    {
        var link = (Windows.Win32.UI.Shell.IShellLinkW)new Windows.Win32.UI.Shell.ShellLink();
        link.SetPath(exePath);
        link.SetWorkingDirectory(Path.GetDirectoryName(exePath)!);
        link.SetDescription("Backdrop: interactive wallpaper dashboard");

        var store = (Windows.Win32.UI.Shell.PropertiesSystem.IPropertyStore)link;
        fixed (char* id = AppId)
        {
            // PROPVARIANT holding a borrowed wide string (VT_LPWSTR). SetValue copies it, so pointing
            // at our pinned string is fine and nothing needs PropVariantClear.
            var value = default(Windows.Win32.System.Com.StructuredStorage.PROPVARIANT);
            value.Anonymous.Anonymous.vt = Windows.Win32.System.Variant.VARENUM.VT_LPWSTR;
            value.Anonymous.Anonymous.Anonymous.pwszVal = id;
            store.SetValue(PInvoke.PKEY_AppUserModel_ID, value);
        }

        store.Commit();
        ((Windows.Win32.System.Com.IPersistFile)link).Save(lnkPath, true);
    }

    /// <summary>The first attempt at this phase wrote this key; tidy it away (no-op if absent).</summary>
    private static void RemoveOldRegistryIdentity() =>
        Registry.CurrentUser.DeleteSubKey($@"Software\Classes\AppUserModelId\{AppId}", throwOnMissingSubKey: false);

    /// <param name="tag">Optional: a later toast with the same tag replaces this one (e.g. break nudges).</param>
    /// <param name="silent">True when Backdrop plays its own sound for this one (no Windows sound on top).</param>
    public void Show(string text, NotifyKind kind = NotifyKind.Info, string? tag = null, bool silent = false)
    {
        if (TryToast(text, kind, tag, silent))
        {
            return;
        }

        _tray.ShowBalloonTip(kind == NotifyKind.Reminder ? 10000 : 8000, AppName, text, ToolTipIcon.Info);
    }

    private bool TryToast(string text, NotifyKind kind, string? tag, bool silent)
    {
        if (_toasts is null)
        {
            return false;
        }

        try
        {
            // Checked every time: the user can switch Backdrop off in Windows Settings while we run.
            // For an app registered without a Start-menu shortcut this getter can throw ("element
            // not found") even though Show works, so an exception here means "unknown", not "off".
            NotificationSetting? setting = null;
            try
            {
                setting = _toasts.Setting;
            }
            catch (Exception ex)
            {
                LogSettingErrorOnce(ex);
            }

            if (setting is { } s && s != NotificationSetting.Enabled)
            {
                LogFallbackOnce($"toasts are switched off ({s})");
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
                        $"<text>{SecurityElement.Escape(text)}</text></binding></visual>{actions}" +
                        (silent ? "<audio silent=\"true\"/>" : "") + "</toast>");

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
            // WinRT errors often carry an empty Message; the HRESULT is what identifies them.
            LogFallbackOnce($"{ex.GetType().Name} 0x{ex.HResult:X8} {ex.Message}".TrimEnd());
            return false;
        }
    }

    private bool _loggedSettingError;

    private void LogSettingErrorOnce(Exception ex)
    {
        if (!_loggedSettingError)
        {
            _loggedSettingError = true;
            Log.Info($"Toast on/off state unreadable (0x{ex.HResult:X8}); trying to show toasts anyway.");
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

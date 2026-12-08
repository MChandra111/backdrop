using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Power;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Backdrop.Host;

/// <summary>
/// Hidden top-level window that receives the system-wide notifications the app reacts to:
/// Explorer restart (TaskbarCreated), display topology/resolution/scale changes, and our global
/// hotkey. One window, no polling.
/// </summary>
internal sealed class MessageWindow : NativeWindow, IDisposable
{
    private const int HotkeyId = 1;
    private const int WM_DISPLAYCHANGE = 0x007E;
    private const int WM_SETTINGCHANGE = 0x001A;
    private const int WM_DPICHANGED = 0x02E0;
    private const int WM_HOTKEY = 0x0312;
    private const int WM_POWERBROADCAST = 0x0218;
    private const int PBT_POWERSETTINGCHANGE = 0x8013;
    private const int PBT_APMSUSPEND = 0x0004;
    private const int PBT_APMRESUMESUSPEND = 0x0007;
    private const int PBT_APMRESUMEAUTOMATIC = 0x0012;
    private const int WM_WTSSESSION_CHANGE = 0x02B1;
    private const int WTS_SESSION_LOCK = 0x7;
    private const int WTS_SESSION_UNLOCK = 0x8;

    // GUID_POWER_SAVING_STATUS from winnt.h (battery saver on/off).
    private static readonly Guid GuidPowerSavingStatus = new("E00958C0-C213-4ACE-AC77-FECCED2EEEA5");

    private readonly uint _taskbarCreatedMsg;
    private bool _hotkeyRegistered;
    private HPOWERNOTIFY _powerNotify;
    private bool _sessionNotify;
    private bool _suspended;

    public MessageWindow()
    {
        // Registered messages get a system-wide ID shared by every process using the same name.
        _taskbarCreatedMsg = PInvoke.RegisterWindowMessage("TaskbarCreated");

        // Must be a TOP-LEVEL window: TaskbarCreated and WM_DISPLAYCHANGE are broadcast only to
        // top-level windows, and message-only (HWND_MESSAGE) windows never receive broadcasts.
        // It is never shown; TOOLWINDOW keeps it out of Alt-Tab regardless.
        CreateHandle(new CreateParams
        {
            Caption = "Backdrop.MessageWindow",
            ExStyle = (int)WINDOW_EX_STYLE.WS_EX_TOOLWINDOW,
        });

        RegisterBatterySaverNotification();

        // Lock/unlock arrive as WM_WTSSESSION_CHANGE only after opting in (0 = NOTIFY_FOR_THIS_SESSION).
        _sessionNotify = PInvoke.WTSRegisterSessionNotification((HWND)Handle, 0);
        if (!_sessionNotify)
        {
            Log.Error("WTSRegisterSessionNotification failed; locked time may be counted as usage",
                new System.ComponentModel.Win32Exception());
        }
    }

    /// <summary>Workstation locked (true) / unlocked (false).</summary>
    public event EventHandler<bool>? SessionLockChanged;

    /// <summary>Machine going to sleep (true) / resumed (false).</summary>
    public event EventHandler<bool>? SuspendChanged;

    /// <summary>Battery saver turned on/off. Also raised once right after startup with the
    /// current state (Windows sends the current value when we register).</summary>
    public event EventHandler<bool>? BatterySaverChanged;

    /// <summary>Last known battery saver state (the initial notification may arrive before anyone
    /// has subscribed).</summary>
    public bool BatterySaverOn { get; private set; }

    public event EventHandler? ExplorerRestarted;

    /// <summary>Monitors added/removed, moved, resolution or scale changed. Fires in bursts —
    /// subscribers should debounce.</summary>
    public event EventHandler<string>? DisplayChanged;

    public event EventHandler? HotkeyPressed;

    /// <summary>Registers e.g. "Ctrl+Alt+B" system-wide. Returns false if unparsable or taken.</summary>
    public bool TryRegisterHotkey(string spec)
    {
        if (_hotkeyRegistered)
        {
            PInvoke.UnregisterHotKey((HWND)Handle, HotkeyId);
            _hotkeyRegistered = false;
        }

        if (!TryParseHotkey(spec, out var mods, out uint vk))
        {
            Log.Error($"Hotkey '{spec}' is not valid (expected e.g. Ctrl+Alt+B).");
            return false;
        }

        // MOD_NOREPEAT: holding the keys down fires once, not on every auto-repeat.
        // Fails if another app already owns this combination (hotkeys are first-come, first-served).
        _hotkeyRegistered = PInvoke.RegisterHotKey((HWND)Handle, HotkeyId, mods | HOT_KEY_MODIFIERS.MOD_NOREPEAT, vk);
        if (!_hotkeyRegistered)
        {
            Log.Error($"RegisterHotKey('{spec}') failed — probably used by another app", new System.ComponentModel.Win32Exception());
        }
        else
        {
            Log.Info($"Hotkey registered: {spec}.");
        }

        return _hotkeyRegistered;
    }

    protected override void WndProc(ref Message m)
    {
        if ((uint)m.Msg == _taskbarCreatedMsg)
        {
            ExplorerRestarted?.Invoke(this, EventArgs.Empty);
        }
        else
        {
            switch (m.Msg)
            {
                case WM_HOTKEY when (int)m.WParam == HotkeyId:
                    HotkeyPressed?.Invoke(this, EventArgs.Empty);
                    break;
                case WM_DISPLAYCHANGE:
                    DisplayChanged?.Invoke(this, "WM_DISPLAYCHANGE");
                    break;
                // A monitor scale change doesn't always produce WM_DISPLAYCHANGE; WM_SETTINGCHANGE
                // and (for a window on that monitor) WM_DPICHANGED are the other signals. Spurious
                // ones are cheap: the debounced reconcile is a no-op when nothing changed.
                case WM_SETTINGCHANGE:
                    DisplayChanged?.Invoke(this, "WM_SETTINGCHANGE");
                    break;
                case WM_DPICHANGED:
                    DisplayChanged?.Invoke(this, "WM_DPICHANGED");
                    break;
                case WM_POWERBROADCAST when (int)m.WParam == PBT_POWERSETTINGCHANGE:
                    OnPowerSettingChange(m.LParam);
                    break;
                // Broadcast to every top-level window, no registration needed. Resume can arrive
                // twice (AUTOMATIC, then RESUMESUSPEND when the user touches input): report once.
                case WM_POWERBROADCAST when (int)m.WParam == PBT_APMSUSPEND:
                    SetSuspended(true);
                    break;
                case WM_POWERBROADCAST when (int)m.WParam is PBT_APMRESUMEAUTOMATIC or PBT_APMRESUMESUSPEND:
                    SetSuspended(false);
                    break;
                case WM_WTSSESSION_CHANGE when (int)m.WParam is WTS_SESSION_LOCK or WTS_SESSION_UNLOCK:
                    bool locked = (int)m.WParam == WTS_SESSION_LOCK;
                    Log.Info($"Session {(locked ? "locked" : "unlocked")}.");
                    SessionLockChanged?.Invoke(this, locked);
                    break;
            }
        }

        base.WndProc(ref m);
    }

    private void SetSuspended(bool suspended)
    {
        if (suspended != _suspended)
        {
            _suspended = suspended;
            Log.Info(suspended ? "System suspending." : "System resumed.");
            SuspendChanged?.Invoke(this, suspended);
        }
    }

    private unsafe void RegisterBatterySaverNotification()
    {
        // Event-driven battery saver tracking: Windows posts WM_POWERBROADCAST to this window when
        // the setting changes (and once immediately with the current value). On a desktop PC with
        // no battery the setting simply never turns on.
        Guid setting = GuidPowerSavingStatus;
        _powerNotify = PInvoke.RegisterPowerSettingNotification(
            new HANDLE(Handle), &setting, REGISTER_NOTIFICATION_FLAGS.DEVICE_NOTIFY_WINDOW_HANDLE);
        if (_powerNotify.Value == default)
        {
            Log.Error("RegisterPowerSettingNotification(battery saver) failed", new System.ComponentModel.Win32Exception());
        }
    }

    private unsafe void OnPowerSettingChange(nint lParam)
    {
        // lParam → POWERBROADCAST_SETTING { GUID PowerSetting; DWORD DataLength; BYTE Data[]; }.
        // For GUID_POWER_SAVING_STATUS, Data is a DWORD: 0 = off, 1 = on.
        byte* p = (byte*)lParam;
        Guid setting = *(Guid*)p;
        uint length = *(uint*)(p + 16);
        if (setting != GuidPowerSavingStatus || length < sizeof(uint))
        {
            return;
        }

        bool on = *(uint*)(p + 20) != 0;
        BatterySaverOn = on;
        Log.Info($"Battery saver is {(on ? "ON" : "OFF")}.");
        BatterySaverChanged?.Invoke(this, on);
    }

    public void Dispose()
    {
        if (_sessionNotify)
        {
            PInvoke.WTSUnRegisterSessionNotification((HWND)Handle);
            _sessionNotify = false;
        }

        if (_powerNotify.Value != default)
        {
            PInvoke.UnregisterPowerSettingNotification(_powerNotify);
            _powerNotify = default;
        }

        if (_hotkeyRegistered)
        {
            PInvoke.UnregisterHotKey((HWND)Handle, HotkeyId);
            _hotkeyRegistered = false;
        }

        DestroyHandle();
    }

    private static bool TryParseHotkey(string spec, out HOT_KEY_MODIFIERS mods, out uint vk)
    {
        mods = 0;
        vk = 0;
        var parts = spec.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2)
        {
            return false; // require at least one modifier: a bare global key would eat normal typing
        }

        foreach (string p in parts[..^1])
        {
            switch (p.ToLowerInvariant())
            {
                case "ctrl" or "control": mods |= HOT_KEY_MODIFIERS.MOD_CONTROL; break;
                case "alt": mods |= HOT_KEY_MODIFIERS.MOD_ALT; break;
                case "shift": mods |= HOT_KEY_MODIFIERS.MOD_SHIFT; break;
                case "win": mods |= HOT_KEY_MODIFIERS.MOD_WIN; break;
                default: return false;
            }
        }

        // WinForms' Keys enum values are the Win32 virtual-key codes ("B" → 0x42, "F9" → 0x78).
        if (!Enum.TryParse(parts[^1], ignoreCase: true, out Keys key) || (key & Keys.Modifiers) != 0)
        {
            return false;
        }

        vk = (uint)key;
        return true;
    }
}

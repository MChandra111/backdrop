using Windows.Win32;
using Windows.Win32.Foundation;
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

    private readonly uint _taskbarCreatedMsg;
    private bool _hotkeyRegistered;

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
    }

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
            }
        }

        base.WndProc(ref m);
    }

    public void Dispose()
    {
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

using Microsoft.Web.WebView2.Core;
using Windows.Win32;

namespace Backdrop.Host;

/// <summary>
/// App lifetime without a main window: owns the tray icon, config, the hidden message window and
/// one wallpaper window per selected monitor. Application.Run(context) ends on ExitThread() (Quit).
/// </summary>
internal sealed class BackdropContext : ApplicationContext
{
    // Explorer may not have rebuilt Progman/WorkerW when TaskbarCreated arrives, so attach is
    // retried on a one-shot timer a bounded number of times (not a polling loop).
    private const int MaxAttachAttempts = 20;
    private const int RetryIntervalMs = 500;

    // Display changes arrive as bursts of messages (several WM_DISPLAYCHANGE + WM_SETTINGCHANGE per
    // plug/unplug); wait for the burst to settle, then reconcile once.
    private const int DisplayDebounceMs = 300;

    private readonly NotifyIcon _tray;
    private readonly MessageWindow _messages;
    private readonly System.Windows.Forms.Timer _retryTimer;
    private readonly System.Windows.Forms.Timer _displayTimer;
    private readonly SynchronizationContext _uiContext;
    private readonly Dictionary<string, WallpaperWindow> _windows = new(StringComparer.OrdinalIgnoreCase);
    private AppConfig _config;
    private Task<CoreWebView2Environment>? _environment;
    private DesktopTarget? _target;
    private SettingsForm? _settings;
    private string _lastLayoutSignature = "";
    private string _pendingDisplayReason = "";
    private bool _pendingForce;
    private ParentWatcher? _parentWatcher;
    private int _attempts;
    private readonly ForegroundWatcher _foreground;
    private readonly DesktopInput _input;
    private bool _simulatedBatterySaver;

    public BackdropContext()
    {
        // Creating the first WinForms control installs WindowsFormsSynchronizationContext on this
        // thread; make sure it exists now so we can queue work back onto the UI thread later.
        _uiContext = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        _config = ConfigStore.Load();
        Log.Info($"Config: mode={_config.Monitors.Mode}, selected={_config.Monitors.Selected.Count}, hotkey={_config.Hotkey}.");

        var menu = new ContextMenuStrip();
        menu.Items.Add("Settings…", null, (_, _) => OpenSettings());
#if DEBUG
        // A desktop PC without a battery can't enable battery saver; this exercises the same path.
        var simulate = new ToolStripMenuItem("Simulate battery saver (debug)") { CheckOnClick = true };
        simulate.CheckedChanged += (_, _) =>
        {
            _simulatedBatterySaver = simulate.Checked;
            ApplyPowerState();
        };
        menu.Items.Add(simulate);
#endif
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quit Backdrop", null, (_, _) => ExitThread());

        // NotifyIcon re-adds itself when Explorer restarts (it handles TaskbarCreated internally).
        _tray = new NotifyIcon
        {
            Icon = SystemIcons.Application, // placeholder until we have real art
            Text = "Backdrop",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _tray.DoubleClick += (_, _) => OpenSettings();

        _retryTimer = new System.Windows.Forms.Timer { Interval = RetryIntervalMs };
        _retryTimer.Tick += (_, _) =>
        {
            _retryTimer.Stop();
            TryAttachOnce();
        };

        _displayTimer = new System.Windows.Forms.Timer { Interval = DisplayDebounceMs };
        _displayTimer.Tick += (_, _) =>
        {
            _displayTimer.Stop();
            bool force = _pendingForce;
            _pendingForce = false;
            Reconcile(force, _pendingDisplayReason);
            _settings?.RefreshMonitors(Monitors.Enumerate());
        };

        _messages = new MessageWindow();
        _messages.ExplorerRestarted += (_, _) =>
        {
            Log.Info("TaskbarCreated received (Explorer restarted); re-attach queued.");
            // Return from the broadcast immediately: Explorer is waiting on every top-level
            // window's reply, so doing Win32 round-trips to it (or disposing WebView2) inside this
            // handler can stall. Post() runs StartAttach on our UI thread after we've replied.
            _uiContext.Post(_ => StartAttach(), null);
        };
        // Same broadcast caveat as above: just (re)arm the debounce timer and return.
        _messages.DisplayChanged += (_, reason) => ScheduleReconcile(reason, force: false);
        _messages.HotkeyPressed += (_, _) => OpenSettings();
        if (!_messages.TryRegisterHotkey(_config.Hotkey))
        {
            _tray.ShowBalloonTip(5000, "Backdrop",
                $"The Settings hotkey {_config.Hotkey} is unavailable. Use the tray icon instead.", ToolTipIcon.Warning);
        }

        _messages.BatterySaverChanged += (_, _) => ApplyPowerState();

        _input = new DesktopInput(WindowAt);
        _foreground = new ForegroundWatcher();
        _foreground.Changed += (_, _) => ApplyForegroundState();

        StartAttach();
        ApplyForegroundState();
    }

    /// <summary>
    /// One WebView2 environment (browser + GPU processes) shared by every wallpaper window; each
    /// window only adds its own renderer. Created lazily on the UI thread (it's an STA COM object).
    /// </summary>
    private Task<CoreWebView2Environment> Environment()
    {
        if (_environment is null || _environment.IsFaulted)
        {
            // Explicit user-data folder: the default is next to the exe, which breaks if the app
            // is ever installed under Program Files (not writable without admin).
            string userData = Path.Combine(
                System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "Backdrop", "WebView2");
            _environment = CoreWebView2Environment.CreateAsync(browserExecutableFolder: null, userDataFolder: userData);
        }

        return _environment;
    }

    /// <summary>Debounced reconcile. force=true repositions windows even if the monitor layout is
    /// unchanged (needed when only Explorer's parent window moved).</summary>
    private void ScheduleReconcile(string reason, bool force)
    {
        _pendingDisplayReason = reason;
        _pendingForce |= force;
        _displayTimer.Stop();
        _displayTimer.Start();
    }

    private void StartAttach()
    {
        _retryTimer.Stop();
        _attempts = 0;
        _target = null;
        _parentWatcher?.Dispose();
        _parentWatcher = null;

        // After an Explorer restart the old windows' parent is gone (and with it, usually, our
        // HWNDs). Throw them all away and build fresh ones rather than repairing them.
        DisposeAllWindows();
        TryAttachOnce();
    }

    private void TryAttachOnce()
    {
        _attempts++;
        var target = DesktopAttacher.FindTarget();
        if (target is { } t)
        {
            Log.Info($"Desktop found: layout={t.Layout}, parent=0x{(nint)t.Parent.Value:X} (attempt {_attempts}).");
            _target = t;
            _parentWatcher = new ParentWatcher(t.Parent);
            _parentWatcher.ParentMoved += (_, _) => ScheduleReconcile("parent moved/resized", force: true);
            Reconcile(force: true, reason: "attach");
            return;
        }

        if (_attempts % 5 == 1)
        {
            Log.Info($"Desktop not ready yet (attempt {_attempts}).");
        }

        if (_attempts < MaxAttachAttempts)
        {
            _retryTimer.Start();
        }
        else
        {
            Log.Error($"Could not find the desktop window after {_attempts} attempts; giving up until Explorer restarts.");
        }
    }

    /// <summary>
    /// Brings the set of wallpaper windows in line with (connected monitors ∩ config): removes
    /// windows for deselected/unplugged monitors, repositions survivors, creates missing ones.
    /// </summary>
    private void Reconcile(bool force, string reason)
    {
        if (_target is not { } target)
        {
            return; // attach still pending; TryAttachOnce will reconcile when it succeeds
        }

        // Explorer can rebuild WorkerW on some display changes; a dead parent means start over.
        if (!PInvoke.IsWindow(target.Parent))
        {
            Log.Info($"Desktop parent window is gone ({reason}); re-attaching.");
            StartAttach();
            return;
        }

        var monitors = Monitors.Enumerate();
        // Cheap no-op for the many spurious WM_SETTINGCHANGEs: skip unless the layout really changed.
        string signature = string.Join("|", monitors.Select(m => $"{m.Id}@{m.Bounds}@{m.Dpi}"));
        if (!force && signature == _lastLayoutSignature)
        {
            return;
        }

        _lastLayoutSignature = signature;
        Log.Info($"Reconcile ({reason}): {monitors.Count} monitor(s):" +
                 string.Concat(monitors.Select(m => $"\n    {m.Describe()}  id={m.Id}")));

        var desired = monitors.Where(_config.IsMonitorEnabled).ToDictionary(m => m.Id, StringComparer.OrdinalIgnoreCase);

        bool removedAny = false;
        foreach (string id in _windows.Keys.Where(id => !desired.ContainsKey(id)).ToList())
        {
            Log.Info($"Removing wallpaper from {_windows[id].Monitor.DeviceName}.");
            DisposeWindow(_windows[id]);
            _windows.Remove(id);
            removedAny = true;
        }

        if (removedAny)
        {
            // The wallpaper WorkerW doesn't repaint the area a destroyed child covered (it stays
            // black, or shows our last frame). Re-applying the current wallpaper makes Explorer
            // redraw it — same trick as on Quit.
            DesktopAttacher.RefreshWallpaper();
        }

        foreach (var monitor in desired.Values)
        {
            if (_windows.TryGetValue(monitor.Id, out var existing))
            {
                // Always reposition: even if this monitor didn't change, the WorkerW's origin
                // (= virtual-screen top-left) may have moved, shifting our parent-client coords.
                existing.Reposition(monitor);
                continue;
            }

            var window = new WallpaperWindow(target, monitor, Environment());
            if (window.AttachAndShow())
            {
                _windows[monitor.Id] = window;
                ApplyStateTo(window);
            }
            else
            {
                DisposeWindow(window);
            }
        }
    }

    private bool BatterySaver => _messages.BatterySaverOn || _simulatedBatterySaver;

    /// <summary>Mouse hook only while the desktop is active; pause the monitor a fullscreen app covers.</summary>
    private void ApplyForegroundState()
    {
        var state = _foreground.State;
        _input.Enabled = state.DesktopForeground && _windows.Count > 0;
        foreach (var w in _windows.Values)
        {
            w.SetPaused(state.FullscreenMonitor == w.Monitor.Bounds);
        }
    }

    private void ApplyPowerState()
    {
        bool saver = BatterySaver;
        Log.Info($"Power saver mode {(saver ? "on" : "off")} (simulated={_simulatedBatterySaver}).");
        foreach (var w in _windows.Values)
        {
            w.SetPowerSaver(saver);
        }
    }

    private void ApplyStateTo(WallpaperWindow window)
    {
        window.SetPaused(_foreground.State.FullscreenMonitor == window.Monitor.Bounds);
        window.SetPowerSaver(BatterySaver);
        _input.Enabled = _foreground.State.DesktopForeground;
    }

    /// <summary>The wallpaper window covering a physical screen point (for mouse forwarding).</summary>
    private WallpaperWindow? WindowAt(Point screen)
    {
        foreach (var w in _windows.Values)
        {
            if (w.Monitor.Bounds.Contains(screen))
            {
                return w;
            }
        }

        return null;
    }

    private void OpenSettings()
    {
        if (_settings is { IsDisposed: false })
        {
            // We just received the hotkey/tray input, so Windows allows us to take the foreground.
            if (_settings.WindowState == FormWindowState.Minimized)
            {
                _settings.WindowState = FormWindowState.Normal;
            }

            _settings.Activate();
            return;
        }

        _settings = new SettingsForm(_config, Monitors.Enumerate());
        _settings.Saved += (_, newConfig) =>
        {
            _config = newConfig;
            ConfigStore.Save(_config);
            Reconcile(force: true, reason: "settings saved");
        };
        _settings.FormClosed += (_, _) => _settings = null;
        _settings.Show();
        _settings.Activate();
    }

    private void DisposeAllWindows()
    {
        foreach (var w in _windows.Values)
        {
            DisposeWindow(w);
        }

        _windows.Clear();
    }

    private static void DisposeWindow(WallpaperWindow window)
    {
        try
        {
            window.Dispose();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Expected after an Explorer crash/restart: the HWND tree (and WebView2's hosting
            // window) was destroyed underneath us, so teardown can fail. The object is garbage
            // either way; log it and carry on.
            Log.Error("Disposing a wallpaper window failed (continuing)", ex);
        }
    }

    protected override void ExitThreadCore()
    {
        _retryTimer.Stop();
        _retryTimer.Dispose();
        _displayTimer.Stop();
        _displayTimer.Dispose();
        _settings?.Close();
        _input.Dispose(); // unhook the mouse first: nothing must forward into windows being destroyed
        _foreground.Dispose();
        _parentWatcher?.Dispose();
        _messages.Dispose();
        DisposeAllWindows();

        _tray.Visible = false; // removes the icon immediately instead of leaving a ghost until hover
        _tray.ContextMenuStrip?.Dispose();
        _tray.Dispose();

        DesktopAttacher.RefreshWallpaper();
        base.ExitThreadCore();
    }
}

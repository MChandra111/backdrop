using System.Text.Json;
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
    private readonly WidgetCatalog _catalog;
    private readonly UsageStore _usageStore;
    private readonly UsageTracker _tracker;
    private readonly Enforcer _enforcer;
    private readonly BreakNudge _breakNudge;
    private readonly Look _look;
    private readonly ToolStripMenuItem _pauseItem;
    private readonly Notifier _notifier; // toasts (tray balloon fallback) for everything user-facing
    private readonly Sounds _sounds;     // short synthesised cues (Kanban done, Pomodoro, breaks)
    private readonly StargazingService _stargazing;
    private readonly WeatherService _weather;
    private PauseBlockingForm? _pauseForm;
    private PromptForm? _prompt; // at most one widget text prompt at a time
    // Timer/countdown alarms requested by widgets, keyed by widget instance: each instance owns a
    // list (e.g. the Pomodoro's upcoming phase ends). Host-side so they still fire while the page
    // is suspended (fullscreen app) — page timers would not.
    private const int MaxAlarmsPerWidget = 32;
    private readonly Dictionary<string, List<System.Windows.Forms.Timer>> _alarms = new(StringComparer.Ordinal);
    // Folder availability pushes per monitor id: only the newest one's answer is posted.
    private readonly Dictionary<string, int> _folderPushes = new(StringComparer.OrdinalIgnoreCase);

    // Grid geometry in CSS pixels (scaled by the monitor's DPI in the page).
    private const int GridCell = 96;
    private const int GridGap = 12;

    public BackdropContext()
    {
        // Creating the first WinForms control installs WindowsFormsSynchronizationContext on this
        // thread; make sure it exists now so we can queue work back onto the UI thread later.
        _uiContext = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        _config = ConfigStore.Load();
        _look = new Look(_config.Appearance);
        Theme.SetMood(_look.Mood);
        _look.Changed += (_, _) => ApplyLook();
        _catalog = WidgetCatalog.Load();
        Log.Info($"Config: mode={_config.Monitors.Mode}, selected={_config.Monitors.Selected.Count}, hotkey={_config.Hotkey}.");

        var menu = new ContextMenuStrip();
        menu.Items.Add("Settings…", null, (_, _) => OpenSettings());
        _pauseItem = new ToolStripMenuItem("Pause blocking…", null, (_, _) => TogglePause());
        menu.Items.Add(_pauseItem);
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
        _notifier = new Notifier(_tray);
        _sounds = new Sounds(_config.Appearance);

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
            _notifier.Show($"The Settings hotkey {_config.Hotkey} is unavailable. Use the tray icon instead.");
        }

        _messages.BatterySaverChanged += (_, _) => ApplyPowerState();

        _input = new DesktopInput(WindowAt);
        _foreground = new ForegroundWatcher();
        _foreground.Changed += (_, _) => ApplyForegroundState();

        _usageStore = new UsageStore();
        _tracker = new UsageTracker(_usageStore, ForegroundIsTrueFullscreen);
        _enforcer = new Enforcer(_tracker, () => _config.Rules,
            text => _notifier.Show(text));
        _enforcer.PauseChanged += (_, _) => UpdatePauseUi();
        _foreground.WindowChanged += (_, _) => OnForegroundWindowChanged();
        _messages.SessionLockChanged += (_, locked) => _tracker.SetLocked(locked);
        _messages.SuspendChanged += (_, suspended) => _tracker.SetSuspended(suspended);
        _breakNudge = new BreakNudge(_config.Breaks, _tracker.Away, ForegroundIsTrueFullscreen,
            text => _notifier.Show(text, NotifyKind.Reminder, tag: "break", silent: _sounds.Enabled),
            () => _sounds.Play(Cue.Break));
        _tracker.AwayChanged += (_, at) => _breakNudge.SetAway(_tracker.Away, at);
        _weather = new WeatherService(() => _config.Stargazing, () => _windows.Values.Any(ShowsSky));
        _stargazing = new StargazingService(() => _config.Stargazing,
            () => _windows.Values.Any(ShowsSky), () => ConfigStore.Save(_config), _weather.Picture);
        _weather.Changed += (_, _) => PushSky();
        _stargazing.Changed += (_, _) => PushSky();
        OnForegroundWindowChanged();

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
            window.PageMessage += OnPageMessage;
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

        _breakNudge.OnForegroundChanged(); // a held break nudge is shown once fullscreen ends
    }

    /// <summary>Feeds the usage tracker. The desktop and our own windows (Settings, the block
    /// overlay) are not "an app being used".</summary>
    private void OnForegroundWindowChanged()
    {
        var hwnd = _foreground.Window;
        bool desktop = DesktopAttacher.IsDesktopWindow(hwnd);
        AppInfo? app = desktop ? null : ProcessIdentity.FromWindow(hwnd);
        bool own = app is not null && app.ProcessId == (uint)System.Environment.ProcessId;
        if (own)
        {
            app = null;
        }

        _tracker.SetForeground(app);
        _breakNudge.OnForegroundChanged(); // leaving an exclusive-fullscreen game shows up here
        _enforcer.SetForeground(app, hwnd, own);
        if (desktop)
        {
            // The desktop just came to the front: the only moment the Screen time widget is
            // visible, so refresh it now instead of on a timer. Same for folder tiles: a drive
            // plugged in or out meanwhile shows up the moment the user can see the wallpaper.
            PushUsage();
            PushAllFolders();
            PushSky(); // "leave now" and "home by" for this very moment; no download
        }
    }

    /// <summary>A video or game in real fullscreen: covers its monitor AND has no title bar. A
    /// maximized window also covers its monitor when the taskbar is elsewhere, but must still
    /// count as idle when nobody touches it.</summary>
    private bool ForegroundIsTrueFullscreen()
    {
        if (_foreground.State.FullscreenMonitor is null)
        {
            return false;
        }

        var style = (Windows.Win32.UI.WindowsAndMessaging.WINDOW_STYLE)PInvoke.GetWindowLong(
            _foreground.Window, Windows.Win32.UI.WindowsAndMessaging.WINDOW_LONG_PTR_INDEX.GWL_STYLE);
        return (style & Windows.Win32.UI.WindowsAndMessaging.WINDOW_STYLE.WS_CAPTION) != Windows.Win32.UI.WindowsAndMessaging.WINDOW_STYLE.WS_CAPTION;
    }

    /// <summary>{type:"usage"} to every page: today's per-app totals with their daily limits.</summary>
    private void PushUsage()
    {
        if (_windows.Count == 0)
        {
            return;
        }

        var payload = UsagePayload();
        foreach (var w in _windows.Values)
        {
            w.PostToPage(payload);
        }
    }

    private object UsagePayload()
    {
        var totals = _tracker.TodayTotals();
        var limits = _config.Rules
            .Where(r => r.Enabled && r.Kind == RuleKind.Limit)
            .GroupBy(r => r.Exe, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Min(r => r.DailyMinutes) * 60, StringComparer.OrdinalIgnoreCase);
        var now = DateTime.Now;
        return new
        {
            type = "usage",
            totalSeconds = Math.Round(totals.Sum(u => u.Seconds)),
            paused = _enforcer.PausedUntil is not null,
            apps = totals.Select(u => new
            {
                exe = u.Exe,
                name = u.DisplayName,
                seconds = Math.Round(u.Seconds),
                limitSeconds = limits.TryGetValue(u.Exe, out int l) ? l : (int?)null,
                // Same view as the Enforcer: protected processes are never blocked, whatever the rules say.
                blocked = !ProcessIdentity.IsProtected(u.Exe)
                    && RulesEngine.Evaluate(_config.Rules, u.Exe, TimeSpan.FromSeconds(u.Seconds), now).Blocked,
            }),
        };
    }

    /// <summary>Tray "Pause blocking…" (30 s countdown dialog) / "Resume blocking".</summary>
    private void TogglePause()
    {
        if (_enforcer.PausedUntil is not null)
        {
            _enforcer.Resume();
            return;
        }

        if (_pauseForm is { IsDisposed: false })
        {
            _pauseForm.Activate();
            return;
        }

        _pauseForm = new PauseBlockingForm();
        _pauseForm.FormClosed += (_, _) =>
        {
            if (_pauseForm?.DialogResult == DialogResult.OK)
            {
                _enforcer.Pause();
            }

            _pauseForm = null;
        };
        _pauseForm.Show();
        _pauseForm.Activate();
    }

    private void UpdatePauseUi()
    {
        bool paused = _enforcer.PausedUntil is { } until;
        _pauseItem.Text = paused ? $"Resume blocking (paused until {_enforcer.PausedUntil:HH:mm})" : "Pause blocking…";
        _tray.Text = paused ? $"Backdrop — blocking paused until {_enforcer.PausedUntil:HH:mm}" : "Backdrop";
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

    /// <summary>Mood or motion changed (Settings, or Auto crossing day/dusk): pages and windows follow.</summary>
    private void ApplyLook()
    {
        Theme.SetMood(_look.Mood);
        foreach (var w in _windows.Values)
        {
            w.SetLook(_look.Message, Theme.PageBackground);
        }

        // Open WinForms windows take the mood when they open; Settings is the one that can stay open.
        _settings?.Retheme();
    }

    private void ApplyStateTo(WallpaperWindow window)
    {
        window.SetLayout(LayoutPayload(window.Monitor));
        window.SetPaused(_foreground.State.FullscreenMonitor == window.Monitor.Bounds);
        window.SetPowerSaver(BatterySaver);
        window.SetLook(_look.Message, Theme.PageBackground);
        window.SetScene(SceneHints());
        _input.Enabled = _foreground.State.DesktopForeground;
    }

    /// <summary>The "layout" message for one monitor: placed widgets with their manifest data and
    /// effective settings. Creates and saves the default layout the first time a monitor is seen,
    /// so widget instance ids (and the state widgets keep under them) are stable.</summary>
    private object LayoutPayload(MonitorInfo monitor)
    {
        bool isNew = _config.FindLayout(monitor.Id) is null;
        var layout = _config.LayoutFor(monitor.Id, _catalog);
        if (isNew)
        {
            ConfigStore.Save(_config);
        }

        var widgets = new List<object>();
        foreach (var p in layout.Widgets)
        {
            if (_catalog.Find(p.WidgetId) is not { } m)
            {
                continue; // widget removed from this build; the next Settings save drops the placement
            }

            widgets.Add(new
            {
                instanceId = p.InstanceId,
                widgetId = m.Id,
                name = m.Name,
                entry = m.EntryUrl,
                style = m.StyleUrl,
                placement = m.Placement,
                x = p.X,
                y = p.Y,
                w = p.W,
                h = p.H,
                settings = WidgetCatalog.EffectiveSettings(m, p),
            });
        }

        return new { type = "layout", grid = new { cell = GridCell, gap = GridGap }, widgets };
    }

    private void PushAllLayouts()
    {
        foreach (var w in _windows.Values)
        {
            w.SetLayout(LayoutPayload(w.Monitor));
        }
    }

    private void OnPageMessage(object? sender, PageMessage msg)
    {
        try
        {
            switch (msg.Type)
            {
                case "layout-save":
                    SaveLayoutFromPage(msg.Source.Monitor, msg.Root);
                    break;
                case "alarm":
                    SetAlarm(msg.Root);
                    break;
                case "sound":
                    // Pages may only ask for the Kanban cue; alarm cues come with the alarm itself.
                    if (msg.Root.TryGetProperty("cue", out var cue) && cue.ValueKind == JsonValueKind.String && cue.GetString() == "done")
                    {
                        _sounds.Play(Cue.Done);
                    }

                    break;
                case "usage-request":
                    msg.Source.PostToPage(UsagePayload());
                    break;
                case "prompt":
                    ShowPrompt(msg.Source, msg.Root);
                    break;
                case "folders-request":
                    PushFolders(msg.Source);
                    break;
                case "sky-request":
                    // A Sky widget just mounted: answer now, and fetch if this hour's update is missing.
                    _stargazing.Update("widget");
                    _weather.Update("widget");
                    break;
                case "folder-open":
                    OpenFolder(msg.Source, msg.Root);
                    break;
                default:
                    Log.Info($"Unknown page message '{msg.Type}' from {msg.Source.Monitor.DeviceName}.");
                    break;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or KeyNotFoundException or FormatException)
        {
            // JsonElement getters throw these on a wrong shape: a buggy widget mustn't crash the host.
            Log.Error($"Malformed '{msg.Type}' message from the page", ex);
        }
    }

    private bool ShowsSky(WallpaperWindow window) =>
        _config.FindLayout(window.Monitor.Id)?.Widgets.Any(p => p.WidgetId == "sky") == true;

    private object SceneHints() => _windows.Values.Any(ShowsSky) ? _stargazing.Scene() : WeatherPicture.NoScene;

    /// <summary>{type:"sky"} to the pages that show the widget (StargazingService.Payload), and the
    /// matching scene hints to every page, so all monitors share one weather. No widget, no hints.</summary>
    private void PushSky()
    {
        var targets = _windows.Values.Where(ShowsSky).ToList();
        var scene = SceneHints();
        foreach (var w in _windows.Values)
        {
            w.SetScene(scene);
        }

        if (targets.Count == 0)
        {
            return;
        }

        var payload = _stargazing.Payload();
        foreach (var w in targets)
        {
            w.PostToPage(payload);
        }
    }

    private void PushAllFolders()
    {
        foreach (var w in _windows.Values)
        {
            PushFolders(w);
        }
    }

    /// <summary>{type:"folders"} to one page: every folder slot with availability. Skipped when that
    /// monitor shows no folder tile. Checks run off the UI thread; if a newer push for the same
    /// monitor starts meanwhile, the older (possibly stale) answer is dropped.</summary>
    private async void PushFolders(WallpaperWindow window)
    {
        var layout = _config.FindLayout(window.Monitor.Id);
        if (layout is null || !layout.Widgets.Any(p => FolderSlot.SlotOfWidget(p.WidgetId) is not null))
        {
            return;
        }

        string monitorId = window.Monitor.Id;
        int generation = _folderPushes[monitorId] = _folderPushes.GetValueOrDefault(monitorId) + 1;
        var snapshot = _config.Folders.ToList(); // Settings may replace the list while we wait
        object payload = await FolderShortcuts.PayloadAsync(snapshot); // resumes on the UI thread
        if (_folderPushes.GetValueOrDefault(monitorId) == generation
            && _windows.TryGetValue(monitorId, out var current) && current == window && !window.IsDisposed)
        {
            window.PostToPage(payload);
        }
    }

    /// <summary>{type:"folder-open", slot: 1…5} — the page names a slot, never a path.</summary>
    private async void OpenFolder(WallpaperWindow window, JsonElement root)
    {
        int slot = root.TryGetProperty("slot", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out int n) ? n : 0;
        if (slot is < 1 or > FolderSlot.Count || !_config.Folders[slot - 1].IsSet)
        {
            Log.Info($"folder-open: slot {slot} invalid or unassigned (from {window.Monitor.DeviceName}).");
            return;
        }

        string path = _config.Folders[slot - 1].Path;
        if (await FolderShortcuts.IsAvailableAsync(path))
        {
            bool ok = FolderShortcuts.Open(path);
            Log.Info($"folder-open slot {slot}: {(ok ? "opened" : "failed")}.");
        }
        else
        {
            Log.Info($"folder-open slot {slot}: not reachable.");
        }

        PushFolders(window); // the tile's greyed state follows what we just found
    }

    /// <summary>{type:"layout-save", items:[{instanceId,x,y,w,h}]} — the user moved/resized widgets.</summary>
    private void SaveLayoutFromPage(MonitorInfo monitor, JsonElement root)
    {
        var layout = _config.LayoutFor(monitor.Id, _catalog);
        int changed = 0;
        foreach (var item in root.GetProperty("items").EnumerateArray())
        {
            string id = item.GetProperty("instanceId").GetString() ?? "";
            var p = layout.Widgets.FirstOrDefault(w => w.InstanceId == id);
            if (p is null)
            {
                continue;
            }

            p.X = Math.Clamp(item.GetProperty("x").GetInt32(), 0, 200);
            p.Y = Math.Clamp(item.GetProperty("y").GetInt32(), 0, 200);
            p.W = Math.Clamp(item.GetProperty("w").GetInt32(), 1, 24);
            p.H = Math.Clamp(item.GetProperty("h").GetInt32(), 1, 24);
            changed++;
        }

        Log.Info($"Layout saved for {monitor.DeviceName}: {changed} widget(s).");
        ConfigStore.Save(_config);
    }

    /// <summary>{type:"alarm", id, at: epoch-ms | null, text} or {type:"alarm", id, alarms:[{at, text}]}
    /// — replace this widget instance's scheduled tray notifications (null / empty list cancels).</summary>
    private void SetAlarm(JsonElement root)
    {
        string id = root.GetProperty("id").GetString() ?? "";
        CancelAlarms(id);
        if (id.Length is 0 or > 100)
        {
            return;
        }

        var requested = new List<(long At, string Text, Cue? Sound)>();
        if (root.TryGetProperty("alarms", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in list.EnumerateArray())
            {
                if (a.ValueKind == JsonValueKind.Object && TryAlarm(a, out var alarm))
                {
                    requested.Add(alarm);
                }
            }
        }
        else if (TryAlarm(root, out var single))
        {
            requested.Add(single);
        }

        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var timers = new List<System.Windows.Forms.Timer>();
        foreach (var (at, text, sound) in requested.OrderBy(a => a.At).Take(MaxAlarmsPerWidget))
        {
            long dueMs = at - now;
            // A one-shot WinForms timer per alarm (not a polling loop); Interval must be ≥ 1 and fit
            // an int (~24.8 days). WM_TIMER is delivered late, never early, after sleep/resume.
            var timer = new System.Windows.Forms.Timer { Interval = (int)Math.Clamp(dueMs, 1, int.MaxValue) };
            timer.Tick += (_, _) =>
            {
                timer.Dispose();
                if (_alarms.TryGetValue(id, out var mine))
                {
                    mine.Remove(timer);
                }

                Log.Info($"Alarm '{id}' fired.");
                // Tagged by widget instance: a newer alarm from the same widget replaces an
                // undismissed older one instead of stacking up.
                if (sound is { } cue)
                {
                    _sounds.Play(cue); // heard even under a fullscreen game, where toasts are held back
                }

                _notifier.Show(text.Length > 0 ? text : "Timer finished", NotifyKind.Reminder, tag: id,
                    silent: sound is not null && _sounds.Enabled);
            };
            timers.Add(timer);
            timer.Start();
        }

        if (timers.Count > 0)
        {
            _alarms[id] = timers;
            Log.Info($"Alarm '{id}': {timers.Count} set, next in " +
                $@"{TimeSpan.FromMilliseconds(Math.Max(requested.Min(a => a.At) - now, 0)):hh\:mm\:ss}.");
        }
    }

    private static bool TryAlarm(JsonElement e, out (long At, string Text, Cue? Sound) alarm)
    {
        alarm = default;
        if (!e.TryGetProperty("at", out var at) || at.ValueKind != JsonValueKind.Number || !at.TryGetInt64(out long ms))
        {
            return false;
        }

        string text = e.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() ?? "" : "";
        // Optional cue name; unknown names are ignored (the alarm still fires, Windows' own sound).
        Cue? sound = e.TryGetProperty("sound", out var c) && c.ValueKind == JsonValueKind.String
            ? c.GetString() switch { "focus-end" => Cue.FocusEnd, "break-end" => Cue.BreakEnd, _ => null }
            : null;
        alarm = (ms, text.Length > 200 ? text[..200] : text, sound);
        return true;
    }

    private void CancelAlarms(string id)
    {
        if (_alarms.Remove(id, out var old))
        {
            foreach (var t in old)
            {
                t.Dispose();
            }
        }
    }

    /// <summary>{type:"prompt", id, title, placeholder} — a widget needs a line of text (keyboard input
    /// never reaches the wallpaper). Replies {type:"prompt-result", id, text | null}.</summary>
    private void ShowPrompt(WallpaperWindow source, JsonElement root)
    {
        string id = root.GetProperty("id").GetString() ?? "";
        string Field(string name, int max)
        {
            string v = root.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() ?? "" : "";
            return v.Length > max ? v[..max] : v;
        }

        // A newer prompt replaces an open one (that one answers null): the latest click wins.
        _prompt?.Close();

        var form = new PromptForm(Field("title", 80), Field("placeholder", 120));
        form.FormClosed += (_, _) =>
        {
            if (_prompt == form)
            {
                _prompt = null;
            }

            string? text = form.Result;
            text = text is { Length: > PromptForm.MaxLength } ? text[..PromptForm.MaxLength] : text;
            try
            {
                source.PostToPage(new { type = "prompt-result", id, text });
            }
            catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException or System.Runtime.InteropServices.COMException)
            {
                // The monitor's window was rebuilt while the prompt was open; the widget is gone too.
                Log.Info($"Prompt answer dropped ({ex.GetType().Name}).");
            }

            form.Dispose();
        };
        _prompt = form;
        form.ShowAndFocus();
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

        _settings = new SettingsForm(_config, _catalog, Monitors.Enumerate(), _usageStore.KnownApps());
        _settings.PreviewSoundRequested += (_, p) => _sounds.Preview(p.Cue, p.Volume);
        _settings.Saved += (_, result) =>
        {
            bool skyChanged = ApplySettings(result);
            ConfigStore.Save(_config);
            Reconcile(force: true, reason: "settings saved");
            PushAllLayouts();
            PushAllFolders(); // the list may have changed without the widget remounting
            if (skyChanged)
            {
                _stargazing.SettingsChanged();
                _weather.SettingsChanged();
            }
            else
            {
                PushSky(); // the widget may have been switched off: its scene hints go too
            }
        };
        _settings.SkyPreviewRequested += (_, preview) => _stargazing.SetPreview(preview);
        _settings.TestNotificationRequested += (_, _) =>
            _notifier.Show("Test notification: this is how Backdrop reminds you.", NotifyKind.Reminder, tag: "test");
        _settings.FormClosed += (_, _) => _settings = null;
        _settings.Show();
        _settings.Activate();
    }

    /// <summary>Merge the Settings dialog's result into the live config. Merging (instead of
    /// replacing the config) keeps widget positions the user dragged while the dialog was open.</summary>
    /// <returns>True if the stargazing settings changed (forecast and drive times need a refresh).</returns>
    private bool ApplySettings(SettingsResult result)
    {
        _config.Monitors = result.Monitors;
        _config.Rules = result.Rules;
        _config.Breaks = result.Breaks;
        _config.Appearance = result.Appearance;
        _look.Reconfigure(result.Appearance);
        _sounds.Reconfigure(result.Appearance);
        _breakNudge.Reconfigure(result.Breaks);
        Log.Info($"Usage rules: {result.Rules.Count}.");
        _enforcer.Evaluate(); // a new rule may apply to the app in front right now
        foreach (var (monitorId, choices) in result.Widgets)
        {
            var layout = _config.LayoutFor(monitorId, _catalog);
            var wanted = choices.ToDictionary(c => c.WidgetId, StringComparer.Ordinal);
            // Drops unticked widgets and placements of widgets no longer in this build (e.g. the
            // Focus and Habit tracker widgets removed in Phase 6b).
            layout.Widgets.RemoveAll(p => _catalog.Find(p.WidgetId) is null || !wanted.ContainsKey(p.WidgetId));
            foreach (var choice in choices)
            {
                var p = layout.Widgets.FirstOrDefault(w => w.WidgetId == choice.WidgetId);
                if (p is null && _catalog.Find(choice.WidgetId) is { } m)
                {
                    p = WidgetCatalog.NewPlacement(m);
                    layout.Widgets.Add(p);
                }

                if (p is not null)
                {
                    p.Settings = choice.Settings;
                }
            }
        }

        _config.Folders = FolderSlot.Normalize(result.Folders);

        // Known drive times stay valid only while home does; Normalized() drops those of removed spots.
        var sky = result.Stargazing;
        if (sky.HomeLat == _config.Stargazing.HomeLat && sky.HomeLon == _config.Stargazing.HomeLon)
        {
            sky.DriveMinutes = _config.Stargazing.DriveMinutes;
        }

        sky = sky.Normalized();
        bool skyChanged = JsonSerializer.Serialize(sky) != JsonSerializer.Serialize(_config.Stargazing);
        _config.Stargazing = sky;
        return skyChanged;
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
        _pauseForm?.Close();
        _prompt?.Close();
        _enforcer.Dispose();
        _breakNudge.Dispose();
        _stargazing.Dispose();
        _weather.Dispose();
        _look.Dispose();
        _sounds.Dispose();
        foreach (var id in _alarms.Keys.ToList())
        {
            CancelAlarms(id);
        }
        _input.Dispose(); // unhook the mouse first: nothing must forward into windows being destroyed
        _foreground.Dispose();
        _tracker.Dispose(); // stores the open usage segment
        _usageStore.Dispose();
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

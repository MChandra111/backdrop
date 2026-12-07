# Decisions

One line each: date — decision — why.

- 2026-12-07 — WinForms host (not raw Win32) — NotifyIcon, Settings window and the WebView2 WinForms control come free for ~10–15 MB; wallpaper windows still get raw Win32 styling/parenting via interop.
- 2026-12-07 — CsWin32 for interop, referenced from Phase 0 — typed, generated P/Invoke; listing APIs in NativeMethods.txt keeps the surface explicit.
- 2026-12-07 — PerMonitorV2 DPI in app.manifest (+ SetHighDpiMode), WFAC010 suppressed — manifest applies before any code runs; retrofitting DPI awareness later is painful.
- 2026-12-07 — global.json pins SDK 8.0.x (rollForward latestFeature) — machine also has the EOL .NET 7 SDK; avoid accidental use.
- 2026-12-07 — TFM net8.0-windows10.0.19041.0 — needed for SupportedOSPlatformVersion 10.0.17763; also unlocks WinRT (toasts) without extra packages.
- 2026-12-07 — Widget TS toolchain deferred to Phase 4 — no widget code exists yet.
- 2026-12-07 — Desktop layout detected structurally (parent of SHELLDLL_DefView), not by OS build — Insider/future builds move the boundary; the hierarchy is what matters.
- 2026-12-07 — Wallpaper window = WS_CHILD Form, then explicit SetParent into WorkerW/Progman — WinForms creates WS_CHILD forms under its hidden parking window and ignores CreateParams.Parent.
- 2026-12-07 — Local web content via WebView2 SetVirtualHostNameToFolderMapping (https://backdrop.invalid/) — normal https origin semantics, no file:// quirks, no network.
- 2026-12-07 — WebView2 user data in %LOCALAPPDATA%\Backdrop\WebView2 — default (next to exe) breaks under Program Files.
- 2026-12-07 — Explorer restart: hidden top-level ShellWatcher gets TaskbarCreated, posts re-attach to after the broadcast, discards and rebuilds the wallpaper window — handling inside the broadcast stalled; repairing an orphaned WebView2 isn't worth it.
- 2026-12-07 — Unhandled exceptions logged to %LOCALAPPDATA%\Backdrop\backdrop.log, no WinForms dialog — a background wallpaper app shouldn't pop modal errors.
- 2026-12-07 — Single instance via Local\ named mutex — a second copy would stack wallpaper windows and tray icons.
- 2026-12-07 — Re-apply current wallpaper (SPI_SETDESKWALLPAPER, no SPIF_UPDATEINIFILE) on quit — forces Explorer to repaint over our last frame.
- 2026-12-07 — Own monitor enumeration (EnumDisplayMonitors + GetDpiForMonitor), not WinForms Screen — Screen is cached and has no DPI / stable id.
- 2026-12-07 — Monitor id = ACTIVE monitor's device-interface path from EnumDisplayDevices — survives DISPLAYn renumbering; index 0 can be an inactive monitor (Win+P).
- 2026-12-07 — Raw CoreWebView2Controller instead of the WinForms WebView2 control — child of WorkerW inherits the parent's DPI; we set RasterizationScale per monitor ourselves.
- 2026-12-07 — One shared CoreWebView2Environment for all wallpaper windows — one browser/GPU process set; each monitor adds only a renderer.
- 2026-12-07 — Reconcile model (desired monitors vs existing windows) with 300 ms debounce, triggered by WM_DISPLAYCHANGE/WM_SETTINGCHANGE/WM_DPICHANGED — messages arrive in bursts; signature check makes spurious ones no-ops.
- 2026-12-07 — WinEvent LOCATIONCHANGE hook on WorkerW (ParentWatcher) → forced reposition — Explorer resizes WorkerW after WM_DISPLAYCHANGE, shifting children.
- 2026-12-07 — Refresh wallpaper whenever a window is removed — WorkerW otherwise leaves the area black.
- 2026-12-07 — config.json: camelCase, atomic tmp+move save, corrupt → .bad + defaults; unplugged selected monitors kept — survives undocking.
- 2026-12-07 — Settings hotkey via RegisterHotKey on the hidden MessageWindow (ShellWatcher renamed), default Ctrl+Alt+B, JSON-editable — no hook needed; failure → tray balloon.
- 2026-12-07 — Mouse forwarding = WH_MOUSE_LL hook, installed only while the desktop is foreground, PostMessage to WebView2's Chrome_RenderWidgetHostHWND — icon list view covers us; hook costs nothing while other apps are active; CompositionController would mean rewriting hosting.
- 2026-12-07 — Forward only when WindowFromPoint is the desktop icon list view; left button + move only — windows over the desktop and the taskbar keep their input; right-click keeps Explorer's menu.
- 2026-12-07 — Foreground via WinEvent FOREGROUND hook + LOCATIONCHANGE scoped to the foreground window's thread — catches F11/game fullscreen toggles without polling.
- 2026-12-07 — Fullscreen pauses only the covered monitor: controller.IsVisible=false + TrySuspendAsync — other monitors stay live; suspend stops timers and trims memory.
- 2026-12-07 — Battery saver (RegisterPowerSettingNotification GUID_POWER_SAVING_STATUS) throttles the page via {type:"power"} instead of hiding — hiding would show a black desktop. DEBUG tray item simulates it.
- 2026-12-07 — Page→host messages accepted only from https://backdrop.invalid/ and dispatched by "type" — base for widget messages.
- 2026-12-07 — Widgets are plain ES modules (mount(root, ctx)) in shadow roots of ONE page per monitor, no iframes, no TS build step — one renderer per monitor; shadow DOM isolates CSS; TS deferred until a widget outgrows JSDoc.
- 2026-12-07 — src/widgets/<id>/ copied to wwwroot/widgets/<id>/ (csproj Link) — same origin as the page, so dynamic import() needs no CORS; manifest entry/style must be bare file names inside the widget folder.
- 2026-12-07 — Layout = config.json "layouts" per monitor id, grid units (96 px cell + 12 px gap); unplaced widgets auto-placed by the page (right of the icon column first) and saved back — positions survive restarts; default layout stored on first sight so instance ids are stable.
- 2026-12-07 — Widget runtime state in WebView2 localStorage keyed by instance id; settings (from manifest schema) in config.json, edited in Settings — state is high-churn and page-local; settings belong with the layout.
- 2026-12-07 — Settings dialog returns a SettingsResult merged into the live config — positions dragged while the dialog is open aren't overwritten.
- 2026-12-07 — Countdown alarms run on the host (one-shot WinForms timer → tray balloon) — page timers stop while the WebView is suspended under a fullscreen app.
- 2026-12-07 — Edit-layout overlay covers widgets while editing; drops that overlap or leave the grid revert — keyboard isn't forwarded, so all widget interaction is mouse-only.

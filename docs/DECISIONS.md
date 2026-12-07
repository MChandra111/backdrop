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

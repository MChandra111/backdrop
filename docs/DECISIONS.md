# Decisions

One line each: date — decision — why.

- 2026-12-07 — WinForms host (not raw Win32) — NotifyIcon, Settings window and the WebView2 WinForms control come free for ~10–15 MB; wallpaper windows still get raw Win32 styling/parenting via interop.
- 2026-12-07 — CsWin32 for interop, referenced from Phase 0 — typed, generated P/Invoke; listing APIs in NativeMethods.txt keeps the surface explicit.
- 2026-12-07 — PerMonitorV2 DPI in app.manifest (+ SetHighDpiMode), WFAC010 suppressed — manifest applies before any code runs; retrofitting DPI awareness later is painful.
- 2026-12-07 — global.json pins SDK 8.0.x (rollForward latestFeature) — machine also has the EOL .NET 7 SDK; avoid accidental use.
- 2026-12-07 — TFM net8.0-windows10.0.19041.0 — needed for SupportedOSPlatformVersion 10.0.17763; also unlocks WinRT (toasts) without extra packages.
- 2026-12-07 — Widget TS toolchain deferred to Phase 4 — no widget code exists yet.

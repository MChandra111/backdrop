# Progress

## Current state
_Overwritten every session. Keep it short._

**Phase 1 — Wallpaper core: DONE (2026-12-07).**
- Verified by owner on Win10 22H2 (19045), 2 monitors: missing-WebView2 dialog
  (`--simulate-no-webview2`); clock page behind desktop icons on primary monitor only; icons
  usable; not in Alt-Tab/taskbar; tray Quit restores wallpaper and exits; Explorer restart →
  re-attached in ~0.1 s, no WebView2 process leak.
- Measured idle: 0.02% CPU; host 13 MB private, host + WebView2 processes ~204 MB private.
- Log: `%LOCALAPPDATA%\Backdrop\backdrop.log` (layout chosen, attach, all unhandled exceptions).
- Unverified: Win11 24H2+ "Raised" path (child of Progman below SHELLDLL_DefView, WS_EX_LAYERED)
  — no Win11 machine. Known gap there: wallpaper/theme/virtual-desktop changes can rebuild
  WorkerW and break z-order; no handling yet.
- Broken / known: nothing on Win10. Tray icon is the generic SystemIcons.Application placeholder.
- Next step: `/next-phase` → Phase 2 (Multi-monitor + Settings). WallpaperWindow currently
  takes the primary monitor; generalise to one window per selected `Screen`.

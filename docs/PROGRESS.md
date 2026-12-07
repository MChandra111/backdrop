# Progress

## Current state
_Overwritten every session. Keep it short._

**Phase 2 — Multi-monitor + Settings: DONE (2026-12-07).**
- One `WallpaperWindow` per selected monitor, reconciled by `BackdropContext.Reconcile()` from
  `Monitors.Enumerate()` (Win32, stable device-interface ids) ∩ `config.json`.
- Settings window (tray "Settings…", tray double-click, Ctrl+Alt+B): All / only-these monitors,
  saved to `%APPDATA%\Backdrop\config.json`, applied immediately.
- DPI: raw `CoreWebView2Controller` with RasterizationScale = monitor DPI (WinForms WebView2
  control dropped). One shared WebView2 environment.
- Display changes: WM_DISPLAYCHANGE / WM_SETTINGCHANGE → 300 ms debounce → reconcile;
  `ParentWatcher` (WinEvent LOCATIONCHANGE on WorkerW) re-places windows when Explorer resizes it.
- Verified by owner on Win10 22H2, 2 monitors (2560×1440 primary + 1200×1920 portrait at y=−238):
  both monitors placed correctly; settings select/deselect + persistence across restart;
  deselected monitor shows normal wallpaper; scale change (Display 1 125→150→125%) updates label;
  Win+P "PC screen only" / "Extend" keeps Display 1 correct; Explorer restart re-attaches.
- Measured idle (1 monitor active): 0.016% CPU; host 13 MB, host + WebView2 213 MB private.
- Not explicitly verified: hot-plug / resolution change with Display 2 *selected* (the Win+P test
  ran with Display 1 only); 2-monitor memory figure; Win11 24H2 path still untested.
- Broken / known: nothing known. Tray icon is still a placeholder. Hotkey editable in JSON only.
- Next step: `/next-phase` → Phase 3 (Interactivity: mouse forwarding, host callback, pause on
  fullscreen/battery saver).

# Roadmap

One phase per session. `/next-phase` picks the first phase with unchecked items.

## Phase 0 — Scaffold
- [x] Solution structure (src/Backdrop.Host, src/widgets/, docs/), .gitignore, git init
- [x] CLAUDE.md, ROADMAP.md, PROGRESS.md, DECISIONS.md
- [x] Hello-World host builds and runs
- [x] `.claude/commands/next-phase.md`

## Phase 1 — Wallpaper core
- [x] WebView2 runtime check at startup (offer bootstrapper if missing)
- [x] Attach a WebView2 window to WorkerW on the primary monitor (Win10 22H2 path)
- [x] Static HTML page with a clock renders behind desktop icons
- [x] Tray icon with Quit; no window in alt-tab or taskbar
- [x] Survives Explorer restart (TaskbarCreated → re-attach)
- [x] Separate Windows 11 24H2+ code path (detect layout) — implemented, UNTESTED on Win11

## Phase 2 — Multi-monitor + Settings
- [x] Settings window from tray + global hotkey
- [x] Monitor selection (individual / all), persisted to config.json
- [x] One wallpaper window per selected monitor, correct virtual-screen placement (negative coords)
- [x] DPI-correct (PerMonitorV2), WM_DISPLAYCHANGE / hot-plug handling

## Phase 3 — Interactivity
- [x] Low-level mouse hook forwarding input only when desktop is foreground
- [x] Clickable button in widget page that calls back into the host
- [x] Pause rendering on fullscreen app/game and battery saver

## Phase 4 — Widget system
- [x] Widget manifest (id, name, entry, default size, settings schema) + loader
- [x] Grid layout saved per monitor; enable/disable in Settings
- [x] Timer widget (countdown + stopwatch)
- [x] Tracker widget (habit checkboxes / counters)

## Phase 3b — Composition hosting (fix)
- [x] Host WebView2 via CoreWebView2CompositionController + DirectComposition visual tree
- [x] Forward input with SendMouseInput (no cursor/hover flicker); deliberate CursorChanged handling
- [x] DPI, multi-monitor, Explorer restart, fullscreen pause, battery saver, edit-layout drag still work
- [x] Found while verifying: WebView2's helper window made click-through; desktop activation also
      detected via icon-view focus (Win+D could leave the mouse hook off)

## Phase 5 — Usage monitor
- [ ] Foreground tracking via SetWinEventHook(EVENT_SYSTEM_FOREGROUND) → SQLite
- [ ] Rules engine per process: daily limit / schedule / always block
- [ ] Escalating enforcement: toast → minimize → close/overlay; system-process allowlist
- [ ] Tray "pause all blocking" with 30s countdown
- [ ] Settings UI for rules; "Screen time" widget

## Phase 6 — Websites
- [ ] MV3 extension (Chrome/Edge) reports active-tab domain over localhost WebSocket + shared secret
- [ ] Domain rules reuse the Phase 5 engine
- [ ] Extension block page

## Phase 7 — Reminders + Calendar (stretch)
- [ ] Windows toast reminders
- [ ] Read-only Google Calendar / Microsoft Graph upcoming-events widget (OAuth, tokens via DPAPI)

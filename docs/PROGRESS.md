# Progress

## Current state
_Overwritten every session. Keep it short._

**Phases 0–4 done and verified by the owner (2026-12-07).** Owner ran the Phase 3 + 4 checklist
(wallpaper widgets, Ping host on both displays, timer/alarm, tracker persistence, Edit layout
drag/resize, Settings widget editors, fullscreen pause per monitor, battery-saver simulation,
idle CPU) — all passed.

- Known issue: hovering wallpaper buttons makes the cursor flash arrow↔hand and the button flash
  hovered/unhovered. Cause: `DesktopInput` PostMessages mouse messages to WebView2's
  `Chrome_RenderWidgetHostHWND`, but Explorer's SysListView32 is the real window under the cursor →
  both set the cursor, and Chromium's TrackMouseEvent gets WM_MOUSELEAVE at once (clears :hover).
- Other known limitations: first click that focuses the desktop isn't forwarded; keyboard never
  forwarded; Explorer's rubber-band selection appears while dragging widgets; Win11 24H2 untested.
- Next step: Phase 3b — host WebView2 in composition mode (CoreWebView2CompositionController +
  DirectComposition, input via SendMouseInput) on branch `fix/composition-hosting`; then
  `/next-phase` → Phase 5 (usage monitor) in a fresh session.

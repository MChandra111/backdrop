# Progress

## Current state
_Overwritten every session. Keep it short._

**Phases 0–4 and 3b (composition hosting) done and verified by the owner (2026-12-07).**

- 3b: WebView2 now runs in visual hosting (`CoreWebView2CompositionController` + DirectComposition,
  `CompositionHost.cs`); `DesktopInput` hands input to it with `SendMouseInput` (move, left button,
  wheel, explicit leave). Cursor/hover flicker gone. Page cursor deliberately not applied (arrow
  stays; Explorer's list view owns WM_SETCURSOR) → CSS :hover is the affordance.
- Two bugs found while verifying (both fixed, both owner-verified):
  1. Visual hosting still creates an invisible top-level helper window (WebView2 process) over the
     WebView; it sat above Explorer's desktop and caught real clicks → `WebViewHelperWindows`
     adds WS_EX_TRANSPARENT (re-applied on show via a WinEvent hook).
  2. Win+D doesn't always deliver a usable EVENT_SYSTEM_FOREGROUND for the desktop (Zen → Win+D
     → Zen → Win+D) → mouse hook stayed off. `ForegroundWatcher` now also hooks EVENT_OBJECT_FOCUS
     on Explorer's desktop thread (log: "Foreground change seen via desktop focus event").
- Known limitations: first click that focuses the desktop isn't forwarded; keyboard never
  forwarded; no hand/move cursors on the wallpaper; Explorer's rubber-band selection appears while
  dragging widgets; Win11 24H2 path untested (a layered child + DComp target is the first suspect).
- Next step: `/next-phase` → Phase 5 (usage monitor) in a fresh session.

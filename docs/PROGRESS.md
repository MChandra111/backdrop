# Progress

## Current state
_Overwritten every session. Keep it short._

**Phase 7 (visual design pass) is built and verified by the owner on both monitors.** Look:
"Instrument" (picked from three live mockups) — near-black dot grid, hairline panels with an orange
corner mark, mono numerals, one orange signal colour. Design tokens are CSS custom properties in
`wwwroot/dashboard.css`, inherited by every widget's shadow root; fonts bundled in `wwwroot/fonts`.
WinForms windows (Settings with a side nav, pause dialog, prompt, block overlay) use `Theme.cs`
with a dark title bar. Debug toolbar removed. Fixed: Explorer restart crashed Backdrop when a usage
push hit the orphaned WebView2.

**Checklist (Phases 5–6) results:** Pomodoro notifications "not seen" — but the owner had used
Skip, which ends a phase without a notification (by design); no phase had run to its end yet.
Other items not reported as failing.
- Known: HH:mm time pickers in Settings stay light (WinForms DateTimePicker ignores colours).
- Known: `usage.db` reported "database disk image is malformed" on 2026-12-08 (screen time and
  limits can't read/write while it is). Cause unknown; renaming the file (Backdrop recreates it)
  clears it at the cost of today's history.
- Known: first focusing click on the desktop isn't forwarded (Phase 3b); the prompt takes focus
  ~250 ms after opening.
- Next step: verify a Pomodoro notification by letting a 1-minute focus phase run out (no Skip;
  log "Alarm 'timer-…' fired"), look into the malformed usage.db, then `/next-phase` → Phase 8.

# Progress

## Current state
_Overwritten every session. Keep it short._

**Phase 10 (Kanban done: lighter ripple + sounds) done; owner confirmed by eye and ear.**
- Ripple: 2 rings, peak opacity 0.5, reach 45% of the screen diagonal, 1.8 s (`RIPPLE` in dashboard.js).
- `Sounds.cs`: four cues synthesised into in-memory WAVs and played by the host (SoundPlayer):
  Done (rising arpeggio + chord), FocusEnd (calm falling fifth), BreakEnd (rising call), Break (pensive).
  Kanban → `ctx.chime()` → page message `sound {cue:"done"}`; Pomodoro alarm entries carry `sound`.
- Settings → Look → Sounds: on/off, volume, Listen buttons. Toasts with a cue are silent.
- Break nudge under fullscreen: tone when due + each repeat; toast waits for fullscreen to end.
- Not separately tried: the break tone and Pomodoro cues inside a real fullscreen game.

Fix-up after Phase 10: `usage.db` "malformed" fixed. The apps index was out of step with its table
(duplicate taskmgr.exe row). UsageStore now runs integrity_check on open, rebuilds both tables from raw
rows (NOT INDEXED) if damaged (history kept), else sets the file aside as usage.db.corrupt-* and starts
empty; corruption at runtime triggers the same once per run; WAL checkpointed on exit. The live file
was repaired on 2026-12-08 (157 segments kept).

Still open from before:
- Idle CPU at Still / Gentle (Phase 7c) not recorded. Pomodoro phase-end toast not separately watched.
- Wrap-up morning view not yet seen on screen. HH:mm pickers in Settings stay light; the first
  focusing click on the desktop isn't forwarded.

**Next step:** owner adds the next phase to ROADMAP.md, then `/clear` → `/next-phase`. Phase Z (website limits) is still parked.

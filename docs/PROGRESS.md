# Progress

## Current state
_Overwritten every session. Keep it short._

**Phase 7c (cozy look) done and merged; confirmed on screen by the owner.**
- Moods Sunroom / Dusk / Auto and motion Still / Gentle / Lively in Settings → Look
  (`config.json` "appearance"; Auto times 07:00 / 19:00, JSON-only). `Look.cs` resolves Auto.
- Scene (sun, clouds, hills, motes/fireflies) behind the grid; tokens per mood in `dashboard.css`;
  Nunito bundled. All widgets and WinForms windows restyled (`Theme.cs` palettes, pill buttons).
- Owner tweaks in the phase: Kanban "done" sparkles + wallpaper ripple (`ctx.ripple`), Pomodoro shows
  a hopping tomato instead of digits, cube clock overhangs its widget and no longer snaps home
  every second during a long hover (fixed `rafAt`).
- Idle CPU at Still and Gentle: not recorded (measurement was stopped). Measure once in Task Manager
  (`dotnet build-server shutdown` first) and note it here.

Still open from before:
- Pomodoro notification not yet verified by letting a phase run out (log "Alarm 'timer-…' fired").
- `usage.db` "database disk image is malformed" seen again on 2026-12-08 (rename the file to reset).
- Wrap-up morning view not yet seen on screen. HH:mm pickers in Settings stay light; the first
  focusing click on the desktop isn't forwarded.
- Branch history: the fonts commit (0893b0c) has a mangled dashboard.css header, fixed in the next commit.

**Next step:** `/next-phase` → Phase 8 (Reminders + Calendar). Website limits moved to
"Phase Z" (parked until everything else is done; owner has more phases to add in between).

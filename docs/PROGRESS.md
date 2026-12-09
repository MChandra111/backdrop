# Progress

## Current state
_Overwritten every session. Keep it short._

**Between Phase 7b and Phase 8: widget tidy-up with the owner, all merged and confirmed on screen.**
- PR #7: Day bar widget removed (the owner works from an office; daily anchors added little).
- PR #8: **Break nudge** (host, `BreakNudge.cs`, Settings → Breaks): after 90 min at the screen
  without 5+ min away (locked / asleep / idle) one tray balloon, then every 30 min. Fullscreen time
  counts, but a due nudge is held until fullscreen ends (own check + `SHQueryUserNotificationState`).
  `UsageTracker` now exposes `Away` / `AwayChanged`.
- PR #9: **Wrap-up** widget (`src/widgets/wrapup/`): 17:00 weekdays card "first thing tomorrow"
  (+ one notification), shown the next working morning until ticked; hidden (`.bare`) otherwise.
  Morning view not yet seen on screen (needs a real next morning).
- Research notes behind these choices: owner's side-session notes (not in the repo). Rejected for now:
  one-thing-now tile, parking lot, "where was I", focus guard (owner switches apps a lot).
- Back burner: typed/voice command line (hotkey → one-line box → open apps, save reminders).

Still open from before:
- Pomodoro notification not yet verified by letting a phase run out (no Skip; log "Alarm 'timer-…' fired").
- `usage.db` "database disk image is malformed" seen on 2026-12-08; cause unknown (rename the file to reset).
- Known: HH:mm pickers in Settings stay light; first focusing click on the desktop isn't forwarded.

**Next step:** glance at the wrap-up morning card on the next workday, then `/next-phase` → Phase 8
(website limits via a browser extension).

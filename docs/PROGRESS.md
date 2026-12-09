# Progress

## Current state
_Overwritten every session. Keep it short._

**Phase 8 (Windows toasts) done; test toast confirmed on screen by the owner.**
- Scope cut by the owner: toasts only. No reminders widget; calendar widget dropped for now
  (noted in ROADMAP, no unchecked boxes, so `/next-phase` won't pick it).
- `Notifier.cs`: every notification (Pomodoro/wrap-up alarms, break nudge, app-limit warnings,
  hotkey warning) is a WinRT toast; reminder-type ones stay until dismissed. Tray balloon only if
  Windows says toasts are off or Show throws (logged with HRESULT).
- Identity: `Start Menu\Programs\Backdrop.lnk` with the AppUserModelID, rewritten each start. The
  registry-only AUMID was tried first and fails on Win10 22H2 (see DECISIONS); its key is removed.
- Settings → Breaks → "Send a test notification".
- Not separately watched: a Pomodoro phase-end toast (same code path as the test toast) — this was
  the old "Pomodoro notification not seen" bug; confirm next time a phase runs out.
- Idle CPU at Still / Gentle (Phase 7c) still not recorded.

Still open from before:
- `usage.db` "database disk image is malformed" (seen again 2026-12-08, also in this session's log;
  rename the file to reset). Worth a small fix-up: detect it on open and start a fresh DB.
- Wrap-up morning view not yet seen on screen. HH:mm pickers in Settings stay light; the first
  focusing click on the desktop isn't forwarded.
- Branch history: the fonts commit (0893b0c) has a mangled dashboard.css header, fixed in the next commit.

**Next step:** the owner adds the next phase(s) to ROADMAP.md, then `/next-phase`. Only Phase Z
(website limits, parked) has unchecked items right now.

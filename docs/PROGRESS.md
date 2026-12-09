# Progress

## Current state
_Overwritten every session. Keep it short._

**Phase 9 (folder shortcuts) done; owner confirmed the tiles on screen.**
- Revised mid-phase on owner feedback: not one list widget but fixed 1×1 tiles `folder-1…5`, each
  movable on its own, no card (icon fills the cell, name below). Shared code in `src/widgets/folder-shared/`.
- Live: Photos (camera), Music (music note), Work (`</>`) on Display 1. folder-4/5 are in the build
  but `"hidden": true` in their manifests — flip to false (and add an icon.svg) when needed.
- Config `folders`: exactly 5 slots {name, path}, same on every monitor; Settings → Folders sets
  them. Page sends `folder-open {slot}`; host checks reachability (1.5 s timeout) and starts explorer.exe.
- Not separately watched: the unplugged-drive grey-out and re-check; Display 2 tiles (not wanted yet).
- Desktop icons left alone; they may overlap the tiles (owner's call).

Still open from before:
- `usage.db` "database disk image is malformed" (seen again on every start this session); rename the
  file to reset. Worth a small fix-up: detect it on open and start a fresh DB.
- Idle CPU at Still / Gentle (Phase 7c) not recorded. Pomodoro phase-end toast not separately watched.
- Wrap-up morning view not yet seen on screen. HH:mm pickers in Settings stay light; the first
  focusing click on the desktop isn't forwarded.

Owner ideas raised at the end of Phase 9: make the Kanban "done" ripple lighter, and play a chime
with it (audio is possible: WebView2 page audio or a host-played sound).

**Next step:** owner adds the next phase to ROADMAP.md (e.g. the Kanban chime), then `/clear` →
`/next-phase`. Phase Z (website limits) is still parked.

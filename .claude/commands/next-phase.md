---
description: Start the next unfinished Backdrop phase in plan mode
---

Start the next phase of the Backdrop project. Follow these steps exactly and keep context small.

1. Read `CLAUDE.md` and `docs/PROGRESS.md` ONLY. Do not explore the rest of the repo yet.
2. Read `docs/ROADMAP.md` and find the FIRST phase that still has unchecked `- [ ]` items,
   SKIPPING "Phase Z" (parked: start it only if I explicitly ask for Phase Z). That is the
   current phase. Say which one it is in one line. If only Phase Z is left, don't start it:
   tell me everything else is done and ask whether to start Phase Z or plan new phases.
3. Enter plan mode. Read only the source files that phase actually needs. For isolated
   research (Win32 behavior, WebView2 options, etc.) use a subagent and ask it for conclusions,
   not dumps.
4. Present a short plan for just that phase (files to touch, approach, how I'll verify visually),
   then wait for my approval before writing code.
5. While building: when a build fails, read only the relevant error lines. At each milestone,
   tell me exactly what to look for on screen and wait for my confirmation before ticking it.
6. At the end of the phase:
   - Overwrite the "Current state" section of `docs/PROGRESS.md` (done / verified / broken / exact next step).
   - Tick the completed items in `docs/ROADMAP.md`.
   - Append one-line entries to `docs/DECISIONS.md` for any architectural decisions.
   - Update `CLAUDE.md` only if conventions/gotchas changed; keep it under ~150 lines.
   - `git commit` with a clear "Phase N: ..." message.
   - Push the phase branch and open/update its PR; merge it once I have confirmed the
     milestones (see "GitHub" in CLAUDE.md). Update README.md (status, roadmap, diagram).
   - Stop. Do not start the next phase.

$ARGUMENTS

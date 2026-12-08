# Progress

## Current state
_Overwritten every session. Keep it short._

**Phase 6b (widget revisions) is merged to main.** Focus and Habit tracker widgets removed; the
Timer is now an auto-advancing Pomodoro (lengths/rounds in Settings, stops after the long break by
default) whose phase ends are a host alarm chain (`ctx.setAlarm([...])`); new Kanban board with a
WIP limit on Doing. Owner confirmed Settings, Pomodoro and Kanban on the desktop. Existing monitors
get Kanban only after ticking it in Settings (defaultEnabled applies to new monitors).

**Owner test checklist** (run `dotnet run --project src/Backdrop.Host`)
1. Idle: leave a *maximized* app untouched 6+ min → log "User idle … usage paused", time stops.
   A true fullscreen video (F11) must keep counting.
2. Pause blocking (tray): Confirm locked for 30 s, then pauses 1 h; tray text shows the time;
   "Resume blocking" restores it.
3. Sleep/resume once: log shows "System suspending/resumed", no usage counted while asleep.
4. Pomodoro over a full set under a fullscreen app: a tray notification at every phase change
   (log "Alarm 'timer-…' fired.").
- Known: first focusing click on the desktop isn't forwarded (Phase 3b limitation); the prompt
  takes focus ~250 ms after opening (keys typed before that go to the desktop).
- Next step: `/next-phase` → Phase 7 (visual design pass with the owner), starting with this checklist.

# Progress

## Current state
_Overwritten every session. Keep it short._

**Phases 5 and 6 are merged to main (PRs #3, #2), built overnight 2026-12-07 while the owner slept.**
Self-tested on the real desktop by Claude (log + screenshots + UI Automation with test rules in the
Claude-launched instance's config, since restored). Fixed on the way: maximized windows counted
as never-idle; enforcer-minimized windows kept counting; modeless dialogs' OK/Cancel did nothing;
the widget prompt lost focus to Explorer; Screen time showed protected processes as blocked.

**Owner test checklist** (run `dotnet run --project src/Backdrop.Host`; ✅ = Claude already saw it work)
1. ✅ Usage totals match reality; lock time not counted (owner-verified).
2. Idle: leave a *maximized* app untouched 6+ min → log "User idle … usage paused", time stops.
   A true fullscreen video (F11) must keep counting.
3. ✅ Settings → Usage limits: add/edit/remove rules; saving `explorer.exe` is refused.
4. ✅ Daily limit: notification → minimized after 30 s → block screen on next activation →
   "Close app" closes it. Also try "Minimize app".
5. ✅ Blocked hours and ✅ Always block (incl. a Store app like Calculator).
6. Pause blocking (tray): Confirm locked for 30 s, then pauses 1 h; tray text shows the time;
   "Resume blocking" restores it. (Not self-tested: tray icon not reachable by automation.)
7. ✅ Screen time widget (enable it in Settings on your monitors): bars, limit marker, red when over.
8. Focus widget: ✅ + Set Now → prompt has focus → text lands in Now → ✅ Done counts.
   Still try: + (Later), ▲ to Next, click Next to swap, Not now, Tiny step?, × + Undo.
9. Timer: ✅ ring + presets start a countdown with host alarm. Still try: reaching zero →
   Keep going / Break 5 / Stop; stopwatch.
10. Day bar (off by default; enable in Settings): text "N min until …", alarm 10 min before.
11. Tracker 7-day dots after ticking a habit.
12. Sleep/resume once: log shows "System suspending/resumed", no usage counted while asleep.
- Known: first focusing click on the desktop isn't forwarded (Phase 3b limitation); the prompt
  takes focus ~250 ms after opening (keys typed before that go to the desktop).
- Next step: `/next-phase` → Phase 7 (visual design pass with the owner), starting with this checklist.

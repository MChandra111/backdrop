# Progress

## Current state
_Overwritten every session. Keep it short._

**Phases 3 + 4 — code complete, compiling, NOT yet verified on screen (2026-12-07).**
Owner asked Claude to continue through phases unattended. Couldn't run the new build: the owner's
Phase 2 instance was running and stopping it was refused → runtime checks below are the owner's.
ROADMAP items are annotated "built, awaiting owner check" instead of ticked.

- Phase 3 (commit 23afa93): `DesktopInput` (WH_MOUSE_LL only while desktop is foreground →
  PostMessage to Chrome_RenderWidgetHostHWND), `ForegroundWatcher` (WinEvent foreground + scoped
  LOCATIONCHANGE → fullscreen per monitor → IsVisible=false + TrySuspendAsync), battery saver via
  RegisterPowerSettingNotification → `{type:"power"}`; page→host "ping"/"pong"; DEBUG tray item
  "Simulate battery saver (debug)".
- Phase 4: `Widgets.cs` (manifest loader + layout types), config `layouts` per monitor id,
  `wwwroot/dashboard.js` (shadow-root widgets, grid, Edit layout drag/resize), widgets
  clock / timer / tracker in `src/widgets/`, Settings "Widgets on:" section with schema editors,
  host-side countdown alarms → tray balloon.
- Verified by Claude (browser pane, fake host): widget mount, auto-placement, timer start/pause/
  finish + alarm message, tracker counts/checks + daily storage, ping round trip, edit-mode move,
  overlap revert, battery-saver clock format, state after reload. NOT verified: anything Win32.

### Owner test checklist (quit Backdrop from tray, then `dotnet run --project src/Backdrop.Host`)
1. Wallpaper shows clock (centre-left of right ⅔), timer + habit tracker top-right; toolbar bottom-right.
2. Win+D, hover "Ping host" → highlight; click → "Host replied #1 (Display 1)". Same on Display 2.
   A window overlapping the button must NOT trigger it. Right-click desktop → Explorer menu; icons work.
3. Timer: +1, Start → counts down; Pause/Reset. Set 1 min, start, open a fullscreen app → tray
   balloon after a minute. Stopwatch tab works.
4. Tracker: +/− and checkboxes; ticks survive a Backdrop restart.
5. Edit layout → dashed boxes; drag a widget (snaps to grid), drag corner to resize; overlap turns
   red and reverts; Done. Restart → positions kept.
6. Settings (Ctrl+Alt+B) → "Widgets on:" per monitor: untick Timer → disappears; select Habit
   tracker, change Items to `Water:count:6; Walk:check` → Save → widget updates.
7. Fullscreen YouTube (F11) on Display 1 → a log line ending "DISPLAY1 paused."; Task Manager renderer ~0% CPU;
   Display 2 still ticking; exit → "resumed", clock correct.
8. Tray → "Simulate battery saver (debug)" → clock drops seconds; untick → back.
9. Idle CPU < 1% with desktop focused (hook on) and with another app focused.
Log: `%LOCALAPPDATA%\Backdrop\backdrop.log` (look for "Mouse hook installed", "Foreground:", "Widgets loaded").

- Known limitations: first click that focuses the desktop isn't forwarded (second works);
  keyboard never forwarded (widget text entry → Settings); Explorer's rubber-band selection also
  appears while dragging widgets. Win11 24H2 path still untested.
- Next step: owner runs the checklist; fix what fails; tick ROADMAP Phases 3–4; then `/next-phase`
  → Phase 5 (usage monitor). Phase 5 deliberately NOT started unattended: enforcement closes/minimises
  other apps and must not be built on unverified foundations.

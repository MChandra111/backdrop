# Roadmap

One phase per session. `/next-phase` picks the first phase with unchecked items.

## Phase 0 — Scaffold
- [x] Solution structure (src/Backdrop.Host, src/widgets/, docs/), .gitignore, git init
- [x] CLAUDE.md, ROADMAP.md, PROGRESS.md, DECISIONS.md
- [x] Hello-World host builds and runs
- [x] `.claude/commands/next-phase.md`

## Phase 1 — Wallpaper core
- [x] WebView2 runtime check at startup (offer bootstrapper if missing)
- [x] Attach a WebView2 window to WorkerW on the primary monitor (Win10 22H2 path)
- [x] Static HTML page with a clock renders behind desktop icons
- [x] Tray icon with Quit; no window in alt-tab or taskbar
- [x] Survives Explorer restart (TaskbarCreated → re-attach)
- [x] Separate Windows 11 24H2+ code path (detect layout) — implemented, UNTESTED on Win11

## Phase 2 — Multi-monitor + Settings
- [x] Settings window from tray + global hotkey
- [x] Monitor selection (individual / all), persisted to config.json
- [x] One wallpaper window per selected monitor, correct virtual-screen placement (negative coords)
- [x] DPI-correct (PerMonitorV2), WM_DISPLAYCHANGE / hot-plug handling

## Phase 3 — Interactivity
- [x] Low-level mouse hook forwarding input only when desktop is foreground
- [x] Clickable button in widget page that calls back into the host
- [x] Pause rendering on fullscreen app/game and battery saver

## Phase 4 — Widget system
- [x] Widget manifest (id, name, entry, default size, settings schema) + loader
- [x] Grid layout saved per monitor; enable/disable in Settings
- [x] Timer widget (countdown + stopwatch)
- [x] Tracker widget (habit checkboxes / counters)

## Phase 3b — Composition hosting (fix)
- [x] Host WebView2 via CoreWebView2CompositionController + DirectComposition visual tree
- [x] Forward input with SendMouseInput (no cursor/hover flicker); deliberate CursorChanged handling
- [x] DPI, multi-monitor, Explorer restart, fullscreen pause, battery saver, edit-layout drag still work
- [x] Found while verifying: WebView2's helper window made click-through; desktop activation also
      detected via icon-view focus (Win+D could leave the mouse hook off)

## Phase 5 — Usage monitor
- [x] Foreground tracking via SetWinEventHook(EVENT_SYSTEM_FOREGROUND) → SQLite
- [x] Rules engine per process: daily limit / schedule / always block
- [x] Escalating enforcement: toast → minimize → close/overlay; system-process allowlist
- [x] Tray "pause all blocking" with 30s countdown
- [x] Settings UI for rules; "Screen time" widget

## Phase 6 — Productivity widgets (ADHD-focused)
Chosen from research on what helps adults with ADHD (time blindness, task initiation, overwhelm);
items are refined by the session that builds them.
- [x] Host text prompt for widgets (`ctx.prompt` → small focused input dialog; keyboard isn't forwarded)
- [x] Focus widget: Now (exactly one + tiny first step) / Next (≤ 3) / Later inbox, Done today, Undo
- [x] Timer upgrade: shrinking ring, one-click 5/10/15/25 presets, at zero Keep going / Break 5 / Stop
- [x] Day bar widget: day bar with now-marker, anchors from Settings, "N min until X", one heads-up alarm
- [x] Habit tracker: forgiving 7-day dots ("5/7"), no streaks or resets
- [x] Widget guide + README updated

## Phase 6b — Widget revisions (owner feedback on Phase 6)
- [x] Remove the Focus and Habit tracker widgets (Settings save drops their placements; build prunes stale output)
- [x] Host alarm chain: `ctx.setAlarm([{at, text}, …])`, one one-shot timer per entry
- [x] Timer → Pomodoro: 25/5/15 every 4 rounds (Settings), auto-start, round dots, "N today", catch-up after suspend
- [x] Kanban board: To do / Doing / Done, WIP limit on Doing, drag + hover buttons, edit, delete + Undo, Done clears at midnight
- [x] Docs updated

## Phase 7 — Visual design pass (with the owner)
Function first was the rule so far; this phase makes it look good before more features land.
- [x] Owner runs the test checklist in docs/PROGRESS.md (functional check of Phases 5–6 on the real desktop)
      — Pomodoro phase-change notifications not seen (open bug, see PROGRESS.md)
- [x] Visual direction agreed with the owner (palette, typography, widget chrome, density) — "Instrument"
- [x] Shared widget styles / design tokens applied to every widget and the dashboard
- [x] Settings window, block overlay and pause dialog restyled to match

## Phase 7b — Cube clock
Clock digits built from small cubes that move and shake when the mouse passes over them.
- [x] Tuning preview page (cube gap/depth, mouse reach/push/shake, springs, digit-change mode)
- [x] `cubeclock` widget: 5×7 dot-matrix cubes on one canvas, each dot a 2×2 block of flat bevelled cubes (owner's pick on the bench, over pseudo-3D and thin flat)
- [x] Spring physics: hover pushes cubes away, a fast sweep shakes and tumbles them; moving cubes glow orange
- [x] Layout: big HH:MM; side column with a short date ("Tue / Dec 08") over half-size seconds
- [x] Digit changes: cubes fly to their new cells (or pop / snap; setting)
- [x] Frame loop only while cubes move; battery saver = static cubes, minutes only
- [x] Owner confirms on screen (look and feel; CPU, battery saver and second monitor not separately reported)

## Between phases — widget tidy-ups (owner feedback)
- [x] Remove the Day bar widget (works from an office; anchors added little)
- [x] Break nudge: 90 min at the screen → tray notification, then every 30; 5 min away resets; held during fullscreen
- [x] Wrap-up widget: 17:00 weekdays card "first thing tomorrow" (+ one notification), shown next morning until ticked

## Phase 7c — Cozy look (supersedes "Instrument")
The dark Instrument look felt numbing; the owner picked a warm, gently animated mockup.
- [x] Bundled Nunito (OFL) replaces JetBrains Mono / IBM Plex Sans
- [x] Two moods: Sunroom (cream, teal, butter) and Dusk (deep teal, cream, lamp yellow); Auto by time of day
- [x] Motion levels Still / Gentle / Lively; CSS transform/opacity only; frozen under battery saver and while paused
- [x] Scene behind the grid: sun, drifting clouds, hills, motes (fireflies at Dusk)
- [x] Design tokens re-pointed per mood; rounded 24px cards, pill buttons, soft shadows
- [x] Every widget restyled (cube clock, clock, Pomodoro, Kanban, Screen time, Wrap-up)
- [x] WinForms windows follow the mood (Settings incl. new Look section, pause dialog, prompt, block overlay)
- [x] Owner confirms on screen (moods, motion levels, saver freeze, edit mode, widgets, windows); CPU figures not recorded
- [x] Owner feedback in the phase: Kanban sparkles + wallpaper ripple on "done", Pomodoro tomato instead of digits, cube clock no longer snaps home mid-hover or clips at the edge

## Phase 8 — Windows toasts
Owner's scope call: toasts only. No reminders widget; the calendar widget is dropped for now (below).
- [x] Notifier: real Windows toasts attributed to "Backdrop", tray balloon as fallback
- [x] Toast identity for the unpackaged exe: Start-menu shortcut carrying the AppUserModelID
      (the shortcut-free registry key was tried first and fails on Windows 10 22H2)
- [x] Every notification routed through it; Pomodoro, wrap-up and break nudge stay until dismissed
- [x] Settings → Breaks: "Send a test notification"
- [x] Owner confirms the test toast on screen (Pomodoro phase-end toast not separately watched)

Calendar widget (read-only Google / Microsoft Graph events, OAuth + DPAPI tokens): dropped for now
by the owner on 2026-12-08 ("never busy enough to need a calendar view"). Re-add as a phase if wanted.

## Phase 9 — Folder shortcuts
Folders at the top left of the wallpaper that open folders in File Explorer.
- [x] Owner's design (revised mid-phase from one list widget): fixed separate 1×1 tiles `folder-1…5`, each
      movable on its own, no card, the icon fills the cell; icons hardcoded per slot
- [x] Photos (camera), Music (music note), Work (code); folder-4/5 kept but hidden (manifest `"hidden"`)
- [x] Click opens the folder in File Explorer via the host (page sends a slot number, never a path)
- [x] Settings → Folders: name + Browse…/Clear per slot; same folders on every monitor (Display 1 for now)
- [x] Missing or unreachable folder shows greyed out (1.5 s check timeout), empty slot faint; no crash
- [x] Desktop icons: kept, may overlap the tiles (owner's call)
- [x] Owner confirms on screen (unplugged-drive grey-out not separately watched)

## Phase 10 — Kanban done: lighter ripple + chime
Owner feedback: the "done" effect is nice but a little in-your-face; add a pretty chime.
- [x] Lighter wallpaper ripple: 2 rings (was 3), half the opacity, 45% of the screen diagonal, 1.8 s ("Soft")
- [x] Owner's additions mid-phase: a grander "done" chord, plus distinct cues for Pomodoro focus end,
      break end and the break reminder (pensive), audible under a fullscreen game
- [x] Sounds synthesised in C# into in-memory WAVs and played by the host (SoundPlayer); first built
      with Web Audio in the page, moved to the host because a suspended page can't play under a game
- [x] `ctx.chime()` (page → host "sound"); alarm entries take an optional `sound`; matching toasts go silent
- [x] Break reminder under fullscreen: tone plays when due and every repeat; toast still waits for fullscreen to end
- [x] Settings → Look → Sounds: toggle (default on), volume, a Listen button per cue
- [x] Widget guide, README, DECISIONS, PROGRESS updated
- [x] Owner confirms on screen and by ear (break tone inside a real fullscreen game not separately tried)

## Phase 11 — Sky widget: stargazing evenings
A clear yes/no for a stargazing trip, 18:00–23:00; a weather placeholder the rest of the day.
- [x] Sun, moon and full darkness computed locally (`SkyMath.cs`, checked against US Naval Observatory times)
- [x] Good-night rules and choice of spot as plain functions (`Stargazing.cs`): nearest good spot, unless a
      clearly darker one costs ≤ 20 more minutes each way; closing times; longest drive per weeknight / weekend;
      back home by 00:15 at the latest (owner's request)
- [x] Forecast at 18, 19, 20, 21, 22:00 from Open-Meteo (spots only), one one-shot timer, two retries,
      nothing older than 2 hours shown
- [x] Drive times looked up once from OpenStreetMap's OSRM server and kept in config.json; estimate as fallback
- [x] Settings → Sky (then "Stargazing"): home (rounded to ~1 km, local only), drive limits, own spots, previews
- [x] Sky widget: evening view + plain weather placeholder (off by default)
- [x] Sky events (owner's request): meteor showers, supermoons, planets at their brightest and one planet
      pairing, 2026-12-10 to 2027-12-13, on the widget from a week ahead at any hour (`sky-events.json`)
- [x] Owner approved the widget (hourly updates over a whole evening and sleep/resume not separately watched)

Every December: replace the dates in `sky-events.json` (the widget says so once the list has run out).

## Phase 12 — Weather as a picture
The Sky widget outside 18:00–22:00. Owner: "a *visual* weather teller rather than a text weather teller".
- [x] Three live mockups in both moods (landscape, snow globes, weather clock); owner picked the landscape,
      and soft hints in the wallpaper scene over "card only" and "whole wallpaper"
- [x] Owner approved sending home (rounded to ~1 km) to Open-Meteo, once an hour, not during stargazing hours
- [x] Hourly forecast for home (`WeatherService.cs`): one one-shot timer, two retries, nothing over 2 hours old shown
- [x] Picture rules (`Weather.cs`): kind per hour, day/twilight/night and moon phase computed locally, °F/°C by region
- [x] Landscape (`sky/weather.js`): 12 hours, hills = temperature; sleeping cloud when offline, loading or no home
- [x] Soft hints in the scene on every monitor; no drops at Still, frozen under battery saver
- [x] Settings page renamed "Sky"; previews for rain later, clear, rain, storm, snow, fog, wind, night, offline
- [x] README, widget guide, privacy wording, DECISIONS, PROGRESS updated
- [x] Stargazing hours shortened to 18:00–22:00 (owner; was 23:00), last spot forecast at 21:00
- [x] Owner confirmed on the wallpaper
- [x] CPU measured: about 0.05% while paused behind a fullscreen app, near 0 at Still
- [ ] CPU under 1% while the scene is moving: not met. The plain Gentle scene (older than this phase) takes about
      1.5–2% of the PC, rain hints add about 0.5%

<!-- The owner has more phases to add between here and Phase Z. -->

## Phase Z — Websites (PARKED: last, only when the owner says so)
Deliberately deferred until every other phase is done. `/next-phase` skips it; Claude reminds the
owner it's waiting now and then (e.g. at the end of a phase) but never starts it on its own.
- [ ] MV3 extension (Chrome/Edge) reports active-tab domain over localhost WebSocket + shared secret
- [ ] Domain rules reuse the Phase 5 engine
- [ ] Extension block page

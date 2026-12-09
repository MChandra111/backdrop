# Progress

## Current state
_Overwritten every session. Keep it short._

**Phase 7b (cube clock) is built on branch `phase-7b-cube-clock`; PR open, not merged — waiting
for the owner's on-screen check.** New widget `src/widgets/cubeclock/` ("Cube clock", off by
default): big HH:MM in a 5×7 dot matrix where each dot is a 2×2 block of bevelled flat cubes, plus a side column with a short date ("Tue / Dec 08") over half-size seconds (default 10×4; no AM/PM); hover pushes cubes, a fast
sweep shakes/tumbles them (orange while moving), springs pull them back; digit changes fly cubes
to their new cells. Settings: seconds (default on), date, mouse reaction 0–3, digit change
fly/pop/snap, glow. Tested in a browser harness (0 animation frames when idle, ~0.35 s bursts per
seconds tick, battery saver static + mouse ignored, no console errors) — not yet in the real app.
Tuning bench (look and feel sliders): https://claude.ai/artifact/1ExVfF3jj19h116WjWERpD

**Owner test list (Phase 7b)** — Settings → each monitor → enable "Cube clock" (and maybe turn off
the plain Clock), Save, then Win+D so the desktop has focus:
1. The cubes read as the current time; the date sits underneath.
2. Hovering pushes nearby cubes away; moving off lets them spring back.
3. A fast sweep across the digits shakes and tumbles them; they glow orange while moving.
4. At the next minute the changed digit's cubes fly into the new shape (try Show seconds on too).
5. Task Manager: Backdrop's WebView2 processes < 1% CPU once the cubes settle with seconds off; note the cost with seconds on.
6. Battery saver on: cubes static, no seconds, the mouse no longer moves them.
7. Both monitors; also Edit layout → resize the widget: cubes rescale crisply.
8. Taste: if gap/depth/push/shake/speed feel off, tune on the bench page and paste "Copy settings".

Earlier: **Phase 7 (visual design pass) verified by the owner on both monitors.** Look:
"Instrument" (picked from three live mockups) — near-black dot grid, hairline panels with an orange
corner mark, mono numerals, one orange signal colour. Design tokens are CSS custom properties in
`wwwroot/dashboard.css`, inherited by every widget's shadow root; fonts bundled in `wwwroot/fonts`.
WinForms windows (Settings with a side nav, pause dialog, prompt, block overlay) use `Theme.cs`
with a dark title bar. Debug toolbar removed. Fixed: Explorer restart crashed Backdrop when a usage
push hit the orphaned WebView2.

**Checklist (Phases 5–6) results:** Pomodoro notifications "not seen" — but the owner had used
Skip, which ends a phase without a notification (by design); no phase had run to its end yet.
Other items not reported as failing.
- Known: HH:mm time pickers in Settings stay light (WinForms DateTimePicker ignores colours).
- Known: `usage.db` reported "database disk image is malformed" on 2026-12-08 (screen time and
  limits can't read/write while it is). Cause unknown; renaming the file (Backdrop recreates it)
  clears it at the cost of today's history.
- Known: first focusing click on the desktop isn't forwarded (Phase 3b); the prompt takes focus
  ~250 ms after opening.
- Next step: verify a Pomodoro notification by letting a 1-minute focus phase run out (no Skip;
  log "Alarm 'timer-…' fired"), look into the malformed usage.db, then merge Phase 7b after the check and `/next-phase` → Phase 8.

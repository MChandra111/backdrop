# Widgets

One folder per widget. The build copies `src/widgets/<id>/**` to `wwwroot/widgets/<id>/` next to the
exe, where the dashboard page (`src/Backdrop.Host/wwwroot/dashboard.js`) loads it from the same origin.

```
src/widgets/<id>/
  manifest.json   # see below; folder name must equal "id"
  widget.js       # ES module: export function mount(root, ctx) → { unmount() } | undefined
  widget.css      # optional; loaded inside the widget's shadow root after /widget-base.css
```

manifest.json:
```json
{
  "id": "timer", "name": "Pomodoro", "entry": "widget.js", "style": "widget.css",
  "defaultSize": { "w": 3, "h": 2 },          // grid cells (96 CSS px + 12 px gap)
  "defaultEnabled": true,                       // on new monitors
  "placement": "topLeft",                       // optional: auto-place from the top-left corner
                                                //   (default: right of the first third, clear of desktop icons)
  "hidden": false,                              // optional: true keeps it in the build but offers it nowhere
  "settings": [ { "key": "defaultMinutes", "label": "Countdown minutes",
                  "type": "number", "default": 25, "help": "tooltip" } ]   // string | number | boolean
}
```

`ctx` (see `makeContext` in dashboard.js): `instanceId`, `settings` (defaults merged with the user's
values from Settings), `powerSaver` + `onPowerChange(fn)`, `storage.get/set` (per-instance, persisted
in WebView2 localStorage), `setAlarm(epochMs | null, text)` or `setAlarm([{at, text, sound?}, …])` (tray notifications from the host, ≤ 32 per
instance; each call replaces the instance's alarms; optional `sound` "focus-end" | "break-end" plays a
host cue with it — see timer/ for a chain of phase ends),
`onUsage(fn)` + `requestUsage()` (today's per-app foreground time from the host; see screentime/),
`prompt(title, placeholder) → Promise<string | null>` (a one-line text input dialog shown by the
host — the only way to get typed text, see kanban/; null when cancelled or empty, ≤ 200 chars),
`mood` ("sunroom" | "dusk") + `motion` ("still" | "gentle" | "lively") + `onLookChange(fn)` (only for
colours drawn in code, e.g. cubeclock's canvas — CSS tokens switch by themselves), 
`ripple(x, y)` (a one-shot ripple around a page point; skipped at Still / saver), `chime()` (the
"done" sound, played by the host if Settings → Look → Sounds is on; at every motion level), and
`onFolders(fn)` + `requestFolders()` + `openFolder(slot)` (the folder tiles' slots from Settings → Folders:
`[{slot, name, set, available}]`; paths never reach the page — see folder-shared/), and
`onSky(fn)` + `requestSky()` (`{answer, events, eventsRanOut}`: the host's finished stargazing answer (`mode: "evening"`) or the weather
(`mode: "weather"`, `status`, and 12 `hours` of `{at, temp, kind, heavy, windy, light, moon}`), plus
this week's sky events — see sky/; never coordinates).

Rules: plain JS, no build step; no network; keep idle CPU at zero (timers only while something
changes, coarser when `ctx.powerSaver`). Keyboard input is not forwarded to the wallpaper — mouse only.

Look: style with the design tokens from `src/Backdrop.Host/wwwroot/dashboard.css` (`var(--ink-1)`,
`--accent`, `--accent-2`, `--break`, `--warn`, `--danger`, `--rail`, `--card-solid`, `--font-num`,
`--radius`, `--radius-sm`, …) — they inherit into
the shadow root — instead of hard-coded colours or fonts. `widget-base.css` already gives `.root` the
rounded panel, `.title` the heading with its dot, pill `button`/`button.primary`, and `.num` (bold,
tabular digits). Ambient animation: set `animation-play-state: var(--ambient-state)` (paused at
Still and under battery saver) and transform/opacity only.
Text no smaller than 13px.
Animate whole layers, not shapes inside one SVG (that repaints every frame): sky/weather.js gives each
moving part its own element. A paused animation shows its first frame, so make that a good still picture.
The weather hints behind the widgets (`body[data-weather]`) belong to the dashboard, not to a widget.
A folder without a manifest.json (e.g. folder-shared/) is not a widget: use it for code several widgets
import (`import … from "../folder-shared/tile.js"`).
A widget that only matters at certain times can hide itself between them: toggle `.bare` on `.root`
and leave it empty (see wrapup/); in "Edit layout" its outline and name still show.

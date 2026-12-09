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
  "settings": [ { "key": "defaultMinutes", "label": "Countdown minutes",
                  "type": "number", "default": 25, "help": "tooltip" } ]   // string | number | boolean
}
```

`ctx` (see `makeContext` in dashboard.js): `instanceId`, `settings` (defaults merged with the user's
values from Settings), `powerSaver` + `onPowerChange(fn)`, `storage.get/set` (per-instance, persisted
in WebView2 localStorage), `setAlarm(epochMs | null, text)` or `setAlarm([{at, text}, …])` (tray notifications from the host, ≤ 32 per
instance; each call replaces the instance's alarms — see timer/ for a chain of phase ends),
`onUsage(fn)` + `requestUsage()` (today's per-app foreground time from the host; see screentime/),
`prompt(title, placeholder) → Promise<string | null>` (a one-line text input dialog shown by the
host — the only way to get typed text, see kanban/; null when cancelled or empty, ≤ 200 chars).

Rules: plain JS, no build step; no network; keep idle CPU at zero (timers only while something
changes, coarser when `ctx.powerSaver`). Keyboard input is not forwarded to the wallpaper — mouse only.

Look: style with the design tokens from `src/Backdrop.Host/wwwroot/dashboard.css` (`var(--ink-1)`,
`--accent`, `--break`, `--warn`, `--danger`, `--rail`, `--font-num`, `--radius`, …) — they inherit into
the shadow root — instead of hard-coded colours or fonts. `widget-base.css` already gives `.root` the
panel and corner mark, `.title` the label style, `button`/`button.primary`, and `.num` (mono, tabular).
Text no smaller than 13px.
A widget that only matters at certain times can hide itself between them: toggle `.bare` on `.root`
and leave it empty (see wrapup/); in "Edit layout" its outline and name still show.

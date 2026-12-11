# Progress

## Current state
_Overwritten every session. Keep it short._

**Phase 12 (weather as a picture in the Sky widget) done: owner confirmed on the wallpaper, merged with PR #15.**
- `WeatherService.cs` (hourly forecast for home), `Weather.cs` (picture rules, samples), `sky/weather.js` (drawing),
  scene hints in `dashboard.js` / `dashboard.css` (`{type:"scene"}`, `body[data-weather]`). Previews: Settings → Sky.
- Home now goes to Open-Meteo, rounded to ~1 km, hourly outside 18:00–22:00 (owner approved).
- Checked without the app: rules, live forecast with a public stand-in place, blocked network, all conditions in
  both moods, small and large sizes, Still, event strips, stargazing views.
- **CPU target missed while the scene moves.** Headless Edge at 2560x1440, share of a 20-core PC, two rounds with a game
  running: Still ~0–0.1%, plain Gentle scene 1.5–2.0%, with rain hints 2.1–2.5%, hints + Sky card 2.2–2.6%. Mostly the GPU
  process drawing every frame. The real app: ~0.05% paused, roughly 1.6% in short stretches while visible.
- Not checked yet: sleep/resume, a whole day of hourly updates.

**Phase 11 (stargazing evenings) merged with PR #14.**
The 00:15 home limit and the sky events came last and weren't separately confirmed on screen.
- `StargazingService.cs` (timer, forecast, retries, previews, page payload), `Stargazing.cs` (rules, pure),
  `SkyMath.cs` (sun/moon), `RouteLookup.cs` (drive times via a hidden WebView2, see DECISIONS: TLS 1.3),
  `StargazingSettings.cs`, `SettingsForm.Stargazing.cs`, `stargazing-spots.json` (embedded, public spots only).
- Sky events: `SkyEvents.cs` + `sky-events.json` (hardcoded until 2027-12-13, renew every December).
- Widget `sky`: evening 18:00–22:00, otherwise the weather. Off by default.
- Privacy: home, own spots and drive times live in config.json only. Never put them in code, docs, commits or PRs.
- Checked without the app: rules, sun/moon times against USNO, live forecast and routing with a public stand-in
  home, blocked network, widget in both moods, Settings page.
- Not checked yet: hourly updates over a whole evening, sleep/resume.

Still open from before:
- Pomodoro phase-end toast not separately watched.
- Break tone and Pomodoro cues not separately tried inside a real fullscreen game.
- Wrap-up morning view not yet seen on screen. HH:mm pickers in Settings stay light; the first
  focusing click on the desktop isn't forwarded.

**Next step:** bring the moving scene under 1% CPU (see Phase 12 above), if the owner wants it; otherwise the next phase.
Phase Z (website limits) is still parked.

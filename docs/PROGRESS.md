# Progress

## Current state
_Overwritten every session. Keep it short._

**Phase 11 (Sky widget: stargazing evenings) built on `phase-11-stargazing` (PR open). Owner likes the widget;
the 00:15 home limit and the sky events were added after that and still need a look.**
- `StargazingService.cs` (timer, forecast, retries, previews, page payload), `Stargazing.cs` (rules, pure),
  `SkyMath.cs` (sun/moon), `RouteLookup.cs` (drive times via a hidden WebView2, see DECISIONS: TLS 1.3),
  `StargazingSettings.cs`, `SettingsForm.Stargazing.cs`, `stargazing-spots.json` (embedded, public spots only).
- Sky events: `SkyEvents.cs` + `sky-events.json` (hardcoded until 2027-12-13, renew every December).
- Widget `sky`: evening 18:00–23:00, otherwise a "Weather, coming later" placeholder. Off by default.
- Privacy: home, own spots and drive times live in config.json only. Never put them in code, docs, commits or PRs.
- Checked without the app: rules, sun/moon times against USNO, live forecast and routing with a public stand-in
  home, blocked network, widget in both moods, Settings page.
- Not checked yet: hourly updates over a whole evening, sleep/resume.

Still open from before:
- Idle CPU at Still / Gentle (Phase 7c) not recorded. Pomodoro phase-end toast not separately watched.
- Break tone and Pomodoro cues not separately tried inside a real fullscreen game.
- Wrap-up morning view not yet seen on screen. HH:mm pickers in Settings stay light; the first
  focusing click on the desktop isn't forwarded.

**Next step:** owner confirms Phase 11 → merge the PR. Later: design the weather display with the owner.
Phase Z (website limits) is still parked.

# Backdrop

**An interactive desktop wallpaper for Windows that doubles as a personal dashboard and an app usage limiter.**

Backdrop replaces your static wallpaper with a live web page that renders *behind your desktop
icons*: a clock, a Kanban board, a Pomodoro timer, an end-of-day wrap-up card, your screen time, folder shortcuts, the weather as a picture and good nights for stargazing, and it can limit or block apps
you want to spend less time in. You can click it like a normal page, it stays out of Alt-Tab and the taskbar, and it
gets out of the way — pausing itself when a fullscreen app or game covers it.

> **Status:** proof of concept, built in phases (see [Roadmap](#roadmap)). Correctness,
> architecture and low resource use come first; Phase 7c gave it its cozy look.

---

## Screenshots

_Coming soon: Sunroom and Dusk on both monitors, edit-layout mode, Settings and the block screen._

---

## Features

### Working now
- **Live wallpaper behind the icons** — a WebView2 page re-parented into Explorer's desktop
  window hierarchy, so it draws above the wallpaper and below the icons.
- **Multi-monitor** — one wallpaper per selected monitor, correct placement with negative
  virtual-screen coordinates, per-monitor DPI, hot-plug and resolution/scale changes.
- **Survives Explorer restarts** — detects the `TaskbarCreated` broadcast and re-attaches.
- **Settings window** (tray icon or `Ctrl+Alt+B`) — choose monitors, enable widgets per
  monitor, edit widget settings generated from each widget's schema.
- **Tray-only app** — no taskbar button, no Alt-Tab entry, single instance.
- **Clickable wallpaper** — mouse input on the empty desktop is forwarded to the page (only
  while the desktop is focused, never through other windows; right-click stays Explorer's menu),
  with stable hover states — no cursor or hover flicker.
- **Smart pausing** — a fullscreen app pauses only the monitor it covers (rendering stopped,
  page suspended); battery saver throttles widgets.
- **Widget system** — widgets are small ES modules with a JSON manifest, isolated in shadow
  DOM, laid out on a per-monitor grid you can drag and resize in *Edit layout* mode.
- **Widgets:** clock · screen time, plus productivity widgets:
  - **Cube clock** — the time in a 5×7 dot matrix drawn with bold 2×2 blocks of small bevelled cubes, with half-size
    seconds and a short date in a column beside the minutes. The cursor pushes them
    away, a fast sweep shakes and tumbles them (they glow warm while moving), springs pull
    them home, and on each change the cubes fly to their new places. Animation frames run only
    while cubes move, so it idles at zero. Scattered cubes may spill past the widget's edge.
  - **Kanban board** — To do / Doing / Done with a work-in-progress limit on Doing (default 2:
    a third card is refused with a shake and a hint). Drag cards or use the hover ◀ ▶ buttons;
    edit, delete with Undo; Done clears at midnight and keeps a "done today" count. Crossing a card
    off sends sparkles from it, a soft ripple around it and a bright rising chord.
  - **Pomodoro** — focus 25 → break 5, a long break 15 after every 4 rounds (all adjustable),
    each phase starting by itself. No ticking digits: the ring counts down around a tomato that
    hops while a round runs; earned rounds show as tomatoes, plus "N pomodoros today". Every phase change is a
    Windows notification with its own sound (a calm "ding-dong" when focus ends, a light rising call
    when a break ends) — scheduled on the host as a chain, so it still fires under a fullscreen game.
  - **Wrap-up** — at 17:00 on weekdays (adjustable) a card asks for "first thing tomorrow", with
    one Windows notification; the next working morning it shows that note until you tick it off.
    Invisible the rest of the day.
  - **Folder shortcuts** — three tiles at the top left (Photos, Music, Work), each its own icon
    with no card behind it and each movable on its own. A click opens the folder in File Explorer;
    a folder that can't be reached (unplugged drive, network share) shows greyed out. Folders are
    picked in Settings → Folders; the page only ever sends a slot number, never a path.
  - **Sky** — from 6 to 11 PM a clear yes or no for a stargazing trip tonight, with the spot, the drive,
    the round trip with 30 minutes of stars, and when you'd be home; or the reason it's no (cloud, bright
    moon, …). If it only gets good later, it says when to leave. The forecast updates hourly from 6 to 10 PM.
    The nearest good spot wins unless a clearly darker one is only a little farther, and every trip must
    have you home by 12:15 AM. Add your own spots in
    Settings → Sky. The rest of the day it shows the weather as a picture: the next 12 hours as one
    landscape, left = now. Clouds, rain, snow, fog, wind and nightfall stand at the hour they come, the
    hilltops follow the temperature, and the moon has its real phase. One number (the temperature now) and a
    few hour labels are the only text. Updated hourly; without a fresh forecast a sleeping cloud shows instead.
    From a week ahead it also announces meteor showers, supermoons and planets at their brightest, with
    the best hours to look (a built-in list, renewed once a year).
- **Text input for widgets** — keyboard input never reaches the wallpaper, so widgets ask the host
  for a small input dialog (`ctx.prompt`).
- **Usage monitor** — per-app foreground time recorded locally to SQLite (executable names only,
  never window titles); locked, sleeping and idle time isn't counted.
- **App limits** — per app: a daily time limit, blocked hours, or always blocked. Escalates from a
  notification to minimising the app after 30 s to a block screen for the rest of the day — it
  never kills a process, and a hard-coded list of system processes is never touched.
- **Break nudge** — after 90 minutes at the screen without a break (5+ minutes locked, asleep or
  idle) one Windows notification with a soft, pensive tone, then one every 30 minutes. Time in a
  fullscreen game counts: there you hear the tone (repeating every 30 minutes) and the notification
  waits until you leave fullscreen. Settings → Breaks.
- **Sounds** — four short cues synthesised in code (no audio files) and played by the host, so they
  are heard over a fullscreen game. Settings → Look → Sounds: on/off, volume, a Listen button each.
- **Windows notifications** — real toasts under the name "Backdrop" (they stay in Action Center and
  respect Focus assist); Pomodoro, wrap-up and break reminders stay on screen until dismissed. To get
  an app identity without an installer, Backdrop keeps a "Backdrop" shortcut in the Start menu.
  Settings → Breaks has a test button.
- **Pause blocking** from the tray — unlocks only after a 30-second countdown, lasts an hour.
- **Cozy look, two moods** — *Sunroom* (cream sky, soft sun, drifting clouds, teal hills, warm paper
  cards, teal and butter accents) and *Dusk* (deep teal, cream text, lamp-yellow accent, a setting sun
  and fireflies); *Auto* switches by time of day. Rounded Nunito type (bundled, no network), 24px cards,
  pill buttons. All colours, fonts and sizes are CSS design tokens that every widget inherits;
  Settings, the pause dialog, the prompt and the block screen follow the mood (dark title bar at Dusk).
- **Weather hints in the scene** — while the Sky widget shows the weather, the wallpaper's own scene picks
  up a little of it: a few more clouds, faint drops, light snow, mist or gusts, and a dimmer sun.
- **Motion levels** — Still, Gentle (default) or Lively, in Settings → Look. Ambient motion is CSS
  transform/opacity only (drawn by the GPU compositor), and all of it stops under battery saver and
  while a fullscreen app covers the monitor.

### Planned
- **Website limits** — a Chrome/Edge MV3 extension reporting the active domain to the app (later).

---

## How it works

Windows draws the desktop as a stack of Explorer windows: the wallpaper at the bottom, the icon
layer (`SHELLDLL_DefView`) on top. Sending an undocumented-but-stable message (`0x052C`) to
`Progman` makes Explorer split these into separate windows, and Backdrop parents its own window
*between* them. Because the icon layer then covers Backdrop, mouse input is picked up with a
low-level mouse hook (installed only while the desktop is focused) and handed to the browser view
under the cursor. The browser view runs in WebView2's *visual hosting* mode: it renders into a
DirectComposition visual on Backdrop's window and receives input only through `SendMouseInput`,
so hover state and the cursor never fight with Explorer's icon layer.

```mermaid
flowchart LR
    subgraph Explorer["Windows Explorer (desktop)"]
        Icons["Icon layer<br/>SHELLDLL_DefView"]
        Worker["WorkerW<br/>(wallpaper layer)"]
    end

    subgraph Host["Backdrop.Host (.NET 8 WinForms, tray app)"]
        Ctx["BackdropContext<br/>lifetime · tray · reconcile"]
        Watch["Watchers<br/>display · Explorer restart ·<br/>foreground/fullscreen · power · lock"]
        Usage["UsageTracker → SQLite<br/>RulesEngine · Enforcer<br/>(notify → minimize → overlay)<br/>BreakNudge"]
        Folders["FolderShortcuts<br/>reachability check ·<br/>explorer.exe"]
        Notify["Notifier<br/>Windows toasts<br/>(tray balloon fallback)"]
        Sounds["Sounds<br/>synthesised cues<br/>(SoundPlayer)"]
        Input["DesktopInput<br/>low-level mouse hook"]
        Cfg["Config + widget catalog<br/>config.json · manifests"]
        Sky["StargazingService<br/>forecast · sun/moon · rules ·<br/>drive times (once)"]
        Weather["WeatherService<br/>hourly forecast · picture per hour"]
        Settings["Settings window"]
        Look["Look<br/>mood (Auto by time) · motion"]
        WW["WallpaperWindow<br/>(one per monitor)<br/>DirectComposition visual"]
    end

    Net["Open-Meteo (spots; home ~1 km)<br/>OSRM routing (once)"]

    subgraph Page["WebView2 page (per monitor)"]
        Dash["dashboard.js<br/>scene · grid · edit layout"]
        Widgets["Widgets (ES modules,<br/>shadow DOM)<br/>clock · cube clock · kanban ·<br/>pomodoro · wrap-up · screen time ·<br/>sky · folder tiles"]
    end

    Watch -- events --> Ctx
    Ctx -- "foreground app" --> Usage
    Usage -- "usage totals" --> Ctx
    Cfg <--> Ctx
    Settings --> Ctx
    Look -- "mood changes" --> Ctx
    Ctx -- "alarms · nudges · limit warnings" --> Notify
    Ctx -- "done · Pomodoro ends · break nudge" --> Sounds
    Ctx --> WW
    Ctx -- "folder-open (slot)" --> Folders
    Sky -- "tonight's answer" --> Ctx
    Weather -- "weather picture" --> Sky
    Net --> Sky
    Net --> Weather
    WW -- "SetParent" --> Worker
    Icons -. "clicks land here" .-> Input
    Input -- "SendMouseInput" --> WW
    WW -- "layout · look · power · monitor · usage · prompt-result · folders · sky · scene" --> Dash
    Dash -- "layout-save · alarm · sound · usage-request · prompt ·<br/>folders-request · folder-open · sky-request" --> WW
    Dash --> Widgets
```

**Design principles**
- **Event-driven, no polling** — window messages, WinEvent hooks and one-shot timers only;
  target idle CPU < 1%.
- **One shared browser environment** — every monitor adds only a renderer process.
- **Local-only** — content is served from disk via a virtual host (`https://backdrop.invalid/`);
  no telemetry, no network calls unless a feature needs them. Only the Sky widget uses the network, and only
  once you enable it and set a home. Home is rounded to about 1 km before it is saved, and that point goes to
  Open-Meteo once an hour for the weather (not from 6 to 11 PM) and once to the OpenStreetMap routing server for
  drive times. In the evening Open-Meteo gets the coordinates of the spots. It keeps request logs, including
  the IP address, for 90 days. Home and your own spots are stored only in the local config file.
- **No admin rights** required.

Architectural decisions and their reasons are logged in [`docs/DECISIONS.md`](docs/DECISIONS.md).

---

## Getting started

**Requirements:** Windows 10 22H2 (primary target; Windows 11 24H2+ has a separate, untested
code path), [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0), and the WebView2
Evergreen runtime (preinstalled on most systems; Backdrop offers to install it if missing).

```powershell
git clone https://github.com/MChandra111/backdrop.git
cd backdrop
dotnet run --project src/Backdrop.Host
```

Backdrop appears in the system tray. Right-click it for **Settings**, **Pause blocking** and
**Quit** (quitting restores your normal wallpaper). Config (including app rules) lives in
`%APPDATA%\Backdrop\config.json`; usage history in `%LOCALAPPDATA%\Backdrop\usage.db`; the log in
`%LOCALAPPDATA%\Backdrop\backdrop.log`.

### Writing a widget
Each widget is a folder in [`src/widgets/`](src/widgets/) with a `manifest.json` (id, name,
default size, settings schema) and an ES module exporting `mount(root, ctx)`. See the
[widget guide](src/widgets/README.md).

---

## Project structure

```
src/Backdrop.Host/        WinForms host: tray, wallpaper windows, watchers, settings
  DesktopAttacher.cs      finds where to parent the wallpaper (structural detection)
  WallpaperWindow.cs      one WebView2 per monitor, DPI, pause, page messaging
  CompositionHost.cs      DirectComposition device/target/visual for WebView2 visual hosting
  WebViewHelperWindows.cs keeps WebView2's invisible helper window click-through
  DesktopInput.cs         low-level mouse hook → SendMouseInput
  ForegroundWatcher.cs    foreground window, desktop focus + fullscreen detection (WinEvent hooks)
  ProcessIdentity.cs      window → exe (UWP-aware), protected system-process list
  UsageTracker.cs         foreground segments (lock/sleep/idle aware) → UsageStore (SQLite)
  RulesEngine.cs          pure rule evaluation: limit / blocked hours / always
  Enforcer.cs             escalation: notify → minimize → BlockOverlay; pause
  BreakNudge.cs           "take a break" nudge; held while a fullscreen app is in front
  Notifier.cs             Windows toasts (Start-menu shortcut identity), tray balloon fallback
  SettingsForm*.cs        Wallpaper, Folders, Usage limits, Breaks, Sky and Look sections (side nav)
  FolderShortcuts.cs      folder tiles: reachability check (with timeout), open in File Explorer
  StargazingService.cs    Sky widget: hourly forecast, retries, previews; rules in Stargazing.cs
  WeatherService.cs       Sky widget by day: hourly forecast for home; rules and samples in Weather.cs
  SkyEvents.cs            meteor showers and other sky events (sky-events.json, one year at a time)
  SkyMath.cs              sun and moon positions, computed locally
  RouteLookup.cs          one-off drive times through a hidden WebView2 (the server needs TLS 1.3)
  Theme.cs                WinForms palette mirroring the CSS tokens, dark title bar
  PromptForm.cs           one-line text input on behalf of a widget (ctx.prompt)
  Widgets.cs              manifest loader, layout model
  wwwroot/                dashboard page (grid, edit mode); design tokens in dashboard.css,
                          shared widget chrome in widget-base.css, bundled fonts in fonts/
src/widgets/              clock, cubeclock, kanban, timer (Pomodoro), wrapup, screentime, sky,
                          folder-1…5 (folder tiles; 4–5 hidden) sharing folder-shared/
docs/                     roadmap, decisions log, progress notes
```

## Roadmap

| Phase | Scope | Status |
|---|---|---|
| 0 | Scaffold, docs, build | ✅ Done |
| 1 | Wallpaper core: WebView2 behind the icons, tray, Explorer-restart recovery | ✅ Done |
| 2 | Multi-monitor, DPI, hot-plug, Settings window | ✅ Done |
| 3 | Interactivity: mouse forwarding, page↔host messaging, fullscreen/battery pause | ✅ Done |
| 4 | Widget system: manifests, grid layout, clock/timer/tracker | ✅ Done |
| 3b | Composition hosting: flicker-free cursor/hover on the wallpaper | ✅ Done |
| 5 | Usage monitor + per-app limits and enforcement | ✅ Done |
| 6 | ADHD-friendly productivity widgets: focus list, visual timer, day bar, 7-day habit dots | ✅ Done |
| 6b | Widget revisions: Kanban board (WIP limit), Pomodoro with host alarm chain; Focus + tracker removed | ✅ Done |
| 7 | Visual design pass: "Instrument" look (superseded by 7c), design tokens, themed Settings/dialogs/block screen | ✅ Done |
| 7b | Cube clock: dot-matrix digits of cubes that react to the mouse (spring physics) | ✅ Done |
| — | Day bar widget removed (owner works from an office; it didn't help) | ✅ Done |
| — | Break nudge: reminder after long stretches, held during fullscreen games | ✅ Done |
| — | Wrap-up card: "first thing tomorrow" at the end of the workday, shown again next morning | ✅ Done |
| 7c | Cozy look: Sunroom/Dusk moods (+ Auto), motion levels, animated scene, Nunito, every widget and window restyled | ✅ Done |
| 8 | Windows toasts for every notification (calendar widget dropped for now) | ✅ Done |
| 9 | Folder shortcuts: Photos / Music / Work tiles at the top left that open in File Explorer | ✅ Done |
| 10 | Lighter Kanban ripple; synthesised sounds for Kanban done, Pomodoro phase ends and break reminders | ✅ Done |
| 11 | Sky widget: good stargazing nights with spot, drive and home time; meteor showers and other sky events | ✅ Done |
| 12 | Weather as a picture: the next 12 hours as a landscape in the Sky widget, soft hints in the wallpaper scene | 🚧 In review |
| Z | Website limits via browser extension | Later |

Details: [`docs/ROADMAP.md`](docs/ROADMAP.md).

---

## Tech stack

| Area | Technology |
|---|---|
| Language / runtime | C# 12, .NET 8 (`net8.0-windows10.0.19041.0`) |
| Desktop host | Windows Forms (tray, settings, window hosting) |
| Win32 interop | [CsWin32](https://github.com/microsoft/CsWin32) source-generated P/Invoke — `SetParent`, WinEvent and low-level mouse hooks, `EnumDisplayMonitors`, power and session notifications, `QueryFullProcessImageName`, `GetLastInputInfo`, `ShellLink` + `IPropertyStore` (toast identity) |
| Notifications | WinRT `Windows.UI.Notifications` toasts from an unpackaged exe |
| Rendering | Microsoft Edge [WebView2](https://learn.microsoft.com/microsoft-edge/webview2/) in visual hosting mode (`CoreWebView2CompositionController` + DirectComposition, per-monitor DPI) |
| Widgets | HTML, CSS, vanilla JavaScript ES modules, Shadow DOM, CSS container queries |
| Host ↔ page | WebView2 web messaging (`PostWebMessageAsJson` / `chrome.webview.postMessage`) |
| Storage | JSON config (`System.Text.Json`), WebView2 `localStorage` for widget state, SQLite (`Microsoft.Data.Sqlite`) for usage history |
| Platform | Windows 10 22H2 primary; Windows 11 24H2+ code path implemented, untested |

## Data credits

- [Weather data by Open-Meteo.com](https://open-meteo.com/), [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)
- Drive times: [OSRM](https://project-osrm.org/) server run by [FOSSGIS](https://routing.openstreetmap.de/about.html),
  © [OpenStreetMap contributors](https://www.openstreetmap.org/copyright) ([fix the map](https://www.openstreetmap.org/fixthemap))
- Meteor shower dates and rates: [International Meteor Organization](https://www.imo.net/) calendars; planets: [JPL Horizons](https://ssd.jpl.nasa.gov/horizons/)
- Darkness of the built-in spots: [Light Pollution Atlas 2022](https://djlorenz.github.io/astronomy/lp2022/) by David Lorenz

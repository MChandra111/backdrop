# Backdrop

Interactive desktop-wallpaper life dashboard + app/website usage limiter for Windows.
Proof of concept: correctness, architecture and low resource use first; visual polish later.
Owner is fluent in Python/AWS, newer to C#/Win32 → explain non-obvious Win32 choices in code comments.

## Stack (decided — don't relitigate unless truly blocked)
- C# / .NET 8 (`net8.0-windows`), WinForms host + one WebView2 per selected monitor.
- Win32 interop via **CsWin32**: add API names to `src/Backdrop.Host/NativeMethods.txt`,
  call them as `Windows.Win32.PInvoke.Xxx`. Hand-written P/Invoke only if CsWin32 can't.
- Widgets: HTML/CSS + vanilla TS (or Preact), no heavy framework. Host↔widget via
  `CoreWebView2.PostWebMessageAsJson` / `window.chrome.webview`.
- Config: JSON at `%APPDATA%\Backdrop\config.json`. Usage history: SQLite.
- Later: MV3 extension (Chrome/Edge) → localhost WebSocket with shared secret.

## Repo layout
```
Backdrop.sln, global.json (SDK 8.0.x), Directory.Build.props (shared C# settings)
src/Backdrop.Host/    WinForms exe: tray, wallpaper windows, settings, monitor (later)
  app.manifest        PerMonitorV2 DPI, asInvoker, Win10 compat GUID
  NativeMethods.txt   CsWin32 API list
src/widgets/          one folder per widget (Phase 4)
docs/ROADMAP.md       phases as checklists
docs/PROGRESS.md      handoff note (overwrite "Current state" each session)
docs/DECISIONS.md     one-line architectural decisions
.claude/commands/next-phase.md   /next-phase: start the next phase in plan mode
```

## Build / run (PowerShell, from repo root)
```
dotnet build
dotnet run --project src/Backdrop.Host
```
Requires .NET 8 SDK (`dotnet --list-sdks`). No admin rights needed.
If a build fails: read only the error lines (`dotnet build 2>&1 | Select-String "error"`).

## How we work (follow strictly)
- ONE PHASE PER SESSION. Stop at the end of a phase; the owner runs /clear.
- Session start: read CLAUDE.md + docs/PROGRESS.md ONLY, then files the phase needs.
  Don't explore the whole repo.
- Plan mode at the start of each phase; wait for OK before building.
- "Phase Z" (website limits) is PARKED: never start it unprompted; remind the owner it's
  waiting now and then (e.g. at the end of a phase). The owner will add phases before it.
- Subagents for isolated research / broad searches; they return conclusions, not dumps.
- Claude can't see the screen: at each milestone, say exactly what to look for and
  wait for visual confirmation before marking it done.
- End of phase: overwrite PROGRESS.md "Current state", tick ROADMAP.md, append
  DECISIONS.md, keep this file < ~150 lines, then `git commit` with a clear message.

## GitHub (public: github.com/MChandra111/backdrop — portfolio, keep history clean)
- Every phase on its own branch `phase-N-<slug>`; commit in small, well-described steps and
  push as you go. Open a PR (summary, what changed, how verified) when the phase is built.
- Merge the PR (merge commit, not squash) once the owner has confirmed the milestones;
  then pull main and delete the branch. Small doc/fix-ups between phases: commit to main + push.
- Keep README.md current: feature status, roadmap table and the mermaid architecture diagram
  change whenever a phase lands.
- Never commit personal data, local paths, secrets, or anything under bin/ obj/.

## Code conventions
- File-scoped namespaces, nullable enabled, `_camelCase` private fields.
- Every non-obvious Win32 call gets a 1–2 line comment saying *why*.
- No polling loops: use window messages, WinEvent hooks, timers only when unavoidable.
- Targets: idle CPU < 1%, reasonable memory, no admin, no telemetry, no network calls
  except those a feature explicitly needs (WebView2 bootstrapper; Open-Meteo + OSRM for the Sky widget).
- All top-level windows: WS_EX_TOOLWINDOW, never WS_EX_APPWINDOW (keep out of alt-tab/taskbar)
  — except the Settings window, which is a normal window while open.

## Build gotchas
- TFM is `net8.0-windows10.0.19041.0` (bare `net8.0-windows` = platform 7.0 → NETSDK1135).
- A ".NET Host" (~500 MB) left after building is the Roslyn compiler server (VBCSCompiler),
  not Backdrop. Run `dotnet build-server shutdown` before measuring memory.
- CsWin32: enums no listed API uses (e.g. WINDOW_STYLE) must be listed in NativeMethods.txt,
  else you hit WinForms' internal copies (CS0122).
- WebView2 package always references its WPF dll → MSB3277; csproj target `DropWebView2Wpf` removes it.
- Runtime log: `%LOCALAPPDATA%\Backdrop\backdrop.log` — read it first when debugging.
- Claude desktop app is MSIX-packaged: AppData of processes Claude launches is redirected to
  `%LOCALAPPDATA%\Packages\Claude_*\LocalCache\`. Runs from the owner's terminal may write a
  different copy → for log-based checks, Claude launches the exe itself (owner quits via tray).
- Toasts need Start Menu\Programs\Backdrop.lnk with the AppUserModelID (Notifier.cs); a registry-only
  AUMID fails on Win10. A Claude-launched run writes the .lnk into the redirected AppData → test toasts
  from the owner's terminal.
- Windows 10's TLS (HttpClient) can't do TLS 1.3: for a 1.3-only server use a hidden WebView2 (RouteLookup.cs).
- Stargazing: home, own spots and drive times are personal → config.json only, never repo, log or page.
- Running instance locks the exe: ask the owner to Quit from tray (killing skips wallpaper
  refresh); compile-check meanwhile with `dotnet build src/Backdrop.Host -o <scratch dir>`.

## Win32 gotchas / constraints
- Wallpaper attach: send 0x052C to Progman, find WorkerW, parent to it.
  PRIMARY TARGET Windows 10 22H2 (classic: WorkerW is a sibling top-level window after the
  one hosting SHELLDLL_DefView). Windows 11 24H2+ has a different hierarchy → separate code
  path (child of Progman below DefView + WS_EX_LAYERED alpha 255; untested). Detection is
  structural in `DesktopAttacher.FindTarget`.
- WinForms puts a WS_CHILD Form under its hidden parking window (ignores CreateParams.Parent):
  always SetParent explicitly after the handle exists.
- Lively Wallpaper is GPL: study its approach for reference only, never copy code.
- Re-attach on Explorer restart via the registered "TaskbarCreated" message. Don't do work inside
  that broadcast (Post it); disposing the orphaned WebView2 throws — catch, discard, rebuild.
- Multi-monitor: virtual-screen coordinates can be negative; handle WM_DISPLAYCHANGE/WM_DPICHANGED.
  Explorer resizes WorkerW *after* WM_DISPLAYCHANGE → ParentWatcher (WinEvent) re-places windows.
  Scale changes make Explorer re-broadcast TaskbarCreated (full rebuild — expected).
- Per-monitor DPI: wallpaper windows inherit WorkerW's DPI, so WallpaperWindow sets the WebView2
  controller's RasterizationScale itself; never use the WinForms WebView2 control there.
- Removing a wallpaper window leaves WorkerW black → DesktopAttacher.RefreshWallpaper().
- WebView2: check Evergreen runtime at startup; if missing, offer the bootstrapper, don't crash.
- Mouse forwarding (low-level hook) only when the desktop is foreground.
- Pause rendering on fullscreen foreground app/game and on battery saver.
- Enforcement must NEVER touch system/critical processes (explorer, csrss, dwm, winlogon,
  lsass, services, smss, svchost, …) — hardcoded allowlist. "Pause all blocking" in tray
  requires a deliberate ~30s countdown.

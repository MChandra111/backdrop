# Progress

## Current state
_Overwritten every session. Keep it short._

**Phase 6 (ADHD productivity widgets) is BUILT but NOT visually verified** (built overnight
2026-12-07 while the owner slept; PR stacked on Phase 5).

- Host: `ctx.prompt(title, placeholder)` → `PromptForm` (topmost input dialog, takes the foreground
  via AttachThreadInput; one at a time; 200 chars). Untested on the real desktop: check that it
  opens focused after a click on the wallpaper (fallback: it is topmost, one click focuses it).
- Widgets: new `focus` (Now/Next/Later, defaultEnabled) and `daybar` (off by default); `timer`
  upgraded (ring, presets, Keep going / Break 5 / Stop; old state migrated); `tracker` 7-day dots.
- `defaultEnabled` only applies to monitors seen for the first time → on the owner's existing
  monitors Focus and Day bar must be ticked in Settings.
- Verified so far: `dotnet build` (0 warnings), `node --check` on every widget, and all widget
  actions exercised in a browser against a stubbed host (prompt, Done/Not now/Undo/swap/▲▼,
  presets, zero-state choices, break, keep going, day bar text/alarm/toggle, tracker dots).
  NOT run inside the real Backdrop wallpaper yet.
- Next step: Phase 7 (visual design pass with the owner). First thing: run Backdrop, enable all
  widgets, and visually check each one (and the prompt dialog) before restyling.

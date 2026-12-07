# Widgets

Each widget is a self-contained folder here, loaded by the host in Phase 4. Planned shape:

```
src/widgets/<widget-id>/
  manifest.json   # id, name, entry (html), default size, settings schema
  index.html
  widget.ts       # vanilla TS (or Preact), compiled to dist/
  style.css
```

Widgets talk to the host only via `chrome.webview.postMessage` / `message` events.
Nothing here yet — Phase 1 uses a single static test page.

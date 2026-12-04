# CLIKSTP local web API

The app serves a small HTTP API while it runs, plus a status page built on it. An in-sim panel (#17) will use it too. You can also poke at it with `curl` or a browser.

```
http://127.0.0.1:8780/          the status page
http://127.0.0.1:8780/explore   the Explorer
http://127.0.0.1:8780/panel     the compact view the MSFS toolbar panel shows
http://127.0.0.1:8780/api       the API
```

## The status page

Open http://127.0.0.1:8780/ in a browser while the app runs.

- **The pad's screen,** live: the same 21-column text the OLED shows.
- **Buttons for the three encoders,** which work like the real ones. They're handy without the pad, or to try a tool.
- **Connection lights for the app, the sim, the pad and the WASM bridge.** A light is green when connected. The bridge light is red when the sim is up but the bridge isn't answering. A line under the screen says what to do about whatever is missing.
- **The loaded aircraft, its GPS units,** and which one the 16 keys drive.
- **Tools:**
  - Show or hide each one, and move it up or down.
  - Click a name to select it.
  - Tools the aircraft doesn't have are dimmed.

  Changes are written to your `tools.json` (its `hide` and `order` lists only; your comments and your own tools are left alone) and apply at once. If the file changed elsewhere since the page read it, nothing is overwritten: the list reloads and says so.

  Moving a tool pins the whole order in `tools.json`. Until you do, tools added in app updates arrive in their shipped place; afterwards, at the end. **Use the shipped order** clears the pin.
- **The log,** live. Whether it's open is remembered per browser.

## In the sim: the toolbar panel

`msfs-panel/` is a Community package that adds a CLIKSTP button to the MSFS 2024 toolbar; its README has the build
steps and an in-sim checklist. The panel shows **http://127.0.0.1:8780/panel**, a compact, always-dark version of
the status page:
- the pad's screen
- the Pad and Bridge lights (no Sim light: you're in the sim)
- the tools the aircraft offers, to tap and select
- inside the panel, a × that closes it (the page posts `{ "clikstp": "close" }` to the panel's shell, which accepts
  it only from the app's address)

Open that address in a browser to see exactly what the panel shows.

Because the panel frames a page served by the app, the page and the API share an origin: no CORS rules apply to it.
The panel's shell checks the app is up by loading `/ui/ping.png`, an image, which needs no CORS either. The pages are
built for an older embedded browser:
- `compat.js` supplies `fetch` and friends when they're missing
- if live events don't arrive within 6 seconds, the page asks for the status once a second instead (`?poll=1` forces
  that, for testing)

Framing is allowed only for the app's own pages and MSFS panels (`frame-ancestors 'self' coui:`).

## The Explorer

http://127.0.0.1:8780/explore, or **Explorer** in the header. It replaces the old InputEventProbe and SimVarWatch tools.

- **Input events and L-vars** of the loaded aircraft, on two tabs, with live values. L-vars need the bridge.
  - Filter by any words in the name: "gns430 knob".
  - **Changed in the last 10 seconds** lists only what moved, most recent first. Work a control in the cockpit and see what it touched. Values that just changed show in amber.
  - Click a row to:
    - set its value
    - toggle a switch
    - step it (by 0.05 for a level between 0 and 1, by 1 otherwise)
    - copy the action string (`input:NAME=value` or `lvar:NAME=value`) for a tool
- **Fire an action:** anything a tool can do, sent once (`hvar:GTN750_HomePush`, `bvar:...`, `calc:...`). The last few are kept as chips to fire again.
- **Watch values:** sim values read once a second through the bridge. These can be `A:INDICATED ALTITUDE, feet` (an A: variable needs its unit), `L:NAME`, `E:SIMULATION TIME, seconds`, or calculator code in parentheses.

**In X-Plane** the tabs are **Commands** (with X-Plane's descriptions; click to Run, or Hold while the button is held)
and **Datarefs** (types and live values for the rows matching the filter; set, toggle or step, one element of an
array at a time). Fire takes `cmd:` / `dref:` actions, and Watch takes dataref names. Learn mode lists the commands
that ran and the cockpit and add-on datarefs that moved. See [xplane.md](xplane.md).

The watch list and the fire history are remembered per browser. The page only asks the app for values while it's open and visible.

### Editing a tool, and learn mode

**Edit** on a tool's row, or **New tool** under the list, opens the editor:

- **Fields:** name, screen text, spoken name, readout, unit and the input events it needs.
- **Encoder actions:** what each encoder does on turn right, turn left, press and release. Add a second page for tools like the transponder, where a press flips between pages with `page:next`.
- **Checking:** each action is checked as you type, so a typo shows straight away, along with whether the action needs the WASM bridge. **Try** sends it to the sim once.
- **Learn:**
  1. Keep your hands off for two seconds, so anything that moves on its own (clocks, animations) gets ignored.
  2. Work the control in the cockpit.
  3. Every input event or L-var that changed shows up with how it moved (`0.4 → 0.45 → 0.5`) and ready-made actions:
     - a switch: on and off on the knob, and toggle on press (L-vars) or press and release (input events)
     - a knob or dimmer: steps of the size it moved, within 0..1, 0..100 or the range seen
     - always: press to set the last value

  Picking one fills that slot, plus the opposite direction (or the release) if it's empty. **Not this one** drops a variable that isn't what you touched.

  Learn mode can't see sim events (K:), H-events or B: bindings, because the sim doesn't report them. Recon notes and the aircraft's behaviors are still the way to find those. It also shares the bridge's change tracking with Recon's watch mode, so don't run both at once.

Saving writes just that tool into your `tools.json`, laid out like the shipped file, and leaves the rest alone, comments included. It applies on the pad at once.

- **A shipped tool:** your version replaces it. **Go back to the shipped version** removes yours.
- **One of your own tools:** **Delete this tool** removes it, along with its place in `hide` and `order`.

The page is plain HTML, CSS and JavaScript with no build step (`src/Clikstp.Web/wwwroot`, embedded in the app). It uses no external fonts or scripts, so the same files can run inside an MSFS panel.

In a panel the page isn't served by the app, so it calls `http://127.0.0.1:8780` by default. Set `window.CLIKSTP_API` to point it elsewhere. Without `EventSource` it falls back to polling the status once a second.

It is on by default. Turn it off or move it in `settings.json`; a saved change applies within a second, with no restart:

```jsonc
"web": {
  "enabled": true,
  "port": 8780,
  "allowedOrigins": []   // extra web pages allowed to call it, e.g. "http://localhost:5173"
}
```

If the port is taken, the log says so and the rest of the app runs as usual. Pick another port.

## Who can reach it

- **This computer only**, unless "Phones on this network" is on (below). It listens on 127.0.0.1 and ::1.
- **Requests must be addressed to `localhost`, `127.0.0.1` or `[::1]`.** This stops DNS rebinding, where a web page points its own domain name at 127.0.0.1.
- **Web pages must be on the allowed list.** A browser marks each request from a web page with its `Origin`. Only these get an answer:
  - MSFS panels (`coui://…`)
  - pages served by the API itself (same port)
  - anything in `web.allowedOrigins`

  Any other site open in your browser can't read your status or change your config. Allowed pages get CORS headers, and browser preflights are answered. `ETag` is exposed to them.
- **Tools without an `Origin` (curl, scripts) only need the localhost address.**

### Phones on this network

With **Phones on this network** ticked on the status page (`web.lan` in settings.json), the server also listens on the
network, and a phone or tablet on the same Wi-Fi can open the page at `http://<this computer's address>:8780/` (the
page lists it). Windows asks once whether to let CLIKSTP through its firewall: allow it on private networks only.

A request from another device (its connection isn't from this computer's loopback address) may use the pad, but not
change the setup:

- `GET` / `HEAD` of the page and its files, `/api`, `/api/status`, `/api/events`, `/api/ws`, `/api/tools/layout`, and
  `HEAD /api/config/tools`.
- `POST /api/tools/{id}/select` and `POST /api/input`: pick a tool, turn and press the encoders.
- `PUT /api/tools/layout` to **reorder** the tools. Its `hide` list must match the tools hidden now (403 otherwise):
  which tools show is set on this computer.
- Everything else is a 403: no other changes to tools or settings, no config, log, editor, learn mode or Explorer, no
  Stop.
- It must be addressed to an IP address or this computer's name (`name` or `name.local`), which turns away DNS
  rebinding, and from a web page only the page this server gave that device (same origin).
- Switched off, every request from the network is refused at once.

There's no login: anyone on the network can use the pad while it's on.

## Endpoints

All replies are JSON (camelCase) except the config file texts, which come back exactly as stored, comments included. Errors are `{ "error": "..." }` with a 4xx status.

### Status

| | |
|---|---|
| `GET /api` | The list of endpoints. |
| `GET /api/status` | Everything the status page shows (below). |
| `GET /api/log` | The last 300 log lines: `[{ "time", "level": "info\|warning\|error", "text" }]`. |

```jsonc
{
  "app":   { "name": "CLIKSTP", "version": "1.0.0", "configDir": "C:\\Users\\…\\CLIKSTP", "started": "…", "running": true,
             "msfs": true, "sims": [ "msfs", "xplane" ],    // the sims it looks for ("Sims you fly")
             "simConnectMissing": false },                  // MSFS is on, but SimConnect wasn't found
  "sim":   { "name": "MSFS 2024", "connected": true, "aircraft": "…\\Asobo_C172sp_AS1000", "bridge": "clikstp-bridge 6" },
  "pad":   { "connected": true, "layer": "normal" },   // "fd" while the pad is in its flight director layer (key 5)
  "tool":  { "id": "com1", "label": "COM 1", "screen": "COM 1", "readout": "121.500 / 118.000", "unit": null },
  "tools": [ { "id": "com1", "label": "COM 1", "unit": null, "available": true, "layer": null }, … ],   // every tool, offered or not; layer "fd" for the FD layer's
  "units": [ { "id": "gns430", "label": "GNS 430", "variant": "wt", "active": true, "keys": true } ],
  "fdKeys": [ { "key": 2, "label": "AP" }, … ]   // the FD layer's keys that do something in this sim and aircraft
}
```

`app.running` is false after Stop (below): the app and this API are up, but the pad and the sim are let go. `app.msfs` is false in a build without MSFS. `app.sims` lists the sims the app looks for: the ones ticked in "Sims you fly" (settings.json's `msfs.enabled` and `xplane.enabled`), less MSFS in a build without it. The page shows only these sims' tools. `app.simConnectMissing` is true while MSFS is on but SimConnect wasn't found: neither next to the app (where releases ship it) nor in an MSFS 2024 SDK (`msfs.simConnect` in settings.json, the `MSFS2024_SDK` variable, or `C:\MSFS 2024 SDK`). The page then says how to fix it; MSFS connects within 15 seconds of it turning up. `tool` is null when nothing is offered. `bridge` is null when the WASM bridge isn't answering. In `units`, `keys: true` marks the unit the pad's 16 keys drive right now.

The shape is sim-neutral, so X-Plane will fill in the same fields.

### Live changes

| | |
|---|---|
| `GET /api/events` | Server-Sent Events (`new EventSource(".../api/events")`). |
| `GET /api/ws` | The same messages over a WebSocket, as `{ "type": …, "data": … }`. |

The first message is always a full `status`. After that:

| type | data | when |
|---|---|---|
| `status` | the full status, as above | Something structural changed: sim, aircraft, bridge, pad, units, offered tools, config. Bursts are coalesced (an aircraft load is one message). |
| `tool` | `{ id, label, screen, readout, unit }` | A tool was selected. |
| `readout` | `{ tool, text }` | The selected tool's value changed (every encoder detent). |
| `log` | `{ time, level, text }` | A log line. |
| `learn` | the learn status, as `GET /api/learn` | Learn mode started, settled, stopped, or saw a change (coalesced like `status`). |

The SSE stream sends a comment every 15 s so proxies and panels don't time it out. The WebSocket uses ping frames instead. A client that stops reading loses its oldest messages; it never slows the others.

### Config files

`{file}` is `settings`, `tools` or `avionics`: your files in the config folder.

| | |
|---|---|
| `GET /api/config/{file}` | Your file's text, with an `ETag`. A 404 means you haven't made one (the shipped one applies); its ETag is `"none"`. `HEAD` gives just the ETag. |
| `GET /api/config/{file}/shipped` | What the app ships: the settings template, or the tools / avionics library your file adds to. |
| `PUT /api/config/{file}` | Save new text. It is checked first, exactly as a hand edit is. If valid, it's written in one step and applied live. |
| `POST /api/config/{file}/validate` | Check text without saving: `{ "valid", "error", "warnings" }`. |
| `POST /api/reload` | Re-read all three files now: `{ "changed": true\|false }`. |
| `GET /api/tools/layout` | Every tool, hidden ones included, in the order the big encoder visits them: `{ "etag", "order", "tools": [{ "id", "label", "unit", "hidden", "source", "layer" }] }` (`layer` is `"fd"` for the FD layer's tools, else null). `source` is `shipped`, `changed` (your tools.json replaces it) or `yours`. `order` is the list your tools.json pins (`[]` means the shipped order). |
| `PUT /api/tools/layout` | `{ "hide": [ids], "order": [ids] }`. Rewrites just those two lists in tools.json, keeping comments and everything else, and applies them. Same `If-Match` and replies as `PUT /api/config/tools`. |
| `GET /api/settings/audio` | The page's Sound checkboxes: `{ "tones", "speakTool", "speakActive", "speakStandby", "muted", "etag" }`. From settings.json's `audio` section (`tones`, `speech`, `speakActive`, `speakStandby`; the older `speakReadouts` stands in for the last two when they're missing). `"enabled": false` reads as all four off. |
| `GET /api/settings/sims` | The page's "Sims you fly" checkboxes: `{ "msfs", "xplane", "etag" }`, from settings.json's `msfs.enabled` and `xplane.enabled` (missing = true). |
| `GET /api/settings/lan` | "Phones on this network": `{ "enabled", "addresses", "etag" }`, the addresses a phone would open. |
| `PUT /api/settings/lan` | `{ "enabled" }` into `web.lan`, comments kept; the server restarts on the network or off it. This computer only. |
| `PUT /api/settings/sims` | `{ "msfs", "xplane" }`, both, each true or false, and not both false (400). Rewrites just those values in settings.json, keeping comments and everything else, and applies them: a sim that's off isn't looked for (one that's connected stays until it closes). Same `If-Match` as `PUT /api/config/settings`; replies `{ "saved": true, "sims": { ...as GET } }`. |
| `PUT /api/settings/audio` | `{ "tones", "speakTool", "speakActive", "speakStandby" }`, all four, each true or false; all false is Mute. Rewrites just those values in settings.json, keeping comments and everything else, and applies them. Turning any of them on also sets `"enabled": true`. Same `If-Match` as `PUT /api/config/settings`; replies `{ "saved": true, "audio": { ...as GET } }`. |
| `GET /api/editor` | What the editor offers: `readouts`, `units` (with the `{placeholders}` each fills and its spellings) and the action `syntax`. |
| `GET /api/tools/{id}` | One tool's definition: `{ "etag", "source", "tool", "shipped" }`. `tool` is yours if your tools.json has it, else the shipped one. `shipped` is the shipped version when yours replaces it. |
| `PUT /api/tools/{id}` | `{ "tool": {...}, "create": false }`. Writes that tool into tools.json (comments and other tools kept) and applies it. `create: true` refuses an id that's taken. Same `If-Match` and replies as the config PUT. |
| `DELETE /api/tools/{id}` | Removes your version: a shipped tool goes back to shipped, one of yours is deleted (and dropped from `hide`/`order`). |
| `POST /api/actions/check` | `{ "action", "unit"? }` → `{ "ok", "error", "kind", "needsBridge", "placeholders" }`. With a unit, its `{placeholders}` are allowed. |
| `POST /api/actions/try` | The same, then runs it once in the sim. 409 with the reason when it can't (sim not connected, unit not fitted, bridge missing). |
| `GET /api/learn` | Learn mode: `{ "active", "settling", "lVars", "started", "muted", "candidates": [{ "source", "name", "values", "changes", "last", "suggestions": [{ "slot", "action", "why" }] }] }`. |
| `POST /api/learn/start` / `stop` | Start (2 s hands-off first, then it records) or stop. It stops by itself after 10 quiet minutes. |
| `POST /api/learn/mute` | `{ "source": "input" \| "lVar", "name" }`: ignore that variable for the rest of the session. |
| `GET /api/panel/log?m=...` | A note from the MSFS toolbar panel for the app's log (`Panel: ...`): what the sim offers it, and what happened when you closed it. A GET, so the panel can send it as an image load. At most 60 a minute. |
| `GET /api/explore/inputs` | The loaded aircraft's input events: `{ "connected", "aircraft", "inputs": [{ "name", "type", "value" }] }`. `value` is null until the sim reports one. |
| `GET /api/explore/lvars` | Its L-vars: `{ "available", "why", "lvars": [{ "name", "value" }] }`. Needs the bridge (`why` says what's missing). |
| `POST /api/explore/read` | `{ "expressions": [ ... ] }` (1–20, one line each) → `[{ "expression", "value", "error" }]`. `A:NAME, unit` and `L:NAME` are read as `(A:NAME, unit)`; anything else is run as calculator code. Needs the bridge. |
| `GET /api/explore/commands` | X-Plane: `{ "connected", "commands": [{ "name", "description" }] }`. Empty when X-Plane isn't the connected sim. |
| `GET /api/explore/datarefs` | X-Plane: `{ "connected", "datarefs": [{ "name", "type" }] }`. |
| `POST /api/explore/datarefs/values` | X-Plane: `{ "names": [ "sim/...", "sim/...[2]" ] }` (1–300) → `[{ "name", "values", "text", "known" }]`. A dataref read for the first time has no value yet (it's subscribed and arrives within a moment); ones not read for 20 s are dropped. |

How to save without trampling a hand edit:

1. `GET` the file and keep its `ETag`.
2. `PUT` the new text with `If-Match: <that ETag>`.
   - **200** `{ "saved": true, "etag", "warnings" }`: saved and applied.
   - **400** `{ "error" }`: invalid. Nothing was written, and the reason is the same one the log would give for a hand edit.
   - **412** `{ "error", "etag" }`: the file changed since you read it, maybe edited in Notepad. Read it again and reapply.

   To create a file that doesn't exist yet, use `If-Match: "none"`. Leaving `If-Match` out saves over whatever is there.

`tools.json` must stay an overlay (`"extends": "shipped"`), so the API refuses a full copy of the shipped list. Warnings, such as a hidden id that no tool has, come back with a successful save.

### Driving the controller

These behave exactly like the pad: same tools, same feedback (screen, voice, log).

| | |
|---|---|
| `POST /api/app/stop` | Let go of the pad and the sim (the tray's Stop). The app, the config and this API keep running. `{ "changed", "running": false }`; `changed` is false if it was already stopped. |
| `POST /api/app/start` | Connect to the pad and the sim again, with the config as it is now. `{ "changed", "running": true }`. |
| `POST /api/tools/{id}/select` | Select an offered tool. A 404 means it isn't offered right now. |
| `POST /api/input` | `{ "control": "left\|right\|big", "action": "cw\|ccw\|press\|release\|click", "count": 1 }`. `count` (1–50) applies to turns. |
| `POST /api/layer` | `{ "layer": "fd\|normal" }` sends which layer shall be made active |
| `POST /api/keys/{n}` | Key 1–16. No body means a click; `{ "action": "press" }` or `"release"` lets you hold a key. |

## Examples

```powershell
curl http://127.0.0.1:8780/api/status
curl -N http://127.0.0.1:8780/api/events
curl -X POST http://127.0.0.1:8780/api/tools/gns530/select
curl -X POST -H "Content-Type: application/json" -d "{\"control\":\"right\",\"action\":\"cw\",\"count\":5}" http://127.0.0.1:8780/api/input
```

```js
// In a panel or a page served by the API
const events = new EventSource("http://127.0.0.1:8780/api/events");
events.addEventListener("status",  e => render(JSON.parse(e.data)));
events.addEventListener("readout", e => showReadout(JSON.parse(e.data)));
```

## Code

- `src/Clikstp.Web`:
  - `ApiServer`: Kestrel, the endpoints, and the embedded page.
  - `wwwroot`: the pages: status (`index.html`, `app.js`), tool editor (`editor.js`), Explorer (`explore.html`, `explore.js`), and their shared `app.css`.
  - `EventHub`: fans changes out to live clients.
  - `LocalOnly`: the host and origin rules.
  - `IAppApi`: what the API needs from the app.
- `src/Clikstp.App/WebApi.cs`:
  - `AppApi`: the app's `IAppApi`, over `ControllerService`.
  - `WebService`: starts, stops and moves the server as settings change.
- `src/Clikstp.Config/ConfigStore.Editing.cs`: reading, validating and atomically writing the config files, with ETags.
- `tests/Clikstp.Web.Tests`: a real server on a free port with a fake app behind it. Run it with `dotnet run --project tests/Clikstp.Web.Tests`.

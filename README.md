# CLIKSTP

CLIKSTP (pronounced _click-stop_) turns a DOIO KB16 rev2 macropad that runs a custom-built QMK-based Raw HID firmware.
The big encoder picks a tool, the two small encoders act on it, and the keys follow the selected GPS. This was created
because I wanted a KnobFS, but because of some really _smart_ people at the FCC currently blocking imports of things from
the EU, I decided to repurpose what I already had sitting around.

```
pad (Raw HID) -> RawHidDevice -> ToolController -> MsfsAdapter -> MSFS 2024 (SimConnect)
                                       |
              ConfigStore ------------>|  (live reload of settings.json / tools.json / avionics.json)
                                       |
                                  FeedbackHub -> log (console + file), audio (later: RGB, web UI)
```

| Project                    | What it does                                                                                                                                                                                                                                                                                                          |
| -------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `src/Clikstp.App`          | The app (`CLIKSTP.exe`). One background process that owns the pad, sim, controller and feedback, and applies config changes live. Ships `settings.json`, `tools.json` and `avionics.json` in `defaults\`.                                                                                                             |
| `src/Clikstp.Config`       | Where the config lives, loading and validation, last-known-good, file watching.                                                                                                                                                                                                                                       |
| `src/Clikstp.Core`         | Tools, actions, the controller (with live reload), the level stepper for dimmers. No dependencies.                                                                                                                                                                                                                    |
| `src/Clikstp.Device`       | HidSharp reader for the pad. Finds it by usage page `0xFF60` / usage `0x61`, reconnects on unplug.                                                                                                                                                                                                                    |
| `src/Clikstp.Msfs`         | MSFS adapter. `MsfsAdapter` owns the SimConnect connection and routes to its parts: `InputEvents` (input events, writes, steps, client events), `Readouts` (radios, transponder, altimeters), `LVarWatcher` (watched L-vars, SimConnect + bridge poll), `BridgeTransport` (the WASM bridge: batched, paced commands). |
| `src/Clikstp.XPlane`       | X-Plane 12 adapter (spike) over X-Plane's own web API: commands, datarefs, readouts, aircraft path. No plugin. See [docs/xplane.md](docs/xplane.md).                                                                                                                                                                  |
| `xplane-panel`             | The in-sim panel for X-Plane 12: a C++ / Dear ImGui plugin (`CLIKSTP/64/win.xpl`...) showing the pad's screen and tools in a native window. See [clikstp-xplane-panel repo](https://github.com/dishboy3947/clikstp-xplane-panel).                                                                                     |
| `src/SimConnect.Stub`      | A do-nothing stand-in for the SDK's SimConnect DLL, used only in builds without MSFS (macOS, Linux).                                                                                                                                                                                                                  |
| `src/Clikstp.Web`          | The local web API on 127.0.0.1 ([docs/web-api.md](docs/web-api.md)): status, live events (SSE and WebSocket), config read/check/save with ETags, virtual pad input. Talks to the app through `IAppApi`, so it knows nothing about MSFS or the pad.                                                                    |
| `src/Clikstp.Audio`        | Sound: a note per tool, the tool's name spoken, chimes. Windows built-ins only (PlaySound, SAPI).                                                                                                                                                                                                                     |
| `src/Clikstp.Recon`        | `ClikstpRecon.exe`: captures each aircraft's input events and L-vars into a collection, and watches what changes as you click in the cockpit.                                                                                                                                                                         |
| `ClikstpBridge`            | Our WASM module for the sim: calculator code, L-vars, H-events, B: events. Built with the MSFS SDK; its logic has desktop tests and a fuzz target. See the [clikstp-wasm repository](https://github.com/dishboy3947/clikstp-wasm).                                                                                    |
| `firmware/qmk`             | The KB16 rev2 QMK keymap: Raw HID for encoders and all keys, RGB layer on key 1, tool name on the OLED. See [firmware/README.md](firmware/README.md).                                                                                                                                                                 |
| `data/avionics`            | The avionics catalog: every unit (GNS, GTN, G1000, G3X, G5), its spellings across aircraft, when it's switched on, and its GPS keys. Unit tools and the key router both use it.                                                                                                                                       |
| `tools/coverage`           | `coverage.py`: predicts every key on every captured aircraft and checks the key-mapping CSV. Report in `docs/coverage/`.                                                                                                                                                                                              |
| `tests/Clikstp.Core.Tests` | 432 checks of everything that doesn't need MSFS or the pad.                                                                                                                                                                                                                                                           |

## Install

Run `CLIKSTP-<version>-setup.exe` from the releases. It installs for your Windows user (no administrator rights), puts
the MSFS 2024 bridge and toolbar panel in the sim's Community folder (or a folder your add-on manager uses) and the
panel plugin in X-Plane 12, and can start CLIKSTP with MSFS or with Windows. Building a release, and what the installer does in detail:
[installer/README.md](installer/README.md).

## User guide

The user guide is a website built from [user-guide/](user-guide/) with [Zensical](https://zensical.org), published to
GitHub Pages by `.github/workflows/docs.yml`. Its Reference pages (tools, pad keys, avionics, settings) are generated
from the app's own data by `tools/Clikstp.DocGen`, so they can't drift from what ships. Preview it locally with
`.\tools\docs.ps1` (needs `pip install zensical==0.1.5`).

## Build and run

Prerequesites for building

- .NET 10 SDK (all operating systems)
- SimConnect API DLLs from the MSFS 2024 SDK, usually installed by default in `C:\MSFS 2024 SDK`

SimConnect when running

- The build copies `SimConnect.dll` and `Microsoft.FlightSimulator.SimConnect.dll` from your SDK next to the exe, and
  binary releases ship them there, so users need no SDK. They are never committed (`.gitignore`; see
  [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)). The app loads them at run time, from `msfs.simConnect` in
  settings.json if set, else its own folder, else an SDK (`MSFS2024_SDK`, `C:\MSFS 2024 SDK`). Without them X-Plane
  still works, the CLIKSTP page says what's missing, and MSFS joins in within 15 seconds of them turning up.
  ClikstpRecon takes `--simconnect DIR` for the same.

Prerequisites for smooth running

- The clikstp-bridge: WASM module that marshals the `bvar` and `calc` commands that SimConnect can't handle (MSFS only: https://github.com/dishboy3947/clikstp-wasm/releases/tag/v0.6.0).
- The clikstp-msfs24-panel: UX layer to show the a view of the Clikstp app within the sim
- The clikstp-xplane-panel: A x-plane 12 plugin to show a view of the Clikstp app within the sim

1. Windows: the build finds the SDK through `MSFS2024_SDK` or `C:\MSFS 2024 SDK`; if yours is elsewhere, set
   `SimConnectLibDir` in `Directory.Build.props` to its SimConnect `lib` folder (on a Mac, see "macOS" below).
2. `dotnet build`
3. Run: start `CLIKSTP.exe` from the build output (or `dotnet run --project src/Clikstp.App`). It has no window: it
   lives in the **tray** (the notification area by the clock; Windows may tuck it under the ^ arrow, and you can drag
   it out to keep it in view).
   - **Left-click** the icon: open the CLIKSTP page in your browser.
   - **Right-click**: Open CLIKSTP, Open Explorer, **Stop / Start** (let go of the pad and the sim without quitting,
     say to use VIA; the icon goes grey), **Start with Windows**, Open config folder, Quit CLIKSTP.
   - Hover: what's connected and the selected tool.
   - Starting it again while it runs just opens the page (one copy per config folder).
   - `--console` opens a console window with the live log; `--no-tray` leaves the icon out.
4. Without the pad: add `--keys` (it opens a console window: arrows = big encoder, A/D = left, J/L = right,
   S/K = presses, Enter = big press, Q = quit).
5. Tests: `dotnet run --project tests/Clikstp.Core.Tests` and `dotnet run --project tests/Clikstp.Web.Tests`
6. While it runs, open **http://127.0.0.1:8780/** for the status page. It shows the pad's screen, connections, the
   aircraft's GPS units, and the tools, which you can show, hide, reorder and edit. Learn mode builds a tool's actions
   from the controls you work in the cockpit. The log is there too. **http://127.0.0.1:8780/explore** lists the
   loaded aircraft's input events and L-vars live, shows what just changed, sets values, fires any action and
   watches sim values (it replaces InputEventProbe and SimVarWatch). In the sim, the toolbar panel in
   [clikstp-msfs-panel](https://github.com/dishboy3947/clikstp-msfs24-panel) shows a compact version: the pad's screen, the encoders and the tools. The API behind it
   (status, live events, config editing, virtual pad input) is described in [docs/web-api.md](docs/web-api.md).
   Both answer on this computer only.

Close any other program that has the pad open (VIA, a monitor app) first.

### macOS (and Linux): X-Plane only

The same code builds and runs on a Mac for X-Plane 12. MSFS support is left out automatically there (`ClikstpMsfs`
in `Directory.Build.props` is off when not building on Windows for Windows), and a stand-in SimConnect
(`src/SimConnect.Stub`) lets the MSFS project compile without the SDK; the app never starts it.

1. Install the .NET 10 SDK (`brew install --cask dotnet-sdk@10`, or from dot.net). No MSFS SDK needed.
2. `dotnet run --project src/Clikstp.App -- --console`, or build once and run `dotnet src/Clikstp.App/bin/Debug/net10.0/CLIKSTP.dll`.
   A standalone app: `dotnet publish src/Clikstp.App -c Release -r osx-arm64 --self-contained` (Apple Silicon; `osx-x64` for Intel).
3. Open http://127.0.0.1:8780/ as on Windows. Config lives in the folder the log names at start-up (.NET's
   application-data folder for your user).

Not there yet on a Mac: sound (tones and speech are silent), the tray / menu-bar icon (it runs in the terminal; Ctrl+C
quits), start at login, and an `.app` package. The pad uses the same HID library (HidSharp), but finding it by its Raw
HID usage page hasn't been tried on macOS yet; if macOS asks to allow "Input Monitoring" for the terminal or app, allow it.

## Configuration: %APPDATA%\CLIKSTP

| File                        | What it is                                                                                               |
| --------------------------- | -------------------------------------------------------------------------------------------------------- |
| `settings.json`             | Device ids, audio on/off, voice rate, timing. Copied from the shipped template on first run; then yours. |
| `tools.json`                | **Your changes** to the shipped tools (see below). Starts empty.                                         |
| `avionics.json`             | Optional: your additions to the shipped avionics catalog (a new spelling, a fix).                        |
| `tools.old-*.json`          | An older full tools.json, moved aside when the app switched to the shipped library.                      |
| `recon\`                    | ClikstpRecon's collection of captured aircraft.                                                          |
| `logs\clikstp-YYYYMMDD.log` | A daily log (7 days kept), so there is a record when no console is open.                                 |
| `logs\setup.log`            | What the MSFS add-on setup did (installer, Start menu, updates at start).                                |
| `msfs-addons.json`          | Where setup put the MSFS add-ons, so updates and uninstall touch only those.                             |
| `xplane-plugin.json`        | Where setup put the X-Plane plugin, for the same reason.                                                 |
| `inputevents.txt`           | Every input event name of the loaded aircraft: the starting point for a new tool.                        |

The shipped `tools.json` and `avionics.json` (beside the exe, in `defaults\`) are **libraries**, read fresh on every
start, so app updates reach you. Your files in the config folder only hold what you change:

```jsonc
// %APPDATA%\CLIKSTP\tools.json
{
  "extends": "shipped",
  "hide":  [ "nav2" ],              // shipped tools to leave out
  "order": [ "gns530", "com1" ],    // these first; the rest follow in the shipped order
  "tools": [ { "id": "com1", ... } ] // a shipped id replaces that tool; a new id adds one
}
```

`avionics.json` works the same way: entries in its `keys`, `families` and `bindings` replace or add to the shipped
ones by name.

- **Saved edits apply live**, within about a second, with no restart and no recompiling, avionics.json included.
- **A broken edit is rejected**: the log says what is wrong (with the line number for JSON mistakes) and the
  previous version stays in force. If a file is broken at start-up, the shipped version is used until you fix it.
- **Ids that match nothing** in `hide` / `order` (a tool renamed in an update) are logged as warnings, not errors.
- **An older full tools.json** (no `"extends"`) is moved to `tools.old-<date>.json` and replaced by an empty overlay;
  copy any tools you'd changed into the new file's `"tools"` list.
- Command-line switches override settings for one run: `--config DIR`, `--console`, `--keys`, `--no-tray`,
  `--no-audio`, `--no-speech`, `--no-tones`, `--speak-readouts`.

## GPS keys

The pad's keys 3, 4, 7, 8, 9 and 11–16 are GPS buttons: + / − (range), D->, MENU, MSG, CLR, ENT, CDI, OBS, FPL, PROC.
On a GTN, MENU is HOME.
On every aircraft load the app works out each key's action from the naming schemes in `data/avionics/msfs.json`
(shipped as `defaults\avionics.json`; put your own `avionics.json` in the config folder to override it), and logs
what it found: `Keys: GNS 530 (11 keys, wt-as530), GNS 430 (11 keys, asobo-gns430)`.

- The keys drive the selected tool's unit when that tool has `"unit": "gns530"` (or `gns430`, `gtn750`, `g3x1`...).
- On any other tool (COM 1, a G5) a GPS key first selects the aircraft's primary GPS (the first unit switched on that
  has keys: 530, 430, G1000, GTN 750, GTN 650, G3X), then acts on it. A selected secondary unit stays selected.
- A unit counts as switched off while its `XMLVAR_GPS_DISABLED_*` L-var reads 1, as when the aircraft's tablet swaps
  the GNS for a GTN, or while its "enabled" rule isn't met (A2A's `AvionicsConfiguration` bitmask, PMS50's
  `*_RUNNING`, `L:G5`, `L:C310_TAB_G5`). An enabled rule that hasn't been read yet counts as not met. Its keys and its
  tool go away within a second and come back the same way. With the WASM bridge loaded, these L-vars are re-read
  through it every second, because plain SimConnect L-var reads didn't always arrive on the bench; the log says once
  when the two disagree. CLR, H-event and L-var-detected units need the bridge.
- `tools\coverage\coverage.py` predicts every key on every aircraft recon has captured.

## Flight director layer (key 5)

Double-tap key 5 on the pad (or hold it) for the FD layer; the screen shows "FD" on its top row. Double-tap again
to go back. The page shows which layer the pad is in, and the tool list has a tab per layer (Normal and FD layer) for each sim, MSFS and X-Plane. While a sim is running only its two tabs show; the other sim's come back when it exits. The tab of the layer the pad is in comes forward when it changes layer, and the tab you pick is remembered. New tool on an FD layer tab starts an FD tool. Only fly one of the sims? Untick the other under "Sims you fly" on the page: its tabs go for good, and CLIKSTP stops looking for it (settings.json's `msfs.enabled` / `xplane.enabled`).

**The big encoder** visits only the FD tools there: HDG, ALT, VS, NAV1 CRS, NAV2 CRS. Each has the left encoder for
coarse steps and the right one for fine; pressing either syncs, as on a Garmin GFC 500:

| Tool            | Left / right  | Press                                                                           |
| --------------- | ------------- | ------------------------------------------------------------------------------- |
| HDG             | 10° / 1°      | heading bug to the current heading                                              |
| ALT             | 1000 / 100 ft | preselected altitude to the current altitude (nearest 100 ft)                   |
| VS              | 500 / 100 fpm | VS target to 0 (it doesn't switch VS mode on)                                   |
| NAV1 / NAV2 CRS | 10° / 1°      | course to the tuned VOR, centring the CDI (MSFS; X-Plane has no command for it) |

**The keys** select modes (the pad's diagram in `firmware/qmk/keymaps/clikstp/keymap.c`): 2 AP, 3 FD, 4 YD, 6 HDG,
7 NAV, 8 APR, 9 ALT, 10 VS, 11 FLC, 12 BC, 13 VNV, 14 NoUp, 15 NoDn. HDG, NAV, ALT and VS also bring up their tool, so
the knobs are ready for the bug. NoUp / NoDn step the VS target by 100 fpm. **FLC** only appears in aircraft whose
cockpit has an FLC button (an input event with FLC in its name: the G950 / G1000 have one, a KAP 140 or the Kitfox's
G3X doesn't). **VNV** has no stock event in MSFS, so it uses the cockpit's own VNAV button where one is known (G1000
WT, G3X). A key with nothing for the loaded aircraft says so once in the log.

It's all in tools.json: tools with `"layer": "fd"`, and an `"fdKeys"` list (one entry per key per sim, with
`requires` and `aircraft` like tools, and `"select"` naming the tool to bring up). Your tools.json can replace an
entry by its `id`, or add one for an aircraft whose autopilot wants different events.

## tools.json

The big encoder cycles the tools in file order. Each tool gives actions for the left and right encoder:
`cw`, `ccw`, `press`, and optionally `release`. Action strings:

| String                                           | Meaning                                                                                            |
| ------------------------------------------------ | -------------------------------------------------------------------------------------------------- |
| `event:NAME` / `event:NAME@123`                  | SimConnect client event, optionally with a data value                                              |
| `event:NAME*10`                                  | The same, sent 10 times per click (2..100; also `hvar:` and `cmd:`): a coarse step from a fine one |
| `input:NAME=value`                               | Write an MSFS input event (B: variable)                                                            |
| `step:NAME=0.1` / `step:NAME=5:0:100`            | Nudge a level-style input event (dimmers) by an amount, within 0..1 or a given range               |
| `page:next`                                      | Next page of the current tool (the transponder uses two pages for its four digits)                 |
| `lvar:NAME=value`                                | Set an L-var _(needs the WASM bridge)_                                                             |
| `lvar-step:NAME=0.05` / `lvar-step:NAME=5:0:100` | Nudge an L-var, like `step:` _(bridge)_                                                            |
| `hvar:NAME`                                      | Fire an H-event _(bridge)_                                                                         |
| `bvar:NAME`                                      | Call a B: event, e.g. `bvar:AS5_a2amod_1_Knob_Button_Push` _(bridge)_                              |
| `calc:CODE`                                      | Run calculator code, e.g. `calc:1 (>L:SOME_SWITCH)` _(bridge)_                                     |

- `unit` names an avionics unit from the catalog (`gns530`, `gns430`, `gtn750`, `g5-1`, `g3x1`...). The tool is offered
  only while that unit is fitted and switched on, its actions take `{unit}`, `{h}`, `{b}`, `{n}`... from whichever
  spelling the aircraft uses (`AS430_GNS430`, `AS430_[UID]`, `AS430_AS430`, ...), and the GPS keys follow it. One
  tool covers every aircraft; a new spelling is a catalog entry. The app logs a warning at start-up if a unit tool
  uses a placeholder some spelling doesn't fill. (`keys` is the older name and still works.)
- `requires` hides a tool unless the loaded aircraft has those input events; `!NAME` means it must be absent.
  `L:NAME` asks for an L-var instead (needs the bridge); `L:NAME==1` / `L:NAME!=1` test its value. A name with `*`
  is a pattern: `*FLC*` needs some input event with FLC in its name.
- `layer`: `"fd"` puts a tool in the pad's FD layer (above); without it, the normal layer.
- `vars` + `{name}` let similar tools share text (the G3X knob tools set `{k}` to L or R).
- `speak` sets how the tool's name is pronounced: plain respelling or SSML (`<phoneme>`, `<say-as>`, `<break>`).

Rules from the bench tests:

- Never write `0` to a rotary input event; it acts as a counter-clockwise click. Send `1` or `-1`.
- Level inputs (dimmers, `0..1`) need `step:`, not `input:...=1`.
- Buttons that toggle (`AS530_C_V`) fire on any write, so send a single `1`.

## Licence

CLIKSTP is MIT-licensed ([LICENSE](LICENSE)), except the pad firmware in [firmware/](firmware/), which is a QMK keymap
and so GPL-2.0-or-later ([firmware/README-LICENSE.md](firmware/README-LICENSE.md)). Binary releases also include
Microsoft's SimConnect DLLs under Microsoft's terms. What it uses and ships: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Roadmap

1. Profiles: `tools\*.json` as a library, `profiles\*.json` choosing tools per aircraft by **folder path**.
   Tools will name sim-neutral functions (`com1.swap`) that per-sim binding tables translate; see
   [docs/action-vocabulary.md](docs/action-vocabulary.md).
1. Profile import/export

In progress alongside: the **WASM bridge** ([wasm/ClikstpBridge](wasm/ClikstpBridge/README.md)) and
**ClikstpRecon**, to build a per-aircraft collection of what can be driven and curate known-working actions;
then **keys that follow the selected tool** (a GNS tool turns the top row into CDI / OBS / FPL / PROC, and so on).

## Recon App

`ClikstpRecon` (run it next to the sim, with or without CLIKSTP):

Requires running in a command prompt window/semi-headless console app.

1. Load an aircraft. Recon captures it into `%APPDATA%\CLIKSTP\recon\aircraft\<folder>\`:
   `inputevents.csv`, `lvars.csv` (with the bridge), `aircraft.txt`; `recon\index.csv` lists every aircraft.
2. Keep hands off for a few seconds while it mutes values that move on their own.
3. Click, turn and press things in the cockpit. Each change prints and goes into `watch.log`. Type a note and
   press Enter to label what you just did.
4. With the bridge, try actions directly: `bvar NAME`, `hvar NAME`, `calc CODE`, `get NAME`, `set NAME VALUE`.
   `selftest` checks the bridge itself against the live sim.

Options: `--out DIR`, `--once` (capture and exit), `--quiet-seconds N`.

## Known gaps

- **Sound Feedback**: Only works on Windows, as I do not have a Mac or Linux PC at the moment capable of developing against to get that feature working.
- **MSFS 2020 Aircraft** do not share the same variables mappings that the 2024-native aircraft do. The Mooney Ovation
  is a really good example of this as the vertical speed setting follows some custom logic instead of the base-sim's event-based
  input structure. Validated the ALT/VS mode does adjust the flight director correctly, it just won't show unless
  you happen to look in the GTN 750s autopilot page.
- **GPS keys** work for the GNS 530/430 and G1000 schemes in `data/avionics/msfs.json`, and for the A2A Comanche's
  GTN 750/650, which only have HOME (on the MENU key) and Direct-To (on D->).
- **CLR** button pushes require the WASM bridge in MSFS 2024 due to the event coding. It can't be pressed with vanilla input events and needs to have
  a press/release behavior variable action to trigger correctly.
- **Test Cases:** While I did try to write as complete of a testing suite as possible, there are still potential gaps as the tests run against fake
  simulators and SimConnect modules where the expected return values are mocked.

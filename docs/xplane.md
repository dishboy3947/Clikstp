# X-Plane 12 (spike, 2026-10-30)

CLIKSTP drives X-Plane 12 through **X-Plane's own local web API**, which needs X-Plane 12.1.4 or later. Nothing is
installed in X-Plane: no plugin, no bridge. The app looks for MSFS and X-Plane at the same time and uses whichever is
running. Running both at once isn't supported: whichever connected first keeps the pad, and the other one's tools stay
hidden until the first one closes (the log says so when that happens). With no sim running, no tools are offered at
all: the pad and the page show "Awaiting sim connection", and nothing is spoken.

Status: built and tested against a fake X-Plane (`tests/Clikstp.Core.Tests`, "X-Plane adapter against a fake
X-Plane"). It has **not been run against the real sim yet**, and the shipped X-Plane command names haven't been
checked in the sim either.

## Try it

1. X-Plane 12.1.4 or later. In X-Plane's **Settings > Network**, "Disable Incoming Traffic" must be **off**. When it's
   on, the log says so.
2. Start CLIKSTP and load a flight. The log shows `[xplane] Connected to X-Plane 12.x (N commands, M datarefs)`, then
   the aircraft's `.acf` path.
3. The big encoder offers the X-Plane tools: COM 1/2, NAV 1/2, XPDR, Altimeter and Panel light. The second line
   shows the same readouts as in MSFS.
4. If a tool doesn't show up, the log names every command or dataref X-Plane doesn't have, for example
   `[xplane] XPDR (xp-xpdr) is hidden in this aircraft: X-Plane has no sim/transponder/...`. Those lines are the
   checklist for fixing the names in tools.json.

Settings (settings.json): `"xplane": { "enabled": true, "port": 8086 }`. Change the port only if X-Plane is started
with `--web_server_port`.

## How it works

| | |
|---|---|
| Connect | `GET /api/capabilities` every 3 s until X-Plane answers. It must list `v2` (12.1.4), which added commands. |
| Names | `GET /api/v2/commands` and `/datarefs` (or the newest API version offered) when connecting, then the two `/count` endpoints every 5 s: when a count changes (X-Plane still starting, an aircraft or plugin loading), the lists are read again and the tools re-checked. Also 1 s and 5 s after an aircraft change. Empty lists mean X-Plane is still starting, which doesn't count as connected yet. Ids hold for the whole X-Plane session. |
| Live values | One WebSocket (`ws://localhost:8086/api/v2`). `dataref_subscribe_values` covers the readouts, the aircraft path and anything a tool watches. X-Plane pushes changes about 10 times a second. |
| Commands | `cmd:` runs once over REST: `POST /api/v2/command/{id}/activate` with a duration of 0, meaning press and release. `cmd-begin:` / `cmd-end:` hold and release over the WebSocket (`command_set_is_active`). |
| Datarefs | `dref:` writes with `dataref_set_values`. `dref-step:` and `dref-toggle:` read the subscribed value, falling back to a REST read the first time. Our own writes hold the cached value for 400 ms, so a fast spin adds up instead of building on a stale echo. |
| Aircraft | `sim/aircraft/view/acf_relative_path` (base64 `data`), e.g. `Aircraft/Laminar Research/Cessna 172 SP/Cessna_172SP.acf`. This is the key for future per-aircraft profiles (#11). |

## Tools and actions

New action strings (`ActionSpec`):

| Action | Meaning |
|---|---|
| `cmd:NAME` | Run an X-Plane command once. |
| `cmd-begin:NAME` / `cmd-end:NAME` | Hold a command down and let it go. Use as press / release. |
| `dref:NAME=value` | Write a dataref. `NAME[n]` writes one element of an array dataref. |
| `dref-step:NAME=amount` | Nudge a dataref, 0..1 by default, or `amount:min:max`. |
| `dref-toggle:NAME` | Flip a dataref between 0 and 1. |

Every action now has a **sim family** (MSFS, X-Plane, or either for `page:next`), and a tool is only offered while its
sim is the connected one. In X-Plane, a tool is also only offered when every command and dataref it names exists.
X-Plane lists all of them, so the names act as the tool's requirements without a `requires` list. A tool that uses an
add-on aircraft's own commands therefore shows up only in that aircraft.

The shipped X-Plane tools are separate tools (`xp-com1`...). Which sim a tool is for comes from its **actions**, not
its id: any `cmd:` / `dref:` action makes it an X-Plane tool, `event:` / `input:` / `lvar:`... an MSFS one, and a tool
with only `page:next` works in either (the `xp-` prefix is just a naming habit). While a sim is connected, the status
page switches the other sim's tools off (not saved) and folds them away under "Show the 24 MSFS tools"; a build
without MSFS (macOS) does so from the start.

**Tools for some aircraft:** `"aircraft": [ "Cessna_172SP_G1000.acf" ]` limits a tool to aircraft whose path matches
(X-Plane: the .acf path; MSFS: the aircraft folder). Text is found anywhere in the path, `*` is a wildcard over the
whole path, `!text` leaves an aircraft out. In the tool editor, **Only in aircraft** has an **Add this aircraft**
button that fills in the loaded one.

## What the spike shows (for the real integration)

- **The web API is enough.** Commands, datarefs, array elements, holding a command, live values and the aircraft path
  are all covered without a plugin. A plugin would only be needed for the in-sim window (below) or for X-Plane before
  12.1.4.
- **Two tools per function is the wrong shape.** COM 1 appears twice in the editor (`com1` and `xp-com1`). The next
  step is per-sim bindings inside one tool: an `"xplane": { "left": ..., "right": ... }` block, or the sim-neutral
  vocabulary in [action-vocabulary.md](action-vocabulary.md) (`com1.swap`, translated per sim). Either one needs the
  editor to show the bindings for each sim.
- **GPS keys: the built-in GNS 430/530 is in** (2026-10-30, from Explorer list). X-Plane names its commands by
  GPS *device*, not model: `sim/GPS/g430n1_...` is device 1 and `g430n2_...` device 2, whether drawn as a 530 or a 430
  (in the default 172 the 530 is device 1). The catalog has families `xp-gns1` / `xp-gns2` (labels "GNS 1" / "GNS 2",
  key bindings `xp-gns`); tools.json has `xp-gns1` / `xp-gns2`: left = outer knob (`chapter_up/dn`), press = `nav_com_tog`
  (C/V); right = inner knob (`page_up/dn`), press = `cursor`. Keys: + / − = `zoom_out` / `zoom_in`, D→, MENU, MSG, CLR
  (held, `cmd-begin`/`cmd-end`), ENT, CDI, OBS, FPL, PROC. Limitation: X-Plane registers these commands in every
  aircraft and its GPS power datarefs (`sim/cockpit2/radios/actuators/gps_power`, `gps2_power`) always read 1, so both
  GNS tools are offered in every X-Plane aircraft; hide GNS 2 on the status page if you don't use it, until profiles
  (#11) say which aircraft have which units. Not mapped: VNAV, the COM/NAV frequency knob (`coarse/fine_up/down`,
  `com_ff`, `nav_ff`: the COM/NAV tools cover the radios) and the volumes.
- **The built-in G1000 is in too** (family and tool `xp-g1000`): `g1000n1` = pilot PFD, `g1000n2` = copilot PFD,
  `g1000n3` = MFD. As in MSFS: the FMS knobs (`fms_outer/inner_up/down`, press = `cursor`) and most keys on the MFD
  (+ / − = `range_up` / `range_down`, D→, MENU, CLR held, ENT, FPL, PROC); CDI, OBS and MSG are PFD softkeys 6, 5 and 12.
  Not mapped yet: the autopilot, HDG / CRS / ALT / BARO knobs (task #12), COM/NAV tuning, pan, the other softkeys.
- **The Vision Jet's GCU 478 (G3000 controller) is in** (family and tool `xp-gcu478`, commands `sim/GPS/gcu478/...`,
  slash-separated): left = outer ring, right = inner ring, right press = `cursor` (cursor / 1-2). Keys: + / − =
  `range_up` / `range_down`, D→, MENU, CLR (held), ENT, FPL, PROC. The GCU has no MSG, CDI or OBS key, so those pad keys
  do nothing on it. Not mapped yet: the letter / digit keypad, HDG / CRS / ALT (with sync), XPDR, COM / NAV, `ff`, pan,
  and the GCU 479's `home`, `crs`, `1_2_ctr`, `cursor`.
- **Which unit gets the keys in X-Plane:** since every unit is "present" in every aircraft, the keys stay with the unit
  whose tool you selected last (GNS 1 until you pick one), even after you move on to COM 1 or a light, and a key
  press brings that unit's tool back. It resets when X-Plane reconnects. (In MSFS the keys still go to the aircraft's
  primary unit when you're not on a GPS tool, since there the units really are detected.) Add-on units (RealityXP) are next.
- **Explorer and learn mode work in X-Plane**, and so does an **in-sim panel**: the CLIKSTP Panel plugin
  ([xplane-panel](../xplane-panel/README.md), C++ / Dear ImGui), a native X-Plane window with the pad's screen, the
  connections and the tools (click to select), that pops out and goes into VR. Plugins > CLIKSTP > Show panel, or the
  command `clikstp/panel/toggle`.
- **Mac and Linux (2026-10-30): builds and runs, X-Plane only** (README, "macOS (and Linux)"). MSFS is left out at
  build time (`ClikstpMsfs`), with `src/SimConnect.Stub` standing in so the MSFS project still compiles; the app never
  starts it, and says "Awaiting sim connection (X-Plane 12)". Any CPU, so Apple Silicon runs natively. Still to do:
  sound (`say` / `afplay` instead of SAPI / PlaySound), a menu-bar icon instead of the tray, start at login (a launch
  agent), an `.app` package, and a first try of the pad on macOS (HidSharp supports it; the Raw HID usage-page match
  is untested there).

## Unverified names

These are X-Plane's standard names as documented in public commands lists. They haven't been checked in the sim:
`sim/radios/stby_com1_coarse_up|down`, `stby_com1_fine_up|down_833`, `com1_standy_flip` (X-Plane's own spelling),
`stby_nav1_coarse/fine_up|down`, `nav1_standy_flip`, `sim/transponder/transponder_{thousands,hundreds,tens,ones}_up|down`,
`transponder_ident`, `sim/instruments/barometer_up|down|2992`, and the dataref
`sim/cockpit2/switches/panel_brightness_ratio`. The readout datarefs are `sim/cockpit2/radios/actuators/com1_frequency_hz_833`
(kHz), `nav1_frequency_hz` (10 kHz), `transponder_code` and `sim/cockpit2/gauges/actuators/barometer_setting_in_hg_pilot|copilot`.

## Finding more tools

Two ways, both on the CLIKSTP page while X-Plane is connected:

**Learn mode (the quickest).** Edit a tool (or make a new one), click **Learn** next to an encoder slot, keep your
hands off for two seconds, then work the control in the cockpit. CLIKSTP lists:

- every **command** that ran (X-Plane reports them as they happen, whether from a click, a key or a joystick), with
  ready-made actions. A command with a direction in its name is paired with its opposite: click the OBS knob up once
  and you're offered `cmd:sim/radios/obs1_up` for clockwise and `cmd:sim/radios/obs1_down` for counter-clockwise.
  Buttons also get `cmd-begin:` / `cmd-end:` for press-and-hold.
- every **dataref** that moved, from the cockpit groups of X-Plane's own (`sim/cockpit2/switches/`, `radios/actuators/`,
  `autopilot/`, `controls/`, the knobs of gauges...) and **all of the aircraft's own** add-on datarefs. A switch gets
  `dref-toggle:`, a level `dref-step:` with the step and range it saw, and an element of an array its `[n]`.

Anything that moves during the first two seconds is treated as noise. "Not this one" mutes a candidate.

**The Explorer.** The tabs become **Commands** (with X-Plane's own description of each, searchable: "landing light")
and **Datarefs** (with types and live values for the rows that match the filter). Click a command to **Run** it, or
**Hold** it down while you hold the button; click a dataref to set it (one element of an array), toggle or step it.
**Copy action** gives the line for tools.json. **Watch values** takes dataref names (`name[2]` for one element).

Outside CLIKSTP, X-Plane's own Settings > Keyboard lists every command with its description, and the free
DataRefTool plugin browses everything, add-ons included.

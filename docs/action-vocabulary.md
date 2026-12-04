# Action vocabulary: one profile, two sims

Status: **proposed** (task #10). Builds into phase 2 (profiles). Nothing here is coded yet.

## The problem

Today a tool says *how* to do something in MSFS:

```json
"left": { "cw": "event:COM_RADIO_WHOLE_INC", ... }
```

X-Plane does the same thing with `sim/radios/stby_com1_coarse_up`. If tools keep sim-specific strings, every
profile has to be written twice, and the "one default config that just works" goal falls apart.

Second problem, already visible in MSFS alone: the same job has several spellings depending on the aircraft.
Baro is three tools today (`baro-g1000`, `baro-steam`, `baro-event`), and the 430 is two (`gns430`, `gns430-uid`).
Each new aircraft adds another near-duplicate tool.

## The decision

Split *what* from *how*:

| Layer | Says | Lives in | Who edits it |
|---|---|---|---|
| **Tools / profiles** | *what*: `com1.mhz.up`, `baro.up`, `gps1.inner.up` | `tools\*.json`, `profiles\*.json` | the user (and the config UI) |
| **Binding tables** | *how*, per sim: `com1.mhz.up` → `event:COM_RADIO_WHOLE_INC` | `sims\msfs.json`, `sims\xplane.json` | shipped with the app; user overlay possible |

The adapter's job doesn't change: it still executes raw actions. A resolver turns functions into raw actions when
the aircraft loads, so the hot path (encoder click → sim) stays exactly as fast as today.

### Rules

1. **An action string without a prefix is a function** (`com1.swap`). A string with a `prefix:` is raw and
   sim-specific (`event:...`, `input:...`). Both keep working; old tools.json files need no changes.
2. **Function names are lowercase and dotted**: `<subject>.<control>.<verb>`, with the control left out when the
   subject has only one (`baro.up`, `hdg.down`).
3. **A binding can list candidates.** The first one whose `requires` is met on the loaded aircraft wins. This is
   where the baro and 430 variants collapse into one tool each.
4. **A tool is offered when its rotations resolve.** Unresolved presses are allowed (the G5 knob push today): the
   press just does nothing, and the log says so once per aircraft.
5. **Raw actions only work in their own sim.** A tool that uses `event:` is hidden in X-Plane, so personal MSFS-only
   tools stay possible without breaking the other sim.
6. **Readout keys are already functions** (`com1`, `nav1`, `xpdr`), so they carry over unchanged.

## Version 1 vocabulary

Verbs: `up`, `down`, `press`, `swap`, `sync`, `std`, `set=<value>`, `step=<amount>`.

| Subject | Functions | Notes |
|---|---|---|
| `com1`, `com2` | `.mhz.up/down`, `.khz.up/down`, `.swap` | standby frequency |
| `nav1`, `nav2` | `.mhz.up/down`, `.khz.up/down`, `.swap` | |
| `xpdr` | `.d1.up/down` … `.d4.up/down`, `.ident` | d1 = thousands digit |
| `baro` (`baro2` later) | `.up/down`, `.sync`, `.std` | sync = local pressure; std = 29.92 / 1013 |
| `hdg` | `.up/down`, `.sync` | heading bug |
| `crs1`, `crs2` | `.up/down`, `.sync` | OBS / course |
| `alt` | `.up/down`, `.fast.up/down` | autopilot altitude select |
| `vs` | `.up/down` | autopilot vertical speed |
| `light.panel`, `light.cabin`, `light.instrument` | `.step=<amount>`, `.set=<value>` | levels 0..1 |
| `gps1`, `gps2` | `.outer.up/down`, `.inner.up/down`, `.inner.press`, `.cdi` | first and second GNS/GTN found |
| `g5.1`, `g5.2` | `.knob.up/down`, `.knob.press` | press unresolved in MSFS today |

Adding to the vocabulary is cheap: a new row here plus a line in each binding table. Anything not in the
vocabulary stays raw until it earns a name.

## Binding table format

`sims\msfs.json` (shipped):

```jsonc
{
  "sim": "msfs",

  // Unit discovery: gps1 = the first unit found on the aircraft, gps2 = the second.
  "units": {
    "gps": [
      { "unit": "AS530",        "requires": ["AS530_GPS_INNER"] },
      { "unit": "AS430_GNS430", "requires": ["AS430_GNS430_GPS_INNER"] },
      { "unit": "AS430_[UID]",  "requires": ["AS430_[UID]_GPS_INNER"] }
    ]
  },

  "bindings": {
    "com1.mhz.up":   "event:COM_RADIO_WHOLE_INC",
    "com1.swap":     "event:COM_STBY_RADIO_SWAP",
    "xpdr.d1.up":    "event:XPNDR_1000_INC",

    // Candidates: the first whose requires is met wins.
    "baro.up": [
      { "requires": ["AS1000_PFD_BARO_1"], "do": "input:AS1000_PFD_BARO_1=1" },
      { "requires": ["ALTIMETER"],         "do": "input:ALTIMETER=1" },
      "event:KOHLSMAN_INC"
    ],

    "hdg.up":        "event:HEADING_BUG_INC",
    "crs1.up":       "event:VOR1_OBI_INC",
    "alt.up":        "event:AP_ALT_VAR_INC",
    "vs.up":         "event:AP_VS_VAR_INC",

    "light.cabin.step": "step:LIGHTING_CABIN_LIGHT_INTENSITY={amount}",

    "gps{n}.outer.up":    "input:{unit}_GPS_OUTER=1",
    "gps{n}.inner.press": "input:{unit}_CRSR=1"
  }
}
```

`sims\xplane.json` (filled in by the X-Plane spike; every name below is **unverified**):

```jsonc
{
  "sim": "xplane",
  "bindings": {
    "com1.mhz.up":  "cmd:sim/radios/stby_com1_coarse_up",
    "com1.khz.up":  "cmd:sim/radios/stby_com1_fine_up",
    "com1.swap":    "cmd:sim/radios/com1_standy_flip",
    "xpdr.d1.up":   "cmd:sim/transponder/transponder_thousands_up",
    "xpdr.ident":   "cmd:sim/transponder/transponder_ident",
    "baro.up":      "cmd:sim/instruments/barometer_up",
    "baro.std":     "cmd:sim/instruments/barometer_2992",
    "hdg.up":       "cmd:sim/autopilot/heading_up",
    "crs1.up":      "cmd:sim/radios/obs1_up",
    "alt.up":       "cmd:sim/autopilot/altitude_up",
    "vs.up":        "cmd:sim/autopilot/vertical_speed_up",
    "light.panel.step": "dref-step:sim/cockpit2/switches/panel_brightness_ratio[0]={amount}"
  }
}
```

X-Plane raw prefixes: `cmd:NAME` (run a command), `dref:NAME=value` (write a dataref), `dref-step:NAME=amount`
(nudge a 0..1 dataref, same idea as MSFS `step:`).

MSFS raw prefixes through the WASM bridge (built): `lvar:NAME=value`, `lvar-step:NAME=amount[:min:max]`,
`hvar:NAME`, `calc:CODE`. Candidates can require an L-var with `"requires": ["L:NAME"]`, so a binding can prefer an
aircraft's own L-var knob and fall back to a standard event.

## What a tool looks like afterwards

Before: three baro tools, sim-specific. After: one, works in both sims.

```jsonc
{
  "id": "baro", "label": "Baro", "speak": "Altimeter",
  "left":  { "cw": "baro.up", "ccw": "baro.down", "press": "baro.sync" },
  "right": { "cw": "baro.up", "ccw": "baro.down", "press": "baro.std" }
}
```

```jsonc
{
  "id": "gps1", "label": "GPS 1", "speak": "G P S one",
  "left":  { "cw": "gps1.outer.up", "ccw": "gps1.outer.down", "press": "gps1.cdi" },
  "right": { "cw": "gps1.inner.up", "ccw": "gps1.inner.down", "press": "gps1.inner.press" }
}
```

The GPS tool's spoken label could come from the resolved unit ("G N S five thirty") — an option for later.

## Aircraft-specific bindings

A profile can override bindings for its aircraft, which is where odd aircraft (and later, WASM L-vars) go
without touching the shared tables:

```jsonc
// profiles\a2a-comanche.json
{
  "match": ["*a2a-aircraft-comanche*"],
  "tools": ["com1", "com2", "nav1", "nav2", "xpdr", "g5.1", "g5.2", "hdg", "baro"],
  "bindings": { "msfs": { "g5.1.knob.up": "input:AS5_A2AMOD_1_KNOB=1" } }
}
```

Lookup order for a function: profile bindings → user overlay (`%APPDATA%\CLIKSTP\sims\msfs.json`) →
shipped table.

## How it gets built (phase 2)

1. `ActionKind.Function` in `ActionSpec`; unprefixed strings parse as functions, `{n}` and `{amount}` handled.
2. `ISimAdapter` gains `SimId` and `Supports(ActionKind)`; X-Plane later adds `Command`, `DataRef`, `DataRefStep`.
3. `BindingTable` loader (candidates, units, `requires`), with line-numbered errors like the other files.
4. `FunctionResolver`: on aircraft load, resolve every tool's functions to raw `ActionSpec`s; tools whose rotations
   don't resolve are hidden; one log line per unresolved press.
5. Rewrite the shipped `tools.json` in functions; collapse baro and GNS variants; add autopilot tools (task #12).
6. Tests: resolution order, candidates, units (530 + 430 stack → gps1/gps2), raw-only tools hidden in the other sim,
   old raw tools.json still loads.

## Unverified, to check on the bench

- MSFS: `HEADING_BUG_INC`, `VOR1_OBI_INC`, `AP_ALT_VAR_INC`, `AP_VS_VAR_INC` on the G1000 and steam 172s.
  `hdg.sync` / `crs.sync` need the current heading or radial read back, so they may wait.
- MSFS: whether `AS530_C_V` is the right `gps.cdi` (it's the COM/VLOC toggle on the 530; CDI is a separate key).
- X-Plane: every name in `xplane.json`, including the real `com1_standy_flip` spelling.

## Open questions

1. Unprefixed strings as functions (`com1.swap`), or a prefix like `fn:com1.swap`? Unprefixed reads cleaner;
   a prefix is more explicit.
2. Baro press: left = sync to local pressure, right = standard (29.92). OK?
3. Should a GPS tool announce the generic "GPS one" or the resolved unit name ("GNS five thirty")?

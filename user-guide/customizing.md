# Customizing

CLIKSTP ships a library of tools and avionics that's read fresh on every start, so updates reach you. Your own files in
`%APPDATA%\CLIKSTP` (tray menu → **Open config folder**) only hold what you change. Saved changes apply within a
second; a mistake is reported in the log, and the previous version stays in force.

Most changes don't need a file at all: reorder and hide tools on [the CLIKSTP page](clikstp-page.md), and make or
edit one with its **New tool** editor.

Tools _must_ have a unique ID. If the app won't start, it usually points to there being a collision on one of the tool IDs.

## Your tools.json

```jsonc
{
  "extends": "shipped",
  "hide":  [ "nav2" ],              // shipped tools to leave out
  "order": [ "gns530", "com1" ],    // these first; the rest follow in the shipped order
  "tools": [ { "id": "com1", ... } ] // a shipped id replaces that tool; a new id adds one
}
```

A tool:

```jsonc
{
  "id": "com1",
  "label": "COM 1",
  "speak": "Com one", // how it's said aloud (plain respelling, or SSML)
  "display": "COM1", // the pad's screen, 21 characters at most (default: the label)
  "doc": "Tunes COM 1.", // a line for the user guide (the app ignores it)
  "left": {
    "cw": "event:COM_RADIO_WHOLE_INC",
    "ccw": "event:COM_RADIO_WHOLE_DEC",
    "press": "event:COM_STBY_RADIO_SWAP",
  },
  "right": {
    "cw": "event:COM_RADIO_FRACT_INC",
    "ccw": "event:COM_RADIO_FRACT_DEC",
    "press": "event:COM_STBY_RADIO_SWAP",
  },
}
```

When a tool is offered:

- `"unit": "gns530"`: only while that avionics unit is fitted and on ([units](reference/avionics.md)). Its actions can
  use the unit's placeholders (`{unit}`...), filled from the aircraft's own spelling, and the GPS keys follow it.
- `"requires": [ "NAME", "!OTHER", "L:VAR==1", "*FLC*" ]`: the aircraft must have input event `NAME`, must not have
  `OTHER`, L-var `VAR` must be 1 (needs the bridge), and some input event must match `*FLC*`.
- `"aircraft": [ "Cessna_172SP_G1000.acf", "*Baron*", "!Kitfox" ]`: matched against the aircraft's path (X-Plane's
  `.acf`, MSFS's aircraft folder).
- `"layer": "fd"`: the tool is in the FD layer.

Which sim a tool is for comes from its actions: `cmd:` and `dref:` ones are X-Plane, the others MSFS.

## Actions

| Action                                           | Sim     | What it does                                                                                 |
| ------------------------------------------------ | ------- | -------------------------------------------------------------------------------------------- |
| `event:NAME` / `event:NAME@123`                  | MSFS    | A SimConnect event, optionally with a value                                                  |
| `event:NAME*10`                                  | MSFS    | The same, 10 times per click (2–100; also `hvar:` and `cmd:`): a coarse step from a fine one |
| `input:NAME=value`                               | MSFS    | Write an input event (B: variable)                                                           |
| `step:NAME=0.1` / `step:NAME=5:0:100`            | MSFS    | Nudge a level (a dimmer) by an amount, within 0..1 or a given range                          |
| `lvar:NAME=value`                                | MSFS    | Set an L-var _(bridge)_                                                                      |
| `lvar-step:NAME=0.05` / `lvar-step:NAME=5:0:100` | MSFS    | Nudge an L-var, like `step:` _(bridge)_                                                      |
| `hvar:NAME`                                      | MSFS    | Fire an H-event _(bridge)_                                                                   |
| `bvar:NAME`                                      | MSFS    | Call a B: event _(bridge)_                                                                   |
| `calc:CODE`                                      | MSFS    | Run calculator code, e.g. `calc:1 (>L:SOME_SWITCH)` _(bridge)_                               |
| `cmd:NAME`                                       | X-Plane | Run a command once                                                                           |
| `cmd-begin:NAME` / `cmd-end:NAME`                | X-Plane | Hold a command down / let go (for press / release)                                           |
| `dref:NAME=value`                                | X-Plane | Write a dataref (`[n]` for an array element)                                                 |
| `dref-step:NAME=0.1` / `dref-toggle:NAME`        | X-Plane | Nudge a dataref / flip it between 0 and 1                                                    |
| `page:next`                                      | both    | The tool's next page                                                                         |

_(bridge)_: needs CLIKSTP's WASM bridge in MSFS, which setup installs.

Tips from testing:

- Never write `0` to a rotary input event: it acts as a counter-clockwise click. Send `1` or `-1`.
- Dimmers (`0..1` levels) need `step:`, not `input:...=1`.
- Toggle buttons fire on any write, so send a single `1`.

## Finding what to send

- **Explorer** (tray menu → **Open Explorer**): send any action once, watch variables live, and see what changed in
  the cockpit in the last ten seconds as you click it with the mouse.
- `inputevents.txt` in the config folder lists every input event of the loaded MSFS aircraft.
- **ClikstpRecon** (in the install folder, run it in a command prompt next to the sim) captures an aircraft's input
  events and L-vars and logs what changes as you click around the cockpit.

## Avionics

`avionics.json` in the config folder adds to the shipped catalog the same way: entries in its `keys`, `families` and
`bindings` replace or add to the shipped ones by name. Use it to teach CLIKSTP a new aircraft's spelling of a GNS or
GTN. The shipped catalog is `defaults\avionics.json` in the install folder: copy the unit you need and change it.

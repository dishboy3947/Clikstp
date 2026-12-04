# ClikstpBridge protocol

Between the ClikstpBridge WASM module (in the sim) and its clients (CLIKSTP, ClikstpRecon).

## Transport

Two SimConnect client data areas, created by the module:

| Area | Size | Written by | Holds |
|---|---|---|---|
| `Clikstp.Bridge.Command` | 1024 bytes | clients | one command |
| `Clikstp.Bridge.Response` | 8192 bytes | the module | one reply message |

Each holds NUL-terminated ASCII text. Clients subscribe to the Response area with `ON_SET`; the module does the
same for Command. Every write is the whole area, so a short message never carries the tail of a longer one.

## Commands

```
<id> <verb> [args]
```

- `<id>` is chosen by the client and echoed in the reply. Each client prefixes its ids with its own random tag, so
  two clients ignore each other's replies. `-` means "no reply wanted" (encoder clicks); errors then go to the
  sim's dev console.
- One line, at most 1023 characters. Longer packets are cut at 1024 bytes; anything after the first NUL is ignored.

| Verb | Args | Reply payload |
|---|---|---|
| `ping` | | `clikstp-bridge <version>` |
| `calc` | calculator code (the rest of the line) | the float result |
| `hvar` | `NAME` or `H:NAME` | the calc result; fires the H-event as calculator code `(>H:NAME)` (version 3; version 2 used `fsEventsHEventCall`, which did nothing on the bench) |
| `bvar` | `NAME` or `B:NAME` | none; calls the user aircraft's B: event (`fsVarsBVarCall`), e.g. `AS5_a2amod_1_Knob_Button_Push` |
| `get` | `NAME` or `L:NAME` | the value |
| `getmany` | `NAME NAME ...` | a list: `name<TAB>value` per name, in the order asked; `-` for one that doesn't exist (version 6) |
| `set` | `NAME VALUE` | the value set |
| `step` | `NAME AMOUNT [MIN MAX]` (default 0 1) | the new value (clamped, rounded to 4 decimals) |
| `lvars` | | a list: `name<TAB>value` per line |
| `diff` | | a list: `name<TAB>was<TAB>now` per changed L-var; the first diff only takes a baseline |

`get`, `set` and `step` fail with `err no L-var named NAME` rather than creating a new L-var.

## Replies

Single message:

```
<id> ok [payload]
<id> err <message>
```

Lists come as numbered parts, then a final `ok` with the line count:

```
<id> part 0\n<line>\n<line>\n...
<id> part 1\n<line>\n...
<id> ok <count>
```

Lines never split across parts. A client that sees a gap in the part numbers reports the list as incomplete. A
line too long for any part (an absurd L-var name) is cut to fit rather than dropped. With the `-` id, lists send
nothing at all.

## Bridge L-vars

| L-var | Meaning |
|---|---|
| `CLIKSTP_BRIDGE_VERSION` | The version once running, -1 if SimConnect couldn't be opened, 0 if the module never started. Loading a flight resets L-vars; package 0.6.1 and later set this (and `CLIKSTP_BRIDGE_TEST`) again on each `FlightLoaded` and `SimStart`. |
| `CLIKSTP_BRIDGE_TEST` | A scratch L-var for ClikstpRecon's `selftest` (version 4 and later). |

## Versioning

`ping` reports the version. A future version may add verbs; existing verbs keep their meaning.

## Verified on the bench

- `bvar` presses the A2A Comanche G5 knob: `AS5_a2amod_1_Knob_Button_Push` then `_Release`, in quick succession.
- H-events fire with `calc (>H:NAME)` (A2A Comanche `GTN750_HomePush`). Version 2's `hvar` (`fsEventsHEventCall`)
  returned without the cockpit reacting, so the app and Recon send H-events as `calc` with any bridge version.

- Version 4 (as megalodon-bridge, under the old names): every `selftest` check passes in the sim (2026-10-26): set/get/step on the test L-var,
  calculator reads and writes, a command near the 1 KB limit, and clean errors for each bad command.

## Not verified yet

- Whether many `SetClientData` calls in one frame (a long `lvars` list) all reach the client. The part numbers
  exist to catch it if not.
- Whether L-var ids are contiguous; the listing tolerates gaps of up to 16 ids to be safe.

Version 6 adds `getmany`, so the app's once-a-second poll of the L-vars it watches is one command, not one per
L-var. The app batches bridge actions too: a burst of encoder clicks becomes as few commands as possible (adjacent
H-events and calculator code join into one `calc`, adjacent steps of one L-var add up), and commands leave at least
20 ms apart, since the shared command area holds one message and two writes in one frame can lose the first. With a
version 5 module the app falls back to one `get` per L-var.
Version 5 renames everything for CLIKSTP (2026-10-26): areas `Clikstp.Bridge.Command` / `.Response`, L-vars
`CLIKSTP_BRIDGE_VERSION` / `_TEST`, package `clikstp-bridge`, module `ClikstpBridge.wasm`, ping reply
`clikstp-bridge 5`. No behaviour change; a version 4 module (the `megalodon-bridge` package) can't talk to the new app.
Version 4 splits the module into a desktop-tested core and a thin sim layer, adds `CLIKSTP_BRIDGE_TEST`, rejects
`hvar` names containing `(`, `)` or spaces (they would inject calculator code), and requires both MIN and MAX for
`step` when either is given. Version 2 uses the MSFS 2024 API (`MSFS_Vars.h`) for L-vars and B: events. Version 3 fires H-events through calculator code. Calculator code
still uses the legacy `execute_calculator_code`, which has no 2024 replacement yet.

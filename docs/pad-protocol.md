# Pad protocol (QMK Raw HID)

Between the KB16 firmware (`firmware/qmk/keymaps/clikstp/keymap.c`) and the app (`HidProtocol` in
`src/Clikstp.Core/DeviceInput.cs`). Every packet is 32 bytes; on Windows a leading report-ID byte (0) is added on
write and stripped on read. Byte 0 is the message type.

## Pad → app

**`0x01` input**: `[0x01, control, event, count]`

| control | What |
|---|---|
| 0 | left encoder |
| 1 | right encoder |
| 2 | big encoder |
| 17..31 | keys 2..16 in the normal layer (key *n* is control 15 + *n*) |
| 33..47 | keys 2..16 in the FD layer (key *n* is control 31 + *n*; 36, key 5, is never sent) |

Key 1 is the RGB layer key and reports nothing (control 16 is reserved for it). Key 5 is the FD layer key and reports
nothing either (control 20 was key 5 before the FD layer). The encoders report 0..2 in both layers; the app tells the
layers apart by the layer message below.

| event | Meaning |
|---|---|
| 1 | clockwise |
| 2 | counter-clockwise |
| 3 | press |
| 4 | release |

`count` is the detent count (1 today).

While the RGB layer is active the pad sends nothing: encoders and keys adjust the lighting.

**`0x05` layer**: `[0x05, layer]`: `0` normal, `2` FD (flight director). Sent when the layer changes, and again
whenever the app (re)connects (its first heartbeat or display text after 3 s of silence), so a restarted app learns
the layer the pad is already in. The RGB layer isn't reported. In the FD layer the app's big encoder visits the tools
with `"layer": "fd"`, and the keys do what `"fdKeys"` in tools.json says (autopilot and flight director modes).  
The communication is bi-directional, as the active layer can be modified from the web interface.  This bi-directional feature is intended to be used on a mobile device that's on the same wifi network as the PC.  It provides another option for utilizing the application suite.

## App → pad

**`0x02` feedback**: reserved for per-tool RGB colour.

**`0x03` heartbeat**: `[0x03]`. The app sends one every second. Without heartbeats or display text for 3 s, the pad
goes back to its own layer display.

**`0x04` display**: `[0x04, line, text...]`

| line | Shown |
|---|---|
| 0 | the selected tool (row 1 of the OLED, centred) |
| 1 | its readout (row 3) |

Printable ASCII, up to 21 characters, NUL-terminated (or up to the packet end). The app sends a line only when it
changes, and everything again when the pad reconnects.

## Pad-only behaviour

- **Key 1** is `TT(_RGB)`: hold for the RGB layer, double-tap to latch it, double-tap again to leave
  (`TAPPING_TOGGLE 2`).
- **RGB layer:**
  - Left encoder: hue. Right encoder: saturation. Big encoder: brightness.
  - Encoder presses: next effect / previous effect / on-off.
  - Keys: the same layout as DOIO's stock Fn2 layer (speed, saturation, on/off, effect, hue, brightness).
  - Hue and saturation only show in effects that use them (a solid colour); rainbow effects pick their own colours.
  - Settings are saved on the pad. Key 4 (`EE_CLR`) erases them, for when a setting gets stuck.
- **Key 5** is `TT(_FD)`, like key 1: hold for the FD layer, double-tap to latch it, double-tap again to leave. The
  OLED shows "FD" on its top row while it's on. Keys 1 and 5 are transparent in it, so RGB and leaving still work.
- **Hold keys 13 + 16 for 3 s** (normal layer): the screen says BOOTLOADER and the pad enters the bootloader for
  flashing. In the normal layer those two key presses also reach the app first (as CDI and PROC); harmless.
- **The OLED turns off** after 2 minutes without pad input (`OLED_TIMEOUT`), against burn-in. App text changes alone
  don't wake it.

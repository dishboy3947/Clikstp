# Firmware: DOIO KB16 rev2 (QMK)

`qmk/keymaps/clikstp/` is a QMK keymap for the KB16 rev2 (`doio/kb16/rev2`). It's GPL-2.0, like QMK, and open
source by design: it only turns the pad into a Raw HID device that the app reads. What it does and the packet layout
are in [docs/pad-protocol.md](../docs/pad-protocol.md).

*IMPORTANT*: Be sure to have a backup copy of the device's default firmware so you can revert to stock functionality
whenever you'd like.

I recommend having QMK Toolbox and the QMK CLI installed on your PC.  It may seem scary if you've never worked with
it before, but it works well and, assuming your device is in good working order, won't brick the macropad 
if you follow the instructions below.  The main thing the firmware does is set up a HID-focused keymap.

QMK MSYS installer: https://docs.qmk.fm/newbs_getting_started

I have previously attempted to map the keys and encoder knobs using assignments within the Simulators, but
the issue ended up being the encoder knobs/sim being out of sync with the number of encoder knob detents.
So a quick spin of a knob 10 notches would result in only like 2-3 of the detents being registered...which
was frustrating.

This process will require flashing the macropad to remove the ability for it to be edited with Vial/VIA.  
Returning the device to standard functionality will require reflashing the default firmware back onto the device.  
See below for the options to put the pad in bootloader mode to flash different firmwares to the device.

## Build and flash

1. Copy the contents of the `clikstp` folder into your QMK firmware tree at `keyboards/doio/kb16/keymaps`.
2. Compile using the following command, targeting the clikstp keymap:
   ```
   qmk compile -kb doio/kb16/rev2 -km clikstp
   ```
3. Put the pad in the bootloader mode:
   - If it's already running this keymap: hold keys 13 + 16 for 3 seconds.
   - If it's running your previous keymap: Fn2 layer, then `QK_BOOT`.
   - Or my personal favorite, hold down the top-left button on the pad while plugging it in
4. Ensure it is boot loader mode - the OLED screen should either be black or say "BOOTLOADER \ Ready to Flash".
4. Flash with QMK Toolbox, or `qmk flash -kb doio/kb16/rev2 -km clikstp`.

## First test

- After the 5-second DOIO logo, the screen shows the stock layer display until CLIKSTP runs. Then it shows the
  selected tool, with the readout below it.
- Hold key 1: the screen shows RGB LIGHTS with hue/saturation/brightness, and the encoders change the lighting. Let go,
  and the encoders drive the sim again. Double-tap key 1 to latch the RGB layer; double-tap again to leave.
- Double-tap key 5: "FD" appears on the screen's top row, and the big encoder visits the flight director tools (HDG,
  ALT, VS, NAV1 CRS, NAV2 CRS) while the keys select autopilot modes. Double-tap key 5 again to go back.

## Note on LEDs

Builds from current QMK left the KB16 rev2's LEDs solid white (DOIO's 2024 factory firmware was fine). The rev2
board files only name the LED pin, so QMK uses the bitbang WS2812 driver, and its default timing is wrong for this
board's STM32F103. The keymap's `config.h` fixes it with `WS2812_BITBANG_NOP_FUDGE 0.21` (any value from about
0.186 to 0.238 builds the same timing) and `WS2812_TIMING 1650` (longer low phases, which stopped the leftover
flicker). Both were confirmed on the bench. They live in the keymap, so other keymaps built for the rev2 need the
same two lines.

So if you have issues with the RGB underlighting - it's likely a timing issue that will take some digging to figure out.
It's up to you if you actually want to go down that rabbit hole, as it doesn't affect the functionality.

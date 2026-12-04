/* CLIKSTP keymap settings for the DOIO KB16 rev2. GPL-2.0-or-later, like the rest of QMK. */
#pragma once

// Key 1 is TT(_RGB): hold for momentary, tap this many times to toggle the RGB layer.
#define TAPPING_TOGGLE 2

// The OLED turns off after this long without a key or encoder (burn-in protection). QMK's default is 60 s.
#define OLED_TIMEOUT 120000

// LED timing (bench, 2026-10-24). DOIO's 2024 factory firmware drives the LEDs fine; anything built from current QMK
// (stock default keymap included) leaves them solid white. The rev2 board files give only the pin (A10), so QMK uses
// the bitbang WS2812 driver, which times each pulse as a whole number of 6-NOP loops:
//     loops = ceil(time_ns / (1e9 / (72 MHz / 6 * fudge)))
// With QMK's default fudge (0.4) a 0 bit's high pulse came out as 2 loops, which the LEDs read as a 1: all white.
// Every fudge from about 0.186 to 0.238 gives the same loop counts (0 bit high 1 loop, 1 bit high 3 loops), so extra
// decimals change nothing; 0.21 sits in the middle. Below 0.186 the 1 bits get too short (dark). The fudge used to be
// called NOP_FUDGE; this is the current name.
#define WS2812_BITBANG_NOP_FUDGE 0.21

// Longer low phases, for the leftover flicker. QMK derives each low time from the bit period (WS2812_TIMING, default
// 1250 ns): with the default, a 1 bit's low phase is a single loop, which is likely marginal. 1650 makes it 2 loops
// and a 0 bit's low 4. If the flicker stays, try 2050; if LEDs go dark or wrong, go back to 1250.
#define WS2812_TIMING 1650

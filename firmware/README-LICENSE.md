# Firmware licence

The firmware in this folder is **GPL-2.0-or-later**, not MIT like the rest of CLIKSTP. See [LICENSE](LICENSE).

- It is a QMK keymap. QMK is GPL-2.0-or-later, so any firmware built from it is too.
- `keymap.c` builds on DOIO's and HorrorTroll's KB16 rev2 keymap (copyright 2022), which carries the same licence.
- Anyone who hands out a built `.bin` / `.hex` must also offer the source it was built from: this folder plus the
  QMK version it was built against.

The app talks to the firmware over USB (Raw HID, [docs/pad-protocol.md](../docs/pad-protocol.md)). They are separate
programs, so the app's MIT licence and the firmware's GPL don't affect each other.

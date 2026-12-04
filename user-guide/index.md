# CLIKSTP

CLIKSTP (say *click-stop*) turns a DOIO KB16 rev2 macropad into a radio and avionics panel for **Microsoft Flight
Simulator 2024** and **X-Plane 12**. The big knob picks a tool (COM 1, NAV 2, the transponder, a GNS 530, the
heading bug...), the two small knobs turn it, and the keys become the GPS buttons of whichever unit you're working.
Fewer mouse clicks on tiny cockpit knobs, in VR, in turbulence, or just at the desk.

<div class="grid cards" markdown>

- **[Install](install.md)**: the app, the pad's firmware, and the add-ons for each sim.
- **[Using the pad](using-the-pad.md)**: tools, encoders, the FD layer, the GPS keys.
- **[The CLIKSTP page](clikstp-page.md)**: choose and order tools, sound, use a phone as a second pad.
- **[Reference](reference/tools.md)**: every tool, key, avionics unit and setting.

</div>

## What you need

- Windows 10 or 11 (X-Plane only also runs on macOS and Linux, without sound or a tray icon for now).
- A **DOIO KB16 rev2** with the CLIKSTP firmware ([Install](install.md#the-pads-firmware)).
- **MSFS 2024** and/or **X-Plane 12** (12.1.4 or later).

## How it fits together

```mermaid
flowchart LR
  pad[KB16 pad] -- USB --> app[CLIKSTP app]
  app -- SimConnect + WASM bridge --> msfs[MSFS 2024]
  app -- X-Plane web API --> xp[X-Plane 12]
  app --> page[CLIKSTP page<br>browser, phone, in-sim panel]
```

The app runs in the background (an icon by the clock). It finds the pad and whichever sim is running, works out what
the loaded aircraft has, and offers only the tools that fit it.

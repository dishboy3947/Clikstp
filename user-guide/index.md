# CLIKSTP

CLIKSTP (pronounced _click-stop_) turns a DOIO KB16 rev2 macropad into a radio and avionics panel for **Microsoft Flight
Simulator 2024** and **X-Plane 12**. The main idea to to provide an _inexpensive_ tactile interface to perform some very common actions in GA aircraft _without_ using a mouse or keyboard, which is immensely useful in VR. Interactions like zooming in and out on GPS units, switching the COM or NAV frequencies, or altimeter adjustments are either a simple key press or twist of the encoder knobs.

The big knob picks a tool (COM 1, NAV 2, the transponder, a GNS 530, the
heading bug...), the two small knobs turn it, and the keys become the GPS buttons of whichever unit you're working.
The result is fewer mouse clicks on tiny cockpit knobs, in VR which can be tougher than normal in turbulence.

This app and associated add-ons/plugins _can_ be utilized without using the macro pad. However, having the ability for tactile feedback in a small form factor without having to hunt for buttons is a fantastic use for a programmable macro pad.

The tooling of this application is aimed at GA aircraft and I tested it mainly with the current and common GA aircraft of 2026. Will it work with bizjets and other categories and classes, yes! Will it work perfectly, probably not! If there is an aircraft you are particularly interested in, please open an issue or send an email to [feedback@nordoman.org](mailto:feedback@nordoman.org).

<div class="grid cards" markdown>

- **[Install](install.md)**: the app, the pad's firmware, and the add-ons for each sim.
- **[Using the pad](using-the-pad.md)**: tools, encoders, the FD layer, the GPS keys.
- **[The CLIKSTP page](clikstp-page.md)**: choose and order tools, sound, use a phone as a second pad.
- **[Reference](reference/tools.md)**: every tool, key, avionics unit and setting.

</div>

## What you need

- A computer (sorry XBox and PlayStation friends)
- **MSFS 2024** and/or **X-Plane 12** (12.1.4 or later...it may work with XP11, I just haven't personally tested it).
- A **DOIO KB16 rev2** (again, optional, but recommended) with the CLIKSTP firmware ([Install](install.md#the-pads-firmware)).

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

## Disclaimers

- This application is a hobby project and may take some technical tinkering

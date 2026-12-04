# Using the pad

The pad has 16 keys, two small knobs (**left** and **right**) and a **big** knob. The full map of what each does is on
[Pad keys and encoders](reference/pad.md).

## Tools

**Turn the big knob** to pick a tool: COM 1, COM 2, NAV 1, NAV 2, the transponder, the altimeter, a GPS, a G5, a
dimmer... The pad's screen shows the tool, and CLIKSTP plays a tone and can say its name (see Sound on
[the CLIKSTP page](clikstp-page.md)).

Only tools the loaded aircraft can use are offered: no GNS 530 tool in an aircraft without one, and a GPS's tool goes
away while that GPS is switched off. Every tool, and when it's offered: [Tools](reference/tools.md).

**Turn the small knobs** to work the tool. On a radio, left is MHz and right is kHz, and **pressing either** swaps
active and standby. The transponder has two pages of two digits: pressing the left knob switches page, and on the first page the right
knob's press is IDENT.

## GPS keys

The keys are the buttons of a Garmin GPS: + / − (map range), D→, MENU, MSG, CLR, ENT, CDI, OBS, FPL, PROC (on a GTN,
MENU is HOME). They press the buttons of:

- the selected tool's GPS, when it's a GPS tool (GNS 530, GNS 430, GTN 750, G1000...);
- otherwise the aircraft's main GPS. A second GPS you selected stays the one the keys drive until you pick another.

The CLIKSTP page shows which unit the keys drive (*Keys drive*), and which GPS units the aircraft has.

## The FD (flight director) layer

**Double-tap key 5** (or hold it): the screen shows **FD** on its top row.

- The keys select autopilot modes: AP, FD, YD, HDG, NAV, APR, ALT, VS, FLC, BC, VNV, and Nose Up / Nose Down.
- The big knob visits the flight-director tools: **HDG**, **ALT**, **VS**, **NAV1 CRS**, **NAV2 CRS**. Left is the
  coarse step, right the fine one, and pressing syncs, as on a Garmin GFC 500:

| Tool | Left / right | Press |
| --- | --- | --- |
| HDG | 10° / 1° | heading bug to the current heading |
| ALT | 1000 / 100 ft | altitude to the current altitude |
| VS | 500 / 100 fpm | vertical speed target to 0 |
| NAV1 / NAV2 CRS | 10° / 1° | course to the tuned VOR (MSFS) |

- HDG, NAV, ALT and VS also bring up their tool, so the knobs are ready for the bug.

Double-tap key 5 again to go back. A mode an aircraft doesn't have (FLC in a KAP 140, say) does nothing.

## Lighting (key 1)

Hold key 1 (or double-tap to stay) for the RGB layer: the knobs change the pad's lighting instead of the sim.

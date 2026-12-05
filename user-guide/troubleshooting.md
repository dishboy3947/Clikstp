# Troubleshooting

Start with the **Log** on [the CLIKSTP page](clikstp-page.md), or the daily log in `%APPDATA%\CLIKSTP\logs\`
(tray menu → **Open config folder**). CLIKSTP says there what it found and what it couldn't do.

## The pad

**The page's Pad light stays off.**
: Check the pad runs the CLIKSTP firmware ([Install](install.md#the-pads-firmware)): its screen shows the stock layer
display until CLIKSTP connects. Unplug it and plug it back in; CLIKSTP picks it up again by itself.

**The knobs change the pad's colours.**
: The RGB layer is latched: double-tap key 1.

**The big knob only offers HDG, ALT, VS and courses.**
: The FD layer is on (**FD** on the screen): double-tap key 5.

## MSFS 2024

**The Sim light stays off.**
: CLIKSTP looks for MSFS every few seconds once the sim is up. If the log says SimConnect is missing, reinstall
CLIKSTP.

**The Bridge light stays off, and some keys (CLR, GTN buttons) do nothing.**
: The WASM bridge isn't in the sim. Close MSFS and use **Start menu → CLIKSTP → Set up MSFS add-ons**, which says what
it did. If you use an add-on manager, check it has the bridge enabled.

**A GPS tool is missing.**
: The tool appears only while that unit is fitted and switched on; some aircraft let you swap GPS units on a tablet.
The page's _GPS units in this aircraft_ shows what CLIKSTP found. [Avionics](reference/avionics.md) lists what's known.

**Setup said MSFS 2024 wasn't found.**
: Start the sim once and close it, then **Set up MSFS add-ons**. What setup did is in `logs\setup.log`.

## X-Plane 12

**The Sim light stays off.**
: In X-Plane, **Settings → Network → Disable Incoming Traffic** must be off. X-Plane 12.1.4 or later is needed.

**No CLIKSTP in the Plugins menu.**
: Run setup again and tick _Install the CLIKSTP panel plugin in X-Plane 12_, with X-Plane closed.

## Phones

**The phone can't open the page.**
: Tick _Let phones and tablets use this page_, use the address the page shows, and check Windows Firewall allows
CLIKSTP on private networks (and that your Wi-Fi is set as a private network AND your device is on the same network).

## Still stuck?

Open an issue on the project's GitHub page with what you did, what happened, and any pertinent log files.

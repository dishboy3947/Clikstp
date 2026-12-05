# The CLIKSTP page

Click CLIKSTP's icon by the clock (or **Open CLIKSTP** in its menu) to open the page in your browser. It's served by
a locally hosted web server on computer as part of the application. Reach it by clicking on the icon in the tray or by navigating to `http://127.0.0.1:8780/`.

## At the top

- **App, Sim, Pad, Bridge** light up when CLIKSTP, the sim, the pad and (in MSFS) the WASM bridge are connected.
- **The pad**: its screen, and buttons for the knobs. Hold a + or − button to keep turning.
- **Aircraft** and **Keys drive**: the loaded aircraft and the GPS the keys press.

## Tools

The big knob visits the tools shown here, in this order, skipping any the aircraft doesn't have.

- There's a tab per sim and layer (_Normal_ and _FD layer_). While a sim runs, only its tabs show.
- **Drag** a tool (or use its arrows) to reorder it; **untick** it to hide it from the big knob.
- **New tool** and a tool's edit button open the editor. **Use the shipped order** puts the order back.
- Changes are saved in your own `tools.json` and apply at once. See [Customizing](customizing.md).

## Settings on the page

- **Sims you fly**: untick a sim you don't have. Its tools are hidden and CLIKSTP stops looking for it.
- **Sound**: a tone when the tool changes, speaking the tool's name, speaking the new active frequency when a radio
  swaps, speaking the standby frequency as you tune it. **Mute** turns them all off.
- **Phones on this network**: see below.

Everything else is in `settings.json`: [Settings](reference/settings.md).

## Phones and tablets

Tick **Let phones and tablets use this page**, then open the address the page shows on a phone on the same Wi-Fi.
The phone gets the pad's screen, picks tools, turns the knobs and can reorder tools; adding, editing or hiding tools and
changing settings stay on the computer. The first time, Windows asks whether to let CLIKSTP through its firewall:
allow it on **private networks only**.

ALL OF THE TRAFFIC STAYS ON YOUR NETWORK. I do not have any intentions of monetizing or collecting usage metrics ever.

## In the sim

- **MSFS 2024**: the CLIKSTP toolbar panel (in the sim's toolbar) shows the same page inside the sim.
- **X-Plane 12**: the CLIKSTP plugin's window (**Plugins → CLIKSTP → Show panel**).

## Explorer

**Open Explorer** (tray menu) is for building your own tools: send any action once to see what it does, watch
variables live, and see what changed in the cockpit in the last ten seconds.

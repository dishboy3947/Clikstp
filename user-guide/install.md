# Install

## The pad's firmware

The KB16 needs the CLIKSTP firmware, which sends the knobs and keys to the app and shows the selected tool on the pad's
screen. Flashing it replaces the pad's VIA/Vial firmware (you can flash the stock firmware back later).

1. Get the firmware: `firmware\` in the CLIKSTP install folder (when the release includes it), or build it from the
   repository's `firmware` folder.
2. Put the pad in its bootloader: hold the top-left key while plugging it in, then let go after a moment. (Once the
   CLIKSTP firmware runs, hold keys 13 and 16 for 3 seconds instead.)
3. Flash the `.bin` with [QMK Toolbox](https://qmk.fm/toolbox).

After the DOIO logo the screen shows the stock layer display until CLIKSTP runs; then it shows the selected tool.

## The app

1. Download `CLIKSTP-<version>-setup.exe` from the project's releases and run it. It installs for your Windows user
   only, without administrator rights, in `%LOCALAPPDATA%\Programs\CLIKSTP`.
   - The WASM bridge, MSFS 2024 Toolbar panel, and X-Plane 12 Plugin are all packaged in the installer.
2. **MSFS 2024 add-ons.** Setup asks where to put them:
   - **In MSFS 2024's Community folder** (recommended). Setup finds it from the sim's own settings, for the Steam and
     the Microsoft Store versions.
   - **In a folder you choose**, if you manage add-ons with a program such as MSFS Addons Linker. Point the program
     at that folder.
   - **Don't install them**, if you only fly X-Plane.
3. **Options:**
   - _Install the CLIKSTP panel plugin in X-Plane 12_ (offered when X-Plane 12 is installed).
   - _Start CLIKSTP when MSFS 2024 starts_: MSFS starts it for you (if it's already running, nothing happens).
   - _Start CLIKSTP when I sign in to Windows_: the same as the tray menu's _Start with Windows_.
4. Close the sims before setup copies the add-ons; if one is running, setup asks you to close it and retry.
5. At the end, start CLIKSTP. Its icon appears by the clock; click it to open [the CLIKSTP page](clikstp-page.md).

!!! tip "MSFS hasn't been started yet?"
The sim makes its settings file on its first start, so setup can't find it before then. Start MSFS once, close it,
then use **Start menu → CLIKSTP → Set up MSFS add-ons**.

### What gets installed

| What                                              | Where                                          | GitHub Repo                                                                                         |
| ------------------------------------------------- | ---------------------------------------------- | --------------------------------------------------------------------------------------------------- |
| The app (with everything it needs)                | `%LOCALAPPDATA%\Programs\CLIKSTP`              | https://github.com/dishboy3947/Clikstp                                                              |
| The WASM bridge and toolbar panel                 | MSFS's Community folder, or your chosen folder | https://github.com/dishboy3947/clikstp-wasm and https://github.com/dishboy3947/clikstp-msfs24-panel |
| The panel plugin                                  | `X-Plane 12\Resources\plugins\CLIKSTP`         | https://github.com/dishboy3947/clikstp-xplane-panel                                                 |
| Your settings, tools and logs (made on first run) | `%APPDATA%\CLIKSTP`                            | N/A                                                                                                 |

### Updating

Run the new setup. It asks whether to remove the installed version first:

- **No** updates it in place and keeps your choices. This is the usual answer.
- **Yes** removes the old version, its add-ons and plugin first (and, if you say so, your settings), then installs
  fresh.

After an update, CLIKSTP brings newer MSFS add-ons into the sim the next time it starts with MSFS closed.

### Uninstalling

**Settings → Apps → CLIKSTP → Uninstall** removes the app, exactly the add-ons and plugin setup installed, and the
start-with-MSFS entry, then asks whether to delete your settings and tools.

## X-Plane 12

Nothing else to install for the knobs: CLIKSTP uses X-Plane's own web API. In X-Plane, **Settings → Network → Disable
Incoming Traffic** must be **off**. The panel plugin is optional: it shows the pad's screen and tools in a window inside
X-Plane (**Plugins → CLIKSTP → Show panel**).

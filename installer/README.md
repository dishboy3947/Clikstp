# Building a release

On Windows, from the repository folder:

```powershell
.\installer\build-release.ps1 -Version 0.9.0 -Bridge C:\Downloads\clikstp-bridge.zip `
    -XPlanePlugin C:\Downloads\ClikstpPanel_v0.2.0_win.zip -Firmware C:\qmk\doio_kb16_rev2_clikstp.bin
```

It writes to `artifacts\`:

- `CLIKSTP-0.9.0-setup.exe`: the installer
- `CLIKSTP-0.9.0-win-x64.zip`: the same files, for people who'd rather unzip (they run `CLIKSTP.exe --setup-msfs` once for the MSFS add-ons)
- `stage\`: what both contain

Needs the .NET 10 SDK, the MSFS 2024 SDK (for the two SimConnect DLLs, which the script checks are in the build) and
[Inno Setup](https://jrsoftware.org/isinfo.php) 7 (6.3 or later also works) (`-NoInstaller` skips it).

| Switch | What |
| --- | --- |
| `-Version` | `1.2.3`: the app's version, the installer's and the file names. |
| `-Bridge` | The WASM bridge package from the clikstp-wasm release: its folder (with `manifest.json`) or zip. Default: whatever is in `wasm\community-export\Community\`. `-NoBridge` leaves it out. |
| `-Panel` | The toolbar panel package. Default: `community-export\Community\clikstp-panel.zip`. |
| `-XPlanePlugin` | The X-Plane 12 panel plugin from the clikstp-xplane-panel release: `ClikstpPanel_v*_win.zip`, or its `CLIKSTP` folder. `-NoXPlane` leaves it out (and the installer then doesn't offer it). |
| `-Firmware` | The pad's `.bin`. Optional. It's GPL, so the script puts its licence, the keymap source and a `SOURCE.txt` saying where the full source is beside it. |
| `-SourceUrl` | The repository named in `SOURCE.txt`. |

## What's in a release

| In the install folder | |
| --- | --- |
| `CLIKSTP.exe`, `ClikstpRecon.exe` and the .NET 10 runtime | Self-contained: nothing else to install. |
| `SimConnect.dll`, `Microsoft.FlightSimulator.SimConnect.dll` | From the MSFS 2024 SDK, unmodified ([THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md)). |
| `defaults\` | The shipped settings, tools and avionics catalog, copied to `%APPDATA%\CLIKSTP` on first run. |
| `msfs\` | The MSFS add-on packages (bridge, toolbar panel), which setup copies into the sim. |
| `xplane\CLIKSTP\` | The X-Plane 12 panel plugin, which setup copies into X-Plane. |
| `LICENSE.txt`, `THIRD-PARTY-NOTICES.md`, `licenses\` | CLIKSTP's MIT licence, the notices, Apache-2.0 (HidSharp), and .NET's licence and notices (`licenses\dotnet\`). |
| `firmware\` | The pad's firmware, when built with `-Firmware`. |

## What the installer does

Per user, without administrator rights: the app goes in `%LOCALAPPDATA%\Programs\CLIKSTP`, because what it changes (the
sim's exe.xml and Community folder, Start with Windows, `%APPDATA%\CLIKSTP`) all belongs to the person installing it.

1. Asks where the MSFS 2024 add-ons go: the sim's **Community** folder (found from `InstalledPackagesPath` in
   UserCfg.opt, for the Steam and the Microsoft Store editions), **a
   folder you choose** (for an add-on manager such as MSFS Addons Linker), or **not at all** (X-Plane only). An update
   remembers the answer.
2. Tasks: **install the panel plugin in X-Plane 12** (offered when X-Plane 12 is installed: each install listed in
   `%LOCALAPPDATA%\x-plane_install_12.txt` gets `Resources\plugins\CLIKSTP`; an update keeps your `panel.ini`),
   **start CLIKSTP when MSFS 2024 starts** (an exe.xml entry, `CLIKSTP.exe --from-sim`, which does nothing when
   CLIKSTP already runs), **start with Windows** (the same Run value as the tray menu's), a desktop icon.
3. Copies the files, then runs `CLIKSTP.exe --setup-msfs`: each package is copied in whole, replacing a copy of another
   version (so no old file stays behind); exe.xml gets only CLIKSTP's own entry, with everyone else's left as they
   were and a backup of the file as it was (`exe.xml.clikstp-backup`). Nothing is changed while the sim runs: setup
   asks you to close it and retry. What it did goes in `%APPDATA%\CLIKSTP\logs\setup.log`.
4. Offers to start CLIKSTP.

After an update the app itself replaces older add-on copies when it starts (never while the sim runs), so a new
version's panel or bridge arrives even if the add-ons were set up long ago.

Start menu: **CLIKSTP**, and **Set up MSFS add-ons** (`--setup-msfs`: for after the sim's first start, a moved
Community folder, or to put them back), which says what it did.

Uninstall stops CLIKSTP, removes exactly the packages and plugin setup installed (recorded in
`%APPDATA%\CLIKSTP\msfs-addons.json` and `xplane-plugin.json`; a folder you chose for the add-ons goes too once
empty) and CLIKSTP's exe.xml entry, turns off Start with Windows, and asks whether to delete your settings and tools.

**Running setup again** over an installed copy first asks whether to remove it: **Yes** takes away its MSFS add-ons,
X-Plane plugin and exe.xml entry (asking you to close a running sim), runs its uninstaller quietly, deletes what's left
of its program folder (only a folder named CLIKSTP), optionally deletes your settings, then installs fresh; **No**
updates it in place, keeping your earlier choices; **Cancel** quits. A silent setup (`/SILENT`) always updates.

## The setup commands

```
CLIKSTP.exe --setup-msfs [--start-with-sim | --no-start-with-sim] [--addons DIR | --addons community] [--quiet]
CLIKSTP.exe --remove-msfs [--quiet]
CLIKSTP.exe --setup-xplane | --remove-xplane [--quiet]
```

Without `--addons` it keeps the last choice; without either start switch exe.xml is left as it is. Exit codes: 0 done,
1 something failed, 2 the sim is running, 3 the sim wasn't found (no UserCfg.opt, or no x-plane_install_12.txt).

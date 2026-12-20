# Third-party notices

CLIKSTP is MIT-licensed ([LICENSE](LICENSE)), except the pad firmware in [firmware/](firmware/), which is
GPL-2.0-or-later ([firmware/README-LICENSE.md](firmware/README-LICENSE.md)). It uses or works with the following.

## Shipped with the app

| Component | Licence | Notes |
|---|---|---|
| [HIDSharp](https://www.zer7.com/software/hidsharp) 2.1.0, Copyright 2010-2019 James F. Bellinger | Apache-2.0 | Talks to the pad over USB. Licence text: [licenses/Apache-2.0.txt](licenses/Apache-2.0.txt). |
| .NET 10 runtime and ASP.NET Core (in a self-contained build) | MIT | Copyright .NET Foundation and Contributors. A self-contained build must also include the runtime's own licence and notices: `LICENSE.txt` and `ThirdPartyNotices.txt` from the .NET install folder, which `installer\build-release.ps1` puts in the release's `licenses\dotnet\`. |

Test-only packages (xUnit and its runners, Apache-2.0) are not shipped.

## Shipped with the app, not in the source: SimConnect

CLIKSTP talks to Microsoft Flight Simulator 2024 through SimConnect. Its two files, `SimConnect.dll` and
`Microsoft.FlightSimulator.SimConnect.dll` (Copyright Microsoft Corporation), come from the **MSFS 2024 SDK** and are
under Microsoft's SDK licence, not CLIKSTP's. That licence lets "distributable code" be handed out without listing
which files that covers. As Little Navmap and most MSFS tools do, CLIKSTP's binary releases (the installer and release
zips) include both files, unmodified, next to the app, so users don't need the SDK. They are not part of the source:
never committed to the repository or put in a source zip (see `.gitignore`); building on Windows takes them from your
own SDK. Microsoft's notices in them are left as they are.

A user's own SDK can stand in for them (`msfs.simConnect` in settings.json, or the SDK in its usual place). If
Microsoft ever says these files may not be redistributed, drop them from the release and the app falls back to the
SDK.

## Built with the MSFS 2024 SDK

The WASM bridge (`clikstp-bridge`) and the toolbar panel are MSFS add-ons built with the MSFS 2024 SDK, the use its
licence is for. Their own source is MIT. The compiled bridge links the SDK's libraries, so it is handed out as an MSFS
add-on, under that licence's terms (among them: no suggestion that Microsoft endorses or supports CLIKSTP).

## Separate projects

The WASM bridge ([clikstp-wasm](https://github.com/dishboy3947/clikstp-wasm)) and the X-Plane panel plugin live in
their own repositories, each with its own licence file. The plugin uses [Dear ImGui](https://github.com/ocornut/imgui)
(MIT) and the X-Plane SDK (under its own licence: include it with the plugin).

## Trademarks

Microsoft Flight Simulator is a trademark of Microsoft Corporation. X-Plane is a trademark of Laminar Research. DOIO is
a trademark of its owner. CLIKSTP is not affiliated with, endorsed or supported by any of them.

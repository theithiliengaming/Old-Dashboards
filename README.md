# Interstellar Dashes

Old-school car and truck dashboards for Star Citizen, driven by the game's own telemetry. Working gauges, warning lamps, an odometer, a backlight and an engine you can hear. Put one on a spare monitor, a touchscreen strip, or along the bottom of the game.

**Dashes so far:** Nineties Diesel Pickup, Seventies Pickup, Eighties Sport Coupe. Each can be shown as a stock dash, with ship labels, or as flight controls with an artificial horizon.

## Download

Builds are under **Actions**: open the newest green `build` run and scroll to **Artifacts** (you need to be signed in to GitHub).

| Artifact | What it is |
| --- | --- |
| `Interstellar-Dashes` | The Windows app on its own. Unzip it and run `Interstellar-Dashes.exe`. |
| `Uplink-with-Dashes` | Interstellar Uplink (Co-Driver) with the Dashes plugin built in. |

Windows may warn that the publisher is unknown, because the app isn't signed yet.

## Connect it to the game

1. In Star Citizen: Options > Comms, FOIP, VR & Head Tracking. Set **Game Telemetry** to Yes, then click **Game Telemetry Passphrase** to copy it.
2. In the app, open the settings and paste the passphrase.

In Uplink, use its Telemetry tab to connect, then switch **Dashes** on under Plugins. It's off until you do.

## Hotkeys

These work while you're in the game, and only change the dash. They never touch the game or its controls. Change them, or switch them off, in the dash's settings under Hotkeys.

| Keys | What they do |
| --- | --- |
| Ctrl+Alt+F8 | SELECT: steps the display through odometer, trip, speed, height, heading, quantum time, countermeasures and quantum distance |
| Ctrl+Alt+F7 | RESET: zeroes the trip |
| Ctrl+Alt+F9 | LIGHTS |
| Ctrl+Alt+F10 | DIMMER |
| Ctrl+Alt+F11 | Engine sound on or off |
| Ctrl+Alt+F6 | Next dash |
| Ctrl+Alt+F5 | Show or hide the dash |

In the browser version, F7 to F11 with Ctrl+Alt work only while the dash's own window has focus.

## What's here

| Folder | What it holds |
| --- | --- |
| `src/Uplink.Dashes` | The dashes, gauges, engine and sound. How to add a dash: [Library/README.md](src/Uplink.Dashes/Library/README.md) |
| `src/Uplink.Dashes.Views` | Draws them on screen |
| `src/Uplink.Dashes.App` | The Windows app |
| `src/Uplink.Telemetry` | Reads the game's telemetry. Copied from Co-Driver |
| `uplink-plugin` | Adds the dashes to Uplink. See [its README](uplink-plugin/README.md) |
| `web` | The browser version. Run `START.bat` (needs Node.js), or open `index.html` for a demo |
| `sound-lab` | The Engine Sound Lab, for making engine sounds |
| `tests` | Checks for every dash, the engine and the sound |

## Build it yourself

With the .NET 10 SDK:

```
dotnet run --project tests/Uplink.DashChecks -c Release
dotnet publish src/Uplink.Dashes.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o release/Interstellar-Dashes
```

See [NOTICE.md](NOTICE.md) for the unofficial notice, your data and credits. No licence has been chosen yet, so all rights are reserved for now.

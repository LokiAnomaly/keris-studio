# Keris Studio

Settings software for the ASUS ROG Keris AimPoint mouse, built with [Avalonia](https://avaloniaui.net/). Windows only.

Project page: https://github.com/LokiAnomaly/keris-studio

Keris Studio is not affiliated with or endorsed by ASUS.

## Features

| Page | What it does |
|---|---|
| Overview | Connection, firmware, profile, battery, DPI stages, performance, lighting and button assignments (read only) |
| Performance | Polling rate, lift-off distance, angle snapping, angle tuning |
| DPI | DPI and color for each of the 4 stages (100 to 36000, steps of 50) |
| Lighting | Effect, brightness, color |
| Power | Sleep timer, low battery alert |
| About | Version, project link, licenses |

Buttons cannot be remapped.

## Use

1. Connect the mouse by USB cable or through the Omni Receiver.
2. Close Armoury Crate.
3. Start `Keris-Studio.exe`.

**Apply** sends only what you changed and reads it back. **Save to mouse** stores the current settings in the mouse. **Refresh** reads the mouse again and discards unapplied edits.

The write commands were captured from Armoury Crate. Use at your own risk.

## Troubleshooting

- *No mouse or Omni Receiver found*: check the cable or dongle.
- *Unexpected reply* or *Could not open the device*: move the mouse to wake it, close Armoury Crate and retry.

## Build

Needs the .NET 11 SDK.

```
build.cmd
```

The output is in `publish\`. It needs the .NET Runtime on the PC that runs it. For a standalone build:

```
dotnet publish KerisStudio.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

## License

GPL-3.0, see [LICENSE](LICENSE). Third-party licenses are in [THIRD-PARTY-LICENSES.txt](THIRD-PARTY-LICENSES.txt).

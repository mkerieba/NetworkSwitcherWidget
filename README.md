# Network Switcher Widget

A floating, always-on-top Windows widget that shows live network information and lets you switch between gateways in one click.

![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11-5AA0FF)
![.NET](https://img.shields.io/badge/.NET-8.0-512BD4)
![Version](https://img.shields.io/badge/version-1.1.0-4ADE80)

## Features

- PC name, active network card, local IP, **public (WAN) IP** and gateway in use.
- Live download/upload graphs with matching colour-coded counters.
- One-click gateway switching (Automatic/DHCP or configured static gateways).
- Change the PC's static IPv4 address from the widget.
- Gateway manager (names + IPs) and **Run at Windows startup** in Settings.
- Four languages: English, العربية (RTL), Français, Deutsch.
- **Built-in updater** that follows this repository's GitHub Releases.
- Production installer for `C:\Program Files\NetworkSwitcherWidget`.

## Requirements

- Windows 10/11 (x64)
- Administrator rights (the widget changes routes and IP addresses)

## Installation

Download the latest `NetworkSwitcherWidget-Setup-X.Y.Z.exe` from the
[Releases](https://github.com/mkerieba/NetworkSwitcherWidget/releases/latest) page and run it.

## Build from source

```powershell
dotnet build -c Release
dotnet publish -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
& "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" installer.iss
```

The installer is written to `installer\NetworkSwitcherWidget-Setup-<version>.exe`.

## Automatic updates

On launch (and every 6 hours) the widget queries the latest GitHub release:

```
GET https://api.github.com/repos/mkerieba/NetworkSwitcherWidget/releases/latest
```

If the release tag (`vMAJOR.MINOR.PATCH`) is newer than the running build, a banner
appears with an **Update** button. Clicking it downloads the release's installer to
`%TEMP%`, runs it silently, and the installer closes and restarts the widget after
upgrading.

> The repository and its release assets must stay **public** for update checks to
> work without embedding credentials in the app.

## Versioning standard

This project follows [Semantic Versioning](https://semver.org/):

| Change | Bump | Example |
| --- | --- | --- |
| Bug fix / small tweak | PATCH | `1.1.0` → `1.1.1` |
| New feature (backwards compatible) | MINOR | `1.1.1` → `1.2.0` |
| Breaking change | MAJOR | `1.2.0` → `2.0.0` |

Every release uses the tag `vX.Y.Z` and the asset
`NetworkSwitcherWidget-Setup-X.Y.Z.exe`. See [RELEASING.md](RELEASING.md) for the
complete checklist and the `release.ps1` helper.

## Credits

Designed & Developed By Eng. Mohamed Khairy

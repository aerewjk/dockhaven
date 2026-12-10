<div align="center">

<img src="docs/images/logo.png" alt="Dockhaven logo" width="160" />

# Dockhaven

**A frosted-glass dock, widget bar and Start launcher for Windows 11.**

Free · open source · no account · no telemetry

[![Build](https://github.com/tigrisloop/dockhaven/actions/workflows/build.yml/badge.svg)](https://github.com/tigrisloop/dockhaven/actions/workflows/build.yml)
[![Release](https://img.shields.io/github/v/release/tigrisloop/dockhaven?sort=semver)](https://github.com/tigrisloop/dockhaven/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
![Platform](https://img.shields.io/badge/platform-Windows%2011%20x64-0078D4)
![.NET](https://img.shields.io/badge/.NET-10-512BD4)
[![Stars](https://img.shields.io/github/stars/tigrisloop/dockhaven?style=flat)](https://github.com/tigrisloop/dockhaven/stargazers)
[![Issues](https://img.shields.io/github/issues/tigrisloop/dockhaven)](https://github.com/tigrisloop/dockhaven/issues)
[![PRs welcome](https://img.shields.io/badge/PRs-welcome-brightgreen.svg)](CONTRIBUTING.md)

[Download](https://github.com/tigrisloop/dockhaven/releases/latest) · [Features](#features) · [Install](#install) · [Build](#build-from-source) · [Security](SECURITY.md) · [Contributing](CONTRIBUTING.md)

<img src="docs/images/dock.png" alt="The Dockhaven dock with apps and widgets" width="760" />

</div>

**[Watch the 27-second launch film](docs/media/dockhaven-launch.mp4)**

## Why Dockhaven

Dockhaven replaces the Windows taskbar with a polished, macOS-style dock and puts the everyday widgets you need (music, weather, clock, battery, clipboard, notes, prayer times) inside it. It is a single self-contained app: no .NET install, no account, no telemetry.

## Features

### Dock
- Dock on any screen edge, with icon magnification, running-app indicators, window previews, a Genie minimize effect, drag-and-drop pinning and smart auto-hide.
- Can replace the Windows taskbar, keeps maximized windows above it, and scales the whole dock to fit the screen.
- A movable **Running apps** section keeps your pinned icons where you put them.
- Frosted-glass look over a still or **live (video) wallpaper**, light and dark themes, and a realistic effects layer (rain, snow, stars, fireflies, fireworks, confetti).
- Live wallpaper and decorative effects pause while a fullscreen app is in front and resume when you leave it.

### Widgets
Media player with synced lyrics, weather, clock and world clocks, battery, CPU / RAM / VRAM, volume and per-app volume, quick controls, calendar, to-do, notes, clipboard history with OCR, timers, file shelf, virtual desktops, notification centre and more. **Network Drives** lists mapped network drives. **Eject USB** appears when the widget is enabled and Dockhaven detects an ejectable USB drive. Widgets live in the dock or a top bar.

### Start launcher
The taller launcher gives you a pinned-app grid, app search, quick shortcuts and a recent-apps view you can enable in Settings.

**Quick Search** (`Alt+Shift+Space`) finds apps, files and Windows actions such as Device Manager, Bluetooth and Display settings. It also handles calculations.

### Files preview

Select a file in Dockhaven Files and press Space to preview supported images, plain text, the first page of a PDF, or audio and video. Use the arrow keys to move between files and Esc to close the preview. Media playback starts when you select **Play**.

### Alt+Tab switcher
Choose **Flip 3D**, **Cover Flow**, **Carousel**, or **Grid overview** in Alt+Tab settings. The switcher lists eligible windows, including minimized windows, and uses higher-resolution previews where Windows provides them. A quick tap jumps to the previous window. Use the arrow keys, Tab, mouse wheel or clicks to navigate, and Esc to cancel.

<p align="center">
  <img src="docs/images/switcher-flip.png" alt="Flip 3D" width="31%" />
  <img src="docs/images/switcher-coverflow.png" alt="Cover Flow" width="31%" />
  <img src="docs/images/switcher-carousel.png" alt="Carousel" width="31%" />
</p>

### Top island
An optional pill at the top of the screen with the clock, the song playing, notifications and battery. Point at it to open the player controls and the volume.

<p align="center">
  <img src="docs/images/island.png" alt="Top island" height="60" />
  <img src="docs/images/island-open.png" alt="Top island open" height="160" />
</p>

### Prayer times
Shia (Ja'fari / Leva Institute Qum, University of Tehran) and Sunni (Muslim World League, Umm al-Qura, Egyptian, ISNA, Karachi, with the Hanafi Asr option) methods, Hijri date, Qibla direction, reminders and an azan at Dhuhr and Maghrib.

### Everything else
- 13 languages: English, Arabic (RTL), Turkish, Spanish, French, German, Portuguese, Russian, Persian, Urdu, Hindi, Indonesian and Chinese. Languages other than English, Arabic and Turkish are machine translated; [corrections are welcome](CONTRIBUTING.md).
- The dock owns the volume keys, with its own volume card instead of the Windows pop-up.
- Weather from [Open-Meteo](https://open-meteo.com) with [MET Norway](https://api.met.no) as an automatic backup. No API key.
- Phone link: send files over your Wi-Fi with a QR code.
- Settings backup and restore, battery saver mode, and a **Recovery** tool that puts the Windows taskbar back if anything goes wrong.
- In-app update check ([see Updates](#updates)).

## Install

Download the self-contained installer from the [Releases page](https://github.com/tigrisloop/dockhaven/releases/latest). It installs for your Windows user account, adds Start menu shortcuts and an uninstaller, and can start with Windows.

**Requirements:** Windows 11, 64-bit.

> **SmartScreen:** the builds are not code-signed yet, so Windows may show "Windows protected your PC". Choose **More info → Run anyway**. You can verify a download against the SHA-256 checksums that GitHub shows for each release asset, or build from source.

On a fresh profile the installer offers to replace the Windows taskbar. You can change it any time under **Settings → App options → Replace the Windows taskbar**. To restore the Windows taskbar manually, run **Dockhaven Recovery**.

### Updates

Installed copies check GitHub for a newer release after startup and from **Settings → About Dockhaven → Check for updates**. Dockhaven asks before downloading, verifies the installer's SHA-256, then closes and runs it. Update a locally built portable copy by replacing its files while Dockhaven is closed.

## Built with

| | |
| --- | --- |
| Language | **C#** (nullable reference types on) and **XAML** |
| UI framework | **WPF** on **.NET 10** (`net10.0-windows`), Windows 11 x64 |
| Windows integration | Win32 / DWM interop (P/Invoke), Windows media sessions, WMI |
| Libraries | [Microsoft.Web.WebView2](https://www.nuget.org/packages/Microsoft.Web.WebView2) (live wallpaper), [System.Management](https://www.nuget.org/packages/System.Management), [QRCoder](https://www.nuget.org/packages/QRCoder) |
| Packaging | [Inno Setup 6](https://jrsoftware.org/isinfo.php) installer, self-contained single-file publish |
| Tooling | GitHub Actions (build, CodeQL, release), Python helper scripts in `tools/` for translations |

## Build from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) on Windows.

```powershell
dotnet build -c Release
dotnet publish -c Release -p:PublishProfile=WindowsPortable    # self-contained single file
dotnet publish -c Release -p:PublishProfile=WindowsLightweight # needs the .NET 10 Desktop Runtime
```

Build the installer with [Inno Setup 6](https://jrsoftware.org/isinfo.php):

```powershell
ISCC.exe /DAppVersion=1.0.6 "/DSourceDir=<publish folder>" "/DOutDir=<output folder>" installer\Dockhaven.iss
```

### Tests

The app has a built-in end-to-end check that opens real windows (leave the mouse alone while it runs):

```powershell
Start-Process .\Dockhaven.exe -ArgumentList '--check "C:\Temp\dockhaven-check.txt"' -Wait
```

The report ends with `PASS all checks` when everything works. Some checks need an internet connection.

### Releasing

Set the version in `Dockhaven.csproj`, commit, then tag and push:

```powershell
git tag v1.0.0
git push origin v1.0.0
```

The [release workflow](.github/workflows/release.yml) compiles the installer from the self-contained build, runs the updater checks, and uploads the installer to GitHub Releases. For a local portable copy, keep `Dockhaven.exe` and `Dockhaven Recovery.exe` together from the same build.

## Privacy and security

- Settings live in `%LOCALAPPDATA%\Dockhaven`. There is **no telemetry** and no account.
- The optional **AI limits** widget is off until you allow it in Settings. When on, it only *reads* Claude Code's and OpenCode's local sign-in files and sends that key to its own provider. It never writes to those files.
- Shared backups are treated as untrusted: restoring one drops scripts, network programs and command lines from shortcuts, and a backup you export leaves out your note text and calendar link.
- Phone link only accepts connections from your local network, and files sent from a phone that look like programs get `.txt` added.
- Network requests: Open-Meteo, MET Norway and Aladhan (weather and prayer times for the city you choose), place-name lookup, and GitHub (update checks).
- Found a vulnerability? Please read [SECURITY.md](SECURITY.md) and report it privately.

## The Shia azan

Dockhaven ships a CC0 (public domain) azan recording. If you have a Shia azan recording you have the right to use, copy it to `%LOCALAPPDATA%\Dockhaven\azan-shia.mp3` and Dockhaven plays it for the Shia methods.

## Logo

The Dockhaven mark is a continuous-corner (squircle) app icon: a glass dock with the middle icon magnified, the same motion the app is known for. Its gradient (blue `#6FB8FF`, violet `#7C5CF2`, pink `#F0629E`) is the app's accent palette. It is original artwork released under the project's MIT licence.

<p align="center">
  <img src="docs/images/logo.png" alt="Dockhaven logo, 1024 px" width="140" />
</p>

Source files: [`docs/images/logo.svg`](docs/images/logo.svg) (vector), [`docs/images/logo.png`](docs/images/logo.png) (1024 px) and [`Assets/Dockhaven.ico`](Assets/Dockhaven.ico) (16 to 256 px, used by the app and installer).

## Contributing

Dockhaven is built in the open and **everyone is welcome to help**, with or without code.

- **Try it and report what you find.** Different monitors, scaling and languages are the most useful tests.
- **Fix a translation.** Ten languages are machine translated and need a native speaker. Editing one JSON file on GitHub is enough.
- **Pick a starter task.** See [good first issue](https://github.com/tigrisloop/dockhaven/labels/good%20first%20issue) and [help wanted](https://github.com/tigrisloop/dockhaven/labels/help%20wanted).
- **Ask or share ideas** in [Discussions](https://github.com/tigrisloop/dockhaven/discussions).
- **Star the repo** and tell a friend: it helps other people find Dockhaven.

Read [CONTRIBUTING.md](CONTRIBUTING.md) to get set up in a few minutes, and [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) for a map of the code. Please follow the [Code of Conduct](CODE_OF_CONDUCT.md).

## License

[MIT](LICENSE). Copyright (c) 2026 Created by **Abbas Abdulkareem - IT Engineer and Vibe Coder**. Third-party material is listed in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

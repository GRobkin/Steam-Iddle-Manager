# Steam Idle Manager

[Español](README.md) · **English** · [Português](README.pt-BR.md)

[![Version](https://img.shields.io/github/v/release/GRobkin/Steam-Iddle-Manager?label=version)](https://github.com/GRobkin/Steam-Iddle-Manager/releases/latest)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-0078D6)](https://github.com/GRobkin/Steam-Iddle-Manager/releases/latest)
[![.NET](https://img.shields.io/badge/.NET-8-512BD4)](https://dotnet.microsoft.com/)
[![Status](https://img.shields.io/badge/status-early%20version-orange)](#early-version-notice)
[![License](https://img.shields.io/badge/license-MIT-green)](LICENSE)
[![Downloads](https://img.shields.io/github/downloads/GRobkin/Steam-Iddle-Manager/total?label=downloads)](https://github.com/GRobkin/Steam-Iddle-Manager/releases)

A Windows program that plays your Steam games without opening them (idling), to add playtime and get trading card drops. It can also hide or show what you're playing on your profile.

**[⬇ Download SteamIdleManager.exe](https://github.com/GRobkin/Steam-Iddle-Manager/releases/latest/download/SteamIdleManager.exe)** (Windows 10/11, 64-bit, no installation needed)

<!-- screenshot -->

## What it does

- Adds playtime to the games you choose, without installing or opening them.
- Collects the trading cards you have left, one game at a time, which is how Steam drops them.
- Available in Spanish, English and Portuguese.
- Hides or shows "Game details" and "Playtime" on your profile, without touching the rest of your privacy settings.
- Connects straight to Steam as just another client. It doesn't use `steam_api.dll` and doesn't need the game installed.

## Download

1. Download [`SteamIdleManager.exe`](https://github.com/GRobkin/Steam-Iddle-Manager/releases/latest/download/SteamIdleManager.exe) from the latest version. Older versions are in [Releases](https://github.com/GRobkin/Steam-Iddle-Manager/releases).
2. Save it in a folder you can write to, such as the Desktop or a folder of your own (not `Program Files`). The program saves your session and language there.
3. Open it. Nothing to install.

Requirements: 64-bit Windows 10 or 11. The `.exe` is about 71 MB and includes everything it needs: you don't need .NET, Steam running, or the games installed.

### If Windows shows "Windows protected your PC"

This is expected: the `.exe` isn't digitally signed (the certificate costs money) and it's a new program, so Windows SmartScreen doesn't know it yet. To open it, click **More info** and then **Run anyway**. It only happens the first time.

For the same reason, some antivirus programs may flag it as suspicious. The full source code is in this repository so anyone can review it, or build it themselves (see [Building from source](#building-from-source)).

The first launch may take a few extra seconds while it unpacks some internal files. After that it opens normally.

## Usage

### Signing in

There are two ways:

- **Username, password and Steam Guard.** After the password, enter the code shown in the Steam mobile app or the one sent to your email. If it's wrong, the program tells you and asks for another one.
- **QR code.** Scan the QR code with the Steam mobile app. No password needed. If the code expires, a new one is generated automatically.

The **Remember me** box is checked by default. With it on, you won't be asked to sign in every time you open the program.

### Privacy

With **Hide my game**, others see you as Online, but not what you're playing or your playtime. **Show (public)** makes it visible again. The program only changes "Game details" and "Playtime".

### Idling games

The table shows your library with these columns:

| Column | What it shows | Sorting |
|---|---|---|
| (checkbox) | Selects the game for idling. Clicking anywhere on the row also selects it. | |
| Icon | Game icon | |
| GAME | Name | A-Z on first click |
| APPID | Steam app number | |
| HOURS | Total playtime | Highest first on first click |
| CARDS | Card drops left | Highest first on first click |
| STATUS | Running or Stopped | |

Click a column header to sort. Click again to reverse the order.

Main buttons:

- **Select all** and **Clear selection**.
- **Start**: starts the selected games.
- **Stop**: stops idling.
- **Start card drops only**: handles only the games with card drops left, in two steps:
  1. Games with less than 3 hours run together (up to 32) to build up playtime, because many accounts don't get cards from a game before that.
  2. Games with 3 hours or more run one at a time, because Steam barely drops cards when several games run at once.

  When a game runs out of cards, it moves on to the next one. When none are left, it stops on its own.
- **Refresh**: reloads games, playtime and cards.

Cards update on their own every 10 minutes, and also when Steam reports something new in your inventory, so a dropped card shows up within seconds.

The search box filters by name or AppID.

The status bar shows the connection to Steam, what idling is doing, and how many card drops are left.

### Language

The globe button at the top right switches between Spanish, English and Portuguese instantly. The first time, it uses your Windows language. Your choice is saved in `settings.json`, next to the `.exe`.

## Limits and notes

- Steam accepts **up to 32 games at once**. If you select more, the first 32 are started.
- You can only "play" from one place at a time. If you open a game on another PC, idling pauses on its own and resumes when you close that game.
- The **–** button sends the program to the system tray, next to the clock, and idling keeps going. Click the icon to open it again. The **✕** closes the program completely (it asks first) and stops idling.
- Card drops are read from Steam's badges page, because there's no API for it. If Steam changes that page, this part may stop working.

## Security and data

- Your password is sent only to Steam's servers. The program doesn't store it.
- With **Remember me** on, a token is saved in `sesion.dat`, next to the `.exe`. The file is encrypted with Windows DPAPI: only your Windows user, on that PC, can read it.
- **Sign out** deletes that file.
- Don't share `sesion.dat`: it gives access to your account. Don't upload it anywhere.
- The code is open so anyone can review it.

## Early version notice

This is version 0.1.0, the first one. It hasn't been tested thoroughly with real accounts yet, so it may have bugs. If you try it and find a problem, report it in [Issues](https://github.com/GRobkin/Steam-Iddle-Manager/issues).

## Disclaimer

Unofficial project. Not affiliated with Valve or Steam. Use it at your own risk.

## Building from source

You need the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0). From the repo root:

```bat
dotnet publish src\SteamIdle.App\SteamIdle.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o dist
```

The executable ends up in the `dist` folder.

## Project structure

| Folder | Contents |
|---|---|
| `src/SteamIdle.Core` | Engine with no UI: Steam connection, sign-in, idling, cards and privacy. Designed to run later without a window, on a server. |
| `src/SteamIdle.App` | WPF graphical interface. Uses the engine from `SteamIdle.Core`. |

Main dependencies: [SteamKit2](https://github.com/SteamRE/SteamKit) (Steam connection) and [QRCoder](https://github.com/codebude/QRCoder) (QR code generation).

## Roadmap

- Console mode, to run it without a window on a server.
- Option to start with Windows.

## License

[MIT](LICENSE): you can use, copy, modify and share the code, including in other projects, as long as you keep the copyright notice and the license.

The `.exe` bundles third-party libraries under their own licenses, including SteamKit2 (LGPL-2.1). Details in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

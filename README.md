# HolicBox

**Song requests for Twitch, straight into your Spotify queue.** Viewers spend channel points or type `!sr artist title`; the song lands in your queue. If a request fails, the points go back to the viewer.

One small Windows program. No Streamer.bot needed (but it works with it), no accounts besides your own Twitch and Spotify.

Made by [opeh](https://www.twitch.tv/opeh). The interface and the built-in guide are in English and Polish.

## Features

- Channel point reward and/or `!sr` chat command
- Failed or refused requests refund the points automatically
- Your playlist keeps playing; viewer songs play next, in order, then the playlist continues
- Limits: song length, songs per person, blocked words, no explicit songs
- Queue panel you can add to OBS as a custom browser dock
- Guided setup with screenshots (Spotify app, Twitch connection, OBS)
- Runs only on your computer (`127.0.0.1`); tokens are encrypted with Windows DPAPI

## Requirements

- Windows 10 or 11
- Spotify **Premium** (Spotify only allows queue control for Premium accounts)
- A Twitch channel (channel points need Affiliate or Partner; `!sr` works without them)

## Install

1. Download `HolicBox-Setup.exe` from the [Releases](../../releases) page and run it (no administrator rights needed).
2. Open HolicBox and follow the **Settings** checklist. It takes a few minutes:
   - create your own Spotify app (free) and paste its Client ID,
   - connect your Twitch channel (a short code you confirm on twitch.tv),
   - send a test request.
3. OBS: *Docks → Custom Browser Docks* → `http://127.0.0.1:3042/dok`

The full guide with screenshots is inside the program (**Help** tab).

## Build from source

Needs the .NET Framework 4 compiler that ships with Windows, and [Inno Setup 6](https://jrsoftware.org/isinfo.php) for the installer.

```powershell
powershell -ExecutionPolicy Bypass -File buduj.ps1
```

Output: `dist\SongRequest.exe` and `dist\HolicBox-Setup.exe`.

Tests run against mock Spotify and Twitch servers (no accounts, no network):

```powershell
cd testy
node test.mjs
```

## Privacy and security

- Your Spotify Client ID is your own; there is no shared secret in this project. Spotify login uses PKCE.
- The Twitch connection uses a public client (device code flow). The Client ID in `src/Twitch.cs` is public by design.
- Data lives in `%APPDATA%\SongRequest\`. Nothing is sent anywhere except to Spotify, Twitch and GitHub.
- Update check: every 12 hours the program asks GitHub for the latest release and shows a banner if there is a newer one. It sends no data about you and never installs anything by itself. You can turn it off in the **Help** tab.

## License

[Apache License 2.0 with the Commons Clause](LICENSE). You may use, modify and share HolicBox for free, including on your own stream. You must keep the copyright notice and attribution to opeh ([NOTICE](NOTICE)). You may **not sell** it or a service built on it.

This is a hobby project, provided as is. Not affiliated with Twitch or Spotify.

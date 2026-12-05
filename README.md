# PitChief

**PL:** Towarzysz wyścigowy dla symulatorów (Assetto Corsa, Le Mans Ultimate) na Windows. Czyta dane z SimHub i daje
radio z własnym spotterem i inżynierem wyścigowym, analizę okrążeń, porównania z rywalami i własne głosy generowane
z próbki. Interfejs po polsku i angielsku.

**EN:** A sim-racing companion for Windows (Assetto Corsa, Le Mans Ultimate). It reads live data from SimHub and gives you
a radio with its own spotter and race engineer, lap analysis, comparisons with rivals and own voices generated from a
voice sample. The UI is in Polish and English.

## Features

- **Live view and standings:** the whole field, gaps, fuel strategy, flags and sectors, from SimHub's web API
  (SimHub Free at 10 Hz works; the paid licence gives 60 Hz).
- **Radio:** spotter calls and race engineer messages (fuel, gaps, position, laps, flags) from recorded phrase packs;
  nothing is synthesised while you drive.
- **Own voices:** make a voice from a short sample (Chatterbox, runs locally on an NVIDIA GPU, installed only after you
  agree to its size). Each voice can have its own phrases with speed and expression, and a chattiness level.
  Generation runs in the background, between sessions.
- **Voice packages:** share a generated voice as an encrypted `.pcvoice` file (never with the sample) and import one in
  another PitChief. Only share a voice with its owner's consent.
- **Laps and telemetry:** lap recording, sector comparison, optimal lap, track map with a computed racing line, coach.
- **Updates:** PitChief checks the GitHub releases of this repository and installs a newer version on request.

## Screenshots

Renders of the real pages with demo data (regenerate with `tools\screenshots\make.ps1`).

**Start:** the spotter and engineer switch, the active voice.
![Start](docs/screenshots/start.png)

**Live:** delta to the reference lap, the whole field with gaps, fuel and pit window, last lap analysis, track map.
![Live](docs/screenshots/live.png)

**Standings:** positions, gaps, sector times shaded by best and slower, tyres, class filter.
![Standings](docs/screenshots/standings.png)

**Telemetry:** sessions and laps, comparison of two laps on the racing line with the loss shown in red.
![Telemetry](docs/screenshots/telemetry.png)

**Settings → Voice:** radio options, the voice engine, built-in and own voices, voice packages.
![Settings, voice](docs/screenshots/settings-voice.png)

**Own phrases:** a voice's own phrases with moment, speed, tone and chattiness.
![Own phrases](docs/screenshots/voice-phrases.png)

**Settings → PitChief:** language, game folders, SimHub address and updates.
![Settings, PitChief](docs/screenshots/settings-pitchief.png)

## Install

1. Install [SimHub](https://www.simhubdash.com/) and start it (PitChief reads its web server, port 8888 by default).
2. Download `PitChief-Setup-<version>.exe` from the [latest release](../../releases/latest) and run it. It installs
   for the current user only (no administrator rights) to `%LOCALAPPDATA%\Programs\PitChief` and brings its own .NET
   runtime. The Microsoft WebView2 runtime must be present (it is part of Windows 11).
3. The setup is not code-signed, so Windows SmartScreen may warn ("More info" → "Run anyway").

Your data (`%APPDATA%\PitChief`, `%LOCALAPPDATA%\PitChief`: settings, laps, own voices) is kept on update and uninstall.

### Updates

At startup PitChief asks GitHub for the latest release (switch it off in Settings → PitChief → Updates). When a newer
version exists, a banner offers **Install and restart**: the setup is downloaded, its SHA-256 is checked against the
digest GitHub reports for the asset, then it runs silently, replaces the files and starts PitChief again.

## Build from source

Requirements: Windows 10/11, .NET 10 SDK.

```powershell
dotnet build PitChief.sln
dotnet test
```

Build the installer (needs [Inno Setup 6](https://jrsoftware.org/isinfo.php): `winget install JRSoftware.InnoSetup`):

```powershell
tools\installer\build.ps1            # artifacts\PitChief-Setup-<version>.exe
tools\installer\build.ps1 -Release   # the same, and creates the GitHub release v<version> (needs gh)
```

The version lives in one place, `Directory.Build.props` (`<Version>`); the release tag is `v<Version>`.
To publish a new version: raise it, commit, run `build.ps1 -Release`.

## Layout

| Path | What |
|---|---|
| `src/PitChief.Core` | Race model, settings, paths |
| `src/PitChief.SimHub` | SimHub parser and polling source |
| `src/PitChief.Bridge` | Race state, session tracking, recording and replay |
| `src/PitChief.Telemetry` | Laps, analysis, storage (SQLite), the field, racing line |
| `src/PitChief.Voice` | Radio, voice packs, own voices (Chatterbox engine, generation, `.pcvoice`) |
| `src/PitChief.UI` | Blazor UI (pages, components, Polish and English strings), update service |
| `src/PitChief.Host` | WPF host: window, tray, wiring (`CompositionRoot.cs`) |
| `tests/` | xUnit and bUnit tests |
| `tools/installer` | Inno Setup script and the release build |
| `tools/screenshots` | Renders the README screenshots from the real pages |
| `docs/` | `HANDOFF.md` (project state), specs and plans |

## Credits

SimHub (data), Chatterbox by Resemble AI (voice generation), Piper (the built-in voice packs), NAudio, Blazor and WPF.
No licence has been chosen yet: until one is added, all rights are reserved.

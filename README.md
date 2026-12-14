<p align="center">
  <img src="Assets/soundsnip.png" alt="SoundSnip Logo" width="96" height="96" />
</p>

<h1 align="center">SoundSnip</h1>

<p align="center">
  A tiny, fast, FastStone Capture–inspired Windows desktop audio recorder and trimmer.
</p>

---

## Features

- **Selected-Device WASAPI Loopback Recording**: Captures whatever audio is playing on your chosen Windows output device without muting or altering playback.
- **Compact Always-on-Top Floating Bar**: Drag anywhere on screen, start/stop with one click or a global hotkey, monitor live audio levels, switch output devices on the fly, or hide to the system tray with a dark rounded context menu.
- **Configurable Global Shortcut**: Start and stop recording from any application (default `Alt+R`, configurable to any key combination with one-click Reset).
- **List All & Visual Audio Trimmer**: Vertically resizable track list, inline renaming, unified Play/Pause Selection & Full controls, Stop & Rewind, per-track **Gain Boost** (`0 dB` to `+18 dB` with soft limiting), and color-coded waveform handles (green Start, red End, white Playhead) with full keyboard shortcut support.
- **Batch Save All & Popular Formats**: Export a single track or save all selected trimmed tracks in one go to:
  - **WAV** (Lossless 16-bit PCM — native)
  - **M4A (AAC)** (native Windows Media Foundation / `ffmpeg`)
  - **MP3** (native Windows Media Foundation / `ffmpeg`)
  - **WMA** (native Windows Media Foundation)
  - **FLAC** & **OGG (Vorbis)** (automatically enabled when `ffmpeg` is available on `PATH`)
- **Multi-Language UI**: Automatic Windows language detection plus instant switching in Settings across **English**, **简体中文**, **繁體中文**, **日本語**, **한국어**, **Español**, **Deutsch**, and **Français**.
- **Portable Single-File App**: Stores `settings.json` right next to `SoundSnip.exe`.

---

## Download

Grab a prebuilt executable from the [Releases](https://github.com/benfy95/SoundSnip/releases) page:

| Build | Size | Requirements |
| --- | --- | --- |
| `SoundSnip-v1.2.0-win-x64-lightweight.exe` | ~900 KB | Requires [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/8.0) |
| `SoundSnip-v1.2.0-win-x64-standalone.exe` | ~69 MB | Self-contained — runs on any 64-bit Windows 10/11 PC without .NET installed |

---

## Quick Start

1. Launch `SoundSnip.exe` — the compact floating bar appears at the top-right of your screen.
2. Pick your desired **output device** from the dropdown (audio continues playing normally).
3. Click **Rec** (or press your configured global shortcut, default `Ctrl+Shift+R`) to start recording; click **Stop** (or press the shortcut again) to end the clip.
4. Click **List All** to review all recorded clips, play them back, drag the `[` and `]` handles in the **Audio Trimmer** to trim each track, choose your format & folder, and click **Save All**.
5. Click **⚙** (Settings) to customize your global shortcut key, default format/bitrate, save folder, or always-on-top behavior.

---

## Build from Source

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/8.0) on Windows.

```powershell
# Standard Release build
dotnet build -c Release

# Single-file lightweight exe (~870 KB, requires .NET 8 Desktop Runtime)
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o publish

# Single-file standalone exe (~69 MB, no .NET installation required)
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o publish-standalone
```

---

## Credits

Created by **Ben ([benfy95](https://github.com/benfy95))** & **Antigravity AI**.

## License

Licensed under the [MIT License](LICENSE).

<p align="center">
  <img src="fleck.png" alt="Fleck — Free Windows System Audio Recorder and Sound Capturer" width="140" />
</p>

<h1 align="center">Fleck — System Audio Recorder &amp; Sound Capturer for Windows</h1>

<p align="center">
  <strong>Click. Record. Drop.</strong><br />
  Ultra-minimal <strong>1.4 MB</strong> floating <strong>system audio recorder</strong>, <strong>system sound recorder</strong>, and <strong>desktop audio capturer</strong> for Windows 10 &amp; 11.
</p>

<p align="center">
  <a href="https://www.virustotal.com/gui/file/a4670326aac66661acbaf9e43447df23a9c61253ad14ac89273b552721653532">
    <img src="https://img.shields.io/badge/Setup%20VirusTotal-0%2F63%20Clean-22c55e?style=flat-square" alt="FleckSetup.msi VirusTotal 0/63 Clean" />
  </a>
  <a href="https://www.virustotal.com/gui/file/e40b1c7a8deda5fd89be03a6c609e753ab57f7b477d244e1efb116774764cb6f">
    <img src="https://img.shields.io/badge/App%20VirusTotal-0%2F69%20Clean-22c55e?style=flat-square" alt="Fleck.exe VirusTotal 0/69 Clean" />
  </a>
  <img src="https://img.shields.io/badge/Windows-10%20%26%2011%20(x64)-0078D6?style=flat-square" alt="Windows 10 and 11 x64" />
  <img src="https://img.shields.io/badge/Setup-FleckSetup.msi%20(1.58%20MB)-38bdf8?style=flat-square" alt="FleckSetup.msi 1.58 MB" />
  <img src="https://img.shields.io/badge/License-MIT-64748b?style=flat-square" alt="MIT License" />
</p>

<p align="center">
  <a href="https://egeg-en.github.io/fleck/"><strong>🌐 Official Website</strong></a>
  &nbsp;·&nbsp;
  <a href="https://github.com/egeg-en/fleck/releases/latest"><strong>⬇ Download (Windows 10 &amp; 11)</strong></a>
  &nbsp;·&nbsp;
  <a href="https://r0bast.itch.io/fleck"><strong>🎮 itch.io</strong></a>
  &nbsp;·&nbsp;
  <a href="https://buymeacoffee.com/r0bast"><strong>☕ Buy me a coffee</strong></a>
  &nbsp;·&nbsp;
  <a href="#privacy--security">Privacy &amp; Security</a>
</p>

<p align="center">
  <a href="https://egeg-en.github.io/fleck/">
    <img src="assets/fleck-demo.gif" alt="Fleck Demo — Click to record lossless Windows system audio and drop WAV straight into your DAW timeline" width="760" />
  </a>
</p>

---

## What is Fleck?

**Fleck** is a tiny, open-source **Windows system audio recorder** and **internal sound capturer** designed for instant sampling — no Audacity windows, no OBS setup, no virtual audio cables, and zero bloat.

Run `FleckSetup.msi` (or open the portable `Fleck.exe`) and a translucent floating crystal snowflake appears on your desktop:

- **Click** Fleck → starts capturing lossless **Windows system audio** (native WASAPI loopback `.wav`).
- **Click again** → stops cleanly and drops a translucent Liquid Glass file card right underneath.
- **Drag & drop** the audio file directly into **FL Studio, Ableton Live, Premiere Pro, DaVinci Resolve, Discord, WhatsApp**, or any folder.

## Key Features

- **True System Sound Capturer (WASAPI Loopback):** Records any internal PC sound playing on your speakers or headphones (browser, YouTube, Spotify, games, DAWs) with zero virtual audio drivers.
- **Clean 2-Second Native Windows Setup (No Admin Needed):** Run `FleckSetup.msi` (pure native Microsoft Windows Installer — zero unsigned loader stubs, `0` VirusTotal detections) to install cleanly into your Start Menu & Desktop as **Fleck** and launch right away (or grab the portable `.zip`). Targets `.NET Framework 4.8` (pre-installed on Windows 10 1903+ and Windows 11) with pure native Windows Core Audio COM — zero third-party DLLs, zero embedded payloads.
- **Instant Drag-and-Drop Workflow:** Grab short samples, vocals, or sound effects in seconds without hunting through file dialogs.
- **Smooth High-Refresh UI:** Adaptive VSync animation (60Hz–240Hz), gentle blue ↔ emerald screen-edge recording aura, `Always on top` toggle (remembered automatically), and single-instance protection.
- **100% Free & Open Source (MIT):** Lightweight native C# — no Electron, no ads, no accounts.

## Who is Fleck for?

- **Music Producers & Beatmakers:** Fast desktop audio capturer for grabbing quick samples straight into FL Studio, Ableton, or MPC Beats.
- **Video Editors & Content Creators:** Capture sound effects and voice clips into Premiere Pro, CapCut, or DaVinci Resolve in two clicks.
- **Gamers & Discord Users:** Clip hilarious audio moments and drop the `.wav` straight into chat.

## Privacy & Security

Fleck is completely open-source so anyone can inspect every line before running it:

- **Zero network requests** — 100% offline; no analytics, telemetry, tracking, or background updates.
- **Zero screen capture / keylogging / dynamic loader APIs** — captures system playback audio via native Windows WASAPI loopback only while you actively record; zero embedded DLLs or `Assembly.Load`.
- **Local files only** — recordings are saved permanently in `Documents\Fleck Recordings`, and your `Always on top` setting is saved in `%LOCALAPPDATA%\Fleck\settings.json`.
- **Transparent Cloud Builds & Verified Clean:** Official releases are compiled directly from this public source code via [GitHub Actions](.github/workflows/build.yml) with `SHA256SUMS.txt` — [VirusTotal v1.0.4 `FleckSetup.msi`: **0 / 63 Clean**](https://www.virustotal.com/gui/file/a4670326aac66661acbaf9e43447df23a9c61253ad14ac89273b552721653532) & [`Fleck.exe`: **0 / 69 Clean**](https://www.virustotal.com/gui/file/e40b1c7a8deda5fd89be03a6c609e753ab57f7b477d244e1efb116774764cb6f).

### Why does Windows SmartScreen show a warning on first launch?

Fleck is a free independent open-source app and does not use a paid commercial code-signing certificate, so Windows Defender SmartScreen displays *"Windows protected your PC"* on fresh downloads.

Click **More info → Run anyway**, or compile `Fleck.exe` yourself from source in 2 seconds below.

## Build from Source

Requires the [.NET SDK](https://dotnet.microsoft.com/download) on Windows:

```powershell
dotnet build Fleck.csproj -c Release
```

The standalone single-file executable is generated at:

```text
bin\Release\net48\Fleck.exe
```

## FAQ

**Does Fleck record internal Windows audio without Stereo Mix or VB-Cable?**  
Yes. Fleck uses Windows' built-in WASAPI loopback API, so it works out of the box on virtually any Windows 10 or 11 audio device with no extra drivers.

**Does Fleck work on both Windows 10 and Windows 11?**  
Yes. It targets `.NET Framework 4.8`, which ships built into Windows 10 (1903+) and all versions of Windows 11.

**Where are recorded WAV files saved?**  
Every capture is saved permanently as a timestamped lossless `.wav` inside `Documents\Fleck Recordings` (and you can drag the latest clip directly from the floating Liquid Glass file card or right-click Fleck → **Open recordings folder**).

## Project Structure

| File | Purpose |
| --- | --- |
| `Program.cs` | Single-instance `Mutex` guard & startup entry point |
| `WasapiRecorder.cs` | Pure native Windows Core Audio (`WASAPI` loopback) lossless WAV recorder (zero external DLLs) |
| `Form1.cs` | Floating per-pixel-alpha snowflake UI, drag-and-drop Liquid Glass file card |
| `AuraOverlay.cs` | Dedicated STA-thread click-through screen-edge glow & minimal snowfall during recording |
| `MenuTheme.cs` | Minimal right-click context menu theme |
| `Native.cs` | Win32 `UpdateLayeredWindow`, `DwmFlush` VSync, and single-instance focus helpers |
| `Compat.cs` | Small `MathF` / `Clamp` helpers for `.NET Framework 4.8` |
| `website/` | Static landing page for Fleck |

## Support Fleck

Fleck is 100% free and open source. If it saves you time while producing, editing, or clipping audio, you can support future updates (macOS, Android/iOS, and code-signing):

<a href="https://buymeacoffee.com/r0bast" target="_blank">
  <img src="https://cdn.buymeacoffee.com/buttons/v2/default-blue.png" alt="Buy Me A Coffee" height="42" />
</a>

## License

[MIT](LICENSE)

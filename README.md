<p align="center">
  <img src="fleck.png" alt="Fleck" width="140" />
</p>

<h1 align="center">Fleck</h1>

<p align="center">
  <strong>Click. Record. Drop.</strong><br />
  Ultra-minimal floating system sound recorder for Windows.
</p>

<p align="center">
  <a href="https://github.com/egeg-en/fleck/releases/latest"><strong>Download Latest Release (Windows 10 &amp; 11)</strong></a>
</p>

---

## What is Fleck?

Fleck is a tiny, single-file (**~2 MB**) floating crystal snowflake for Windows 10 & 11 that records whatever audio is playing on your PC — no setup, no installer, no menus getting in your way.

- **Click** Fleck to start recording lossless system audio (WASAPI loopback `.wav`).
- **Click again** to stop — a translucent Liquid Glass file card drops smoothly underneath.
- **Drag & drop** the file card straight into Discord, FL Studio, Ableton, Premiere, WhatsApp, or any folder.
- **Single-file portable `.exe`**: targets `.NET Framework 4.8` (built into Windows 10 1903+ and Windows 11) with `NAudio.Wasapi` embedded inside — just double-click and run.
- **Single-instance**: launching Fleck again focuses your already-open snowflake instead of spawning duplicates.

## Privacy & Security

Fleck is 100% open-source so anyone can audit every line before running it:

- **Zero network access** — completely offline; no analytics, telemetry, ads, or update pings.
- **Zero screen capture / keylogging APIs** — only captures system audio playback via Windows WASAPI loopback (`NAudio.Wasapi`) when you explicitly click Fleck.
- **Local storage only** — recordings are saved in a `recordings/` folder next to `Fleck.exe`, and your `Always on top` preference is stored in `%LOCALAPPDATA%\Fleck\settings.json`.

### Why does Windows SmartScreen show a warning on first launch?

Fleck is a free indie open-source tool and is not signed with a paid commercial code-signing certificate. Because of that, Windows Defender SmartScreen displays *"Windows protected your PC"* on new downloads.

You can either click **More info → Run anyway**, or build `Fleck.exe` directly from this source code yourself in seconds.

## Build from Source

Requires the [.NET SDK](https://dotnet.microsoft.com/download) on Windows:

```powershell
dotnet build Fleck.csproj -c Release
```

The standalone single-file executable is generated at:

```text
bin\Release\net48\Fleck.exe
```

## Project Structure

| File | Purpose |
| --- | --- |
| `Program.cs` | Single-instance `Mutex` guard & embedded `NAudio` assembly loader |
| `Form1.cs` | Floating per-pixel-alpha snowflake UI, WASAPI loopback recording, drag-and-drop file card |
| `AuraOverlay.cs` | Dedicated STA-thread click-through screen-edge glow & minimal snowfall during recording |
| `MenuTheme.cs` | Minimal right-click context menu theme |
| `Native.cs` | Win32 `UpdateLayeredWindow`, `DwmFlush` VSync, and single-instance wake helpers |
| `Compat.cs` | Small `MathF` / `Clamp` helpers for `.NET Framework 4.8` |
| `website/` | Static landing page for Fleck |

## License

[MIT](LICENSE)

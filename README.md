<div align="center">
  <img src="src/FlickVox/Assets/Branding/flickvox-icon.png" alt="FlickVox logo" width="112">
  <h1>FlickVox</h1>
  <p>A lightweight offline Windows text-to-speech companion powered by Piper.</p>
  <p><strong>Ctrl+Alt+T → Type → Enter → Colour &amp; Tide show who hears you.</strong></p>
  <p><a href="https://github.com/10ishk/FlickVox/releases"><strong>Download from GitHub Releases</strong></a></p>
</div>

FlickVox is a .NET 10 WPF desktop application built around a single morphing capsule with an inline tray, dual `Only you` / `My call` audio outputs, left-to-right Tide playback progress, one-line speech queueing, and a 5-state system tray icon & menu.

<p align="center">
  <img src="docs/screenshots/capsule-idle.png" alt="FlickVox capsule in idle state" width="460"><br><br>
  <img src="docs/screenshots/capsule-live-call.png" alt="FlickVox live-to-call capsule with Tide playback" width="460">
</p>

## Features

- **Morphing Capsule & 8 States:** `Idle`, `Typing`, `Preparing` (shimmer + Cancel), `Live-me` (`Only you`), `Live-call` (`Call hears this`), `Queued`, `Error` (preserves draft and offers one-click speaker fallback/fix), and `Setup needed` (`Get a voice`).
- **Dual Audio Outputs (`Only you` / `My call`):** Keep separate output devices for local speakers/headphones and your virtual audio cable (such as Wave Link for Discord or games). Switch anytime with `Ctrl+Alt+M` or the capsule destination pill.
- **Tide & Over-Game Pill:** Left-to-right playback fill driven by real audio progress (`NAudio` `CurrentTime` / `TotalTime`). With **Hide quick pill** enabled, a compact non-focus-stealing (`WS_EX_NOACTIVATE`) pill displays while speaking and exits `160 ms` after completion.
- **One-Line Queue & Echo History:** Press `Enter` while speaking to snapshot `(text, destination)` as the next line; `Esc` stops current speech and clears the queue. Press `Up`/`Down` to recall recent lines with two floating Echo ghost cards.
- **Inline Opened Tray (`Ctrl+E`):** Quick lines (`Alt+1`–`Alt+9`) with in-place editing (`Enter` saves, `Esc` cancels) and 6-second Delete `Undo`, `Just said` (`Say again`, `Keep`), voice/speed controls, and unified Settings.
- **5-State System Tray Icon & Styled Menu:** Taskbar icon adapts automatically to Windows Light, Dark, and High Contrast taskbars across `Ready`, `Preparing` (hollow ring), `Only you` (solid dot), `Call hears` (bright lime tile), and `Problem` (`!`), paired with a styled WPF tray menu.
- **Six Palettes & Unified Settings:** **Afterglow** *(default)*, **Plum Lime**, **Forest Apricot**, **Graphite Coral**, **Berry Mint**, and **Ink and Paper**, each with Light, Dark, and `System default` modes plus automatic Windows High Contrast and reduced-motion support. Unified 4-tab Settings (`Sound`, `Voices`, `Window`, `Look`) handles first-run Piper + voice downloads (`Ryan` and `Lessac` Low/Medium/High) in one place.

<p align="center">
  <img src="docs/screenshots/capsule-tray.png" alt="FlickVox capsule with opened quick lines tray" width="460">&nbsp;&nbsp;
  <img src="docs/screenshots/tray-menu.png" alt="FlickVox 5-state styled tray menu" width="240">
</p>

<p align="center">
  <img src="docs/screenshots/settings-look.png" alt="FlickVox unified Settings Look tab" width="600">
</p>

## Install & First Run

Download the Windows x64 setup EXE and its SHA-256 file. Verify the checksum, quit any running FlickVox from its notification-area menu, and run setup. Open **FlickVox Local Preview** from Start. [GitHub Releases](https://github.com/10ishk/FlickVox/releases)

Setup installs per-user into `%LOCALAPPDATA%\Programs\FlickVox-LocalPreview`. The preview saves settings, voices, and phrases to `%LOCALAPPDATA%\FlickVox-LocalPreview`, which uninstall preserves. FlickVox shares a single-instance lock across builds. The installer and application are unsigned.

On first run, click **Get a voice** to open **Settings → Sound**, download the official Piper runtime, and install a voice on the **Voices** tab. Internet access is only used for those initial downloads; synthesis and playback run offline afterward.

For **My call**, select an explicit audio endpoint in **Sound**. If you used an older build, select the endpoint again so FlickVox can remember its Windows device ID. Speech pauses at the routing error if that endpoint is unavailable.

## Gaming & Discord Routing

1. In **Settings → Sound**, set **Just me** to your headphones/speakers and **My call** to an installed virtual audio output (for example, Wave Link or VB-Cable), and choose that virtual device's paired input as your microphone in Discord/chat.
2. Press `Ctrl+Alt+T`, type your line, switch to **Call hears this** (`Ctrl+Alt+M`), and press `Enter`.
3. With **Hide quick pill** on, focus returns immediately to your game while the non-activating over-game pill tracks playback (`Alt+Tab` / game focus is never stolen).

## Keyboard Shortcuts

| Shortcut | Action |
|---|---|
| `Ctrl+Alt+T` | Summon the capsule (configurable global hotkey) |
| `Ctrl+Alt+M` | Switch destination between `Only you` and `My call` (configurable global hotkey) |
| `Enter` | Speak draft, or queue next line while speaking |
| `Shift+Enter` | Insert a newline |
| `Up` / `Down` | Recall recent lines with Echo ghost preview |
| `Ctrl+E` | Toggle the opened quick-lines tray |
| `Ctrl+S` | Save current draft as a quick line |
| `Ctrl+R` | Say last line again |
| `Ctrl+L` | Clear composer |
| `Alt+1`–`Alt+9` | Speak one of the first nine quick lines |
| `Esc` | Cancel inline edit, close tray, stop speech & clear queue, or hide capsule |

## Build & Package Installer From Source

Requirements on Windows x64: [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and [NSIS 3 (`makensis`)](https://nsis.sourceforge.io/Download).

```powershell
# Build solution & smoke project
dotnet build FlickVox.sln

# Build self-contained publish + upgradeable NSIS installer in dist/
powershell -ExecutionPolicy Bypass -File scripts/Build-Installer.ps1
```

For isolated local checks without touching `%LOCALAPPDATA%\FlickVox`, set `FLICKVOX_DATA_ROOT` to a temporary directory before launching `FlickVox.exe`.

## License & Acknowledgements

FlickVox is [MIT licensed](LICENSE), created and maintained by [10ishk](https://github.com/10ishk). Speech synthesis is powered by [Piper](https://github.com/rhasspy/piper); playback uses [NAudio](https://github.com/naudio/NAudio). Font (`Figtree`, `Atkinson Hyperlegible`) and Fluent icon notices are in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

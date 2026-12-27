# FlickVox v0.2.0 — Capsule Redesign Preview

Press **Ctrl+Alt+T**, type a line, and press **Enter**. The redesigned capsule shows where your speech is going and how far playback has progressed.

- **Only you / My call** gives you two destinations. Set an explicit playback device for My call under **Settings → Sound**. FlickVox pauses with a setup prompt if that device is unavailable. If you previously configured My call, select your device again.
- **Tide progress and an optional over-game pill** show playback status. Press **Esc** to stop and clear the queued line.
- **Quick lines** open inline with **Ctrl+E**. Edit them in place, or speak the first nine with **Alt+1–9**. Queue one more line while speech is playing.
- **Appearance and setup** include six palettes with Light, Dark and System modes, Windows High Contrast support, a state-aware tray icon, and consolidated voice and audio settings.
- **Piper speech** uses a warm worker between utterances. The first-run setup can download Piper and the Ryan or Lessac US English voices. Speech runs offline after those downloads.

## Install on Windows x64

Download `FlickVox-0.2.0-x64-setup.exe` and its SHA-256 file below. Verify the checksum, quit any running FlickVox from the notification-area menu, and run setup. Open **FlickVox Local Preview** from Start. The preview uses a separate profile in `%LOCALAPPDATA%\FlickVox-LocalPreview`. Uninstall preserves that profile. No separate .NET installation is required.

The installer and application are **unsigned**. My call depends on your selected Windows audio endpoint and the chat app configuration. For Discord or other voice chat, configure a virtual audio device and select its paired input as the microphone. Exclusive-fullscreen games and hardware-specific routing may behave differently.

FlickVox is MIT licensed and maintained by **10ishk**. The installer includes the third-party runtime, font, and icon notices. Piper and voice models are downloaded separately.

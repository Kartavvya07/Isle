# Isle

A lightweight **Dynamic Island-style floating music widget for Windows** built with WPF and .NET 8.

**Isle** stays quietly hidden in the background until media starts playing anywhere on your system — Spotify, YouTube in Chrome/Edge/Brave/Firefox, VLC, Apple Music, Windows Media Player, or any app that integrates with **Windows System Media Transport Controls (SMTC)**. It smoothly animates down at the top-center of your screen with album art, playback controls, a real-time audio waveform visualizer, and optional synced lyrics.

---

## Features

- **System-wide Media Detection (SMTC):** Works with any media player or browser that reports playback to Windows — no app-specific APIs or logins required.
- **Dynamic Island State Machine:**
  - **Hidden** when no media is active or after being paused past the configured timeout.
  - **Compact Pill** (`220×36`) showing tiny album art, marquee-scrolling track title, and a 4-bar live mini equalizer.
  - **Expanded Card** (`420×184`) on hover, playback start, or track change — showing album art with an adaptive dominant-color glow, title/artist/source app, 36-band mirrored waveform visualizer, interactive seek bar (or `● LIVE` badge for livestreams), and centered playback controls.
- **Non-Intrusive & Focus-Safe:** Uses `WS_EX_TOOLWINDOW` and `WS_EX_NOACTIVATE` so it never appears in Alt-Tab/taskbar and clicking controls never steals focus from your active app or game.
- **Real-Time Audio Visualizer:** 36-band log-spaced WASAPI loopback FFT visualizer that automatically stops when paused or hidden to keep idle CPU near 0%.
- **Synced Lyrics (Optional):** Async [LRCLIB](https://lrclib.net/) lookup with LRC timestamp synchronization and in-memory caching.
- **Fullscreen Awareness:** Automatically hides during fullscreen games, videos, or presentations (`SHQueryUserNotificationState`).
- **Multi-Monitor & Per-Monitor DPI v2:** Target your Primary monitor, Monitor under cursor, or a specific display.
- **System Tray & Single Instance:** Clean tray menu with *Show island now*, *Settings*, *Pause/Resume island*, *Start with Windows*, and *Quit*.

---

## Download & Run

1. Download **`Isle.exe`** from the [Releases](https://github.com/Kartavvya07/Isle/releases/latest) page.
2. Make sure you have the [.NET 8 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/8.0) installed (standard on most Windows 10/11 dev machines).
3. Double-click **`Isle.exe`** — it runs quietly in the system tray and appears automatically when media plays.
4. *(Optional)* Right-click the **Isle** tray icon → **Start with Windows** to keep it running across reboots.

---

## Global Hotkeys

| Shortcut | Action |
|---|---|
| `Ctrl + Alt + Space` | Play / Pause |
| `Ctrl + Alt + Right` | Next track |
| `Ctrl + Alt + Left` | Previous track |
| `Ctrl + Alt + Up` | Toggle island visibility |

*(If another app already registered one of these shortcuts, Isle logs a warning to `%AppData%\Isle\log.txt` and continues running normally.)*

---

## Mouse & Keyboard Controls

- **Hover** over the compact pill to expand it; move away (600 ms grace delay) to collapse.
- **Esc** or **Middle-click** on the island to collapse immediately.
- **Right-click** on the island for quick actions (*Settings*, *Hide for 1 hour*, *Quit*).

---

## Settings

Settings are saved automatically to `%AppData%\Isle\settings.json`:

- **Auto-expand duration** (default `4s`) and **Hide after paused** (default `30s`)
- **Monitor selection** (`Primary`, `Monitor under mouse cursor`, or `Specific monitor`) and **Top margin** (default `8px`)
- **Enable audio visualizer (WASAPI loopback)**
- **Enable synced lyrics (LRCLIB)**
- **Hide in fullscreen apps and games**
- **Start with Windows**
- **Accent color:** `Album color` or `White`
- **Excluded apps:** Comma-separated AUMID substrings to ignore (e.g., `chrome, msedge`)

---

## Build from Source

### Prerequisites
- Windows 10 (version 2004 / build 19041+) or Windows 11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

### Build & Run
```powershell
git clone https://github.com/Kartavvya07/Isle.git
cd Isle
dotnet build -c Release
dotnet run --project MusicIsland\MusicIsland.csproj -c Release
```

### Publish Single-File `.exe`
```powershell
dotnet publish MusicIsland\MusicIsland.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true
```
Output: `MusicIsland\bin\Release\net8.0-windows10.0.19041.0\win-x64\publish\Isle.exe`

---

## Troubleshooting

- **Nothing appears when music is playing:** Press a hardware media key or adjust volume to open the **Windows volume/media flyout**. If your player doesn't appear in Windows' built-in flyout, it isn't publishing to SMTC:
  - **Chrome / Edge / Brave:** Ensure `#hardware-media-key-handling` is set to **Enabled** in `chrome://flags` / `edge://flags` / `brave://flags`.
  - **Spotify:** Enable *Show desktop overlay when using media keys* in Spotify settings.
- **Tray icon not visible:** Check the **^** (Show hidden icons) overflow menu on the right side of the Windows taskbar.
- **Logs:** Diagnostic logs are written to `%AppData%\Isle\log.txt`.

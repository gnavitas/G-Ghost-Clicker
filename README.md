<p align="center">
  <img src="assets/logo.png" width="96" height="96" alt="G+ Ghost Clicker logo" />
</p>
<p align="center">
  <img src="assets/logo.png" width="96" height="96" alt="G+ Ghost Clicker logo" />
</p>

https://github.com/user-attachments/assets/83372f73-eb11-44eb-89fd-4d0716ac08cb

<h1 align="center">G+ Ghost Clicker</h1>

<h1 align="center">G+ Ghost Clicker</h1>

<p align="center">
  Minimal Windows background auto-clicker, key presser, and macro recorder.<br />
  Automate one window without moving your cursor, stealing focus, or interrupting other apps.
</p>






<p align="center">
  <img alt="Platform" src="https://img.shields.io/badge/platform-Windows-0ea5e9?style=flat-square" />
  <img alt="Framework" src="https://img.shields.io/badge/.NET%20Framework-4.x-242429?style=flat-square" />
  <img alt="Dependencies" src="https://img.shields.io/badge/dependencies-none-242429?style=flat-square" />
</p>

---

## Why G+ Ghost Clicker?

Most auto-clickers use global input injection (`SendInput`), which hijacks your real cursor and types into whatever window is in focus. **G+ Ghost Clicker** sends window messages directly to the specific window or child control (`HWND`) you pick via Win32 `PostMessage` — so you can keep an auto-clicker or macro running in one app while you Alt-Tab and use another app (or play a game) undisturbed.

## Features

- **Background-only playback** — Never moves the physical cursor, steals focus, or sends input to other windows.
- **Minimal floating UI** — Compact dark interface (`260 × 270`) with an always-on-top pin toggle.
- **Window & child-control picker** — Click **Pick** to highlight and lock onto an exact window or inner control (like a canvas or text box). Coordinates are stored relative to the target.
- **Auto mode**
  - Mouse buttons: **Left (`L`)**, **Right (`R`)**, or **Middle (`M`)** at either the center or a pinned point.
  - Keyboard mode: **Key** — bind any key (e.g., `A`, `Space`, `Enter`) and repeatedly send background key taps (`WM_KEYDOWN` / `WM_KEYUP`).
  - Configurable interval (`ms`) with infinite **Loop** or fixed repeat count.
- **Macro mode**
  - Records mouse clicks, drags (throttled for smooth strokes), scroll wheel, and keyboard input scoped to the target window.
  - Playback **Speed** multiplier, **Loop** or repeat count, and **Save / Load** as readable `.json` files.
- **Clean hook lifecycle** — Low-level mouse/keyboard hooks are only installed while actively recording (`F7`) and immediately unhooked on stop. Idle and playback only use standard Windows hotkeys (`RegisterHotKey`).
- **Safety cleanup** — Automatically releases any virtually held mouse buttons or keys when playback stops, and halts cleanly if the target window closes.

## Usage

1. Run `G+ Ghost Clicker.exe` (or build it from source below).
2. Click **Pick**, then click the target window or canvas you want to automate (`Esc` cancels).
3. Choose a mode:
   - **Auto**: Pick `L` / `R` / `M` (optionally **Set** a specific click point) or `Key` (click the key button and press any key to bind), set your interval, and press **Start** (`F6`).
   - **Macro**: Press **Rec** (`F7`), interact with the target window, press **Stop** (`F7`), and press **Play** (`F6`).
4. Alt-Tab to whatever else you want to do. Keep the target window **open behind other windows** (not minimized).

### Hotkeys

| Hotkey | Action |
| --- | --- |
| `F6` | Start / Stop playback |
| `F7` | Start / Stop macro recording |
| `Esc` | Cancel window or point picker |

> Note: `F6` and `F7` are reserved as global hotkeys and are ignored while recording or binding a key. If another app already owns a hotkey, you can still use the buttons directly.

## Compatibility & Notes

- **Classic Win32 / WinForms / WPF apps** generally respond reliably to background `PostMessage` input.
- **Modern WinUI 3 / UWP, Electron, or DirectInput / Raw Input apps** (including newer Windows 11 builds of Paint or games) may ignore certain background messages when unfocused, or require targeting the exact inner canvas child window with **Pick**.
- **Do not minimize the target window** — leave it open behind your active window.
- **Elevated (Administrator) targets** block messages from non-elevated processes due to Windows UIPI. G+ Ghost Clicker will show a status warning if Windows denies message delivery.
- **Single standalone executable** — The icon and resources are embedded directly inside `G+ Ghost Clicker.exe`; no installer or runtime packages beyond built-in Windows .NET Framework 4.x are required.

## Building from Source

Uses the C# compiler (`csc.exe`) built into Windows — no Visual Studio or .NET SDK required.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

This compiles `src/*.cs` with the embedded icon and logo resource into `G+ Ghost Clicker.exe`.

## Project Structure

```text
G+ Ghost Clicker/
├── assets/
│   ├── logo.ico             # Multi-resolution Windows icon (16–256px)
│   └── logo.png             # Embedded header logo & window icon (256px)
├── src/
│   ├── BackgroundSender.cs  # Win32 PostMessage dispatcher & cleanup
│   ├── InputRecorder.cs     # Scoped WH_MOUSE_LL / WH_KEYBOARD_LL recorder
│   ├── MainWindow.cs        # Minimal dark WPF UI & global hotkeys
│   ├── Models.cs            # Settings, target metadata, macro events
│   ├── NativeMethods.cs     # Win32 P/Invoke, DPI awareness, HWND helpers
│   ├── PlaybackEngine.cs    # Background timing loop (Auto & Macro)
│   ├── Program.cs           # DPI-aware application entry point
│   └── WindowPicker.cs      # Click-through highlight overlay picker
├── build.ps1                # Zero-dependency build script using csc.exe
└── G+ Ghost Clicker.exe     # Compiled standalone executable
```

## License

Add your preferred license (e.g., MIT) before publishing.

# OLED Burn-In Saver 🖥️🖤

An ultra-lightweight, native Windows utility designed to protect OLED and QD-OLED displays from burn-in by monitoring keystroke inactivity and blanking selected displays into pitch-black (`#000000`) or putting screens into hardware power-off standby.

---

## ⚡ Why OLED Burn-In Saver?

When standard Windows power management puts monitors to sleep:
* ⚠️ Windows plays device disconnect chimes.
* ⚠️ Open windows get shuffled and moved onto remaining displays.
* ⚠️ High refresh rate / HDR / DisplayPort monitors take 3–10 seconds to handshake and turn back on.
* ⚠️ Audio routed through DisplayPort/HDMI gets cut off.

**OLED Burn-In Saver gives you the best of both worlds:**
* 🌟 **Mode 1: Pure OLED Blackout Overlay (`#000000`)**:
  * Self-emissive OLED subpixels turn off completely (0 nits, zero power per pixel, zero burn-in risk).
  * **Instant 0 ms Resume**: Moving the mouse or touching any key instantly restores your display with zero delay and zero window rearrangement.
  * **Per-Display Target**: Choose which specific monitors go dark (e.g., blank only your OLED monitor, leaving LCD screens active).
  * Uses two non-activating black panels per display to cover every pixel without presenting a single full-screen window to Windows' automatic Do Not Disturb rule. Existing Do Not Disturb settings and app-specific notification settings still apply.
* ⚡ **Mode 2: Hardware Screen Power Off (Standby / No Signal)**:
  * Uses native Windows DPMS (`SC_MONITORPOWER`) to cut video signal to all monitors, putting them into deep hardware power-saving standby.
  * PC, running apps, and background downloads stay active. Audio through HDMI/DisplayPort may stop when the display powers off; use Overlay mode to keep that audio connection active.
  * Resumes automatically on any mouse movement or keystroke.

---

## 🔒 100% Privacy (Zero Key Logging)
Uses passive Windows Raw Input (`RIDEV_INPUTSINK`) and event timestamping purely to measure idle duration. During blackout a separate recovery watchdog checks Escape and compares transient keyboard/mouse-button pressed states between polls to detect a new press, rather than a held or stuck state. These states are discarded when recovery stops. Typed text and keystroke history are never recorded; individual key codes and pressed-state details are never written to diagnostic logs.

---

## 🚀 Quick Start

1. Download [**`OLEDSaver.exe`** from the latest release](https://github.com/Muhammad-Rajput-IT-Professional/OLED-Burn-In-Saver/releases/latest/download/OLEDSaver.exe) and double-click to launch. Only the EXE is needed.
2. Choose your timeout (e.g., **5 minutes** or use preset buttons: 1m, 2m, 5m, 10m, 15m, 30m).
3. Choose your **Idle Action Mode** (Pure Blackout Overlay or Hardware Screen Power Off).
4. Click **`⏻ Blackout Now`** / **`⏻ Turn Off Now`** or press **`Ctrl + Alt + B`** to test immediately!

---

## ⚙️ Features

| Feature | Description |
| :--- | :--- |
| **Keystroke Timer** | Monitors keyboard activity. If no key is registered within your configured minutes, your chosen action triggers. |
| **Dual Inactivity Modes** | Choose between **Keyboard Inactivity Only** (ideal for reading/watching) or **Keyboard + Mouse Inactivity**. |
| **Two Idle Protection Modes** | **Pure OLED Blackout Overlay** (instant 0ms wake, per-monitor) OR **Hardware Screen Power Off** (cuts video signal to all displays). |
| **Per-Display Selection** | Choose any individual display or combination in Overlay mode. Non-selected displays stay untouched. |
| **Effective Display Checks** | Checkboxes show the displays that will be affected. An empty or disconnected saved selection falls back to all displays, visibly checked and marked **DEFAULT**. **Reset to All** restores this fallback. Hardware standby shows all displays checked because it always affects every monitor. |
| **Instant Wake-Up** | Moving the mouse (configurable sensitivity), clicking, or pressing any key immediately dismisses the action. |
| **Global Hotkey** | Press **`Ctrl + Alt + B`** anywhere in Windows to trigger the action immediately; press it again to dismiss blackout. |
| **System Tray** | Minimizes to the notification area with a live countdown tooltip and right-click quick menu. |
| **Windows Startup** | One-click toggle to launch silently in the background when Windows boots up. |
| **Media Playback Detection** | Pauses the countdown after 5 seconds of sustained audible playback from supported browsers and media players. Brief notification sounds and silent audio sessions do not reset the timer; short silent gaps during confirmed playback are tolerated for up to 2 seconds. |
| **Fullscreen Games** | Game audio and fullscreen mode do not pause the inactivity timer. In Overlay mode, a foreground fullscreen app covering a selected display is temporarily minimized at blackout so it cannot hide the black panels or retain exclusive fullscreen; it is restored on wake. Video/media and configured Teams pauses still take priority. |
| **Captured Mouse Support** | Background raw mouse and keyboard input drive inactivity and wake detection even when a game captures or recenters the cursor. Mouse movement uses the configured sensitivity; a click or new keypress also wakes the screen. |
| **Controller Activity** | Automatically monitors up to four Xbox/XInput-compatible controllers in both idle modes. Buttons, triggers and sticks outside standard deadzones reset inactivity and wake blackout. Held controls count as activity; simply connecting a controller, neutral state updates and minor stick drift do not pause the timer. Supports automatic connection/disconnection without restarting. |
| **Update Check** | The GUI shows the installed version and checks the latest stable GitHub release on demand. When newer, **Download Update** opens the official EXE download in your browser. The app does not download, run, or replace executables itself. |
| **High-DPI GUI** | Text, buttons, badges and spacing scale together for 4K TVs and high-DPI laptops, including when moving the window between monitors with different scaling. The window fits the monitor's working area, with scrolling for the remaining settings. |
| **Dock / Resolution Changes** | Overlay panels track current physical monitor bounds, including the switch from a lower-resolution fullscreen game back to the desktop. Cursor-coordinate jumps alone do not dismiss blackout; absolute pointing devices keep separate position histories that reset on display changes. |
| **Blackout Recovery** | If raw events stop, independent polling can wake on a recent post-blackout Windows input timestamp confirmed by a newly pressed key or mouse button. Held/stuck states, timestamp-only dock reports and cursor jumps do not dismiss blackout. **Escape** requests wake even if normal input delivery fails. If the saver cannot process a wake request within 2 seconds, a background watchdog exits the saver to remove its black windows rather than leave the desktop covered. |

---

## Updating

Open the app and scroll to **App Updates**, then click **Check for Updates**.
If a newer release is available, click **Download Update**. After downloading,
choose **Exit OLED Saver** from the tray menu, replace the EXE in its existing
location, and reopen it. Each PC keeps its existing settings and startup path.
Checks compare published release versions, not unreleased commits on `main`.

For future releases, increment `AssemblyVersion` and `AssemblyFileVersion` in
`AssemblyInfo.cs`, rebuild, and publish a matching `vMAJOR.MINOR.PATCH` GitHub
release with an asset named `OLEDSaver.exe`.

---

## Troubleshooting unexpected wake-ups

In the GUI, scroll below **App Updates** and tick **Enable diagnostic logging**.
On the affected PC, let the timer reach zero and wait for the unwanted wake-up.
Then click **Save Diagnostic Log...** and share the exported
`OLEDSaver-diagnostics.txt` file. Turn logging off when finished.

Logs record the app version/platform, display geometry/events, blackout lifecycle,
and which path requested wake (raw mouse, keyboard, controller, Windows input,
Escape, or the watchdog). They do not record typed text, key codes, window titles,
device serial numbers, or usernames, and are never uploaded automatically.
Files are stored under `%LOCALAPPDATA%\OLEDSaver\Diagnostics`, with at most two
256 KiB log files retained. The export combines both, using UTC timestamps.
Diagnostics also record ignored Windows timestamp reports, helping distinguish dock-related updates from confirmed input.

---

## 🛠️ Building from Source

No external SDKs or runtime downloads required! Compiles natively with the built-in Windows C# compiler (`csc.exe`):

```cmd
build.bat
```

Run the regression tests in PowerShell (temporary files only; real settings and
Windows startup entries are not changed; fullscreen detection is tested without
showing windows or blanking the screen; a disposable child process verifies
recovery from a deliberately blocked UI thread):

```powershell
.\Tests\Run-Tests.ps1
```

Run only the release-version/download-link tests (no settings fixtures or
screen/input monitoring):

```powershell
.\Tests\Run-Tests.ps1 -Suite Updates
```

---

## 📁 Settings Location
Settings are saved automatically for the current Windows user on this PC in:
`%LOCALAPPDATA%\OLEDSaver\settings.json`

This is Windows' standard per-user, non-roaming application-data folder (normally
`C:\Users\<username>\AppData\Local`). The app and its required files can stay in
OneDrive; settings are not stored beside the EXE or synchronized between PCs.
Each PC keeps its own checkbox selections, timeout, display choices, and other
preferences. Start with Windows is also configured separately for each Windows
user on each PC.

On the first launch after this update, existing settings from
`%APPDATA%\OLEDSaver\settings.json` are copied to the local folder if no local
settings file exists. The old file is left untouched and ignored thereafter.

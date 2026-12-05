# OMI — Hardware Control & UI Overhaul

<p align="center">
  <strong>Ultra-lightweight, zero-bloat hardware companion for HP OMEN and Victus laptops.</strong><br>
  Complete control over fans, thermal modes, power gain, customizable profiles, keyboard remapping, and RGB lighting — without OMEN Gaming Hub's telemetry, ads, or background services.
</p>

<p align="center">
  <a href="https://github.com/JITHINDSK1/ohman-with-overlay-and-ui-overhaul/releases/latest"><img alt="Latest Release" src="https://img.shields.io/github/v/release/JITHINDSK1/ohman-with-overlay-and-ui-overhaul?color=success&style=for-the-badge"></a>
  &nbsp;
  <a href="https://github.com/JITHINDSK1/ohman-with-overlay-and-ui-overhaul"><img alt="GitHub Repo" src="https://img.shields.io/badge/GitHub-Repository-238636?style=for-the-badge&logo=github"></a>
  &nbsp;
  <img alt="Platform" src="https://img.shields.io/badge/Platform-Windows%2010%20%2F%2011-0078D6?style=for-the-badge&logo=windows">
  &nbsp;
  <img alt="Framework" src="https://img.shields.io/badge/.NET%20Framework-4.8%20(Native)-512BD4?style=for-the-badge">
  &nbsp;
  <img alt="License" src="https://img.shields.io/badge/License-GPL--3.0-blue?style=for-the-badge">
</p>

---

## 📥 Download & Easy Installation

### Option 1: Standalone 1-Click Installer (Recommended)
1. Download **[OMI-Setup.exe](https://github.com/JITHINDSK1/ohman-with-overlay-and-ui-overhaul/releases/latest/download/OMI-Setup.exe)** from the [Latest Release](https://github.com/JITHINDSK1/ohman-with-overlay-and-ui-overhaul/releases/latest).
2. Run **`OMI-Setup.exe`**.
3. **Done!**
   - Installs OMI cleanly into `%ProgramFiles%\OMI` with admin-protected ACLs, storing runtime configuration under `%ProgramData%\OMI` (migrating any legacy `%LOCALAPPDATA%\Programs\OMI` settings).
   - Creates Start Menu and Desktop shortcuts.
   - Configures elevated Windows logon autostart (no UAC prompts on reboot).
   - Starts running in the system tray.
   - *Signing note:* Binaries are signed with a **self-signed** publisher certificate (`CN=JITHINDSK1`, `JITHINDSK1.cer`). Because it is not issued by a commercial CA, Windows SmartScreen may still show a warning on initial download until you choose **More info → Run anyway** (or trust `JITHINDSK1.cer` locally).

> [!TIP]
> Alternatively, download **[OMI-v2.0.0-Setup.zip](https://github.com/JITHINDSK1/ohman-with-overlay-and-ui-overhaul/releases/latest/download/OMI-v2.0.0-Setup.zip)** which includes `OMI-Setup.exe`, `OMI.exe`, `install.cmd`, `uninstall.cmd`, and the `JITHINDSK1.cer` public certificate. To cleanly uninstall anytime, run `uninstall.cmd`.

### Option 2: Standalone Portable Binary
If you prefer not to install anything:
1. Download **[OMI.exe](https://github.com/JITHINDSK1/ohman-with-overlay-and-ui-overhaul/releases/latest/download/OMI.exe)** directly.
2. Place it in any folder and run it as Administrator.

---

## ⚡ What is this Overhaul?

This overhaul transforms the laptop companion into **OMI** — an ultra-lightweight interface with a **Silk Blend** gradient background, translucent glass card styling, an always-on-top telemetry overlay, stepped fan cooling, multi-profile customization with instant <kbd>Alt</kbd> + <kbd>W</kbd> switching, keyboard remapping, and low idle overhead:

- **Silk Blend Background**: Smooth static Silk Blend linear gradient (`#16130E` → `#0C1617` → `#63959C`) with hardware-accelerated WPF animations when open and automatic background memory trimming when minimized to the tray.
- **Customizable Profiles with <kbd>Alt</kbd> + <kbd>W</kbd> Hotkey**: Create unlimited tailored profiles (Gaming, Productivity, Silent Night, Heat Wipe) configuring starting fan speeds (Auto Curve, 0 RPM silent, Fixed, 5700 RPM Turbo, 6200 RPM Heat Wipe), power gain, and RGB lighting.
- **Process Auto-Boost Triggers & In-App Process Picker**: Automatically ramp fan speeds and mode when specific games or background operations launch, with a convenient running application selector modal (no browsing File Explorer).
- **Zero-RPM Fan Thresholds**: Fans completely shut off (0 RPM) when CPU & GPU temperatures are under 45°C (or under 70°C in Quiet mode).
- **Stepped Fan Deceleration**: Prevents harsh mechanical wear and sudden acoustic drops by ramping down speeds progressively (e.g. `6200` ➔ `5700` ➔ `4800` ➔ `3300` ➔ `2300` ➔ `1800` ➔ `0 RPM`).
- **Pinned Performance Overlay (`OverlayWindow`)**: Non-activating, Alt+Tab-hidden (`WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`) floating telemetry HUD that stays visible over apps and Windowed Fullscreen / Borderless games without stealing focus *(see Anti-Cheat Caveat below)*.
- **Global Hotkeys**:
  - <kbd>Alt</kbd> + <kbd>W</kbd>: Cycle custom profiles with live HUD status notification.
  - <kbd>Win</kbd> + <kbd>O</kbd>: Cycle performance modes (**Quiet**, **Balanced**, **Performance**, **Unleashed**) with a 5-second click-through HUD overlay.
  - <kbd>Fn</kbd> + <kbd>Q</kbd>: Quick-toggle between active mode and max cooling **5700 RPM Turbo Mode** with HUD notification.
  - <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>K</kbd>: Emergency keyboard lock/unlock toggle.
- **Heat Wipe Mode (6,200 RPM Overdrive)**: Dedicated in-app tab for rapid maximum-airflow thermal dissipation.
- **System-Wide Keyboard Remapping**: Zero-allocation low-level Windows hook (`WH_KEYBOARD_LL`) with quick presets (Caps Lock ➔ Ctrl, Caps Lock ➔ Esc, Swap Alt ↔ Win, etc.) and interactive key-capture.
- **Per-Key RGB Lighting**: Unlocked individual key, row, and zone color customization with custom hex palettes and one-click reset.
- **Lag-Free Lightweight Architecture**: Single unified scroll container (full mouse wheel + 2-finger precision touchpad scrolling), cached graphics brushes/pens, lazy-cached WMI fan tables, background-throttled animations, and zero blocking UI-thread GC stalls.

---

## 🚀 Key Features

### 1. Thermal & Performance Modes
| Mode | Behavior & Target |
| :--- | :--- |
| **Quiet** | Fans stay completely off up to 60°C and only engage at 70°C for near-silent operation during light work or study. |
| **Balanced** | Default HP thermal curve with smart dynamic boost and zero-RPM below 45°C. |
| **Performance** | Elevated power ceilings and aggressive cooling for heavy workloads and gaming. |
| **Unleashed** | Unrestricted battery/AC fan control and full hardware cooling headroom (formerly EME). |

### 2. Fan Controls & Thermal Guard
- **Zero-RPM Mode**: True fan shutdown below 45°C across standard modes (below 70°C in Quiet).
- **Sequential Stepping**: Gradual step-by-step deceleration to ease fan motor bearing strain and avoid distracting noise spikes.
- **High-Airflow Profiles**:
  - `5700 RPM Mode`: Accessible anywhere via <kbd>Fn</kbd> + <kbd>Q</kbd> (with Unleashed headroom).
  - `Heat Wipe`: Dedicated in-app 6,200 RPM overdrive mode for clearing heat soak quickly.
- **Custom Curves**: Interactive 7-point fan curve editor with separate CPU/GPU unlink support.
- **Thermal Guard**: Emergency failsafe (CPU, GPU, chassis/IR, fan-stall, and missing-sensor detection) that forces max fan speeds if hardware temperatures exceed safety limits or a previously working sensor drops out.

### Thermal Guard Thresholds
| Constant / Setting | Default Value | Behavior |
| :--- | :--- | :--- |
| `GuardIntervalMs` | `10000 ms` (10 s) | Background `System.Threading.Timer` cadence (independent of UI visibility) |
| `CpuHot` / `CpuSafe` | `90 °C` / `78 °C` | Engage max fan at `>= 90 °C`; release after `60 s` (`SafeSeconds`) below `78 °C` |
| `GpuHot` / `GpuSafe` | `86 °C` / `76 °C` | Engage max fan at `>= 86 °C`; release after `60 s` below `76 °C` (active dGPU) |
| `ChassisHot` / `ChassisSafe` | `56 °C` / `48 °C` | Engage max fan at `>= 56 °C`; release after `60 s` below `48 °C` (when scale verified) |
| `QuietEmergencyCpu` | `85 °C` | Automatically switches `Quiet` → `Balanced` and engages max fan |
| `CpuHardCeiling` / `GpuHardCeiling` | `95 °C` / `88 °C` | Unconditional ceiling: overrides user fan holds and all modes |
| `StallCpu` / `StallLevelSum` | `70 °C` / `< 10` | Engages max fan if warm and combined fan level is stalled |
| `MissingSensorTimeoutSec` | `30 s` | Engages fail-safe max fan if a previously working CPU/active-GPU sensor drops out |

### 3. Pinned Telemetry Overlay & Anti-Cheat Caveat
- Enable **Show performance overlay** and **Pin overlay** in Settings for live CPU, GPU, and fan RPM readouts with expandable fan sliders.
- Uses `WS_EX_TOOLWINDOW` + `WS_EX_NOACTIVATE` + `WM_MOUSEACTIVATE` blocking so Windows never shows it in `Alt+Tab` and clicking/dragging never steals focus.
- **Anti-Cheat Caveat:** While OMI does not inject DLLs into game processes, aggressive kernel-level anti-cheats (e.g. Riot Vanguard, Easy Anti-Cheat, BattlEye) may inspect or restrict `Topmost` overlays (`OverlayWindow`) or global low-level keyboard hooks (`WH_KEYBOARD_LL`). Disable the overlay and keyboard remapping/lock before launching competitive anti-cheat titles if required.

### 4. Keyboard Remapping (`WH_KEYBOARD_LL`)
- Directly intercepts keystrokes via zero-allocation low-level Windows keyboard hooks and maps output keys via `keybd_event`.
- Completely immune to infinite recursion loops using `LLKHF_INJECTED` filtering.
- **Popular Presets Built-in**:
  - `Caps Lock → Ctrl`
  - `Caps Lock → Escape`
  - `Swap Alt ↔ Windows`
  - `Caps Lock → Backspace`
- **Custom Mapping**: Click "Detect Key" and press any key on your keyboard, or click the desired key on the visual keyboard layout.

### 5. Custom Lighting
- Choose between **Key**, **Row**, **Zone**, or **All** granularities.
- Supports Static, Breathe, Cycle, Wave, and Windows Dynamic Lighting.
- Click any individual key on the interactive UI keyboard to assign custom hex colors.
- "Reset per-key colors" button to return to stock mode defaults in one click.

### 6. Keyboard Lock
- **Built-in Laptop Keyboard Lock**:
  - Soft-locking toggle to clean the keyboard or prevent accidental keypresses.
  - Safe low-level input filtering that keeps mice, touchpads, and recovery keys fully operational.
  - Emergency instant unlock shortcut: <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>K</kbd> (plus automatic 10-minute unlock timeout).
  - **Zero Keylogging:** OMI's keyboard hook runs strictly in-memory for remapping, hotkeys, and lock filtering; no keystrokes are ever logged, stored, or transmitted.

### 7. Customizable Profiles & App Auto-Boost Triggers
- **Switch Anytime via <kbd>Alt</kbd> + <kbd>W</kbd>**: Instantly cycles between custom profiles with a floating on-screen HUD flash displaying active mode, fan speeds, power gain, and color.
- **Granular Customization**:
  - **Base Performance Mode**: Quiet, Balanced, Performance, or Unleashed.
  - **Starting Fan RPM**: Auto Curve, 0 RPM (True Silent), Fixed Speeds (1800–4800 RPM), 5700 RPM Turbo, or Heat Wipe (6200 RPM).
  - **Power Gain**: Dynamic TGP power limit slider (+0W to +15W).
  - **Keyboard Lighting**: Static, Breathe, Cycle, Wave, or Off with hex color picker and brightness slider.
- **Application Auto-Boost Triggers**:
  - Automatically ramps fan speeds and activates Unleashed/Performance mode when designated games or applications are launched or focused (e.g. `VALORANT-Win64-Shipping.exe`, `blender.exe`).
  - Seamlessly restores base profile settings and steps down fan speeds when the application exits.
- **Zero-Friction Process Picker**:
  - Select active apps and operations directly from a live running process picker dialog—**no browsing through File Explorer required**.

### 8. Hotkeys & Shortcuts Summary
| Shortcut | Action |
| :--- | :--- |
| <kbd>Alt</kbd> + <kbd>W</kbd> | Cycle Custom Profiles + Show HUD Overlay |
| <kbd>Win</kbd> + <kbd>O</kbd> | Cycle Modes (Quiet ➔ Balanced ➔ Performance ➔ Unleashed) + Show HUD Overlay |
| <kbd>Fn</kbd> + <kbd>Q</kbd> | Toggle 5700 RPM Max Fan Mode + Show HUD Overlay |
| <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>K</kbd> | Emergency Keyboard Lock/Unlock |
| <kbd>Shift</kbd> + <kbd>F11</kbd> | Cycle Modes (legacy shortcut) |
| <kbd>Esc</kbd> | Minimize to system tray (when app window is focused) |

---

## 🛠️ Building & Running

### Requirements
- Windows 10 or 11 (64-bit).
- Built with the Microsoft .NET Framework 4.8 C# compiler (`csc.exe`) included with Windows — **no Visual Studio, SDK, or external dependencies required**.

### Quick Build & Run
Run from PowerShell or Command Prompt:

```cmd
:: Build preview (non-elevated, simulated hardware UI)
build.cmd preview

:: Build production binaries (requires Administrator for BIOS WMI)
build.cmd
```

Output binaries will be placed in the root (`OMI.exe`, `OMI-Setup.exe`) and `preview\OMI.exe`.

### One-liner Build & Launch:
```powershell
cmd /c build.cmd; Start-Process -FilePath ".\OMI.exe" -Verb RunAs
```

---

## 💻 Supported Hardware & Tested Matrix

OMI **uses the same undocumented WMI interface (`root\wmi:hpqBIntM`) as OMEN Gaming Hub**. Compatibility is strictly scoped as follows:

| Category | Boards / Models | Status & Behavior |
| :--- | :--- | :--- |
| **Directly Verified** | `8C58` (HP OMEN Transcend 14, 14-fb0xxx), `8D26` (HP OMEN 16, 16-ap0xxx) | Full mode, fan, `+15 W` power gain, GPU power (`0x22`), and lighting support verified on hardware. |
| **Owner-Reported** | `8748`, `8EEC`, `8DCF`, `88D2`, `88EE`, `8BAB`, `8A26`, `8BCD`, `8BAD`, `8787`, `8E10`, `8BBE`, `8A4C` | Reported working by owners; uses firmware-reported capabilities (`0x28`/`0x2F`). |
| **OMEN / Victus Family** | Boards in `Families.Omen`, `Families.Victus`, `Families.VictusS` (`src/Platform.cs`) | Adaptive probing of `0x28`, `0x2F`, `0x21`, and mode bytes. |
| **Unknown / Unlisted Boards** | Any other HP board | **Read-only monitoring by default.** Requires explicit, logged user opt-in before firmware writes are permitted. |

---

## 🔒 Privacy, Network & Warranty / Risk Disclaimers

- **Network / Telemetry Statement:** OMI sends **zero** telemetry, usage analytics, or device identifiers. The only outbound network traffic is an optional HTTPS check to GitHub's Releases API (`Update.cs`), which verifies `SHA256SUMS.txt` and Authenticode signatures before staging any update.
- **Warranty & Risk Disclaimer:** OMI does **not** perform CPU/GPU overclocking, undervolting, MSR/SMU writes, or third-party kernel driver injection, and keeps HP's `+15 W` Smart Performance Gain cap. However, overriding fan curves, disabling OEM background software, or using extreme fan modes (`Turbo6200` / `>4800 RPM`) is done at your own risk. HP's official support expects OMEN Gaming Hub.
- **Restore / Rollback Procedure:**
  1. Right-click the OMI tray icon → **Restore OEM defaults** (resets mode to Balanced, `0x29` TDP to `BaseTdp`, `0x22` GPU power to `GpuBase`, and hands fans back to BIOS).
  2. For full removal, open **Settings → Reset** (re-enables HP OMEN tasks, hands keyboard lighting back to Windows, resets firmware, and deletes settings/logs) or run `%ProgramFiles%\OMI\uninstall.cmd` as Administrator.

---

## 📁 Project Architecture

```
src/
├── Engine.cs          # Thermal policy, fan stepping logic, settings, keep-alive loop
├── Ui.cs              # Main window code, HUD triggers, smooth scrolling, key hook
├── Ui.xaml            # Modern translucent glass WPF layout and visual components
├── Profile.cs         # Multi-profile manager, process triggers, hotkey dispatcher
├── OverlayWindow.cs   # Always-on-top game-safe non-activating telemetry overlay
├── Theme.cs           # Cached brushes, animations, font loading, UI choice tables
├── Controls.cs        # Custom segmented bars, color strip pickers, click-through OSD
├── Keyboard.cs        # Visual interactive keyboard geometry renderer
├── Hardware.cs        # WMI / BIOS mailbox communication (hpqBIntM) + Demo hardware
├── Platform.cs        # Verified HP OMEN & Victus hardware capability profiles
├── Lighting.cs        # 4-zone / per-key HID lighting controller
├── Curve.cs           # Custom fan curve editor with cached rendering
├── Sensors.cs         # RAPL CPU power counters, ACPI thermals, and GPU polling
├── Display.cs         # Built-in display refresh rate management
├── Hid.cs             # Native HID / LampArray device interface
├── Support.cs         # Diagnostics report & GitHub issue prefill builder
├── Update.cs          # Self-update downloader & staging
└── Program.cs         # Application entry point, single-instance mutex, CLI flags
```

---

## 📄 License & Trademarks

- **Code**: Licensed under [GPL-3.0-or-later](LICENSE).
- **NuGet Packages (GitHub Packages)**: Reusable libraries (`Omi.HpBios`, `Omi.Sensors`, `Omi.Display`, `Omi.Lighting`) under `packages/` are published to GitHub Packages via `.github/workflows/packages.yml` (`https://nuget.pkg.github.com/JITHINDSK1/index.json`).
- **Architecture & AI Handoff**: See [AI_HANDOFF.md](AI_HANDOFF.md) for the complete file map, dependency graph, build pipeline, and GitHub Packages evaluation.
- **Audit**: See [AUDIT_FINDINGS.md](AUDIT_FINDINGS.md) and [docs/AUDIT_AND_CHANGES.md](docs/AUDIT_AND_CHANGES.md).
- **Fonts**: IBM Plex Sans / Mono licensed under the [SIL Open Font License 1.1](fonts/OFL.txt).
- **Trademarks**: *OMEN* and *Victus* are registered trademarks of HP Inc. This project is independent and not affiliated with HP.

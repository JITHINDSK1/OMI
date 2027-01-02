# OMI — Hardware Control & UI Overhaul

> **Stable · [OMI v3.1.1](https://github.com/JITHINDSK1/OMI/releases/tag/v3.1.1)** · [Release notes and rollback](docs/changes-v3.1.1.md) · [Verification](ARCHITECTURE_AUDIT.md)

> **New in 3.1.1** · Quiet Auto targets zero below 60 °C when sensor and firmware checks pass. A brief missing sample after a recent cool reading can be tolerated for up to 2.5 seconds while both fans are already stopped.

> **New in 3.1.0** · Open **Keyboard → Custom** to layer effects, choose palettes and control which zones participate. Save the full mix as a lighting preset.

> **New in 3.0.2** · Fan startup waits for feedback. OMEN Quiet and Fan Stop explain sensor blocks. Battery transitions restore cooling when Manual is unavailable. Firmware determines actual RPM.

> **New in 3.0.1** · Disk logging is off by default. Turn on **Save diagnostic logs** for troubleshooting. Enable **Disable Windows animations at 60 Hz** in Settings to temporarily reduce Windows effects while OMI runs.

> Open **Settings → Diagnose My Laptop** for a filtered local report. In **Keyboard → Lighting Presets**, use **Apply** beside **Save Current** to resend the current settings. Auto-apply stays enabled. Hardware support varies by board and BIOS.


<p align="center">
  <strong>Ultra-lightweight, zero-bloat hardware companion for HP OMEN and Victus laptops.</strong><br>
  Complete control over fans, thermal modes, power gain, customizable profiles, keyboard remapping, and RGB lighting — without OMEN Gaming Hub's telemetry, ads, or background services.
</p>

<p align="center">
  <a href="https://github.com/JITHINDSK1/OMI/releases/latest"><img alt="Latest Release" src="https://img.shields.io/github/v/release/JITHINDSK1/OMI?color=success&style=for-the-badge"></a>
  &nbsp;
  <a href="https://github.com/JITHINDSK1/OMI"><img alt="GitHub Repo" src="https://img.shields.io/badge/GitHub-Repository-238636?style=for-the-badge&logo=github"></a>
  &nbsp;
  <a href="docs/laptops.md"><img alt="Supported Laptops" src="https://img.shields.io/badge/127%20Boards%20Tracked-Laptops-3F8CFF?style=for-the-badge"></a>
  &nbsp;
  <a href="docs/research.md"><img alt="Firmware Research" src="https://img.shields.io/badge/Firmware%20Specs-hpqBIntM-1F6FEB?style=for-the-badge"></a>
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
1. Download **[OMI-Setup.exe](https://github.com/JITHINDSK1/OMI/releases/latest/download/OMI-Setup.exe)** from the [Latest Release](https://github.com/JITHINDSK1/OMI/releases/latest).
2. Run **`OMI-Setup.exe`**.
3. **Done!**
   - Installs OMI cleanly into `%ProgramFiles%\OMI` with admin-protected ACLs, storing runtime configuration under `%ProgramData%\OMI` (migrating any legacy `%LOCALAPPDATA%\Programs\OMI` settings).
   - Creates Start Menu and Desktop shortcuts.
   - v2.5 configures elevated startup. In v3, enable it explicitly in Settings. Existing tasks are left in place.
   - Starts running in the system tray.
   - **Signing** uses a self-signed JITHINDSK1 certificate. Verify the source, digest and signer independently before running. v3 leaves Windows trust settings alone. Automatic updates can fail closed on systems that do not trust the signer.

> [!TIP]
> The [Releases page](https://github.com/JITHINDSK1/OMI/releases/latest) also includes the Windows x64 ZIP and SHA-256 checksums.

### Option 2: Standalone Portable Binary
If you prefer not to install anything:
1. Download **[OMI.exe](https://github.com/JITHINDSK1/OMI/releases/latest/download/OMI.exe)** directly.
2. Place it in any folder and run it as Administrator.

---

## ⚡ What is this Overhaul?

This overhaul transforms the laptop companion into **OMI** — an ultra-lightweight interface with a **Silk Blend** gradient background, translucent glass card styling, an always-on-top telemetry overlay, stepped fan cooling, multi-profile customization with instant <kbd>Alt</kbd> + <kbd>W</kbd> switching, keyboard remapping, and low idle overhead:

- **Silk Blend Background**: Smooth static Silk Blend linear gradient (`#16130E` → `#0C1617` → `#63959C`) with hardware-accelerated WPF animations when open, plus lazy WPF unloading (`UnloadUi()`) so closing to the system tray tears down the visual tree cleanly.
- **Customizable Profiles with <kbd>Alt</kbd> + <kbd>W</kbd> Hotkey**: Create unlimited tailored profiles (Gaming, Productivity, Silent Night, Heat Wipe) configuring starting fan speeds (Auto Curve, 0 RPM silent, Fixed, 5700 RPM Turbo, 6200 RPM Heat Wipe), power gain, and RGB lighting.
- **Process Auto-Boost Triggers & In-App Process Picker**: Automatically ramp fan speeds and mode when specific games or background operations launch, with a convenient running application selector modal (no browsing File Explorer).
- **Automatic fan stops** require fresh, cool readings. Missing or indirect data can keep the fans running, including when a dedicated GPU sleeps.
- **Stepped Fan Deceleration**: Prevents harsh mechanical wear and sudden acoustic drops by ramping down speeds progressively (e.g. `6200` ➔ `5700` ➔ `4800` ➔ `3300` ➔ `2300` ➔ `1800` ➔ `0 RPM`).
- **Pinned Performance Overlay (`OverlayWindow`)**: Non-activating, Alt+Tab-hidden (`WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`) floating telemetry HUD that stays visible over apps and Windowed Fullscreen / Borderless games without stealing focus *(see Anti-Cheat Caveat below)*.
- **Global Hotkeys**:
  - <kbd>Alt</kbd> + <kbd>W</kbd>: Cycle custom profiles with live HUD status notification.
  - <kbd>Win</kbd> + <kbd>O</kbd>: Cycle performance modes (**Quiet**, **Balanced**, **Performance**, **Unleashed**) with a 5-second click-through HUD overlay.
  - <kbd>Fn</kbd> + <kbd>Q</kbd>: Toggle **5700 RPM Turbo Mode** outside Quiet without switching power profiles.
  - <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>K</kbd>: Emergency keyboard lock/unlock toggle.
- **Heat Wipe Mode (6,200 RPM Overdrive)**: Dedicated in-app tab for rapid maximum-airflow thermal dissipation.
- **System-Wide Keyboard Remapping**: Zero-allocation low-level Windows hook (`WH_KEYBOARD_LL`) with quick presets (Caps Lock ➔ Ctrl, Caps Lock ➔ Esc, Swap Alt ↔ Win, etc.) and interactive key-capture.
- **Per-Key & Chassis Light Bar RGB**: Customize individual keys, rows, or 4-zone keyboards plus OMEN MAX / chassis Light Bars (`Keyboard | Light Bar | Remap Keys`) with real-time **Screen** colour sync, per-zone / per-LED effect masks (`Breathe`, `Cycle`, `Wave`, `Screen` on selected regions while others hold static colours), 200% brightness overdrive (`Rgb.Boost`), 9 built-in Light Bar presets, gradient editors, savable custom presets, Windows Dynamic Lighting handoff, and one-click reset.
- **Background memory** measured 42.02 MiB in a short demo run. See the [benchmark report](ARCHITECTURE_BENCHMARKS.md) for overlay and open dashboard measurements.

---

## 🚀 Key Features

### 1. Thermal & Performance Modes
| Mode | Behavior & Target |
| :--- | :--- |
| **Quiet** | Auto requests zero below 60 °C on both chips with fresh direct temperatures, valid fan readings and a cool chassis. Either chip reaching 60 °C restarts cooling. Quiet replaces Manual with Auto. |
| **Balanced** | Uses the board profile and the selected fan curve. |
| **Performance** | Elevated power ceilings and aggressive cooling for heavy workloads and gaming. |
| **Unleashed** | Separate performance and cooling settings. Battery fan control also works in Balanced and Performance, subject to firmware limits. |

### 2. Fan Controls & Thermal Guard
- **Zero RPM** is conditional. Linked cooling requires both chips to be cool before stopping. A custom curve cannot bypass the board minimum when the automatic stop conditions fail.
- **Sequential Stepping**: Gradual step-by-step deceleration to ease fan motor bearing strain and avoid distracting noise spikes.
- **High-Airflow Profiles**:
  - `5700 RPM Mode` uses <kbd>Fn</kbd> + <kbd>Q</kbd> outside Quiet without changing power profiles.
  - Quiet Auto requests BIOS cooling while awaiting reliable startup readings. Sustained sensor loss after a stop restarts cooling. ACPI alone cannot authorize forced zero. Keep Thermal Guard enabled. Firmware may maintain a minimum speed.
  - **Settings → Diagnose My Laptop** reports HP mode (0x1A) and power gain (0x29) errors separately. On 8D26, a zero offset skips automatic gain writes unless OMI needs to undo a previous gain.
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
| `CpuHardCeiling` / `GpuHardCeiling` | `95 °C` / `88 °C` | These thresholds apply across modes while Thermal Guard is enabled. |
| `StallCpu` / `StallLevelSum` | `70 °C` / `< 10` | Engages max fan if warm and combined fan level is stalled |
| `MissingSensorTimeoutSec` | `30 s` | Engages fail-safe max fan if a previously working CPU/active-GPU sensor drops out |

### 3. Pinned Telemetry Overlay & Anti-Cheat Caveat
- **Show performance overlay** opens the compact CPU, GPU and fan HUD. **All Stats overlay** replaces it with the metrics chosen under **Configure All Stats**. You can switch back to the compact HUD at any time.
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

### 5. Custom Lighting (Keyboard & Light Bar)

**Keyboard → Custom** combines up to eight layers on supported RGB keyboards. Each layer holds up to 24 ordered swatches. The keyboard map follows the lamp or zone layout reported by the device.

1. Choose **Cycle**. Pick a swatch, choose **Only this**, then edit it with the picker or hex field. Use **+ Color** to add another swatch. **Exclude color** skips a swatch without deleting it. **Steps** uses the enabled colors in order. **Fade** blends between them.
2. Select keys on the map (Ctrl-click to extend), then choose **Only selected**. Use **+ Add**, **- Exclude** or **All zones** to change the active layer's coverage.
3. Select another zone and choose **+ Layer**. Try **Breathe** on WASD over a blue and purple cycle. Later layers cover earlier ones. Reduce **Mix** to show both, or use **Earlier**, **Later** and **Mute**. **Rate** changes one layer while the main speed and brightness sliders affect the whole mix.
4. Edits apply automatically. **Save Current** stores the entire mix as a keyboard lighting preset. Syncing the light bar copies a single frame. White-only and Windows-only keyboards cannot run Custom.


- **Keyboard Tab**: Choose between **Key**, **Row**, **Zone**, or **All** granularities across **Static**, **Breathe**, **Cycle**, **Wave**, **Screen** (real-time 16×9 GDI desktop/game colour matching), or **Windows Dynamic Lighting** modes, assign hex colors per key/zone, push brightness up to **200% LED Overdrive** (`Rgb.Boost` peak + gamma + sub-LED luminance push), and save/delete custom presets.
- **Selective Effect Zones & LEDs**: Keep key/zone and Light Bar LED selectors active in **Breathe**, **Cycle**, **Wave**, and **Screen** — use **Only selected**, **+ Add**, **- Exclude**, or **All zones / All LEDs** (persisted via `LightEffectZones`, `BarEffectZones`, and presets' `EffectZones`) to animate or screen-sync specific zones/keys/LEDs while excluded regions hold their static base color.
- **Light Bar Tab (OMEN MAX / HID LampArray)**: Dedicated `Keyboard | Light Bar | Remap Keys` sub-tab for chassis light bars (`All | Left | Center | Right | LED`) with selective effect-LED masking, 9 built-in presets, custom gradient stops, savable user presets, sync-with-keyboard, and Windows Dynamic Lighting handoff.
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

### 8. Graphics / MUX Switching, Sensors & Self-Update
- **Graphics / MUX Switch & Auto Advanced Optimus**: Reads BIOS `0x28` byte 7 (`Info.GpuModes`) and automatically exposes every hardware-supported graphics mode in **Settings → Graphics / MUX Switch** and the **Tray → Screen** menu (`Hybrid` [bit 2], hardware MUX `Discrete` [bit 4], **`Advanced Optimus`** [bit 8, automatically shown when supported by the laptop], and `iGPU only` [bit 1] which pauses dGPU polling). Switches via legacy BIOS `0x52` and prompts for the required restart.
- **OMEN and Victus profiles** use board IDs, model information and firmware capabilities. Simulations cover 127 identifiers. Hardware compatibility varies by model and BIOS.
- **Zero-Telemetry Self-Update**: Checks `JITHINDSK1/OMI` over HTTPS (`api.github.com` with `github.com/.../releases/latest` fallback), downloads and verifies `SHA256SUMS.txt` + `WinVerifyTrust` Authenticode signatures in-app via **Update now** → **Restart OMI to update** (falling back to the Releases page only if download/signature verification fails).

### 9. Hotkeys & Shortcuts Summary
| Shortcut | Action |
| :--- | :--- |
| <kbd>Alt</kbd> + <kbd>W</kbd> | Cycle Custom Profiles + Show HUD Overlay |
| <kbd>Win</kbd> + <kbd>O</kbd> | Cycle Modes (Quiet ➔ Balanced ➔ Performance ➔ Unleashed) + Show HUD Overlay |
| <kbd>Fn</kbd> + <kbd>Q</kbd> | Toggle 5700 RPM outside Quiet + Show HUD Overlay |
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

## 🛡️ Battle-Tested Firmware Layer, 127 Tracked Boards & Sensor Tracking

OMI is built upon **[OhMan](https://github.com/P4R1H/Ohman)** (`P4R1H/Ohman`), inheriting its reverse-engineered HP BIOS control layer, hardware safety guards, and community-verified board tables rather than relying on fragile trial-and-error register writes.

### Why It's Battle-Tested
- **Reverse-Engineered Against OMEN Gaming Hub (`docs/research.md`)**: Every BIOS mailbox opcode in `root\wmi:hpqBIntM` — performance modes (`0x1A`), max fan (`0x27`), manual fan levels (`0x2E`), fan count (`0x10`), fan tables (`0x2F`), system-design capabilities (`0x28`), concurrent power budget (`0x29`), GPU power (`0x22`), graphics MUX switching (`0x52`), and 4-zone lighting (`0x20009`) — plus OMEN key events (`hpqBEvnt`) was verified byte-for-byte against OGH background logs, decompiled OGH SDKs, and the Linux kernel `hp-wmi` driver.
- **No Risky Direct EC Register Poking**: OMI communicates strictly through HP's sanctioned BIOS mailbox and HID `LampArray` (`0x59`) interfaces without installing third-party kernel drivers or writing raw embedded-controller registers (avoiding EC corruption on 2025+ OMEN MAX platforms where EC register maps differ).
- **Desktop & External Peripheral Guards (`Platform.cs`, `Hid.cs`)**: `Platforms.IsDesktop()` checks SMBIOS `Win32_SystemEnclosure.ChassisTypes` and `Model` so HP desktops (e.g. Victus 15L / OMEN 25L–45L) remain safely read-only, while `LampArray.Internal` guards external USB RGB keyboards from being hijacked from Windows Dynamic Lighting.
- **Thermal Guard** checks temperatures and fan feedback on a 10-second timer. Hot samples can also queue an immediate check. Active protection takes priority over manual fan requests. Keep Thermal Guard enabled.

### Supported Hardware Matrix (127 Unique Tracked Boards)
Board capability tables in [`src/Platform.cs`](src/Platform.cs) and [`docs/laptops.md`](docs/laptops.md) cover **127 unique HP baseboard IDs** across OMEN, OMEN Transcend, OMEN MAX, HyperX OMEN, and Victus lineups:

| Category | Boards / Models | How It Is Tracked & Driven |
| :--- | :--- | :--- |
| **Reference-Verified Profile (`Platforms.Known`)** | `8C58` (HP OMEN Transcend 14, `14-fb0xxx`) | Verified byte-for-byte against OMEN Gaming Hub `1101.2608` logs (`+15 W` gain, `0x22` GPU power, `0x2E` curves, 4-zone RGB, `hpqBEvnt`). |
| **Owner-Confirmed Boards (`OwnerReported`, 53 boards)** | 53 confirmed boards across OMEN 15/16/17, Transcend 14/16 (`8E41`, `8BB3`), OMEN MAX (`8D41`, `8D87`), HyperX OMEN (`8EEC`, `8EDD`), and Victus 15/16 (`8A25`, `8A3D`, `8BC2`, `8BD4`, `8BD5`, `8C99`, `8C9C`, `8E5C`, etc.) | Confirmed by laptop owners using [`docs/laptops.md`](docs/laptops.md#verifying-your-laptop); includes per-board quirks (`ZoneSlotOrder` for `8F21`, Power Gain fallback policy for `8BCD` and `8D26`, `WhiteOnly` single-color backlight detection). |
| **Linux `hp-wmi` & OMEN / Victus Families (127 unique IDs total)** | **97** `Families.Omen` + **23** `Families.Victus` + **8** `Families.VictusS` + **53** `OwnerReported` + the reference profile (`8C58`) and board-specific entries such as the `8F21` lighting slot mapping | Auto-matched by baseboard ID (`Win32_BaseBoard.Product`) plus `Win32_ComputerSystem.Model` (`OMEN`, `Victus`, `HyperX`, `Pavilion Gaming`) & `SystemFamily`. Reads `0x28` system-design bytes, `0x2D` fan counts, and `0x2F` fan tables dynamically across policy versions (`v0` / `v1` / `v2+`) and Victus mode bytes (`0x00`/`0x01`/`0x03`). |
| **Unlisted OMEN / Victus vs. Unknown HP Boards & Desktops** | Unlisted OMEN/Victus laptops vs. non-family HP boards / desktops | **Unlisted OMEN/Victus laptops:** profiled via `Platforms.Generic()` from live firmware answers. **Desktops (`IsDesktop`) & unknown boards:** **read-only monitoring by default** (`ReadOnly = true`). |

### How Telemetry & Sensors Are Tracked (`src/Sensors.cs`)
Hover over the CPU temperature for its source. Windows zone temperatures can differ from the CPU die temperature.
1. OMI reads available HWiNFO, Core Temp, LibreHardwareMonitor or OpenHardwareMonitor data and can use HP numeric sensors.
2. Windows PDH, ACPI and MPTF provide fallback estimates. OMI rejects suspect low or frozen zones and filters old samples before making fan decisions.
3. HP BIOS command `0x23` reads board probes. These can increase cooling demand without replacing a missing CPU temperature.
4. NVIDIA telemetry uses `nvidia-smi` with retry backoff. On multi-GPU systems the hottest valid NVIDIA temperature determines the row shown. Windows GPU counters can provide utilization and memory when supported.

> [!TIP]
> **Help Verify Your Laptop (5 Minutes):** Run `tools\support-info.cmd` (or `OMI.exe --lamps` for per-key RGB / Light Bar `LampArray` discovery) and open a [Verify my laptop](.github/ISSUE_TEMPLATE/verify-laptop.yml) issue so your board ID is promoted to `OwnerReported` in [`src/Platform.cs`](src/Platform.cs).

---

## 🔒 Privacy, Network & Warranty / Risk Disclaimers

- **Network / Telemetry Statement:** OMI sends **zero** telemetry, usage analytics, or device identifiers. The only outbound network traffic is an optional HTTPS update check (`Update.cs`) against `JITHINDSK1/OMI` (`api.github.com` with `github.com/.../releases/latest` HTTPS redirect fallback when rate-limited), which downloads and verifies `SHA256SUMS.txt` + `WinVerifyTrust` Authenticode signatures to stage updates in-app (or opens the GitHub Releases page if signature/network verification fails).
- **Warranty & Risk Disclaimer:** OMI does **not** perform CPU/GPU overclocking, undervolting, MSR/SMU writes, or third-party kernel driver injection, and keeps HP's `+15 W` Smart Performance Gain cap. However, overriding fan curves, disabling OEM background software, or using extreme fan modes (`Turbo6200` / `>4800 RPM`) is done at your own risk. HP's official support expects OMEN Gaming Hub.
- **Restore / Rollback Procedure:**
  1. Right-click the OMI tray icon → **Restore OEM defaults** (resets mode to Balanced, `0x29` TDP to `BaseTdp`, `0x22` GPU power to `GpuBase`, and hands fans back to BIOS).
  2. In v3, use **Settings → Reset** first if you want to remove settings. Exit from the tray and run `%ProgramFiles%\OMI\uninstall.cmd` as Administrator. The v3 uninstaller retains configuration and legacy folders for rollback. Back up before using older uninstallers.

---

## 📁 Project Architecture

```
src/
├── CoreHost.cs        # Pure Win32 daemon host (tray, hotkeys, LL hook, power events, lazy WPF launcher)
├── Engine.cs          # Thermal policy, fan stepping logic, settings, keep-alive loop
├── Ui.cs              # Lazy WPF main window, WpfLauncher, GPU-accelerated pages, UnloadUi()
├── Ui.xaml            # Modern translucent glass WPF layout and visual components
├── Profile.cs         # Multi-profile manager, process triggers, System.Threading.Timer auto-boost
├── OverlayWindow.cs   # Pure Win32 UpdateLayeredWindow telemetry HUD + NativeOsd toasts
├── Theme.cs           # Cached brushes, animations, font loading, UI choice tables
├── Controls.cs        # Custom segmented bars, color strip pickers, LightBarView preview, legacy OSD
├── Keyboard.cs        # Visual interactive keyboard geometry renderer
├── Hardware.cs        # WMI / BIOS mailbox (hpqBIntM), NativePower, NativeMemory, NativeProc, DemoHardware
├── Platform.cs        # Verified HP OMEN & Victus hardware capability profiles & GuardLimits
├── Lighting.cs        # 4-zone / per-key / Light Bar HID lighting controller & presets
├── Curve.cs           # Custom fan curve editor with cached rendering
├── Sensors.cs         # Zero-alloc PDH + ACPI thermals, RAPL power, GlobalMemoryStatusEx, nvidia-smi
├── Display.cs         # Built-in display refresh rate management
├── Hid.cs             # Native HID / LampArray device interface
├── Meta.cs            # Shared assembly product, company, and version metadata
├── Setup.cs           # Standalone WinForms installer (OMI-Setup.exe) deploying with admin-only ACLs
├── Support.cs         # Diagnostics report & GitHub issue prefill builder
├── Update.cs          # HTTPS updater + web fallback, SHA-256 & WinVerifyTrust verification
└── Program.cs         # Application entry point, single-instance mutex, CLI flags
```

---

## 👨‍💻 About the Developer

I'm **Jithin Reddy Gurrala**, an 18-year-old Computer Science student from India with a passion for technology, hardware, performance optimization, and software development.

OMI started as a personal project to recreate the performance overlay of OMEN Gaming Hub without its excessive resource consumption. What began as a modification of OhMan gradually evolved into a comprehensive, lightweight hardware management suite.

OMI is independently maintained by me, using AI-assisted development. Every feature, design decision, optimization, and iteration is personally directed and tested by me.

My goal is simple: give users greater control over the hardware they own, without unnecessary bloat, advertisements, or telemetry.

### Acknowledgements

Special thanks to [P4R1H](https://github.com/P4R1H), the original developer of [OhMan](https://github.com/P4R1H/ohman), whose hardware research and open-source foundation made OMI possible.

- **Developer**: [JITHINDSK1](https://github.com/JITHINDSK1)
- **Project**: Independently developed and maintained
- **License**: GPL-3.0-or-later

If you find OMI useful, consider leaving a ⭐ on the repository. Feedback, bug reports, and contributions are always welcome!

---

## 📄 Contributing, License & Trademarks

- **Contributing**: See [CONTRIBUTING.md](CONTRIBUTING.md) before opening a laptop support issue or pull request.
- **Code of Conduct**: See [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md).
- **Security Policy**: See [SECURITY.md](SECURITY.md) to report vulnerabilities privately via GitHub Security Advisories.
- **Code License**: Licensed under [GPL-3.0-or-later](LICENSE).
- **NuGet Packages (GitHub Packages)**: Reusable libraries ([Omi.HpBios](https://github.com/users/JITHINDSK1/packages/nuget/package/Omi.HpBios), [Omi.Sensors](https://github.com/users/JITHINDSK1/packages/nuget/package/Omi.Sensors), [Omi.Display](https://github.com/users/JITHINDSK1/packages/nuget/package/Omi.Display), [Omi.Lighting](https://github.com/users/JITHINDSK1/packages/nuget/package/Omi.Lighting)) under `packages/` are published via `.github/workflows/packages.yml`.
- **Architecture & AI Handoff**: See [AI_HANDOFF.md](AI_HANDOFF.md) for the complete file map, dependency graph, build pipeline, and GitHub Packages evaluation.
- **Audit & Changelog**: See [AUDIT_FINDINGS.md](AUDIT_FINDINGS.md) and [docs/AUDIT_AND_CHANGES.md](docs/AUDIT_AND_CHANGES.md).
- **Fonts**: IBM Plex Sans / Mono licensed under the [SIL Open Font License 1.1](fonts/OFL.txt).
- **Trademarks**: *OMEN* and *Victus* are registered trademarks of HP Inc. This project is independent and not affiliated with HP.

# OMI — Hardware, Sensor, Power & Overclocking Audit & Changelog

This document audits every subsystem in OMI (`src/`) that reads sensors or modifies fan, power, GPU, thermal, or input settings, and records all major changes through the pure-Win32 daemon / lazy-WPF memory refactor.

---

## v2.4.2 release audit

Reviewed the [v2.4.2 release](https://github.com/JITHINDSK1/OMI/releases/tag/v2.4.2) at commit `e3643cc` on December 8, 2026. The review covers the two overlay modes, telemetry lifetimes, the direct Power Gain control, and the published Windows artifacts.

### Verification results

| Check | Result | Coverage |
| :--- | :--- | :--- |
| Board compatibility | **Passed in simulation** | 127 unique board IDs, including 53 owner-reported entries. Tests exercised firmware-data fallback, legacy policy, desktop exclusion, adapter and battery gates, board-specific lighting slot mappings, and the +15 W Power Gain cap. |
| Native overlay lifecycle | **Passed on Windows** | 20 create/close cycles without GDI handle growth. Switching between Compact and All Stats destroys the previous window, and turning off the overlay closes the active window. WPF search, metric selection, removal, and blank profiles also passed. |
| Telemetry and frame statistics | **Passed in synthetic tests** | Only selected rows contribute subscriptions. Disabled rows have no graph history. Frame statistics use timestamped presents. PresentMon starts only when All Stats has a frame metric, a configured process, and an available collector. Live ETW capture was outside this rerun. |
| Windows release artifacts | **Hashes matched** | The installer, app executable, and x64 ZIP matched the release SHA-256 manifest. Both executables reported version 2.4.2 and included a signature from `CN=JITHINDSK1`. The audit host returned `UnknownError` for Authenticode verification, so local trust was not established. |
| Bundled frame collector | **Hash and license verified** | The PresentMon executable embedded in the released OMI binary matched the pinned upstream SHA-256. Its license was present as an embedded resource. |

### Open findings

| Priority | Finding | Evidence and effect |
| :--- | :--- | :--- |
| Medium | Profiles can skip Power Gain even when the main slider is available. | [Profile application](../src/Profile.cs#L251) checks the platform's standard capability flag. [The engine](../src/Engine.cs#L1305) also allows the direct slider on 8D26 with a valid firmware base. Applying a profile on that board can therefore leave the previous offset in effect. |
| Medium | Repeated NVIDIA telemetry failures require an app restart to retry. | [The sensor loop](../src/Sensors.cs#L807) skips NVIDIA queries after five failures, and [the failure count](../src/Sensors.cs#L932) resets only after a successful query. This behavior also exists in v2.3.5. |
| Low | OEM restore can log a requested power budget as restored after a skipped or failed write. | [The restore path](../src/Engine.cs#L812) makes a conditional firmware request and [prints a summary](../src/Engine.cs#L824) regardless of the individual result. The summary does not establish that the BIOS applied the budget. |

On 8D26, the direct slider requests up to +15 W when firmware provides a valid base and the AC power gate passes. The request and test results establish code behavior. Actual wattage changes, per-board firmware acceptance, live in-game frame capture, and GPU sleep behavior require on-device verification.

---

## 1. Safety & Overclocking Audit (What OMI Does and Does Not Touch)

| Area | Status in Current Code | Exact Mechanism & Limits |
| :--- | :--- | :--- |
| **CPU Overclocking / Undervolting** | **Not implemented (None)** | OMI does **not** alter CPU multipliers, BCLK, core voltages, V/F curves, PBO/CO, or AMD SMU/Intel MSR registers. No `WinRing0`, `RyzenAdj`, or third-party kernel drivers are used. |
| **GPU Core / Memory Overclocking** | **Not implemented (None)** | OMI does **not** touch GPU core/memory clock offsets, fanless VBIOS flashes, or NVAPI overclocking. |
| **CPU / Concurrent Power Limits (`0x29`)** | **OEM BIOS-bounded (`+0` to `+15 W`)** | Uses HP's BIOS WMI interface `hpqBIntM` opcode `OP_CPU_POWER_SET (0x29)` via `SetConcurrentTdp(watts)` (`src/Hardware.cs`). Sends `{ 0xFF, 0xFF, 0xFF, watts }`, leaving PL1/PL2/PL4 untouched (`0xFF`) and adjusting only HP's Smart Performance Gain concurrent CPU+GPU budget (`BaseTdp` to `BaseTdp + TdpGainMax`, clamped to `0..15` in `Engine.cs`, `Profile.cs`, and `Platform.cs`). |
| **GPU Power / Dynamic Boost (`0x21`/`0x22`)** | **OEM BIOS presets only** | Uses `OP_GPU_POWER_SET (0x22)` (`{ cTGP, PPAB, DState, PeakTemp }`) with HP's stock 3 levels (`GpuBase`, `GpuBoost`, `GpuMax`, e.g. `{0,0,1,75}`, `{0,1,1,87}`, `{1,1,1,87}`), only when `0x21` responds. |
| **Windows Power Mode Overlay** | **Standard OS power overlay** | `SetWinPowerOverlay` (`src/Engine.cs`) mirrors the active OMI mode into the standard Windows power-mode overlay when `SyncWinPower` is enabled. Does not force hidden OS power-plan hacks or unlock hidden processor throttle bypasses. |
| **Fan Control (`0x2E`/`0x27`) & Thermal Guard** | **HP BIOS WMI with thermal safety** | Uses `OP_FAN_LEVEL_SET (0x2E)` and `OP_MAX_FAN_SET (0x27)` with keep-alive `OP_FAN_COUNT (0x10)`. Thermal Guard (`GuardTick` in `src/Engine.cs`) enforces emergency/max fan on high CPU/chassis temperatures or stalled fans, while allowing explicit user fan overrides (`userFanOverrideUntil` 60 s release window) and full fan range up to firmware ceiling (`>= 62` in Turbo6200 / Heat Wipe or firmware table ceiling). |

> **Historical Power-Limit Note (`9b8c10a` → `fd3307f`):**  
> An earlier experiment (`9b8c10a`) raised the Power Gain slider cap to `+45 W`, which was **reverted in `fd3307f`** back to HP's stock `+15 W` (`TdpGainMax = 15`, `Math.Min(15, ...)`). Current `main` strictly enforces HP's `+15 W` BIOS cap.

---

## 2. Sensor Reading Audit (`src/Sensors.cs`)

All sensor values in OMI are **read-only telemetry**. OMI never spoofs, clamps-down, or injects synthetic values into OS/BIOS sensors.

1. **CPU / ACPI Temperature (`CpuTemp`)**
   * Primary: Native PDH (`\Thermal Zone Information(*)\Temperature`) reading Kelvin and converting to °C (`k - 273.15`, valid range `10..125 °C`, hottest valid zone wins).
   * Fallback: `root\wmi` `MSAcpi_ThermalZoneTemperature` (with failure backoff after 3 failures).
2. **CPU Load (`CpuLoad`)**
   * Primary: Native PDH (`\Processor Information(_Total)\% Processor Utility`, clamped `0..100%`).
   * Fallback: Win32 `GetSystemTimes` delta calculation (`ReadCpuUtilFallback`).
3. **CPU Frequency (`CpuMhz`)**
   * Native PDH `\Processor Information(_Total)\Processor Frequency` × `\Processor Information(_Total)\% Processor Performance / 100.0`.
4. **CPU Package Power (`CpuWatts`)**
   * Native PDH `\Power Meter(*)\Power` (mW → W, smoothed via `Watts()`): prioritizes `PKG` (`RAPL_Package0_PKG`), with `CPU Power` / `Apu Power` fallback for AMD Ryzen / modern mobile APUs.
5. **GPU Telemetry (`GpuTemp`, `GpuLoad`, `GpuWatts`, `GpuMhz`, `VramUsedMb`, `VramTotalMb`)**
   * NVIDIA systems: Polls `nvidia-smi.exe` only when due (`DueForGpu` avoids waking an idle dGPU unnecessarily; clears stale readings after `GpuStaleMs`).
   * Non-NVIDIA / iGPU fallback: Native PDH `\GPU Adapter Memory(*)\Dedicated Usage` + `Win32_VideoController.AdapterRAM` (`fallbackVramTotalMb`).
6. **System RAM & Battery (`RamUsedGb`, `RamTotalGb`, `RamPercent`, `OnBattery`, `BatteryPercent`)**
   * `GlobalMemoryStatusEx` P/Invoke and `NativePower.ReadBattery` (`GetSystemPowerStatus` P/Invoke; `System.Windows.Forms` removed).
7. **Chassis / IR Temperature & Fan RPM (`src/Hardware.cs`, `src/Engine.cs`)**
   * Chassis/IR temp via BIOS `OP_TEMP (0x23)` (with `FanCurve.UseChassis` safety gating on unmeasured boards).
   * Fan RPM/levels via `OP_FAN_LEVEL_GET (0x2D)` and `OP_FAN_TABLE_GET (0x2F)` (gracefully handling `rc=3` / unsupported `0x2F` on non-gaming HP laptops).

---

## 3. Verified Reference Snapshot (`OMEN Gaming Laptop 16-ap0xxx`, Board `8D26`)

Observed directly on the test machine (`AMD Ryzen AI 7 350 w/ Radeon 860M`, AMD official cTDP `15–54 W`, default `28 W`):

* **BIOS `0x28` (`SystemDesignData`)**: `E6 00 2D 01 0B 00 01 07 2D 00 00 00 ...`
  * Adapter limit: `230 W` (`0xE6`)
  * `DefaultPl4`: `0 W` (individual PL1/PL2/PL4 bytes left `0xFF` on `0x29`)
  * `DefaultConcurrentTdp`: `45 W` (`0x2D`)
  * OMI request range for that base: `45 W` (`+0 W`) to `60 W` (`+15 W`). The base came from firmware. The upper value is the app limit and was not measured on this board.
* **Windows Power Plan (`powercfg`)**: `Balanced` (`381b4222-f694-41f0-9685-ff5bb260df2e`), `PROCTHROTTLEMAX = 100%`, `PROCTHROTTLEMIN = 5%`.

---

## 4. Chronological Summary of Changes

| Commit | Summary of Change |
| :--- | :--- |
| `564a9f8` | Added dedicated 6200 RPM overdrive fan mode (`Turbo6200` / Heat Wipe) with custom UI view. |
| `bbd5b05`, `1441a5b` | Fixed `StaticResource` / `NamedObject` XAML issues and added comprehensive `README.md`. |
| `199877e` | Added keyboard remapping, per-key lighting, initial RAM optimizations, and removed unused activity/security tabs. |
| `671357c` | Added Input Controls tab (keyboard lock / hardware management). |
| `9b8c10a` → `fd3307f` | Temporarily tested `+45 W` Power Gain slider, then **reverted to stock `+15 W`** and streamlined Keyboard Lock. |
| `c772b9a` | Performance optimizations, Settings scrolling fix, renamed Unleashed & Heat Wipe modes, game-safe overlay overhaul. |
| `8c03333` | Added 1-click install and uninstall scripts and updated docs. |
| `cadc569` | Added customizable profiles system (`Profile.cs`), `Alt+W` quick-switching, running process picker, and auto-boost triggers. |
| `c6cc252`, `6c9dd98` | Rebranded application to **OMI**, added translucent glass UI and GPU-accelerated background. |
| `cec3bd7` | Gracefully handled unsupported fan table opcode `0x2F` (`rc=3`) on non-gaming HP laptops. |
| `cbc29d0` | Implemented 21st.dev Silk Blend gradient background and reduced working set to ~30 MB. |
| `ebea21d` | Standardized build, release workflow, and scripts exclusively to `OMI.exe`. |
| `50acdf1` | Added `OMI-Setup.exe` installer and Authenticode code signing (`CN=JITHINDSK1`) to eliminate SmartScreen warnings. |
| `a8413ed` | Allowed explicit user fan overrides over Thermal Guard (`userFanOverrideUntil`) and unlocked fan speeds beyond 4800 RPM across modes. |
| `254fa6c` | Added customizable keyboard lighting presets (`Lighting.cs`) with save, delete, and built-in themes. |
| `cefc983` | Expanded universal OMEN/Victus compatibility, non-NVIDIA/WMI sensor fallbacks, and aggressive RAM optimization (~8–17 MB WS). |
| `e86fb44` | Switched sensors (`Sensors.cs`) to zero-alloc native PDH, deferred hidden UI construction, and eliminated idle thread wakeups (~0.068% CPU, ~1–15 MB WS). |
| `d35e9c4` | **Group 1:** Hardened Thermal Guard (added `GpuTemp`, active-dGPU staleness refresh, missing-sensor fail-safe, unconditional `95 °C`/`88 °C` hard ceilings, fan-read fail-safe, WMI temp retry/backoff), moved install/config to `%ProgramFiles%\OMI` + `%ProgramData%\OMI` with admin-only write ACLs, disabled `KeyCommand` LPE, and added HTTPS + SHA-256 + Authenticode verification in `Update.cs`. |
| `2a6f8c8` | **Group 2:** Added OEM defaults restore (`ModeBalanced`, `0x29` `BaseTdp`, `0x22` `GpuBase`, `MaxFan(false)`) on exit/unhandled exception/dirty-startup, AC/DC & resume sync, and tray **Restore OEM defaults** action. |
| `b2a746f` | **Group 3:** Enforced lowest-layer WMI bounds in `Hardware.cs`, clamped JSON profile/preset loads, and gated power gain on `!OnBattery` + `0x28` adapter limit. |
| `c960adb` | **Group 4:** Gated unknown/unlisted boards to read-only monitoring by default with explicit logged opt-in and opcode logging. |
| `afe2930` | **Group 5:** Added 20-minute timeout, cool-down auto-exit, and one-time disclosure for `Turbo6200` and `>4800 RPM` manual modes. |
| `df98174` | **Group 6:** Resolved `nvidia-smi.exe`, `schtasks.exe`, `explorer.exe`, and `shutdown.exe` via explicit system paths and moved task XML out of `%TEMP%`. |
| `78891b3` | **Group 7:** Added 10-minute auto-unlock timeout to keyboard lock alongside `Ctrl+Alt+K`. |
| `1190131`..`5898c87` | Finalized audit docs, published `Omi.HpBios`, `Omi.Sensors`, `Omi.Display`, and `Omi.Lighting` packages to GitHub Packages (`v2.1.2`), added `NativeProc`, and shipped GPU-accelerated UI with `TrimFull()` background trim. |
| **v2.2.0 (`CoreHost` + Pure-Win32 Overlay)** | Removed `System.Windows.Forms` from `OMI.exe` and `Omi.Sensors`, replaced `SystemInformation.PowerStatus` with `NativePower` (`GetSystemPowerStatus`), replaced `Process.WorkingSet64` with `GetProcessMemoryInfo` (`NativeMemory`), switched `Profile.cs` to `System.Threading.Timer`, rewrote `OverlayWindow.cs` to pure Win32 `UpdateLayeredWindow` + `System.Drawing`, and extracted `CoreHost.cs` + lazy `WpfLauncher` (`UnloadUi()` on close to tray). |
| **v2.2.1 (`Update.cs` + Telemetry Accuracy)** | Fixed `Update.Repo` (`JITHINDSK1/ohman-with-overlay-and-ui-overhaul`), added `github.com/releases/latest` HTTPS redirect fallback when `api.github.com` hits IP rate limits, updated `Support.IssueUrl` to use `Update.Repo`, exposed thread-safe `Sensors.Current` for instant `MainWindow`/`OverlayWindow` seeding on open, added thread-safe locking around `OverlayWindow` sensor/fan strings, and restored `2000 ms` AC / `3000 ms` battery background sensor polling without sacrificing `< 5 MB` background (`Avg 1.22 MB`), `< 10 MB` overlay (`Avg 4.62 MB`), or `< 20 MB` open (`Avg 10.81 MB`) RAM. |
| **v2.2.1.1 (Updater Verification Release)** | Maintenance patch release (`2.2.1.1`) to verify end-to-end in-app self-update discovery (`Update.Latest()`), `SHA256SUMS.txt` download, Authenticode verification (`WinVerifyTrust`), and `NuGet` (`2.2.1.1`) package publication from `v2.2.1`. |
| **v2.3.0 (OMEN MAX Light Bar, Universal Sensors & In-App Self-Update)** | Added OMEN MAX / HID `LampArray` (`0x59`) Light Bar customization (`Keyboard \| Light Bar \| Remap Keys` tab, `LightBarView`, `LightBarLighting`, `DemoLightBar`, `WinLighting` bar handoff, 9 built-in presets + `lightbar_presets.json`), expanded HP OMEN/Victus `SystemFamily` + passive `0x2D` fan + `0x23` thermal index probing, added multi-source temperature/GPU fallbacks (high-precision PDH thermal zones, `MSAcpi_ThermalZoneTemperature` / `Win32_PerfFormattedData_Counters_ThermalZoneInformation` / `Win32_TemperatureProbe`, `DriverStore\FileRepository` `nvidia-smi.exe`, `\GPU Engine(*)\Utilization Percentage`), implemented in-app `DownloadAndStageUpdate()` self-updating (`Restart OMI to update`) with safe Releases fallback, and republished `Omi.*` packages at `2.3.0`. |
| **v2.3.0.1 (Updater Verification Release)** | Maintenance patch release (`2.3.0.1`) to verify end-to-end `2.3.0` → `2.3.0.1` in-app update checking (`Update.Latest()`), staging (`DownloadAndStageUpdate()` / `SHA256SUMS.txt` / `WinVerifyTrust`), and `2.3.0.1` NuGet package publishing. |
| **v2.3.1 (OMEN MAX 16-ah0000 Static 28°C CPU Sensor Fix)** | Fixed OMEN MAX / `16-ah0000` (`8D41` / `8D87`) getting trapped on Windows' static `~28°C` ACPI thermal zone stub (`301 K`): added `\MPTF Information(*)\Temperature` PDH/WMI support, HP `root\HP\InstrumentedBIOS:HP_BIOSNumericSensor`, zero-alloc Win32 shared-memory & WMI readers for **HWiNFO** (`Global\HWiNFO_SENS_SM2`), **Core Temp** (`CoreTempMappingObjectEx`), **LibreHardwareMonitor**, and **OpenHardwareMonitor**, plus multi-index `0x23` (`{1,0,2,3,4,5}`) `Bios.GetMaxTemperature()` fallback (`Engine.BiosTempFallback`) and clear `static ACPI` tooltip/label when firmware exposes no moving die sensor without an external monitor. |
| **v2.3.2 (200% Keyboard & Light Bar Brightness Overdrive)** | Extended keyboard (`LightLevel`) and Light Bar (`BarLevel`) brightness sliders and preset/profile clamps from `100%` to **`200%`** (`Rgb.Boost()` in `Lighting.cs`), applying proportional peak gain normalization, perceptual gamma lift, and secondary sub-LED luminance push up to `255` hardware diode drive across Static, Breathe, Cycle, and Wave modes on both 4-zone BIOS and HID `LampArray` (`0x59`) devices. |
| **v2.3.3 (Selective Zone & LED Effect Masking)** | Unlocked Keyboard (`Key \| Row \| Zone \| All`) and Light Bar (`All \| Left \| Center \| Right \| LED`) region selectors plus colour editors during **Breathe**, **Cycle**, and **Wave** (`Engine.StepDeviceEffect`, `LightEffectZones`, `BarEffectZones`, `LightPreset.EffectZones`). Added **Only selected**, **+ Add**, **- Exclude**, and **All zones / All LEDs** controls with cyan active-region dots on `KeyboardView` and `LightBarView` while unselected zones/LEDs hold custom static colours, and republished `Omi.*` NuGet packages at `2.3.3`. |
| **v2.3.4 (Upstream OhMan Board Expansion & Hardware Guards)** | Synced verified upstream [P4R1H/Ohman](https://github.com/P4R1H/Ohman) hardware updates: expanded `OwnerReported` from `13` to **`53`** owner-confirmed boards, added `Platforms.IsDesktop()` (`Win32_SystemEnclosure.ChassisTypes` guard keeping HP desktops read-only), disabled unsupported `0x29` power gain on `8BCD` and `8D26` (`NoConcurrentBoards`), added Microdia `8F21` 4-zone colour table slot remapping (`ZoneSlotOrder` + `BiosLighting.Slots`), added `BiosLighting.WhiteOnly` white-backlight detection, added `LampArray.Internal` so external USB keyboards stay with Windows Dynamic Lighting, and bumped `Omi.*` NuGet packages to `2.3.4`. |
| **v2.3.5 (Auto Advanced Optimus MUX, 127 Tracked Boards & Sensor/Timer Optimizations)** | Enabled mode `2` (`Advanced Optimus`) automatically in **Settings → Graphics / MUX Switch** and **Tray → Screen** whenever firmware `0x28` byte 7 bit `8` (`0x08`) is supported (`Engine.GpuModeOffered`), added in-app MUX documentation & tooltips, expanded `Families.Omen`/`Victus`/`VictusS` + `HyperX` model recognition to **127 unique tracked boards**, short-circuited dead WMI thermal classes (`*Dead` flags) + `DateTime.UtcNow` interval comparisons in `Sensors.cs`, reduced idle working-set trim wakeup frequency (`CoreHost.cs`), and republished `2.3.5` release & `Omi.*` packages. |

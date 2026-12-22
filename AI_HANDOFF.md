## Stable v3.0.0

See [final changes, checks and limitations](docs/changes-v3.0.0.md). The earlier RC instructions below are historical. Continue owner testing on Victus and OMEN, especially fan feedback and temperature accuracy.

## 3.0.0-rc.1 handoff

Keyboard Apply is included. Verify rapid zone switches, brightness changes and Windows lighting handoff on real keyboards. Performance measurements predate this keyboard follow-up.

Read [scope and rollback](docs/changes-v3.0.0-rc.1.md), [software checks](ARCHITECTURE_AUDIT.md) and [measurements](ARCHITECTURE_BENCHMARKS.md). Keep v2.5.0 stable. Verify clean installation and uninstall in a VM, owner fan and thermal readback on recent Victus and OMEN boards, and elevated startup opt-in before promotion. The diagnostic check is read-only. Never infer a safe fan write from a board ID or GPU generation.

# OMI — AI & Developer Handoff Reference

> **[OMI v2.5.0](https://github.com/JITHINDSK1/OMI/releases/tag/v2.5.0)** · [Release notes and rollback](docs/changes-v2.5.0.md) · [Verification](ARCHITECTURE_AUDIT.md) · [Measurements](ARCHITECTURE_BENCHMARKS.md)

**Language / Compiler:** C# 5 syntax compatible with Windows in-box `.NET Framework 4.8` `csc.exe` (`%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`).  
**External NuGet Packages:** **None (0)** consumed by OMI. (Four reusable libraries are published from `packages/` to GitHub Packages: `Omi.HpBios`, `Omi.Sensors`, `Omi.Display`, `Omi.Lighting`.)

---

## 1. Root Files & Directories (What Each File Does)

| Path | Purpose |
| :--- | :--- |
| `build.cmd` | Master 6-step build script (see §2). `build.cmd preview` builds only `preview\OMI.exe`. |
| `app.manifest` | UAC `requireAdministrator` + PerMonitorV2 DPI manifest embedded in `OMI.exe`. |
| `app.demo.manifest` | Standard-user (`asInvoker` / no admin) manifest embedded in `preview\OMI.exe`. |
| `setup.manifest` | UAC `requireAdministrator` manifest embedded in `OMI-Setup.exe`. |
| `install.cmd` | Batch installer: trusts `JITHINDSK1.cer`, installs to `%ProgramFiles%\OMI`, sets admin-only write ACLs (`icacls`), migrates `%LOCALAPPDATA%\Programs\OMI` config to `%ProgramData%\OMI`, registers logon task. |
| `uninstall.cmd` | Batch uninstaller: stops `OMI.exe`, removes scheduled tasks (`OMI`, `Ohman`), shortcuts, `%ProgramFiles%\OMI`, `%ProgramData%\OMI`, and legacy `%LOCALAPPDATA%\Programs\OMI`. |
| `JITHINDSK1.cer` | Public self-signed Authenticode certificate (`CN=JITHINDSK1`) generated/exported by `tools\sign.ps1` and embedded into `OMI-Setup.exe`. |
| `OMI.exe` | Signed, elevated production binary. |
| `OMI-Setup.exe` | Signed standalone 1-click installer embedding `OMI.exe`, `uninstall.cmd`, and `JITHINDSK1.cer`. |
| `preview\OMI.exe` | Signed non-elevated demo/preview binary (`DemoHardware`). |
| `tools\sign.ps1` | Signs binaries with `CN=JITHINDSK1` (`SHA256` + RFC 3161 timestamp via `http://timestamp.digicert.com` with offline fallback). |
| `tools\omenprobe.cs` / `.exe` | Standalone elevated CLI to query HP `root\wmi:hpqBIntM` and `hpqBEvnt`. |
| `tools\verify.cmd` | Runs read-only `omenprobe.exe` + ACPI thermal queries and saves `verify.txt`. |
| `tools\support-info.cmd` / `.ps1` | Collects machine/BIOS/OGH diagnostics for GitHub issues. |
| `tools\fantest.*`, `modetest.*`, `powertest.ps1` | Hardware measurement scripts for fans, modes, and Dynamic Boost wattage. |
| `.github/workflows/release.yml` | Tag-triggered (`v*`) Windows CI: runs `build.cmd`, packages `OMI-$tag-win-x64.zip`, computes `SHA256SUMS.txt`, publishes GitHub Release (actions pinned to commit SHAs). |
| `.github/workflows/packages.yml` | Packs and publishes `packages\Omi.*` (`Omi.HpBios`, `Omi.Sensors`, `Omi.Display`, `Omi.Lighting`) to GitHub Packages NuGet registry. |
| `AUDIT_FINDINGS.md` | 28-point security/safety audit (#1–#28) and Phase 2 fix status table. |
| `docs\AUDIT_AND_CHANGES.md` | Hardware/sensor/power/OC audit + chronological commit summary. |
| `docs\research.md` | Reverse-engineered HP `hpqBIntM` opcodes, `0x28` bytes, and `0x10` keep-alive behavior. |
| `docs\laptops.md` | Verified/reported HP OMEN & Victus board notes. |

---

## 2. Build Pipeline (`build.cmd`)

1. Compiles `preview\OMI.exe` (manifest `app.demo.manifest`, no icon) from `SRC` + `RES` + `REFS`.
2. Runs `preview\OMI.exe --make-ico app.ico` so `Program.cs` renders the app icon programmatically.
3. Recompiles `preview\OMI.exe` with `app.ico`.
4. Compiles `OMI.exe` (`app.manifest`) and `tools\omenprobe.exe` (`tools\omenprobe.cs` + `src\Meta.cs`).
5. Signs `OMI.exe` and `preview\OMI.exe` via `tools\sign.ps1`.
6. Compiles `OMI-Setup.exe` (`src\Setup.cs`, `setup.manifest`, embedding `OMI.exe`, `uninstall.cmd`, `JITHINDSK1.cer`) and signs it via `tools\sign.ps1`.

**Referenced .NET Framework 4.8 Assemblies (`REFS` for `OMI.exe` / `preview\OMI.exe`):**  
`System.Management.dll`, `System.Drawing.dll`, `System.Xaml.dll`, `PresentationCore.dll`, `PresentationFramework.dll`, `WindowsBase.dll` (plus `System.dll` / `System.Core.dll` default). `System.Windows.Forms.dll` is no longer linked by `OMI.exe` or `Omi.Sensors` (only by `OMI-Setup.exe`).

---

## 3. Source Architecture & Module Connection Graph (`src/`)

All files in `src/` (except `src\Setup.cs`, namespace `OmiSetup`) share `namespace Ohman`.

### Core Entry & Hardware Layer
* **`Meta.cs`**: Assembly metadata (`AppName="OMI"`, `Version="2.3.5"`, `Publisher="JITHINDSK1"`).
* **`Program.cs`**: Entry point (`Main`, WPF-free until `--screenshot` or user opens the window), single-instance named mutex + IPC show/exit events, CLI switches (`--demo`, `--probe`, `--hidden`, `--set`, `--lamps`, `--make-ico`, `--updated`), elevation check (`Bios` vs `DemoHardware`), `AppDomain.UnhandledException` cleanup hook (`engine.Park(true)`). Calls `Engine.Init()`, `Sensors.Start()`, and `CoreHost.Run(...)` (or `WpfLauncher.RunScreenshot(...)`).
* **`Hardware.cs`**:
  * `DataPaths`: Resolves storage directory (`%ProgramData%\OMI` with admin-only write ACLs when elevated under `%ProgramFiles%\OMI`, else `BaseDirectory` or `%LOCALAPPDATA%\OMI`) and migrates legacy `%LOCALAPPDATA%\Programs\OMI` / `Ohman` files.
  * `NativePower`: Zero-WinForms Win32 `GetSystemPowerStatus` battery/AC helper.
  * `NativeMemory`: Zero-allocation `GetProcessMemoryInfo` (`psapi.dll`) working-set reader + `TrimOsOnly()` (`SetProcessWorkingSetSize` + `EmptyWorkingSet`, zero GC pause) and `TrimFull()` (compacting GC + `EmptyWorkingSet`, used only when UI is closed/hidden).
  * `NativeProc`: Zero-allocation Win32 process enumeration (`CreateToolhelp32Snapshot`).
  * `Bios : IHardware`: Lowest-layer WMI `root\wmi:hpqBIntM` wrapper with strict input validation (`SetMode`, `SetFanLevels` `0` or `18..100`, `SetConcurrentTdp` `[BaseTdp..BaseTdp+15]`, `SetGpuPower` `65..87`).
  * `DemoHardware : IHardware`: Simulated hardware for `preview\OMI.exe` and non-elevated runs.
* **`Platform.cs`**: `PlatformProfile`, `GuardLimits` (named constants: `GuardIntervalMs=10000`, `CpuHardCeiling=95`, `GpuHardCeiling=88`, `QuietEmergencyCpu=85`, `MissingSensorTimeoutSec=30`), `FanCurve`, `Families` (OMEN/Victus board lists), `ReadBoard()`, `ReadModel()` (querying both `Model` and `SystemFamily`), and `Platforms.Generic` / `IsKnownFamily`.

### Telemetry & Control Engine
* **`Sensors.cs`**: Background `"sensors"` thread reading optional external CPU die monitors (zero-alloc shared-memory `Global\HWiNFO_SENS_SM2` & `CoreTempMappingObjectEx`, plus lazy WMI `root\LibreHardwareMonitor`, `root\OpenHardwareMonitor`, and `root\HP\InstrumentedBIOS:HP_BIOSNumericSensor`), zero-alloc native PDH (`\Thermal Zone Information(*)` + `\MPTF Information(*)\Temperature`, `\Processor Information(_Total)`, `\Energy Meter(*)\Power`, `\GPU Adapter Memory(*)`, `\GPU Engine(*)\Utilization Percentage`), `NativePower.ReadBattery`, `GetSystemTimes` fallback, `ReadThermalWmiFallback()` + HP BIOS `0x23` `GetMaxTemperature()` escape when Windows ACPI stays missing/static (~28 °C), and on-demand `nvidia-smi.exe`. Exposes `Current`, `CpuTempSource`, `BiosTempFallback`, `IsGpuActive`, `IsGpuStale`, and `RequestGpuRefresh()`.
* **`Engine.cs`**: Central state machine owning `Settings` (`omi.state`), `Engine.Init()`, `ApplyAll()`, `SetMode()`, `SetFan()`, `SetTdpOffset()`, `SetGpu()`, `FanTick()`, `Heartbeat()`, `GuardTick()`, `RestoreOemDefaults()`, `FactoryReset()`, `OnResume()`, `OnPowerSource()`, and `KillOgh()` / `SetOghTasks()`.
  * Reads `Sensors` values directly via `Engine.BindSensors(sensors)` without depending on WPF.
* **`Profile.cs`**: `ProfileManager` (`profiles.json` with clamped JSON load), `Alt+W` profile cycling, and `System.Threading.Timer` + `NativeProc` auto-boost triggers (WPF-free).

### Pure-Win32 Daemon & UI Layer
* **`CoreHost.cs`**: Pure Win32 daemon host keeping background RAM `< 5 MB` (`preview\OMI.exe --demo --hidden`: `Avg 0.78 MB`, `Max 3.49 MB` at `>= 1.5s`) and overlay RAM `< 10 MB` (`OverlayShow=True`: `Avg 1.85 MB`, `Max 4.98 MB` at `>= 1.5s`) by keeping WPF (`PresentationFramework`, `PresentationCore`, `WindowsBase`, `wpfgfx_v0400`) completely unloaded until `ShowPanel()`. Owns `IconMark`, `Shell_NotifyIconW` tray icon, `CreatePopupMenu` context menu, `RegisterHotKey`, `WH_KEYBOARD_LL` hook (`Ctrl+Alt+K` + 10-min auto-unlock lock, in-memory remaps, hotkeys), `WM_POWERBROADCAST` / `WM_QUERYENDSESSION`, `TIMER_WS_TRIM` (`250 ms` hidden / `350 ms` open OS working-set soft cap: `2 MB` background, `5 MB` overlay, `14 MB` UI open), and `IUiHost` lazy STA WPF launcher interface.
* **`OverlayWindow.cs`**: Pure Win32 `UpdateLayeredWindow` + `System.Drawing` layered telemetry HUD (`WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`) with compact + expanded interactive fan sliders, `WM_MOUSEACTIVATE -> MA_NOACTIVATE`, drag/pin support, and click-through `NativeOsd` toast banners (zero WPF).
* **`Theme.cs`**: Color tokens (Silk Blend palette `#16130E` / `#0C1617` / `#63959C`), cached brushes, font loader (`IBM Plex Sans/Mono` from embedded resources), and `Choice` tables (`FanModes`, `KeyActions`, `Light`).
* **`Controls.cs`**: Custom WPF controls (`Seg`, `LinkSeg`, `LightBarView`, legacy `Osd`).
* **`Curve.cs`**: Interactive 7-point `CurveView` control for CPU/GPU custom fan curves.
* **`Keyboard.cs`**: Interactive `KeyboardView` geometry & HID usage-to-key binding.
* **`Ui.xaml` / `Ui.cs`**: Main WPF window (`MainWindow`) + `[MethodImpl(NoInlining)]` `WpfLauncher` (`RunScreenshot`, `RunUiLoop`) and `WpfUiHostBridge : IUiHost`. On `HideToTray()`, `UnloadUi()` drops the XAML visual tree (`Content = null`, `root = null`, `pageShown = false`, `uiBuilt = false`) and triggers `NativeMemory.TrimFull()`, while open-window trimming uses `TrimOsOnly()` (zero blocking `GC.Collect`) so GPU animations stay smooth (`preview\OMI.exe --demo` open: `Avg 9.19 MB`, `Max 14.55 MB` at `>= 1.5s`).
* **`Setup.cs`**: Standalone WinForms installer (`OMI-Setup.exe`) deploying to `%ProgramFiles%\OMI` + `%ProgramData%\OMI` with admin-only write ACLs and legacy migration.

### Peripherals, Display & Utilities
* **`Hid.cs`**: Native Win32 HID (`hid.dll`, `setupapi.dll`) `LampArray` (usage page `0x59`) device enumeration, keyboard (`PerKeyLighting`) and chassis light bar (`LightBarLighting`) discovery and RGB packet output.
* **`Lighting.cs`**: 4-zone BIOS (`0x20009`) + `LampArray` per-key lighting, `DemoLightBar` + `LightBarPresetManager` (`9` built-in + `lightbar_presets.json`), `WinLighting` (Windows Dynamic Lighting handoff for keyboard and light bar), and `LightPresetManager` (`lighting_presets.json` with clamped JSON load).
* **`Display.cs`**: Built-in panel refresh rate enumeration/switching (`EnumDisplaySettings` / `ChangeDisplaySettingsEx`).
* **`Update.cs`**: HTTPS-only GitHub release check (`Latest()` against `JITHINDSK1/OMI` with web redirect fallback), `SHA256SUMS.txt` + `WinVerifyTrust` Authenticode verification (`Stage()` / `Engine.DownloadAndStageUpdate()`), and safe binary swap (`Swap()`).
* **`Support.cs`**: Diagnostic report generator (`Support.Build`) and GitHub issue URL builder; resolves `nvidia-smi.exe` via explicit system paths.

---

## 4. GitHub Packages Assessment (NuGet / Reusable Modules)

Per [GitHub Packages documentation](https://docs.github.com/en/packages/learn-github-packages/introduction-to-github-packages), GitHub Packages hosts `.nupkg` NuGet libraries at `https://nuget.pkg.github.com/OWNER/index.json` (published via `dotnet pack` + `dotnet nuget push` using `GITHUB_TOKEN`).

* **Why OMI currently consumes 0 NuGet packages:** Adding NuGet dependencies would break `build.cmd`, which compiles directly with Windows' in-box .NET 4.8 `csc.exe` with no Visual Studio or `.NET SDK` required.
* **Reusable modules published to GitHub Packages (`packages/`):**
  1. `Hardware.cs` + `Platform.cs` → HP `hpqBIntM` WMI BIOS & board-profile library (`Omi.HpBios`).
  2. `Hid.cs` + `Lighting.cs` → 4-zone BIOS + Win32 HID `LampArray` (`0x59`) + Windows Dynamic Lighting library (`Omi.Lighting`).
  3. `Sensors.cs` → Zero-alloc native PDH + WMI + `nvidia-smi` telemetry library (`Omi.Sensors`).
  4. `Display.cs` → Win32 display refresh-rate switcher (`Omi.Display`).

---

## 5. Rules & Guardrails for Future AI Sessions

1. **C# 5 only:** Do not use C# 6+ syntax (`?.`, `$""` interpolation, `nameof()`, expression-bodied members, `switch` expressions) because `csc.exe` for .NET Framework 4.8 rejects them.
2. **No overclocking / SMU / MSR / WinRing0:** Never add voltage/clock overrides or third-party kernel drivers. Keep the `+15 W` `TdpGainMax` BIOS cap.
3. **Foreground smoothness vs background RAM:** Keep `ProcessRenderMode` at default (GPU-accelerated) and never call `TrimFull()` / `GC.Collect` while `MainWindow` is visible (`TrimOsOnly()` only while open; `TrimFull()` + `UnloadUi()` only after `HideToTray()`). Keep `Program`, `CoreHost`, `OverlayWindow`, `Profile`, and `Engine` free of direct `System.Windows.*` types so WPF stays completely unloaded in background and overlay-only modes.
4. **Hardware verification:** Any BIOS/sensor/sleep fault-injection behavior not directly observed on physical hardware must be marked **`needs on-device test`**.

# OMI Security, Safety & Reliability Audit — Phase 1 Findings

> **[Stable v2.4.4](https://github.com/JITHINDSK1/OMI/releases/tag/v2.4.4)** · [Release notes and rollback](docs/changes-v2.4.4.md) · [Experimental v2.5.0-beta.2](https://github.com/JITHINDSK1/OMI/releases/tag/v2.5.0-beta.2) needs physical hardware testing.


> The December 8, 2026 [v2.4.2 release audit](docs/AUDIT_AND_CHANGES.md#v242-release-audit) records the current checks and findings. The Phase 1 results below refer to their original commit.

**Scope:** Read-only audit of `src/`, `tools/`, `install.cmd`, `uninstall.cmd`, `.github/workflows/release.yml`, and `README.md` (commit `25e6678`).  
**Constraints:** No code modified in Phase 1. No CPU/GPU overclocking, MSR/SMU access, or third-party kernel drivers. `+15 W` power-gain cap preserved.

---

## Status Counts (28 Findings: #1–#28)
* **PASS (4):** `#4`, `#6`, `#22`, `#23`
* **PARTIAL (8):** `#5`, `#7`, `#8`, `#10`, `#11`, `#13`, `#14`, `#21`
* **FAIL (16):** `#1`, `#2`, `#3`, `#9`, `#12`, `#15`, `#16`, `#17`, `#18`, `#19`, `#20`, `#24`, `#25`, `#26`, `#27`, `#28`

---

## Findings Summary Table

| # | Question | Status | Evidence (`file:line`) | Risk | Proposed Fix |
| :-: | :--- | :---: | :--- | :---: | :--- |
| 1 | Thermal Guard inputs & GPU temperature | **FAIL** | `src/Engine.cs:1282-1356` (`GuardTick` reads `CpuTemp`, `Hw.GetTemperature()`, `Hw.GetFanLevels()`, never `GpuTemp`) | **High** | Include `GpuTemp` in `GuardTick` with dedicated `GpuHot`/`GpuSafe` thresholds; if dGPU is active and `GpuTemp` is stale/NaN, force fresh read or fail safe. |
| 2 | Failed / null / out-of-range temperature handling & MSAcpi 3-fail backoff | **FAIL** | `src/Sensors.cs:205-231` (PDH `10..125 °C`, `wmiTempFail < 3` permanently stops WMI reads after 3 failures); `src/Engine.cs:1283,1295,1332` (`cpuKnown == false` skips hot/emergency checks) | **High** | Track last valid silicon temp timestamp; if a previously working sensor fails/goes out-of-range for `> N` s, engage max fan + visible warning; if never worked, use conservative floor + warning. Replace permanent `wmiTempFail >= 3` stop with periodic retry/backoff. |
| 3 | GPU staleness (`DueForGpu`, `GpuStaleMs`) interaction with Guard | **FAIL** | `src/Sensors.cs:70,275,293,301-310` (`GpuIdleMs = 30000`, `GpuStaleMs = 45000`); `src/Engine.cs:1268-1358` (Guard ignores GPU) | **High** | When `GpuTemp` is added to Guard, if dGPU is active (`gpuQuiet < 3`) and reading is older than `GpuStaleMs`, force immediate `nvidia-smi` refresh or fail safe without waking an idle dGPU. |
| 4 | Guard thresholds, hysteresis, and tick interval | **PASS** | `src/Platform.cs:38-45` (`CpuHot=90`, `ChassisHot=56`, `CpuSafe=78`, `ChassisSafe=48`, `SafeSeconds=60`, `StallCpu=70`, `StallLevelSum=10`, `MaxFanCoolBelow=60`, `MaxFanCoolSeconds=120`); `src/Engine.cs:486` (`10000` ms); `src/Engine.cs:1294` (`85.0` Quiet emergency) | **Low** | Centralize inline `85.0` / `95.0` / `10000` literals as named constants in `GuardLimits` / `Engine`. |
| 5 | User fan override (`userFanOverrideUntil`) vs hard temperature ceiling | **PARTIAL** | `src/Engine.cs:1173,1285,1294` (`userFanOverrideUntil = 60 s`; override skipped only if `t >= 95.0`; `CpuHot=90`, `Quiet=85`). Ryzen AI 7 350 Tjmax ~100 °C, Intel 185H Tjmax ~110 °C, NVIDIA `peakTemp=87` (`src/Platform.cs:18`) — GPU has **no** hard ceiling | **High** | Enforce unconditional hard ceilings (`CpuHardCeiling = 95 °C`, `GpuHardCeiling = 88 °C`) as named constants that immediately cancel `userFanOverrideUntil` and override all modes. |
| 6 | Guard timer type & independence from UI / `e86fb44` / Modern Standby | **PASS** | `src/Engine.cs:486` (`guard = new System.Threading.Timer(delegate { GuardTick(); }, null, 10000, 10000);`) — threadpool timer, independent of `uiTimer`, window visibility, `EnsureUiBuilt`, and `bgTrimTimer` (`src/Ui.cs:288-321`) | **Low** | Keep `System.Threading.Timer`; on resume from Modern Standby (`OnResume`), trigger an immediate guard evaluation alongside `ApplyAll`. |
| 7 | Fan-stall detection & fan read failure handling | **PARTIAL** | `src/Engine.cs:1291,1333-1343` (`StallCpu=70`, `StallLevelSum=10`; `try/catch` at `1288,1357` logs `guard: ...` if `Hw.GetFanLevels()` throws, doing nothing) | **Med** | If `Hw.GetFanLevels()` fails repeatedly while `CpuTemp >= StallCpu`, log warning and engage fail-safe max fan. |
| 8 | Graceful exit OEM restore (fan, `0x22`, `0x29`) | **PARTIAL** | `src/Engine.cs:651-685` (`Park()` restores WinLighting, calls `MaxFan(false)` and `WriteLevels(want, want)`); **does NOT** reset BIOS mode (`0x1A`), GPU power (`0x22`), or concurrent TDP (`0x29`) | **Med** | Restore OEM defaults (`ModeBalanced`, `BaseTdp` via `0x29`, `GpuBase`/`GpuBoost` per A5 via `0x22`, `MaxFan(false)`, `Fallback` fan) on exit. |
| 9 | Crash/kill state, BIOS revert, and watchdog/unclean-exit recovery | **FAIL** | `src/Program.cs:111-112` (`UnhandledException` only logs); `src/Engine.cs:641-642` (comments note ~120 s EC revert without `0x10`, **needs on-device test** across boards; `0x22`/`0x29`/WinLighting persist); **NOT FOUND**: dirty-exit marker | **High** | Write `CleanExit=False` at startup and `True` on `Park`; on dirty startup, reset to OEM defaults first; hook `UnhandledException` to call `E.Park(true)`. |
| 10 | Sleep / Modern Standby / resume / lid / AC-DC handling | **PARTIAL** | `src/Ui.cs:3311-3324` (`PowerModeChanged`: `Resume` -> `E.OnResume()`, `StatusChange` -> `E.OnPowerSource(bat)`); `src/Engine.cs:1360-1375` (`OnResume` waits 4 s and calls `ApplyAll(false)`; `OnPowerSource` does **not** re-apply `ApplyPowerCore`/`ApplyGpuCore` when `EcoOnBattery=false`). Lid close: **NOT FOUND** | **Med** | Re-check AC/DC on `OnResume` before `ApplyAll`; on `OnPowerSource(true)` (DC), reset/clamp power gain (`BaseTdp`) and GPU boost safely. |
| 11 | "Restore OEM defaults" function or UI button | **PARTIAL** | `src/Engine.cs:600-638` (`FactoryReset()` resets OGH tasks, WinLighting, refresh rate, `P.ModeBalanced`, `MaxFan(false)`, `Fallback` fan, backlight; **misses** `0x29` `BaseTdp` and `0x22` GPU power); `src/Ui.cs:942` | **Med** | Extend `FactoryReset()` to reset `0x29` (`BaseTdp`) and `0x22` (`GpuBase`), and expose a dedicated "Restore OEM defaults" action in Settings. |
| 12 | Power gain gating by `OnBattery` or `0x28` adapter wattage | **FAIL** | `src/Engine.cs:1117,1183-1189` (`ApplyPowerCore` / `SetTdpOffset` never check `OnBattery` or `Info.Raw[0]` adapter wattage) | **High** | Gate `SetConcurrentTdp > BaseTdp` on `!OnBattery` and valid `0x28` adapter wattage (`Raw[0]`). |
| 13 | All three `+15 W` clamps, JSON import clamping, and `0x28` failure fallback | **PARTIAL** | `src/Engine.cs:43,364,1184` (`Math.Min(15, ...)`), `src/Profile.cs:248` (`Math.Min(15, p.PowerGain)`), `src/Platform.cs:17` (`TdpGainMax = 15`). **FAIL** on JSON load: `src/Profile.cs:481` (`ParseJson` does not clamp). `0x28` fail: `src/Platform.cs:202-203` (`TdpBase=0`, `HasPowerGain=false`) | **Med** | Clamp `PowerGain` (`0..15`), `ModeIndex` (`0..3`), `FanMode`, `FanRpm`, and light values inside `ProfileManager.ParseJson` and `Hardware.SetConcurrentTdp`; keep `HasPowerGain = false` when `0x28` fails. |
| 14 | `0x28` byte offset for `DefaultConcurrentTdp` | **PARTIAL** | `src/Hardware.cs:390` (`s.DefaultConcurrentTdp = d[8]`); `docs/research.md:30` (`8C58` raw `8C 00 35 01 01 9F 00 03 1E`, `d[2]=0x35=53`, `d[8]=0x1E=30 W`; `8D26` raw `E6 00 2D 01 0B 00 01 07 2D`, `0x2D=45` at both `d[2]` and `d[8]`). Meaning of `d[2]` is **NOT FOUND** / undocumented | **Low** | Keep `d[8]` (verified on `8C58` against OGH `30 W` and `8D26` `45 W`); mark **needs verification on other boards**. |
| 15 | Board/model detection, capability probing, unknown boards, `0xFF` verification | **FAIL** | `src/Platform.cs:159-169,202-205` (`PolicyVersion` returns `1` for any board where `hwResponds` is true, allowing writes on unverified boards); `src/Hardware.cs:422` (no readback of `0x29`/`0xFF`) | **High** | Default unknown/unlisted boards to `ReadOnly = true` (monitoring-only) with an explicit, logged UI opt-in to enable writes; log enabled opcodes. |
| 16 | WMI input validation at lowest layer (`Hardware.cs`) | **FAIL** | `src/Hardware.cs:397-427`: `SetFanLevels` allows `18..255` (>100%); `SetConcurrentTdp` allows `0..255` (not `BaseTdp..BaseTdp+15`); `SetGpuPower` casts `(byte)peakTemp` unchecked; `SetMode` accepts any `byte` | **High** | Enforce hard bounds in `Hardware.cs` (`SetConcurrentTdp`, `SetFanLevels`, `SetGpuPower`, `SetMode`) as the single lowest-layer gate. |
| 17 | `Turbo6200` / `>4800 RPM` time limits, auto-exit, and temperature gating | **FAIL** | `src/Engine.cs:504-533` (`NoteFanMode` only tracks `maxSince` for `FanMode.Max`, **not** `Turbo6200` or `Manual > 48`; `FanTick` writes `62, 62` every 30 s indefinitely) | **Med** | Add max duration (e.g. 20 min) and cool-down auto-exit for `Turbo6200` and `>48` Manual levels, plus a one-time disclosure. |
| 18 | Elevation, install/uninstall privileges, and ACLs on install/config files | **FAIL** | `app.manifest:8` & `setup.manifest:7` (`requireAdministrator`); `install.cmd:48,76` & `src/Setup.cs:137,259` (installs to user-writable `%LOCALAPPDATA%\Programs\OMI` and registers `/RL HIGHEST` task without restrictive ACLs) | **Critical** | Install binary under `%ProgramFiles%\OMI` (or set restrictive ACLs so only `Administrators`/`SYSTEM` can write install & config dirs), migrating from `%LOCALAPPDATA%\Programs\OMI`. |
| 19 | `nvidia-smi.exe` & external binary path resolution (`Process.Start`) | **FAIL** | `src/Sensors.cs:102` (absolute path: **PASS**); `src/Support.cs:375` (`new ProcessStartInfo("nvidia-smi", ...)` via PATH: **FAIL**); `src/Engine.cs:1394,1409`, `src/Setup.cs:259`, `src/Ui.cs:919,957,1213,3731,3749` (unqualified `schtasks.exe`, `explorer.exe`, `shutdown.exe`) | **High** | Resolve `nvidia-smi.exe` from `SystemDirectory` / `ProgramW6432\NVIDIA Corporation\NVSMI` in `Support.cs`, and use explicit `SystemDirectory` / `Windows` paths for system tools. |
| 20 | User-controlled strings passed to shell / command line | **FAIL** | `src/Ui.cs:2905-2914` (`RunKeyCommand` executes `E.S.KeyCommand` from `omi.state` via `Process.Start` with `UseShellExecute = true` from elevated process); `src/Engine.cs:1408-1409` (`schtasks` task name concatenation) | **Critical** | Remove `KeyCommand` or launch it de-elevated as the interactive user without shell string concatenation; validate `schtasks` names strictly. |
| 21 | Keyboard lock escape hatch, timeout, and crash recovery | **PARTIAL** | `src/Ui.cs:3438-3454` (`Ctrl+Alt+K` unlocks; OS removes `WH_KEYBOARD_LL` on crash, **but** no auto-unlock timeout exists) | **Low** | Add auto-unlock timeout (e.g. 10 minutes) alongside `Ctrl+Alt+K`. |
| 22 | Low-level keyboard hook logging / storage / transmission | **PASS** | `src/Ui.cs:3391-3505` (`GlobalKeyHook` handles only capture, `remapTable`, `Ctrl+Alt+K`, `keyboardLocked`, hotkeys; **no** keystroke logging/storage/network) | **Low** | Keep hook strictly in-memory; document zero-keylogging guarantee. |
| 23 | Network connections (HTTP, update checks, telemetry, URLs) | **PASS** | `src/Update.cs:24,62,126` (GitHub releases API & download only, no telemetry); `src/Support.cs:132` & `src/Ui.cs:921,3036` (user-clicked URLs) | **Low** | Document GitHub-only update check in `README.md`. |
| 24 | Release workflow, installer, timestamped signing, SHA-256 hashes, pinned deps | **FAIL** | `tools/sign.ps1:15,52` (self-signed `CN=JITHINDSK1`, **no** `-TimestampServer`); `.github/workflows/release.yml:19,47,54` (`@v4`/`@v2` tags, not commit SHAs; no SHA-256 hashes published) | **Med** | Pin GitHub Actions to commit SHAs, publish `SHA256SUMS.txt` in `release.yml`, add RFC 3161 `-TimestampServer` to `sign.ps1`, and document self-signed cert honestly. |
| 25 | README / docs claims vs actual code | **FAIL** | `README.md:28` ("prevent Windows SmartScreen" overstated); `README.md:49` ("GPU-Accelerated Mesh Drift Shader" stale, `Program.cs:110` uses `SoftwareOnly`); `README.md:54` ("Game-Safe Overlay" lacks anti-cheat caveat); `cefc983` ("universal compatibility" overstated) | **Med** | Correct all overstated/stale claims in `README.md` and `docs/AUDIT_AND_CHANGES.md`; add warranty, risk, and anti-cheat disclaimers. |
| 26 | `Update.cs`: HTTPS, SHA-256/Authenticode verification, elevation | **FAIL** | `src/Update.cs:126-174,205` (uses HTTPS to GitHub, checks only `fi.Length == r.Size` and `ProductVersion == r.Tag`; **NO** SHA-256 hash check, **NO** Authenticode signature check; `Process.Start(exe, "--updated")` with `UseShellExecute = false` executes unverified binary **elevated**) | **Critical** | Enforce HTTPS, verify expected SHA-256 (from release `SHA256SUMS.txt`) and/or valid Authenticode signature before `Swap()`, and never run an unverified binary elevated. |
| 27 | Settings/profile/state files (`omi.state`, `profiles.json`, `lighting_presets.json`): location, writers, validation | **FAIL** | `src/Hardware.cs:19-48` (`DataPaths.Dir` uses `BaseDirectory` or `%LOCALAPPDATA%\OMI`, both user-writable); `src/Profile.cs:475-485` & `src/Lighting.cs:451-461` (`ParseJson`/`ParsePresetsJson` load integers/strings without range clamping); `src/Engine.cs:211` (`KeyCommand` loaded unvalidated) | **High** | Store elevated config under admin-ACL directory (or validate/clamp every loaded field strictly and never trust executable paths from user-writable files). |
| 28 | Other privilege-escalation / unsafe-default paths in A2/A3 | **FAIL** | `src/Update.cs:199-205` (`Swap` moves/executes `StagePath` in user-writable `Dir` with inherited admin token); `src/Ui.cs:3705` (writes scheduled task XML to `%TEMP%` before `schtasks /Create`) | **Critical** | Move install & config under admin-protected ACLs (`#18`), verify staged update cryptographically (`#26`), and write temporary task XML to an admin-only directory or pass secure args. |

---

## OEM Default Definitions (Code Evidence, Step A5)

1. **GPU Power Preset (`0x22`):**
   * `PlatformProfile.GpuBase` = `{ 0, 0, 1, 75 }` (`customTgp=false`, `ppab=false`, `dState=1`, `peakTemp=75`) and `PlatformProfile.GpuBoost` = `{ 0, 1, 1, 87 }` (`src/Platform.cs:18,217`, `src/Hardware.cs:425-427`, `docs/research.md:27`).
   * On exit / OEM restore, resetting to `P.GpuBase` (or `P.GpuBoost` on AC Balanced) is deterministic in code; exact factory boot register state across all models **needs on-device test**.
2. **Concurrent TDP (`0x29`):**
   * `Engine.BaseTdp` = `Info.Valid && Info.DefaultConcurrentTdp > 0 ? Info.DefaultConcurrentTdp : P.TdpBase` (`src/Engine.cs:362`), parsed from `0x28` byte `d[8]` (`src/Hardware.cs:390`; e.g., `45 W` on `8D26`, `30 W` on `8C58`).
3. **Fan Mode (BIOS-auto):**
   * `Hw.SetMode(P.ModeBalanced, OnBattery)` (`0x1A` with `P.ModeBalanced = 0x30` for v1, `0x00` for v0/Victus; `src/Engine.cs:621`, `src/Hardware.cs:397`), `Hw.SetMaxFan(false)` (`0x27` `{0}`, `src/Hardware.cs:400`), and stopping `0x10` keep-alive (`src/Engine.cs:671-683`). Whether BIOS always reverts to its internal curve after ~120 s without `0x10` across all boards **needs on-device test**.

---

## Ranked Fix List (Phase 2 Order)
1. **Group 1 — Guard hardening + local/remote privilege escalation (`#1–#3, #5–#7, #18, #20, #26, #28`)** — **FIXED** (`d35e9c4`)
2. **Group 2 — Lifecycle safety (`#8–#11`)** — **FIXED / NEEDS ON-DEVICE TEST** (`2a6f8c8`)
3. **Group 3 — Input validation (`#12–#14, #16, #27`)** — **FIXED** (`b2a746f`)
4. **Group 4 — Board capability gating (`#15`)** — **FIXED** (`c960adb`)
5. **Group 5 — Extreme fan modes (`#17`)** — **FIXED** (`afe2930`)
6. **Group 6 — Remaining process hygiene (`#19, #27`)** — **FIXED** (`df98174`)
7. **Group 7 — Keyboard lock (`#21, #22`)** — **FIXED** (`78891b3`)
8. **Group 8 — Docs and release (`#23–#25`)** — **FIXED**

---

## Phase 2 Final Status Table (#1–#28)

| # | Area | Final Status | Notes |
| :-: | :--- | :---: | :--- |
| 1 | Guard GPU temp | **FIXED** | `GpuHot=86`/`GpuSafe=76` added to `GuardTick` (`d35e9c4`); hardware thermal trigger **needs on-device test**. |
| 2 | Failed/missing temp fail-safe | **FIXED** | `MissingSensorTimeoutSec=30` fail-safe + retry/backoff (`d35e9c4`); sensor unplug **needs on-device test**. |
| 3 | GPU staleness + Guard | **FIXED** | `IsGpuActive && IsGpuStale` triggers `RequestGpuRefresh()` (`d35e9c4`). |
| 4 | Guard constants & cadence | **FIXED** | All thresholds/cadence centralized as named constants in `GuardLimits` (`d35e9c4`). |
| 5 | Hard thermal ceiling | **FIXED** | `CpuHardCeiling=95.0` / `GpuHardCeiling=88.0` override `userFanOverrideUntil` & all modes (`d35e9c4`). |
| 6 | Guard timer independence | **PASS / FIXED** | `System.Threading.Timer` every `10000 ms`, plus immediate `GuardTick()` on `OnResume()` (`2a6f8c8`). |
| 7 | Fan-stall & read failure | **FIXED** | Repeated `GetFanLevels()` failures (>=3) at `>= StallCpu` trigger max fan (`d35e9c4`). |
| 8 | Graceful exit OEM restore | **FIXED** | `Park()` restores `ModeBalanced`, `0x29` `BaseTdp`, `0x22` `GpuBase`, `MaxFan(false)` (`2a6f8c8`). |
| 9 | Crash/kill & dirty-exit recovery | **PARTIAL / NEEDS ON-DEVICE TEST** | `CleanExit` marker resets OEM defaults on next launch; `UnhandledException` calls `Park(true)`. Force-killed process cannot run cleanup; ~120 s BIOS revert **needs on-device test**. |
| 10 | Sleep / Modern Standby / AC-DC | **FIXED / NEEDS ON-DEVICE TEST** | `OnResume()` re-reads AC/battery before `ApplyAll`; `OnPowerSource()` re-applies `0x1A`/`0x29`/`0x22` (`2a6f8c8`). |
| 11 | Restore OEM defaults action | **FIXED** | Tray **Restore OEM defaults** (`RestoreOemNow`) + `FactoryReset()` resets `0x22` & `0x29` (`2a6f8c8`). |
| 12 | Battery & adapter power gating | **FIXED** | `PowerGainAllowed` gates on `!OnBattery` and `AdapterWatts >= 90` (`b2a746f`); adapter pull **needs on-device test**. |
| 13 | `+15 W` clamps & JSON load | **FIXED** | Clamped in `Engine.cs`, `Profile.cs` (`ParseJson`), `Lighting.cs`, `Hardware.cs` (`b2a746f`). |
| 14 | `0x28` byte 8 offset | **PARTIAL / NEEDS ON-DEVICE TEST** | `d[8]` verified on `8C58` (30 W) and `8D26` (45 W); **needs verification on other boards**. |
| 15 | Unknown board gating | **FIXED** | Unknown boards default to `ReadOnly` monitoring with logged UI opt-in & opcode log (`c960adb`). |
| 16 | Lowest-layer WMI bounds | **FIXED** | `Hardware.cs` clamps `SetMode`, `SetFanLevels`, `SetConcurrentTdp`, `SetGpuPower` (`b2a746f`). |
| 17 | `Turbo6200` / `>48` limits | **FIXED** | 20-minute timeout, cool-down auto-exit, and one-time disclosure (`afe2930`). |
| 18 | Install & config ACLs | **FIXED** | `%ProgramFiles%\OMI` + `%ProgramData%\OMI` with admin-only write ACLs & legacy migration (`d35e9c4`). |
| 19 | Absolute paths (`Process.Start`) | **FIXED** | `Support.cs:375`, `Engine.cs`, `Setup.cs`, `Ui.cs` use explicit system paths (`d35e9c4`, `df98174`). |
| 20 | `KeyCommand` LPE | **FIXED** | Elevated `KeyAction.Run` / `RunKeyCommand` disabled (`d35e9c4`). |
| 21 | Keyboard lock timeout | **FIXED** | `Ctrl+Alt+K` + 10-minute auto-unlock timeout (`78891b3`). |
| 22 | Zero keylogging | **PASS** | `GlobalKeyHook` runs strictly in-memory; verified no logging/storage/network. |
| 23 | Network / Telemetry | **PASS** | GitHub release check only; documented in `README.md`. |
| 24 | Release & timestamped signing | **FIXED** | RFC 3161 timestamping in `sign.ps1`, pinned action SHAs + `SHA256SUMS.txt` in `release.yml`. |
| 25 | Docs & disclaimers | **FIXED** | Updated `README.md` (WMI wording, SmartScreen/self-signed note, Silk Blend, Guard table, tested matrix, warranty/anti-cheat disclaimers). |
| 26 | Update verification (`Update.cs`) | **FIXED** | HTTPS-only + `SHA256SUMS.txt` + `WinVerifyTrust` Authenticode check before `Swap()` (`d35e9c4`); tampered installer **needs on-device test**. |
| 27 | Config file ACLs & validation | **FIXED** | `%ProgramData%\OMI` admin-ACL storage + strict JSON/settings bounds (`d35e9c4`, `b2a746f`). |
| 28 | `Swap()` & task XML hygiene | **FIXED** | Verified `StagePath` in admin-ACL dir; task XML written to `DataPaths.Dir` (`d35e9c4`, `df98174`). |

# OMI 3.0.0-rc.1 · Diagnose My Laptop

Experimental Windows x64 candidate. The stable channel remains v2.5.0. No new board write permissions or power limits. No physical validation on 2025–26 OMEN or Victus systems.

## Keyboard lighting

- Auto-apply remains enabled. Previously, switching keys within the 120 ms delay could write the last color to the new selection. OMI now sends the edited zone buffer without looking up the selection again.
- If the keyboard and preview disagree, select **Keyboard → Lighting Presets → Apply** beside **Save Current**. Apply resends the current lighting state and includes pending brightness and speed changes. It does not create a preset. The confirmation means the command was sent. Hardware response still needs visual confirmation.
- Both previews now reflect shared hardware zones. Per-key keyboards retain individual colors. Apply is unavailable under Windows Dynamic Lighting control or when OMI cannot drive the keyboard. The demo keyboard path skips changes to Windows lighting ownership.
- Test on a real keyboard by editing two zones in quick succession, comparing both previews to the LEDs and pressing Apply. Also check Off, brightness, effects and returning control to Windows. Demo regression tests passed. Physical validation remains open.

## Try the candidate

1. Back up omi.state, profiles.json and lighting_presets.json from the existing data directory. Exit OMI from the tray. Keep the previous verified installer.
2. For a simulation, run preview/OMI.exe with --demo. Open Settings → Diagnose My Laptop. Refresh takes a new snapshot without starting a second sensor loop or subscribing to overlay metrics.
3. Review the support tier, firmware status, fan count, requested mode, power restrictions, graphics modes, lighting interfaces and temperature age. ACPI and HP BIOS values can be proxies. Data age measures time since OMI read a value. Even a recent read cannot prove a provider refreshed its hardware sample.
4. Check fan feedback asks before reading two raw levels 1.5 seconds apart. It sends no fan commands, leaves the current controller in charge and needs no mode restoration. Equal readings do not establish mechanically linked fans. Zero can mean idle. A successful request does not establish airflow. Stop the workload if cooling seems ineffective.
5. Save Markdown writes the preview locally. It includes the family, filtered series, board ID, simple BIOS revision, capacity estimate when available and up to 24 session transitions. It excludes raw logs, paths, serial numbers and arbitrary provider strings. Review timestamps and hardware details before sharing. The separate **Report Issue** workflow requests consent before collecting richer logs, writing a file, copying to the clipboard and opening GitHub. Technical details remain local.
6. A single Windows battery with usable full and design capacities gets a read-only estimate. Many machines omit these fields. No charge commands are sent.

## Installation, updates and rollback

- The signed Setup executable no longer adds a root or trusted publisher or explicitly removes Windows download markings. The source installer and signing helper also stop adding trust. Previous trust entries are left untouched. Self-signing is not independent publisher validation. Check hashes and signer through a trusted channel. The updater still requires Windows trust, the matching signer, checksum and version. On a clean machine manual download may be necessary.
- Setup requests normal exit so the host can restore firmware control. It aborts if a running process stays open. Linked install directories and ACL application failures stop Setup. Use the standalone installer for tests. The legacy batch path has fewer protections.
- New elevated logon tasks require Settings consent. Existing tasks are no longer rewritten when opening the dashboard. If a previous task points at a legacy location, disable and re-enable startup from the verified Program Files copy. Do not enable elevated startup from a folder other users can modify.
- Exit OMI before running the batch installer or uninstaller. The v3 uninstaller retains settings and legacy folders. For rollback, exit the candidate, disable any newly enabled startup task, restore the backed-up config and reinstall the verified previous release or restore its portable executable. Avoid running both at once. Older installers may add certificate trust automatically. The installer replaces individual files atomically, without a multi-file rollback transaction.
- Both GitHub tag workflows exclude hyphenated candidates. Keep the RC out of the stable updater and NuGet stable channel.

## Research and scope

Public GitHub release snapshot on 2026-12-21. Dates are UTC publication dates. Links identify the release, implementation reviewed and selected reports. Default branches can move. A report indicates a failure mode worth testing, not an independently reproduced defect.

| Project and release | Date | License as declared | Evidence and boundary |
| --- | --- | --- | --- |
| [OmenCore 5.0.5](https://github.com/theantipopau/omencore/releases/tag/v5.0.5) | Dec 13 2026 | MIT | [Fan curves](https://github.com/theantipopau/omencore/blob/HEAD/src/OmenCore.Avalonia/Services/FanCurveService.cs), guided tests and capability reasons. [Victus 8DD0 report](https://github.com/theantipopau/omencore/issues/298) cautions against inferring support for writes. |
| [Ohman 1.4.7](https://github.com/P4R1H/ohman/releases/tag/v1.4.7) | Dec 18 2026 | GPL-3.0-or-later | [Engine](https://github.com/P4R1H/ohman/blob/HEAD/src/Engine.cs) has mode, key and fan policies. [8D26 report](https://github.com/P4R1H/ohman/issues/203) is for Linux. Preserve the original foundation and attribution. |
| [OmenMon 0.61.1](https://github.com/OmenMon/OmenMon/releases/tag/0.61.1) | Feb 15 2024 | GPL-3.0 | [Fan interface](https://github.com/OmenMon/OmenMon/blob/HEAD/Hardware/Fan.cs) distinguishes levels and rates. Units cannot be universally inferred. |
| [OmenMon-Reborn 1.6.2](https://github.com/seakyy/OmenMon-Reborn/releases/tag/v1.6.2) | Nov 14 2026 | GPL-3.0 | [Fan implementation](https://github.com/seakyy/OmenMon-Reborn/blob/HEAD/Hardware/Fan.cs) and release notes on silent BIOS failures motivate separate request and feedback labels. |
| [OMEN X Hub 4.1.10.23](https://github.com/MasonDye/OmenXHub/releases/tag/4.1.10.23) | Oct 23 2026 | GPL-3.0 | [Automation](https://github.com/MasonDye/OmenXHub/blob/HEAD/Services/AutomationProcessor.cs) and web monitoring. [Graphics mode report](https://github.com/MasonDye/OmenXHub/issues/43) illustrates mapping risk. |
| [OpenOMEN 0.6.2](https://github.com/openomen/openomen/releases/tag/v0.6.2) | Dec 10 2026 | GPL-3.0 | [Doctor](https://github.com/openomen/openomen/blob/HEAD/src/openomen/core/doctor.py) groups prerequisites. Kernel checks are Linux-specific. |
| [OMEN Space 2.9.0](https://github.com/omenspace/omen-space/releases/tag/v2.9.0) | Dec 20 2026 | GPL-3.0 | [CLI](https://github.com/omenspace/omen-space/blob/HEAD/src/omen-cli/src/commands/fan.rs) uses a service. Linux dual-channel PWM support cannot validate Windows HP calls. |
| [omen-fan-control 2.2.0](https://github.com/arfelious/omen-fan-control/releases/tag/v2.2.0) | Dec 17 2026 | GPL-3.0 | [Controller](https://github.com/arfelious/omen-fan-control/blob/HEAD/src/omen_fan_control/fan_controller.py) checks board and hwmon paths. [Hardware report](https://github.com/arfelious/omen-fan-control/issues/43) applies to a specific model. |

[HP documentation](https://support.hp.com/ro-en/document/ish_3912817-3737596-16) describes model-dependent performance and graphics options. GPU generation alone cannot establish board support. Microsoft documents [battery fields](https://learn.microsoft.com/en-us/windows/win32/cimwin32prov/win32-battery) and [root trust](https://learn.microsoft.com/en-us/windows-hardware/drivers/install/trusted-root-certification-authorities-certificate-store). No competitor implementation was imported. Retain Ohman GPL-3.0-or-later notices, IBM Plex OFL and the bundled PresentMon license. Distribute corresponding source with binary releases.

## Feature decisions against v2.5.0

| Status before this RC | Source and decision |
| --- | --- |
| Partial | Support.cs and Ui.cs offered technical output and broad issue reporting. Diagnosis.cs now separates a filtered preview, local export, provenance and capability explanations. Some controls still have no individual inline tooltip. |
| Missing | Bounded transition history, passive fan check and battery estimate added. Sensor health uses existing Engine and Sensors validity windows. No new idle polling. |
| Partial | Setup.cs, Update.cs, Program.cs and CoreHost.cs already had migration, backup recovery and update checks. Trust, graceful exit and startup changes above. Full install rollback and owner-tested matrix remain open. |
| Already implemented | Engine.cs has timed Max and cool-down. CoreHost.cs provides tray actions and hotkeys. Profile.cs has profiles and process triggers. Lighting and keyboard controls, presets, compact and configurable overlays remain intact. |
| Partial | Eco and low refresh on battery exist. Full AC profiles, per-game bundles and rules need manual-override, resume and thermal-priority tests. GPU sampling already has backoff and suspension. No new GPU probe. |
| Partial | OverlayFrameCapture.cs already calculates optional FPS, frame times, averages, lows and p99. A stream change or gap can reset history. Defer session recording, comparisons, CSV, stutter and power correlation until game attribution and provider accuracy can be validated. |
| Missing or partial | Multi-monitor routing, inactivity lighting, DDC/CI, selectable providers, longer trends, localization, high contrast, CLI status, onboarding, contribution wizard and external API docs need separate compatibility work. Keep existing Windows lighting handling. OpenRGB coordination needs exclusive-ownership testing. |
| Unsupported without board evidence | Charge limits, unavailable lighting zones, additional MUX modes and separate fan control on single-channel hardware. Do not guess commands. |
| Requires further validation | Active fan sweeps cannot guarantee OEM restoration across a crash or ignored write. CPU voltage, PL and AMD curve changes, NVIDIA unlocks, direct EC and PawnIO add thermal or driver risk. Linux needs its own backend. Broad OS tweaks persist beyond exit. A control API would expose elevated operations. All deferred. |

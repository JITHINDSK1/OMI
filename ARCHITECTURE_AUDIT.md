# Quiet Auto · 3.1.1

All five suites passed. The fan probe recorded no new commands during a one-second CPU gap. Tests also covered GPU loss, heat on either chip, expiry after 2.6 seconds, BIOS handoff, Quiet Manual migration and separate mode and gain failures. These tests use simulated hardware. See [release notes](docs/changes-v3.1.1.md).

# Custom keyboard lighting · 3.1.0

The signed build passed hardening, screen sync, overlay and board simulations, WPF diagnosis and setup tests. The v3.0.2 updater accepted the production executable offline. Custom lighting tests covered skipped colors, zone isolation, blending, reverse order, fades, mute, wave position, static timer suppression, bar sync, hex input and saved settings and presets. Physical RGB output and timing remain unverified. See the [release notes](docs/changes-v3.1.0.md).

# Fan feedback and battery restart · 3.0.2

A passive 8D26 check with OMI closed returned levels 35/35 twice, 1.5 seconds apart. A separate CPU probe reported ACPI only. No firmware writes were made during these checks. The startup fallback was confirmed in code. The cause of the physical speed remains unknown.

The simulated OMEN unplug test failed at 82 °C GPU with both manual levels at zero before the battery fix and passed afterward. The new probe counts fan commands, including the 0x10 keepalive, and checks that none are sent while waiting or exiting in that state. It covers missing, malformed, zero and recovered feedback. The hardening, screen sync, overlay and board, diagnosis and setup suites all passed on the final build. The 127 IDs represent software fixtures. Physical stop, restart, firmware handoff and battery behavior still need hardware checks. See [release notes](docs/changes-v3.0.2.md).

# OMEN Fan Stop · 3.0.2-rc.2

The five regression commands below passed for RC2. The zero-speed cases use DemoHardware. See [thresholds and limitations](docs/changes-v3.0.2-rc.2.md). A read-only sample on 8D26 returned ACPI only. A successful physical stop has not been established.

# Victus battery fix · 3.0.2-rc.1

The signed preview passed the five regression commands below. See [failure reproduction and release limits](docs/changes-v3.0.2-rc.1.md). The new battery cases use DemoHardware. Physical readback from the reporting Victus is still required.

# Stable 3.0.1 verification

See [logging, Windows animation policy and test scope](docs/changes-v3.0.1.md). All five commands below passed on 3.0.1. The 127 board IDs remain software coverage. No new firmware changes or hardware support claims.

# Stable 3.0.0 verification

See [results, scope and rollback](docs/changes-v3.0.0.md). Reran the five commands below against the stable output. The WPF test now clicks Apply and verifies simulated colors and backlight. Tested rejection of a partial release tag and both prior updater paths with the real signed binary offline. The prior RC verification below is historical.

# OMI 3.0.0-rc.1 verification

See [release scope, evidence, risks and rollback](docs/changes-v3.0.0-rc.1.md) and [matched measurements](ARCHITECTURE_BENCHMARKS.md).

The desktop host, updater checks, firmware mappings, +15 W cap, profile schema and overlay collectors retain their v2.5.0 implementations. Engine records bounded event transitions and shares its 15-second CPU validity rule with diagnostics. The WPF dialog loads on demand. The new local export only includes structured fields. It does not call the existing broad support reporter.

## Keyboard lighting follow-up

Engine.cs sends the edited zone buffer on the existing work queue. Ui.cs and Ui.xaml provide Apply and flush pending brightness and speed edits. Keyboard.cs uses zone colors for shared-zone hardware while retaining stored per-key values. BoardCompatibilityTests.cs simulates two zone edits, a device losing its colors and backlight, a manual resend, Off and Windows ownership. These checks passed with DemoLighting. They do not verify physical LED output or reproduce every WPF click sequence.

## Reproduce on Windows

Run the following against isolated, signed output from the project compiler. Use separate Windows PowerShell processes for each reflection test.

~~~powershell
powershell -NoProfile -File tests/test_hardening.ps1 -Exe preview/OMI.exe
powershell -NoProfile -File tests/test_screen_sync.ps1 -Exe preview/OMI.exe
powershell -NoProfile -File tests/test-overlay.ps1 -Native
powershell -NoProfile -STA -File tests/test_diagnosis.ps1 -Exe preview/OMI.exe
powershell -NoProfile -File tests/test_setup.ps1 -Installer OMI-Setup.exe
~~~

- Passed offline signed update, checksum, signer mismatch, downgrade, stable channel, configuration recovery, power limit, concurrent demo commands, sensor shutdown and Screen Sync checks. Installer trust and automatic startup checks include source assertions.
- Passed simulated board and thermal recovery tests across the suite. 127 distinct IDs in the board audit, 53 with historical owner reports. These counts measure different things. No new owner results.
- Passed 20 native overlay cycles with no GDI handle growth, designer smoke checks, sampling and lifecycle regression tests. No in-game FPS or anti-cheat validation.
- Passed diagnosis filtering, future and stale timestamps, suspended GPU, bounded events, capacity calculations, unavailable firmware and single/dual feedback tests. The WPF smoke fixture initially omitted initialized fan curves. After supplying them the dialog rendered and enabled export. The actual file picker was not automated.
- Signed preview, production executable and installer verified on the build host with the existing self-signed certificate. Verified embedded application, certificate, uninstaller and PresentMon hashes. The installer fixture now passes a plain string to reflection. Missing resource and locked target preserved prior contents and left no staging file. Replacement then passed.
- No actual installation, registry or trust changes, scheduled task registration, live firmware commands, real uninstall, full downgrade or clean-machine signature validation performed. Test these in a disposable Windows VM before stable distribution. Check sensor latency, actual fan recovery, thermal protection under load, AC transitions, sleep, MUX, hotkeys, RGB and power behavior on representative OMEN and Victus hardware. The overheating report is unresolved.

# OMI v2.5.0 verification

The stable release builds on v2.4.4 and the beta 3 thermal changes. It keeps the NVIDIA command-line provider and existing keyboard, lighting and overlay implementations. It excludes the experimental NVML path from beta 2. The sections below the divider describe earlier development builds.

## Software checks passed

- The signed x64 preview, app and installer matched the project certificate and product version. Verified embedded app, certificate, uninstall script and PresentMon. Tested extraction, replacement and missing payload refusal in a temporary directory.
- Windows PowerShell `tests/test_hardening.ps1 -Exe <signed preview>` tested trusted and foreign signatures, hash and version mismatches, upgrade paths, prerelease exclusion, backup recovery, reset, profile and hotkey persistence, sensor shutdown and six concurrent workers running 20 mode, gain and fan iterations each.
- `tests/test-overlay.ps1 -Native` included 127 simulated board IDs, 20 native overlay cycles without GDI growth, designer checks, telemetry demand, timing and persistence. Screen Sync and zone-effect checks passed. A demo process shut down through the named exit event with status 0.
- New cases exercise CPU and GPU freshness, unsupported NVIDIA fields, mixed adapter rows, hot linked and single-fan cooling, zero custom curves, active holds, GPU-only recovery and shutdown. The all-zero custom curve test failed before the minimum-level correction and passed afterward.

## Scope and references

[HP describes model-specific performance controls](https://support.hp.com/hr-en/document/ish_4052969-4031879-16). The [upstream HP WMI tables](https://github.com/torvalds/linux/blob/master/drivers/platform/x86/hp/hp-wmi.c) differ from existing family assignments on 8A17 and 88EE. No mode bytes or firmware limits were changed based on a GPU name. Confirm these mappings on physical hardware before changing them.

[Microsoft describes ACPI zones](https://learn.microsoft.com/en-us/windows-hardware/drivers/bringup/acpi-defined-devices) as platform regions. The [Core Temp SDK](https://www.alcpu.com/CoreTemp/developers.html) defines the Fahrenheit and distance flags. Ambiguous combinations fall through to other sources. [NVIDIA documents unavailable query fields](https://docs.nvidia.com/deploy/nvidia-smi/index.html). A failed temperature query does not refresh its timestamp.

No physical firmware writes were tested. Sensor accuracy, actual fan RPM, dGPU sleep, resume, gaming performance and long-term memory use require physical checks. Elevated installation, system trust changes and a live updater swap were not run. [Rollback instructions](docs/changes-v2.5.0.md#rollback).

---

# Architecture verification · v2.5.0-beta.1

> Historical beta results. For stable v2.4.4 see [release verification](docs/changes-v2.4.4.md). The full experimental suite is preserved at the [beta 2 tag](https://github.com/JITHINDSK1/OMI/tree/v2.5.0-beta.2/tests).

Experimental Windows x64 build, 2026-12-12. Stable reference v2.4.3 (3cad727). This resumes the interrupted changes and prior audit and SSD findings. [Measured results](ARCHITECTURE_BENCHMARKS.md) include regressions.

## Changes and rationale

- Engine and Hardware serialize fan, guard and firmware command paths. Active thermal holds reject manual fan changes. CPU samples older than 15 s and stale NVIDIA readings cannot justify zero RPM. Guard retains its existing enable setting. Removed the private +40 W experiment and retained the 15 W cap.
- Sensors tracks successful GPU sample age, backs off after failures and frees NVML, PDH and WMI resources on the worker after sampling stops. A blocked driver can outlast the bounded join. CoreHost stops timers and notifications, signals the listener and waits before disposing its event. Engine rejects queued work during shutdown.
- HID and lighting release devices and avoid redundant writes. Screen sampling and suspend share the command lock. Layout, mappings, effect choices and overlay code remain unchanged.
- Engine, Profile and Lighting reduce duplicate persistence. Settings recover a missing or empty primary from backup. A malformed nonempty file is outside this check. Hardware, Ui and Theme reduce repetitive logging.
- Program and Setup restrict DLL search. Setup checks directory links, preserves old data and extracts embedded files only. Update verifies SHA-256 at download, trust and signer thumbprint, and rechecks trust and version at swap. A publisher key change requires manual installation. Both workflows skip prerelease tags. GitHub latest remains the stable channel for existing installations.

## Verification

Run each script separately using Windows PowerShell on an isolated signed preview. The recovered harness bound the signer to the host, attempted PowerShell callbacks on CLR workers without runspaces and created an invalid RGB delegate. The test now uses the loaded application assembly for the signer reference, compiled CLR tasks and a counted callback. Screen Sync retains every recovered mapping, color threshold and excluded-zone assertion with a deterministic synthetic frame. No earlier script revision was available for comparison.

|Check|Observed result|
|---|---|
|tests/test_hardening.ps1 -Exe <preview>|Exit 0. Trusted and foreign signer cases, downgrade and beta rejection, backup value, profile cap, hotkey settings, NaN and aged CPU sample, sensor thread termination, six workers × 20 mode/gain/fan iterations, simulated emergency priority, identical frame skip and closed queue passed.|
|tests/test_screen_sync.ps1 -Exe <preview>|Exit 0. Synthetic RGB regions, mapping and zone mask passed. Recovered zone effects and preset scripts also exited 0.|
|tests/test-overlay.ps1 -Native|127 board IDs, designer, lifecycle, sampling, formatting and persistence passed. No GDI increase over 20 native create/close cycles.|
|Demo exit|Named exit event with compact overlay requested returned process exit 0.|
|Build and payloads|Clean .NET Framework x64 preview, app and installer signed with existing local certificate. Signatures valid on build host. Installer payload, certificate, uninstall script and bundled PresentMon matched source hashes. Temporary extraction, replacement and missing-resource rejection passed. Four package source sets compiled with csc. No .NET SDK installed for NuGet pack.|

## Remaining checks and rollback

Physical validation remains incomplete. Verify actual fan response, sensor accuracy and latency, sleep and resume, dGPU sleep, lighting output and ownership, global hotkeys, in-game FPS, sustained resource use and driver stalls on supported devices. No firmware stress tools were run. Demo tests cannot establish board safety. Elevated installation, certificate provisioning on a clean machine and a live updater swap were not exercised. Installer trust changes persist. Signatures use the existing self-signed project key without timestamping. See [backup and rollback](docs/changes-v2.5.0-beta.1.md#installation-and-rollback).

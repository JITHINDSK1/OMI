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

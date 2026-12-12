# OMI v2.5.0-beta.1 — Architecture, Efficiency & Reliability

**Experimental pre-release. Physical hardware validation remains incomplete.** Keep [v2.4.3](https://github.com/JITHINDSK1/OMI/releases/tag/v2.4.3) for stable use. This beta requires manual installation.

- Fan requests now respect active thermal holds. Missing and stale temperatures cannot authorize automatic zero RPM. The existing +15 W ceiling remains in place.
- Sensor shutdown releases native resources on the worker thread. NVIDIA telemetry uses NVML where available with a command-line fallback.
- Settings and profiles use replacement writes. Update checks reject beta version strings and require a trusted matching signer. Setup preserves legacy data and requires embedded payloads.
- Existing layouts, keyboard controls, effects and overlay modes are unchanged.

Short demo measurements reached 4.09 MiB background and 7.80 MiB compact-overlay working set at the sample endpoint. Both modes used roughly 44 MiB private bytes, up from about 25 MiB. Background page faults and write counts rose. See [measurements](https://github.com/JITHINDSK1/OMI/blob/v2.5.0-beta.1/ARCHITECTURE_BENCHMARKS.md) and [checks and limitations](https://github.com/JITHINDSK1/OMI/blob/v2.5.0-beta.1/ARCHITECTURE_AUDIT.md).

## Installation and rollback

Exit OMI and back up omi.state, profiles.json and lighting preset files from the portable folder or %ProgramData%\OMI. Compare SHA-256 with SHA256SUMS.txt. Use OMI.exe for portable use or OMI-Setup.exe for installation. The installer requests elevation and installs the project's self-signed certificate in Windows trust stores. Windows may show a trust warning. For simulation use the ZIP's preview\OMI.exe --demo.

To roll back, quit the beta, reinstall v2.4.3 or replace the portable files with the stable copy, then restore the backup before launching. Reinstalling does not undo trust-store changes. No NuGet packages are published with this beta.

# OMI v2.5.0 — Thermal Guard and sensor reliability

**Stable release for Windows x64.** If you use an OMEN or Victus laptop, leave Thermal Guard enabled. Fans may run more often when a temperature is unavailable or the dedicated GPU is asleep.

## What changed

- Automatic fan control respects shared cooling, single-fan systems and the board minimum when sensor data is missing. A custom zero curve can no longer stop a hot processor’s fan. Active thermal protection blocks manual overrides.
- Hot samples can trigger an earlier guard check. A recovered GPU no longer leaves controls locked on a system without a CPU reading.
- Board probes stay separate from CPU temperature. OMI checks timestamps, rejects ambiguous Core Temp distances, retries NVIDIA reads and keeps GPU measurements on the same adapter.
- Shutdown stops queued work. Background operation no longer repeatedly evicts memory. The +15 W ceiling, layouts, keyboard controls and overlay choices are unchanged.

## Verification and limits

Automated checks passed across 127 simulated board IDs. Short demo working sets measured 42.02 MiB in the background, 42.32 MiB with the compact overlay requested and 141.34 MiB for the dashboard. See the [test report](https://github.com/JITHINDSK1/OMI/blob/v2.5.0/ARCHITECTURE_AUDIT.md) and [measurements](https://github.com/JITHINDSK1/OMI/blob/v2.5.0/ARCHITECTURE_BENCHMARKS.md).

**Physical hardware validation remains incomplete.** Actual fan response, sensor accuracy, GPU sleep and sustained gaming temperatures vary by board and BIOS. This release cannot establish the cause of a particular overheating incident.

## Install

Back up settings and profiles first. Check your download against SHA256SUMS.txt. Choose OMI.exe for portable use or OMI-Setup.exe for installation. The installer requests administrator access and adds the project’s self-signed certificate to Windows trust stores. The ZIP includes the preview for simulation with --demo.

## Rollback

Quit OMI, reinstall [v2.4.4](https://github.com/JITHINDSK1/OMI/releases/tag/v2.4.4) or restore its portable executable, then restore your saved settings, profiles and presets. Reinstallation does not remove certificate trust.

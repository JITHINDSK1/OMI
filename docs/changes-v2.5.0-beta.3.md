# OMI v2.5.0-beta.3 — Thermal test build

**Experimental pre-release. Physical hardware validation is incomplete.** Use [v2.4.4](https://github.com/JITHINDSK1/OMI/releases/tag/v2.4.4) for daily use. This test build is based on v2.4.4. It carries selected guard and sensor-lifetime fixes from beta 2. It uses the existing NVIDIA command-line provider. The beta 2 NVML and lighting experiments are excluded.

## Why cooling behavior changed

- In v2.4.4, an unavailable temperature could override the curve fallback with zero RPM. A cool reading on one side could also stop a fan while the other side needed airflow. Shared cooling now follows the higher target. Unknown fan counts use linked behavior. Missing or indirect readings retain a conservative floor. This can make fans more audible on machines with limited telemetry or a sleeping GPU.
- A fan request could clear thermal holds for 60 seconds. Active holds now reject these changes. A hot sample queues a guard check in addition to the periodic watchdog. Limits and the +15 W cap are unchanged. Keep Thermal Guard enabled.
- HP firmware command 0x23 can return ambient, chassis, chipset or regulator temperatures. These readings can increase cooling demand but no longer populate the CPU temperature. Missing and suspect readings can display as unavailable. ACPI zones remain estimates. Check the CPU tooltip for the source.
- Control paths expire CPU samples after 15 seconds and GPU samples after 45 seconds. GPU retries back off to five minutes instead of stopping after five failures. Failed reads cannot refresh a timestamp. For multiple NVIDIA rows the hottest valid temperature determines the row for all GPU fields.
- The host no longer forces working-set eviction every few seconds. Sensor resources are released by the sampling worker after it stops.

## Coverage and limits

The simulated suite exercises 127 tracked board IDs with hot GPU, hot CPU, missing readings, fan holds and power limits. Separate synthetic cases cover stale timestamps, thermal zones, NVIDIA CSV parsing, guard engagement and backoff. Settings, update channel, Screen Sync, 20 native overlay cycles and installer extraction passed. These checks do not validate physical RPM, thermal sensor calibration, board-specific firmware behavior or sustained gaming.

No new firmware mappings were guessed from GPU names. OMEN 15/16 and Victus 15/16 configurations with RTX 4050, 5050, 5060 and other 40/50-series GPUs use shared telemetry paths. The model year and GPU alone do not establish board support. Reference for family differences is the [Linux HP WMI driver](https://github.com/torvalds/linux/blob/master/drivers/platform/x86/hp/hp-wmi.c). The existing 8A17 and 88EE family assignments differ from the upstream lists. Confirm the actual board and firmware before changing those mode bytes.

## If a laptop runs hot

Stop the workload and exit OMI. Let the laptop cool under firmware control. If overheating continues with OMI closed, follow [HP cooling guidance](https://support.hp.com/us-en/document/ish_3045299-2819686-16). Avoid reproducing a shutdown or forcing fan settings.

For a useful comparison record the exact notebook model, board ID, BIOS version, CPU and GPU, AC or battery, active profile, OMI version, CPU source tooltip, both fan readings and temperatures at the same time as an independent monitor. Note whether readings freeze, disappear or disagree. Omit serial numbers. Avoid running multiple fan controllers together.

For simulation use preview/OMI.exe --demo. The portable executable and installer can control physical hardware. Back up settings before testing. To revert, exit this build and restore the prior app and data. The installer adds the project certificate to Windows trust stores.

## Signed preview measurements

One 15-second sample after 3 seconds warm-up per mode, 16 logical processors, simulated firmware and Windows power synchronization disabled. The compact overlay was requested via settings. These are process counters and cannot establish a sustained ceiling or the memory cost of the full open dashboard.

| Mode | Working set MiB | Peak MiB | Private MiB | Host CPU | Page faults | Handles | Threads | GDI |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| Background | 42.07 | 43.20 | 25.01 | 0.019% | 476 | 446 | 22 | 24 |
| Compact overlay | 42.35 | 43.45 | 25.14 | 0.065% | 1248 | 450 | 21 | 24 |

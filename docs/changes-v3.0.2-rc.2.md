# OMI v3.0.2-rc.2 · OMEN Fan Stop

**Experimental cooling policy.** This build includes the RC1 Victus battery changes. The new thresholds apply only to board IDs in the OMEN family list. These are requested software thresholds, not HP hardware guarantees.

- **Quiet + Auto** requests zero below 70 °C on both CPU and GPU when the chassis and sensor checks allow. Either reading at or above 70 °C restarts cooling. The delayed ramp-down now uses the same rule as the automatic curve.
- **Manual + Fan Stop** with both sliders at zero requests a restart when either reading reaches 80 °C. Thermal Guard can intervene earlier, including the existing 70 °C CPU fan-stall check. Leave Thermal Guard enabled. Split manual settings, custom curves and Victus keep their independent thresholds.
- Clicking Fan Stop again resends the request. OMI rechecks a blocked manual stop on its normal fan tick and queues an earlier restart on hot or missing readings while stopped. Automatic ramp-down and firmware behavior can delay the physical response.
- The Fans page and **Settings → Diagnose My Laptop** now explain why a stop request is waiting or blocked. Firmware can keep fans running independently.

## If the fans keep spinning

Look at the temperature sources in Diagnose My Laptop. Fan stop requires a direct CPU source and a current GPU temperature. ACPI, MPTF and other proxy temperatures alone are insufficient. For example, start HWiNFO sensors with Shared Memory Support enabled and refresh diagnostics. Check that the CPU source reads HWiNFO and that the GPU reading is present. OMI also recognizes Core Temp, LibreHardwareMonitor and Open Hardware Monitor. A suspended or unavailable GPU sensor prevents a stop. OMI does not wake the GPU just to request silence.

Keep vents clear. Compare **Check fan feedback** with actual airflow during normal use. Stop the workload if cooling appears ineffective. Do not run stress tests to check the thresholds.

## Testing and rollback

Simulated tests reproduced the old 69 °C Quiet failure. The updated software passed CPU and GPU restart boundaries, a hot reading during slowdown, missing and indirect sensor protection, manual recovery, repeated WPF Fan Stop selection, Victus regression checks and the existing software suite. No live zero-speed commands or heating tests were performed. Physical LED and fan operation remain unverified.

Use the signed production executable for hardware testing. The preview uses simulated hardware. Verify checksums and the self-signed publisher independently. Back up settings, exit from the tray before changing builds and restore the v3.0.1 executable and prior settings to roll back.

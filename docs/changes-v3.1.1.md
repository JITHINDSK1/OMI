## Quiet Auto and brief temperature gaps

- Quiet Auto requests zero when both chips are below 60 °C, temperatures are reliable, fan feedback is valid and chassis checks permit it. Either chip reaching 60 °C requests cooling immediately. Manual is hidden in Quiet and old Quiet Manual settings use Auto.
- When both fans have already been commanded off after recent cool readings, a missing sample can display as `--` for up to 2.5 seconds without triggering a restart. Repeated misses cannot extend this window. Active heat, suspended GPU monitoring and Thermal Guard bypass the delay. A missing sample never authorizes a new stop.
- Battery fan controls no longer require Unleashed. The 5,700 RPM shortcut stays in the current power profile outside Quiet. Firmware restrictions still apply.
- On 8D26, OMI skips redundant zero-offset gain requests. Diagnose My Laptop distinguishes HP mode requests (0x1A) from gain requests (0x29). The precise cause of the reported WMI generic failure remains unconfirmed.

Keep Thermal Guard enabled. ACPI alone cannot verify CPU die temperature. Firmware may keep fans spinning. Physical RPM and battery behavior remain unverified.

All five regression suites passed, including simulated one-second gaps, hot readings during gaps, sustained loss, battery transitions and 127 board IDs. The v3.1.0 updater accepted the signed build offline.

Use OMI-Setup.exe to install or OMI.exe for portable use. The ZIP includes the preview and documentation. Verify downloads against SHA256SUMS.txt. For rollback, exit OMI and reinstall [v3.1.0](https://github.com/JITHINDSK1/OMI/releases/tag/v3.1.0).

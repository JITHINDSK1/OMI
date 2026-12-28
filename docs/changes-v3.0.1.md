# OMI v3.0.1 · Optional disk logging and reduced animation at 60 Hz

## Diagnostic logging

OMI no longer writes omi.log by default, including after an upgrade from v3.0.0. Existing files are left intact. Settings → Save diagnostic logs turns file logging on for troubleshooting and reveals the Log link. Switching it off stops further appends and excludes the old OMI log from detailed support reports. The setting persists. A previously write-protected log must be writable before opting back in.

Thermal Guard and controls remain active. The last 24 diagnostic transitions stay in memory. Settings, profiles, updates and explicitly requested reports can still write files. No disk endurance improvement has been measured.

## Windows animations

Under Settings, turn on **Disable Windows animations at 60 Hz**. It defaults off. OMI checks the active built-in panel rate, falling back to the primary display when the internal panel cannot be identified. Both 59 and 60 Hz count because Windows can report 59.94 Hz as 59.

While active, OMI temporarily disables Windows client-area effects and minimize/restore animations for the current Windows session across displays. Apps with their own animations may be unaffected. OMI tracks each effect independently and restores only those it disabled when the rate changes away, the option is turned off or OMI exits normally. Startup, resume, display changes and AC/battery refresh changes trigger checks without a polling loop. Demo mode leaves system effects alone. After a forced termination, sign out and back in if the session effects need restoring.

## Verification

The signed preview created no log during a default demo run and created one with logging enabled. Automated tests covered persistence, stopping writes, simulated refresh changes, mixed prior settings, failure handling and restoration. Both native animation flags were read successfully at 60 Hz. Live writes and physical refresh switching were not exercised. The hardening, overlay, keyboard, diagnostics, Screen Sync, board simulation and isolated installer suites passed.

## Install and rollback

Verify SHA256SUMS.txt and the self-signed publisher independently. Use OMI-Setup.exe for installation, OMI.exe for portable use or the ZIP for the preview and documentation. Back up settings and exit OMI normally before replacing it. To roll back, exit normally and restore the previous verified v3.0.0 executable and backed-up settings. Earlier versions log by default.

Based on Ohman by P4R1H under GPL-3.0-or-later.

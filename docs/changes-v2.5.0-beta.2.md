# OMI v2.5.0-beta.2 — Hardware testing

**Experimental pre-release. Physical validation remains incomplete.** Use the [latest stable version](https://github.com/JITHINDSK1/OMI/releases/latest) for daily use.

This build combines the settings, profile, installer and updater fixes in the 2.4.4 line with the experimental hardware work. Since beta 1, saving recovered settings or missing profiles recreates their files. Reset also clears the backup so old settings cannot return.

Please test normal fan behavior under Thermal Guard, sensor freshness and dGPU sleep, sleep/resume, RGB ownership and Screen Sync, global hotkeys and clean shutdown. Keep normal hardware limits. The +15 W ceiling, layouts and overlay choices are unchanged. Earlier demo results showed higher hidden private memory. See ARCHITECTURE_BENCHMARKS.md for the earlier measurements.

Exit OMI and back up settings and profiles before installing. Check SHA256SUMS.txt. OMI.exe is portable. OMI-Setup.exe installs the project certificate in Windows trust stores. To roll back, quit the beta, reinstall the latest stable release and restore your backup. Reinstallation does not remove certificate trust.

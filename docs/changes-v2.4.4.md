# OMI v2.4.4 — Settings recovery and update reliability

Stable maintenance release based on v2.4.3. Fan logic, hardware polling, power limits (+15 W maximum gain), lighting, keyboard mappings, UI layouts and overlays retain v2.4.3 behavior.

- Settings and profiles use replacement writes and skip identical saves. Missing or empty settings can recover from backup. Reset clears the backup, and saving recreates missing files.
- The updater rejects prerelease versions, checks the signing certificate against the running app and rechecks the staged version before replacement.
- Setup extracts embedded payloads only and preserves legacy files for rollback.

Signed x64 binaries passed local signature and payload verification. Automated checks covered settings recovery, profile persistence, update channel selection, Screen Sync and overlay lifecycle. Board checks covered 127 identifiers. No physical firmware tests, elevated installation or live updater swap were performed.

## Install or roll back

Back up settings, profiles and presets first. Compare the download with SHA256SUMS.txt. Choose OMI.exe for portable use or OMI-Setup.exe to install. Setup adds the project's self-signed certificate to Windows trust stores. To roll back, quit OMI, reinstall [v2.4.3](https://github.com/JITHINDSK1/OMI/releases/tag/v2.4.3) or restore its portable files, then restore your backup. Reinstalling does not remove certificate trust.

Experimental sensor, thermal, lighting and lifecycle changes are available separately in [v2.5.0-beta.2](https://github.com/JITHINDSK1/OMI/releases/tag/v2.5.0-beta.2).

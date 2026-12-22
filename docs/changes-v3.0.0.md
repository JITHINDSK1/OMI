# OMI v3.0.0 · Diagnostics, keyboard lighting and safer updates

## What changed since v2.5.0

- **Diagnose My Laptop** shows board and BIOS details, capability reasons, thermal sources, reading age and battery capacity where available. Review a filtered Markdown snapshot with up to 24 recent events before sharing it. Detailed issue reporting is a separate opt-in action.
- **Check fan feedback** requests consent before two passive reads. No fan mode or power limit changes. Raw levels cannot prove airflow.
- **Keyboard → Lighting Presets → Apply** resends colors, brightness and the chosen lighting state. Auto-apply sends edited zones even when the selection changes quickly. Both previews respect shared zones.
- Setup requests a normal exit, stops on failed folder permissions and leaves Windows certificate trust alone. New elevated logon tasks require the Settings toggle. Existing tasks remain in place. The uninstaller preserves settings and legacy folders.
- Existing fan policies, Thermal Guard limits, +15 W cap, overlay configurations and profile format remain unchanged.

## Fixes since RC1

- The updater now requires an exact product version match. For example, a 3.0 tag cannot authorize a 3.0.0 payload. Signature, signer identity, size when supplied and SHA-256 checks still apply.
- Demo light-bar commands no longer change Windows Dynamic Lighting ownership.
- Diagnostics identify MPTF temperatures as firmware proxies instead of showing an unknown source.

## Verification and limits

Signed x64 app, installer and preview passed local signature and embedded payload verification. The v2.5.0 and RC1 update verifiers accepted the production 3.0.0 executable offline on the signing host. Keyboard Apply restored simulated device state through the WPF button. Diagnostics, Screen Sync, thermal recovery, concurrent commands, sensor shutdown, profile persistence, installer extraction failure recovery and overlay tests passed. Background, compact overlay and dashboard demo launches each exited normally through the host exit event. The 127 IDs are simulated profile coverage. The 53 owner reports are historical.

Read-only testing on an OMEN 16-ap0xxx (8D26, BIOS F.11) returned ten ACPI samples over 20 seconds, aged 0.80–0.82 seconds at observation. Values ranged from 58.1 to 61.1 °C. ACPI cannot establish package accuracy. Direct fan and design queries returned access denied in the test session. Battery design capacity was unavailable.

No physical LED, fan, firmware write, thermal load, real upgrade, clean Windows installation or uninstall test was performed. No claim that V3 resolves the reported Victus overheating. Stop demanding workloads if the machine appears to overheat. The [benchmark data](../ARCHITECTURE_BENCHMARKS.md) covers earlier candidate builds.

## Install or roll back

Verify SHA256SUMS.txt and the signer independently. The publisher certificate is self-signed. Automatic updates require Windows trust. Choose OMI-Setup.exe for installation, OMI.exe for portable use or the ZIP for documentation and the demo preview. Run the preview with --demo.

Before upgrading, exit from the tray and back up omi.state, profiles.json and lighting_presets.json in ProgramData\OMI or the portable directory. To roll back, exit V3, restore the backed-up settings and the previous verified portable executable or reinstall v2.5.0. Older installers may add certificate trust automatically. Check the logon task points to the intended executable. Do not run two versions together.

Based on Ohman by P4R1H under GPL-3.0-or-later. Retain the bundled font and PresentMon notices.

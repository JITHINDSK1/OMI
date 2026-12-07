# OMI v2.2.1

- **Update Checker Fix (`Update.cs`, `Support.cs`):** Fixed `Update.Repo` from upstream `P4R1H/Ohman` to `JITHINDSK1/ohman-with-overlay-and-ui-overhaul`, made JSON asset lookup whitespace-tolerant (`"name": "OMI.exe"`), and added an HTTPS web redirect fallback (`github.com/.../releases/latest`) so checking for updates continues working even when GitHub's unauthenticated REST API (`api.github.com`) returns a 403 rate-limit response. Downloads still enforce HTTPS on GitHub hosts, `SHA256SUMS.txt` verification, `WinVerifyTrust` Authenticode validation, and product version checks.
- **Uncompromised Telemetry & Instant Seeding (`Sensors.cs`, `CoreHost.cs`, `OverlayWindow.cs`, `Ui.cs`):**
  - Kept background sensor polling fast (`2000 ms` AC / `3000 ms` battery instead of `15s/30s`) while `MainWindow` and `OverlayWindow` poll at full `E.S.PollMs` (`500 / 1000 / 2000 ms`).
  - Added thread-safe `Sensors.Current` snapshot cloning and `OverlayWindow` synchronization so opening or reopening the main panel or overlay populates live CPU, GPU, RAM, VRAM, and fan RPM data immediately (and triggers an immediate `ReadFansAsync()` + `RequestGpuRefresh()`).
- **Verified Demo Memory (`preview\OMI.exe --demo`, 0.5s sampling `>= 1.5s`):**
  - Background (`--demo --hidden`): `1.22 MB` avg (`0.13–3.42 MB` WS), zero WPF/WinForms loaded.
  - Overlay ON (`--demo --hidden --set OverlayShow=True`): `4.62 MB` avg (`0.14–8.28 MB` WS), zero WPF/WinForms loaded.
  - App Open (`--demo`): `10.81 MB` avg (`0.15–17.64 MB` steady; `23.95 MB` transient single sample at `4.5s` before next OS trim), zero GC pauses.
- **NuGet Packages (`v2.2.1`):** Republished `Omi.HpBios`, `Omi.Sensors`, `Omi.Display`, and `Omi.Lighting` at `2.2.1` (including `Sensors.Current` in `Omi.Sensors`). Physical HP firmware and in-place update verification on installed builds require on-device testing.

# OMI v2.4.0 overlay development notes

## Use the overlay

1. Open **Settings → Overlay Settings → Add Metric**. Search by name or category and add the metrics you want.
2. Use each row’s checkbox to disable collection and hide it while keeping its configuration. Use **Remove** to delete the row. Drag vertically or use **Move up** and **Move down** to reorder.
3. Pick a minimum refresh interval in milliseconds. The overlay uses the newest available reading at that cadence. Hardware may publish less often. Enable **Graph** on a numeric row to keep up to 60 display samples.
4. Enable **Show performance overlay** in Settings. An empty profile, including a profile with every metric disabled, leaves the native HUD closed. The designer preview shows current values when the HUD is active and shows the layout with unavailable values when the HUD is disabled.
5. Create a blank profile for another layout. Each profile keeps ordering, enabled rows, refresh intervals, optional graphs, font size, opacity, capture target, rolling frame window, optional fan controls, and the HUD position from the last drag. Show and pin are global controls.

Existing configurations start with an empty metric library selection. Opt in to the fan control widget separately through **Show fan controls** in the designer.

## Collection and lifetime

The catalog is metadata. Browsing, searching and reordering the catalog do not start a collector. `CoreHost` creates the Win32 layered window only when the overlay is enabled and the active layout requests telemetry or the fan control widget. The window owns its enabled metric subscriptions, renderer, optional frame worker and pin timer. Closing clears the subscriptions before destroying the HWND and disposing its fonts and bitmap. Frame capture is stopped and its ETW session is asked to close.

The hardware dashboard and overlay share the existing sensor worker. Optional RAM fields, CPU frequency, CPU power, generic GPU counters and additional NVIDIA columns follow their combined demand. The sensor thread removes optional PDH counters when their last requester goes away. A query already running can finish, and disposed overlay readings discard its output. OMI’s independent thermal and control path still polls the data it needs. Overlay visibility never invokes the forced GPU refresh path or increases the global sensor polling frequency.

Plain rows have no history. Sparklines allocate storage only for enabled graph rows. Rolling frame statistics use at most 8,192 timestamped intervals and allocate a sort buffer only for rank-based statistics. The renderer repaints when data, configuration, controls or explicit graph history change. The designer is created on demand and releases its preview timer on close.

## Supported metrics and availability

| Category | Available metrics | Source and conditions |
|---|---|---|
| Frames | Presented FPS, present interval, captured presents, rolling average FPS, 1% low, 0.1% low, p99 present interval | Optional PresentMon console collector. Requires an explicit target executable and access to Windows ETW. Reports application presents for one PID and swap chain. |
| CPU | Utilization, temperature, frequency, package power | Existing PDH, ACPI, WMI and model-specific fallbacks. Package power and frequency depend on counters exposed by the system. |
| GPU | Utilization, temperature, core clock, power, dedicated VRAM usage and reported capacity | Existing NVIDIA sensor path when available, subject to OMI power policy. Generic Windows counters expose utilization and VRAM usage, and legacy WMI may report representable adapter capacity. Multi-adapter readings are limited by the existing aggregate provider. |
| Memory | Used RAM, usable physical RAM, RAM utilization | One shared Windows memory query. Each derived field is calculated only when requested. |
| Cooling | CPU fan, GPU fan | Existing HP fan report. The second fan depends on model support. Firmware levels are shown in RPM where the conversion is known, otherwise as a percentage. |
| Power | Battery charge, power source | Existing Windows power status. Battery charge is unavailable on systems without a battery. |

Unavailable readings display `N/A`. Present telemetry goes stale after 2.5 seconds without a valid event. The current implementation does not report displayed FPS, input latency, GPU timing or frame-generation attribution.

## Enable frame metrics

Download the standalone **PresentMon-2.3.1-x64.exe** into `%ProgramFiles%\OMI`. OMI verifies the upstream SHA-256 before launching the executable. It does not download the collector, register a service, or enable frame collection merely because the executable is present. In Overlay Settings, enable a frame metric and set a target such as `game.exe`. Run under an account with permission to create the required Windows trace session. [Upstream console release and SHA-256](https://github.com/GameTechDev/PresentMon/releases/expanded_assets/v2.3.1) · [Collector options](https://github.com/GameTechDev/PresentMon/blob/v2.3.1/README-ConsoleApplication.md)

OMI reads streamed CSV in memory and explicitly disables display, GPU and input tracking in this collector. FPS counts the intervals between presents divided by their measured elapsed time over approximately one second. Rolling average FPS uses the number and sum of valid present intervals. The first active PID and swap chain are held until an inactivity gap so simultaneously active chains are not summed. The 1% and 0.1% lows convert the average of the slowest corresponding intervals to FPS and require 100 and 1,000 samples respectively. The separately labeled p99 uses the nearest-rank percentile. These are present-event measurements and derived statistics. [PresentMon CSV implementation](https://github.com/GameTechDev/PresentMon/blob/v2.3.1/PresentMon/CsvOutput.cpp)

## Verification

- `tests/test-overlay.ps1` exercises blank, disabled, removed and disposed subscriptions, shared demand, cadence, stale values, graph allocation and bounds, settings round-trips, PresentMon CSV parsing, stream isolation, and synthetic frame statistics.
- `tests/test-overlay.ps1 -Native` adds repeated HWND and GDI resource checks and WPF designer interaction checks.
- `tests/profile-overlay.ps1` builds v2.3.2 and the working tree from source, runs independent demo processes, verifies native window presence, and samples Windows process counters. The figures below are one 10-second run per case after a 5-second warmup on Windows build 26300.

| Scenario | Mean working set (MiB) | Mean private bytes (MiB) | Peak working set (MiB) | CPU (% of one logical core) | Handles | GDI |
|---|---:|---:|---:|---:|---:|---:|
| v2.3.2 disabled | 1.14 | 24.18 | 37.26 | 0.78 | 399 | 24 |
| v2.3.2 built-in HUD | 2.77 | 58.54 | 107.13 | 7.90 | 1073 | 44 |
| Development build, disabled with RAM configured | 1.35 | 23.83 | 37.29 | 1.09 | 400 | 24 |
| Development build, enabled and blank | 1.88 | 23.75 | 37.56 | 1.08 | 393 | 24 |
| Development build, RAM only | 2.28 | 24.26 | 39.12 | 0.93 | 409 | 24 |

Existing working-set trimming affects the resident-memory figures. A shorter run showed large variation in the v2.3.2 HUD case, so these observations do not establish a performance gain or a resource budget. The native lifecycle check completed 20 create/close cycles with no GDI growth. The verified PresentMon binary ran, but this test account was denied ETW session access. Live game capture, battery draw, GPU wake behavior, multi-hour leak checks, and on-device HP regression tests remain unverified.

## Remaining scope

The development build covers strict selection and provider lifecycle, the searchable designer, independent profiles, bounded sparklines, and a limited optional frame provider. Per-game switching, benchmark recording and export, arbitrary layout canvases, advanced render types, diagnostics UI, the broader storage and network catalog, and comparisons against external FPS tools remain open. This is a development build with v2.4.0 metadata.

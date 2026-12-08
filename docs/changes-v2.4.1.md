# OMI v2.4.1

- The Windows installer bundles the checksum-verified PresentMon console collector. Installed OMI extracts and starts it only when the overlay is enabled, a frame metric is selected, and a game target is configured.
- Overlay Settings can pick a running game and show whether the collector is waiting for frame events, receiving events or blocked by Windows.
- CPU and GPU temperature rows now request hardware refreshes at their selected cadence. New temperature rows default to 500 ms, active NVIDIA temperature reads are capped at once per second, and an idle GPU keeps its existing slow cadence. Older saved intervals remain in effect. Stale NVIDIA temperatures display N/A.
- Power Gain stays visible. Boards whose firmware does not expose Smart Performance Gain, including 8D26 and 8BCD, show a disabled slider and an unavailable status.

The automated tests cover overlay demand and GPU polling policy. Live Forza capture and on-device temperature timing still need verification on an installed Windows system with ETW access.

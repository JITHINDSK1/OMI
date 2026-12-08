# OMI overlay modes and manual Power Gain

- The standard overlay preserves the compact CPU, GPU and fan HUD. All Stats closes it first, then opens the native HUD for the enabled metrics in the selected profile. An empty All Stats profile stays blank. Switching back restores the compact HUD and its saved position.
- The All Stats designer retains searchable metrics, per-profile layout settings, optional graphs and the verified PresentMon capture path.
- The Power Gain card now exposes an explicit manual opt-in for board 8D26 with valid firmware data. It sends the normal firmware command on AC and clamps the requested increase to +15 W. A failed command restores the previous selection. Turning the option off restores the base budget.
- The manual slider shows the requested offset. Firmware acceptance and a measured change in CPU/GPU power are separate checks. Physical 8D26 response remains unverified.

The PowerShell overlay tests cover the two native HUDs switching without overlap and the 8D26 opt-in, limit and reset logic using simulated hardware.

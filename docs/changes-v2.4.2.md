# OMI overlay modes and direct Power Gain

- The standard overlay preserves the compact CPU, GPU and fan HUD. All Stats closes it first, then opens the native HUD for the enabled metrics in the selected profile. An empty All Stats profile stays blank. Switching back restores the compact HUD and its saved position.
- The All Stats designer retains searchable metrics, per-profile layout settings, optional graphs and the verified PresentMon capture path.
- The Home card uses the direct v2.3.3-style Power Gain slider on 8D26 when firmware reports a valid base budget. It keeps the 0, 5, 10 and 15 W steps. A failed firmware command restores the previous selection. Moving the slider back to +0 W restores the base budget.
- The slider shows the requested offset. Firmware acceptance and a measured change in CPU/GPU power are separate checks. Physical 8D26 response remains unverified.

The PowerShell overlay tests cover the two native HUDs switching without overlap and the 8D26 eligibility, limit and reset logic using simulated hardware.

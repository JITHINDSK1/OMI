# OMI v3.0.2-rc.1 · Victus fan control on battery

This opt-in pre-release addresses a reproduced software fault that could leave one fan stopped after unplugging. The original report concerns an Intel Victus with an RTX 5060. The exact board, BIOS, fan mode and physical cause remain unknown.

## Changes

- A sensor sample arriving before the Windows power notification could make OMI miss the transition. OMI now tracks the last applied state separately and checks Windows power status on its command queue.
- On Victus systems reporting two fans, AC/DC changes cancel pending fan speed reductions and reapply the cooling policy. When battery rules block Manual, OMI temporarily uses the automatic curve. Reconnecting restores the saved AC profile. Unleashed manual control remains available.
- On battery, dual-fan Victus automatic and custom curves no longer request zero on only one side while the other needs cooling. Both fans can still idle together under the existing cool, fresh sensor conditions. Independent positive speeds remain available.
- The tray, fan page and diagnostics reflect the automatic fallback. Thermal Guard retains priority. No new firmware commands, power increases or fan speed ceilings.

## Validation

The previous code failed a simulated unplug with manual levels 0/33, an early battery sensor sample, warm CPU and missing GPU temperature. The updated code requested both channels above zero and restored the original profile on AC. Tests also covered split curves in both directions, shared idle, single-fan exclusion, Unleashed, Thermal Guard and emergency cooling. The 127-ID board audit is software coverage. It does not establish physical compatibility.

The remaining regression, UI, installer extraction, signature and asset checks passed. No physical fan tests were performed on the reported laptop. Firmware can ignore requests or report levels that differ from physical rotation.

## Check without stress testing

1. Exit the previous OMI version. Back up your settings. Verify the signed downloads against SHA256SUMS.txt. The publisher certificate is self-signed.
2. Use the production OMI.exe with Auto and Thermal Guard enabled. The preview runs on simulated hardware.
3. In Settings → Diagnose My Laptop, use Check fan feedback on AC and again on battery during ordinary use. Review the two reports before sharing them. Include the board ID, BIOS, mode, sensor sources and both fan readings. A zero reading at idle alone does not prove a fault.
4. If heat rises without adequate cooling, stop the workload and exit OMI. Avoid stress testing. If the behavior persists outside OMI, have HP check the cooling system.

To roll back, exit normally and restore your previously verified v3.0.1 executable and settings. The stable channel remains on v3.0.1.

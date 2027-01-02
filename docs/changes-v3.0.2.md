## Fan control on OMEN and Victus

- OMI could request level 35 (3,500 RPM on a 100 RPM/level board) before sensors were ready. At normal temperatures Auto, Custom and dual Manual zero now wait for valid fan feedback before taking control. OMEN Quiet Auto and Manual Fan Stop also wait for fresh direct CPU and GPU temperatures. While waiting, OMI requests BIOS cooling, retries on the existing five-second tick and skips the usual exit fan write.
- A valid zero is distinct from a failed read. The panel clears failed readings. The Fans page and Diagnose My Laptop explain pending stop requests. Selecting Fan Stop again retries the request.
- On recognized OMEN boards, Quiet Auto can request zero below 70 °C with both chips cool and chassis checks satisfied. Manual with both sliders at zero requests cooling again at 80 °C on either chip. Thermal Guard can intervene earlier, including the CPU stall check at 70 °C. Keep Thermal Guard enabled. Heat, loss of sensors after takeover and safe shutdown can still require cooling without a current RPM reading.
- When battery rules block Manual, recognized OMEN profiles with a stopped fan and dual-fan Victus profiles temporarily use Auto. Reconnecting restores the AC settings. Dual-fan Victus automatic curves on battery avoid stopping only one side when cooling is needed.

## Checking your laptop

Use **Settings → Diagnose My Laptop** to check the CPU source and GPU reading. ACPI alone cannot authorize forced zero. A direct source such as HWiNFO with sensor shared memory enabled can supply the CPU reading. A sleeping GPU may prevent a stop. Firmware can independently keep the fans running.

All five automated suites passed, including simulations across 127 board IDs, hot restart on unplug, sensor loss and recovery. Signed preview, portable and setup binaries passed verification. The v3.0.1 updater accepted the signed build offline. **Physical fan stop, restart and battery transitions remain unverified.** Passive reads alone cannot establish the cause of a particular speed.

Download OMI-Setup.exe to install or OMI.exe for portable use. The ZIP includes the preview build and documentation. Compare the download with SHA256SUMS.txt. To roll back, exit OMI and reinstall [v3.0.1](https://github.com/JITHINDSK1/OMI/releases/tag/v3.0.1). That version lacks these fan fixes.

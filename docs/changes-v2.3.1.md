# OMI v2.3.1

- **OMEN MAX (`16-ah0000`) & Static-ACPI 28°C CPU Temperature Fix (`Sensors.cs`, `Hardware.cs`, `Engine.cs`, `Support.cs`, `Ui.cs`):**
  - On HP OMEN MAX (`16-ah0000` / Intel Core Ultra 9 275HX, `8D41`) and similar systems where Windows' ACPI `\Thermal Zone Information(*)` returns a static `~28°C` (`301 K`) stub, OMI previously stopped at `28°C` and never consulted other thermal channels.
  - Added **PDH + WMI `\MPTF Information(*)\Temperature`** (Microsoft Platform Thermal Framework) and **`root\HP\InstrumentedBIOS:HP_BIOSNumericSensor`**.
  - Added zero-driver, zero-exception-spam shared-memory & WMI monitor readers: **HWiNFO** (`Global\HWiNFO_SENS_SM2` / `HWiNFO_SENS_SM2`, prioritizing `CPU Package` / `Core Max`), **Core Temp** (`CoreTempMappingObjectEx` / `CoreTempMappingObject`), **LibreHardwareMonitor**, and **OpenHardwareMonitor**.
  - Added **`Bios.GetMaxTemperature()`** (`OP_TEMP 0x23` across `{1,0,2,3,4,5}`) wired via **`Sensors.BiosTempFallback`**, automatically used when Windows ACPI is unavailable or stuck flat (`<= 31.5°C` or unchanging under load) and another board sensor moves higher.
  - Added `CpuTempSource` telemetry attribution (`HWiNFO`, `Core Temp`, `LHM`, `OHM`, `HP BIOS`, `MPTF`, `ACPI`, `BIOS 0x23`, `ACPI (static)`), enhanced `Support.Report` diagnostics (`MPTF Information` + `0x23` probes `0..5`), and surfaced a `static ACPI` hint + tooltip in `Home` when firmware provides only the `~28°C` stub without a helper monitor.
- **Verified Builds, Sensor Tests & Demo Memory (`preview\OMI.exe --demo`, 12 samples @ 0.5 s from `1.5 s`):**
  - Verified live ACPI readout (`57.1°C`), simulated **Core Temp** shared memory (`71.0°C`), and simulated **HWiNFO** shared memory (`74.2°C`, ignoring GPU/PCH).
  - Background (`--demo --hidden`): `1.66 MB` avg (`0.14–2.96 MB` WS).
  - Overlay ON (`--demo --hidden --set OverlayShow=True`): `3.61 MB` avg (`0.14–6.11 MB` WS).
  - App Open (`--demo`): `8.92 MB` avg (`1.16–25.52 MB` WS).
- **NuGet Packages (`2.3.1`):** Republished `Omi.HpBios`, `Omi.Sensors`, `Omi.Display`, and `Omi.Lighting` at `2.3.1`. Testing on physical OMEN MAX `16-ah0000` hardware is required to confirm which `0x23` / `MPTF` / external-monitor channel is active on a given BIOS revision.

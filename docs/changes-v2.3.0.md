# OMI v2.3.0

- **OMEN MAX / Chassis Light Bar Tab & Presets (`Hid.cs`, `Lighting.cs`, `Engine.cs`, `Controls.cs`, `Ui.xaml`, `Ui.cs`):**
  - Added `LampArray.UsableAsLightBar`, `LampArray.FindLightBar()`, `LightBarLighting` (left-to-right X-sorted LED segments), `DemoLightBar` (12 segments), and `WinLighting` bar detection/handoff (`PresentBar`, `HasBarControl`, `SetBarControl`).
  - Added the `Keyboard | Light Bar | Remap Keys` segmented sub-tab (`KbdBarPanel`), interactive `LightBarView` preview, gradient stop editor, sync-with-keyboard, `--page lightbar`, and `LightBarPresetManager` with **9 built-in presets** plus custom savable presets (`lightbar_presets.json`).
- **Broadened OMEN & Victus Compatibility (`Platform.cs`, `Hardware.cs`, `Engine.cs`):**
  - `Platform.ReadModel()` now inspects both `Win32_ComputerSystem.Model` and `SystemFamily` so OMEN/Victus machines with generic `Model` strings auto-enable cleanly.
  - Added passive `OP_FAN_LEVEL_GET (0x2D)` fan-count probing fallback when `0x2C`/`0x2F` are refused, `0x23` thermal index probing (`{1, 0, 2, 3}`), and `ModeCool` → `ModePerformance` fallback in `SetBiosMode`, keeping the `+15 W` TDP cap and zero-OC rules intact.
- **Universal Temperature & GPU Fallbacks (`Sensors.cs`):**
  - Added PDH `\Thermal Zone Information(*)\High Precision Temperature` alongside standard thermal zones, always-available `ReadThermalWmiFallback()` (`MSAcpi_ThermalZoneTemperature` → `Win32_PerfFormattedData_Counters_ThermalZoneInformation` → `Win32_TemperatureProbe` with retry/backoff), `DriverStore\FileRepository\nv*\nvidia-smi.exe` discovery, and non-NVIDIA `\GPU Engine(*)\Utilization Percentage` GPU load.
- **In-App Self-Update (`Update.cs`, `Engine.cs`, `Ui.cs`, `.github/workflows/release.yml`, `tools/sign.ps1`):**
  - Clicking **Update now** runs `Engine.DownloadAndStageUpdate()` (`Update.Stage()` against `JITHINDSK1/OMI`) to download, SHA-256 verify (`SHA256SUMS.txt`), and Authenticode-verify (`WinVerifyTrust`) the release binary in-app (`Restart OMI to update`), falling back to the Releases page if download or signature verification fails.
  - Added optional `SIGNING_PFX_BASE64` + `SIGNING_PFX_PASSWORD` secret support in `tools/sign.ps1` and `release.yml`.
- **NuGet Packages (`2.3.0`):** Updated `Omi.HpBios`, `Omi.Sensors`, `Omi.Display`, and `Omi.Lighting` `.csproj` versions to `2.3.0` (`Omi.Lighting` includes Light Bar `LampArray` and preset support).
- **Verified Demo Memory (`preview\OMI.exe --demo`, `>= 1.5s`, 12 samples @ 0.5s):**
  - Background (`--demo --hidden`): `1.42 MB` avg (`0.14–3.48 MB` WS).
  - Overlay ON (`--demo --hidden --set OverlayShow=True`): `2.67 MB` avg (`0.14–5.83 MB` WS).
  - App Open (`--demo`): `9.43 MB` avg (`0.14–16.75 MB` WS).
  - Physical HP BIOS/thermal hardware and Light Bar HID packet output require on-device verification.

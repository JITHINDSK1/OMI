# OMI v2.3.2

- **200% Keyboard & Light Bar Brightness Overdrive (`Lighting.cs`, `Engine.cs`, `Profile.cs`, `Keyboard.cs`, `Controls.cs`, `Ui.xaml`, `Ui.cs`):**
  - Extended keyboard (`LightLevel`), Light Bar (`BarLevel`), lighting presets, and custom profile brightness ranges from `100%` to **`200%`** (`5–200%` in sliders with amber overdrive readout above `100%`).
  - Added **`Rgb.Boost(double f)`** in `Lighting.cs` (used across Static, Breathe, Cycle, Wave, and UI previews): keeps linear scaling identical below `100%`, and from `101%` to `200%` applies peak-channel normalization, perceptual gamma lift, and secondary sub-LED luminance boost up to `255` hardware diode drive while keeping BIOS `0x20009/0x05` (`0xE4`) and HID `LampArray` (`255`) within spec.
- **Verified Demo Builds & Memory (`preview\OMI.exe --demo`, 12 samples @ 0.5 s from 1.5 s):**
  - `Boost(1.0)` on `#0F84FA` `(15, 132, 250)`: sum `397`; `Boost(1.5)` → `(88, 179, 255)` sum `522`; `Boost(2.0)` → `(159, 216, 255)` sum `630`.
  - Background (`--demo --hidden`): `1.79 MB` avg (`0.14–5.32 MB` WS).
  - Overlay ON (`--demo --hidden --set OverlayShow=True`): `4.17 MB` avg (`0.14–9.83 MB` WS).
  - App Open (`--demo`): `7.33 MB` avg (`0.14–15.32 MB` WS).
- **NuGet Packages (`2.3.2`):** Republished `Omi.HpBios`, `Omi.Sensors`, `Omi.Display`, and `Omi.Lighting` at `2.3.2` (`Rgb.Boost` included in `Omi.Lighting`). Hardware brightness output on physical per-key/4-zone keyboards requires on-device inspection.

# OMI v2.3.3

- **Selective Zone & LED Effect Masking (`Engine.cs`, `Lighting.cs`, `Keyboard.cs`, `Controls.cs`, `Ui.xaml`, `Ui.cs`):**
  - Choose which keyboard zones/keys (`Key | Row | Zone | All`) or Light Bar segments (`All | Left | Center | Right | LED`) participate in **Breathe**, **Cycle**, and **Wave** animations (`LightEffectZones` and `BarEffectZones` persisted in `omi.state` and `--set` overrides).
  - Unselected zones/LEDs hold their configured static base colours (with `Rgb.Boost` brightness scaling up to `200%`), while **Wave** distributes hues smoothly across participating regions.
  - Added **Effect zones** / **Effect LEDs** controls (`Only selected`, `+ Add`, `- Exclude`, and `All zones` / `All LEDs`) alongside colour pickers so static regions can be customized directly during effects, plus active cyan indicator dots on `KeyboardView` and `LightBarView`.
  - Extended `LightPreset` (`EffectZones` in `LightPresetManager` and `LightBarPresetManager`) so saved keyboard and Light Bar presets preserve partial effect zone/LED selections.
- **Verified Demo Builds & Memory (`preview\OMI.exe --demo`):**
  - `test_zone_fx.ps1`: verified `ParseZoneIndices`, `FormatZoneIndices`, `Settings.Apply`, `Cycle`/`Wave` static-zone hold across ticks, Light Bar 12-LED segment masking, and `LightPreset.Clone()` (`ALL FUNCTIONAL ZONE-EFFECT TESTS PASSED`).
  - Background (`--demo --hidden`): `2.91 MB` WS (`< 5 MB`); Overlay ON: `5.79 MB` WS (`< 10 MB`); Open Window (`Keyboard Cycle`): `7.13 MB` WS (`< 20 MB`).
- **NuGet Packages (`2.3.3`):** Republished `Omi.HpBios`, `Omi.Sensors`, `Omi.Display`, and `Omi.Lighting` (`EffectZones` in `LightPreset`) at `2.3.3` to GitHub Packages.

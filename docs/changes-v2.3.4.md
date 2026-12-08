# OMI v2.3.4

- **Upstream OhMan Board Expansion & Hardware Compatibility (`Platform.cs`, `docs/laptops.md`):**
  - Expanded `OwnerReported` from `13` to **`53`** owner-confirmed HP boards (covering **119 unique tracked baseboard IDs** total across OMEN, OMEN Transcend, OMEN MAX `8D41`/`8D87`, HyperX OMEN `8EEC`/`8EDD`, and Victus 15/16).
  - Added **`Platforms.IsDesktop()`** (`Win32_SystemEnclosure.ChassisTypes` + model name check) so HP desktops (`Victus 15L`, `OMEN 25L–45L`) remain strictly read-only instead of running laptop fan curves/thermal guards.
  - Added **`NoConcurrentBoards`** (`8BCD`, `8D26`) matching OMEN Gaming Hub (`IsTppSupport = False`) so unsupported `0x29` concurrent TDP sliders stay hidden cleanly.
  - Added **`ZoneSlotOrder` (`8F21` → `{ 3, 0, 2, 1 }`)** and wired `BiosLighting.Slots` so Microdia 4-zone keyboards map colours to the correct physical zones.
- **Lighting & Peripheral Protections (`Lighting.cs`, `Hid.cs`, `Ui.cs`):**
  - Added **`BiosLighting.WhiteOnly`** detection (`OP_PLATFORM_INFO` support bytes + colour-table probe) to hide non-functional RGB colour strips/effects on single-color white-backlight HP boards while preserving brightness and breathe/static controls.
  - Added **`LampArray.Internal`** guard on `UsableAsPerKey` (`HID_DEVICE_SYSTEM_VHF` and internal Darfon/Primax/Chicony/ITE vendor IDs) so external USB RGB keyboards are not taken away from Windows Dynamic Lighting when the laptop keyboard lacks HID `LampArray`.
- **Verification & NuGet Packages (`2.3.4`):**
  - Compiled `preview\OMI.exe`, `OMI.exe`, `OMI-Setup.exe`, and all 4 `/langversion:5` package libraries (`Omi.HpBios`, `Omi.Sensors`, `Omi.Display`, `Omi.Lighting` at `2.3.4`) cleanly.
  - Republished `Omi.*` packages (`2.3.4`) and release assets via `.github/workflows/packages.yml` and `.github/workflows/release.yml`.

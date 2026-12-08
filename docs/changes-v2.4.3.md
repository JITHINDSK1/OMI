# OMI v2.4.3

- **Real-Time Screen Sync Lighting (`Engine.cs`, `Theme.cs`, `Lighting.cs`, `Profile.cs`, `Ui.cs`):**
  - Added **Screen** (`LightEffect = 4` / `BarEffect = 4`) to Keyboard, Light Bar, and Profile lighting modes (`Off | Static | Breathe | Cycle | Wave | Screen | Windows`).
  - Implemented zero-allocation `ScreenSampler` using a single reusable `16×9` 32-bpp Win32 GDI DIB (`CreateDIBSection` + `StretchBlt`), captured once per ~8 FPS effect tick when active and disposed automatically when idle.
  - Spatial mapping supports **4-zone keyboards** (Left, Middle, Right, WASD), **per-key HID `LampArray` keyboards** (lamp `X/Y` coordinates), and **chassis Light Bars** (left-to-right segments), with **Speed** (`1..5`) transition smoothing, **Brightness** (`5–200%` `Rgb.Boost`), and **Effect zones / Effect LEDs** masking.
- **Verified Builds & Memory (`preview\OMI.exe --demo`):**
  - `test_screen_sync.ps1` and `test_zone_fx.ps1` passed across `Choice.OfLight`, `ScreenSampler.SampleRegion`, and masked `StepDeviceEffect`.
  - Background + Screen Sync: `2.25 MB` WS; Overlay + Screen Sync: `4.52 MB` WS.
- **NuGet Packages (`2.4.3`):** Republished `Omi.HpBios`, `Omi.Sensors`, `Omi.Display`, and `Omi.Lighting` at `2.4.3` to GitHub Packages.

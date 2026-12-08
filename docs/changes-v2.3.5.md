# OMI v2.3.5

- **Graphics / MUX Switching & Automatic Advanced Optimus (`Engine.cs`, `Ui.xaml`, `Ui.cs`, `CoreHost.cs`):**
  - Enabled mode `2` (`Advanced Optimus`) alongside `Hybrid`, `Discrete` (hardware MUX), and `iGPU only` in both **Settings → Graphics / MUX Switch** (`Ui.cs`) and the **Tray → Screen** menu (`CoreHost.cs`).
  - Automatically displays **Advanced Optimus** only when BIOS `0x28` byte 7 bit `8` (`0x08`) is advertised by the laptop (`E.GpuModeOffered(2)`), keeping it hidden when unsupported.
  - Added inline **Settings → Graphics / MUX Switch** documentation subtitle (`TxtGfxSub`) and per-mode explanatory tooltips explaining Hybrid, Discrete MUX, Advanced Optimus, and iGPU-only power behavior.
- **Expanded Multi-Board Support — `127` Unique Tracked IDs (`Platform.cs`, `docs/laptops.md`):**
  - Classified additional OMEN, OMEN Slim (`8D40`), HyperX OMEN (`8EDD` / `"HyperX"` model matching), OMEN 16 (`8BAC`, `8D2F`, `8D3F`, `8E71`, `8F21`), and Victus 15/16 boards into `Families.Omen` (`97` boards), `Families.Victus` (`23`), and `Families.VictusS` (`8`) so `127` unique baseboard IDs resolve full thermal-policy and Cool/Quiet byte behavior immediately alongside generic runtime probing.
- **Runtime & Sensor Optimizations (`Sensors.cs`, `CoreHost.cs`):**
  - Short-circuited unsupported/unavailable WMI thermal query classes (`*Dead` flags on `ManagementException`) and extended `wmiTempCooldown` when `BIOS 0x23` (`BiosTempFallback`) is active on static-ACPI boards.
  - Replaced `DateTime.Now` with `DateTime.UtcNow` for internal GPU polling/staleness interval checks to avoid local timezone conversion overhead per tick.
  - Relaxed `CoreHost` `TIMER_WS_TRIM` wakeup frequency (`1200 ms` idle / `1500 ms` open) while maintaining `< 5 MB` background, `< 10 MB` overlay, and `< 20 MB` open working-set bounds.
- **NuGet Packages (`2.3.5`):** Republished `Omi.HpBios`, `Omi.Sensors`, `Omi.Display`, and `Omi.Lighting` at `2.3.5` to GitHub Packages.

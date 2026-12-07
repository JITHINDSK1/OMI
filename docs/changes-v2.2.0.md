# OMI v2.2.0

- **Pure-Win32 Daemon Host (`CoreHost.cs`) & Lazy WPF UI (`WpfLauncher`):** Replaced startup WPF/WinForms dependencies (`PresentationFramework`, `PresentationCore`, `WindowsBase`, `wpfgfx`, and `System.Windows.Forms`) with a native Win32 daemon loop (`Shell_NotifyIconW`, `CreatePopupMenu`, `RegisterHotKey`, `WH_KEYBOARD_LL`, `WM_POWERBROADCAST`, `WM_QUERYENDSESSION`). WPF now loads lazily only when the main panel or `--screenshot` is opened, and `HideToTray()` releases the XAML visual tree (`UnloadUi()` + `TrimFull()`).
- **Pure-Win32 Telemetry Overlay & OSD (`OverlayWindow.cs`):** Replaced the WPF overlay window with `UpdateLayeredWindow` + `System.Drawing` (`Win32Hud`, `OverlayWindow`, `NativeOsd`) so the floating HUD stays non-activating (`WS_EX_NOACTIVATE`) without loading WPF.
- **Zero-Allocation Memory & Power Helpers (`Hardware.cs`, `Sensors.cs`, `Engine.cs`, `Profile.cs`):** Replaced `SystemInformation.PowerStatus` with `NativePower` (`GetSystemPowerStatus`), replaced `Process.WorkingSet64` with `GetProcessMemoryInfo` (`psapi.dll`), switched `ProfileManager` auto-boost timer to `System.Threading.Timer`, and kept open-window working-set trimming OS-only (`TrimOsOnly()`, zero blocking `GC.Collect`).
- **Demo Memory Measurements (`preview\OMI.exe --demo`, 0.5s sampling `>= 1.5s`):**
  - Background (`--demo --hidden`): `0.78 MB` avg (`0.14–3.49 MB` WS), no WPF/WinForms loaded.
  - Overlay ON (`--demo --hidden --set OverlayShow=True`): `1.85 MB` avg (`0.14–4.98 MB` WS), no WPF/WinForms loaded.
  - App Open (`--demo`): `9.19 MB` avg (`3.37–14.55 MB` WS).
- **NuGet Packages (`v2.2.0`):** Bumped `Omi.HpBios`, `Omi.Sensors`, `Omi.Display`, and `Omi.Lighting` to `2.2.0` (`Omi.Sensors.csproj` now drops `System.Windows.Forms`). Physical HP firmware and overlay behavior require on-device verification.

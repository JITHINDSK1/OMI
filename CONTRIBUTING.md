# Contributing

## Adding a laptop

1. Open a **New laptop support** issue (the template asks for `tools\support-info.cmd` output and,
   ideally, OMEN Gaming Hub's background log with every mode clicked once).
2. The issue's evidence becomes one `PlatformProfile` entry in `src/Platform.cs`, in a PR whose body
   lists the proving log line for every byte. Anyone can raise that PR; nothing in it is guesswork.
3. The PR is merged only after the checklist in it has been run on the real machine by the issue author.

Everything model-specific lives in `src/Platform.cs`: verified profiles, the board families generic mode uses,
and the firmware probes. Please don't special-case a model anywhere else.

## Code

- **C# 5 only:** the project compiles directly with Windows in-box `.NET Framework 4.8` `csc.exe` via `build.cmd` (no SDK required).
- **Keep WPF lazy:** `CoreHost.cs`, `OverlayWindow.cs`, `Profile.cs`, `Engine.cs`, `Sensors.cs`, `Hardware.cs`, `Update.cs`, and `Program.Main` must stay free of direct `System.Windows.*` types so WPF stays unloaded in background and overlay-only modes.
- **Safety & hardware bounds:** Every firmware write must be backed by a primary source (`docs/research.md` or OGH logs) and measured on the device. Never add CPU/GPU overclocking, SMU/MSR writes, or third-party kernel drivers, and keep HP's `+15 W` power-gain cap intact.
- **NuGet packages:** Verify standalone library compilation of `packages\Omi.HpBios`, `packages\Omi.Sensors`, `packages\Omi.Display`, and `packages\Omi.Lighting` when changing shared `src/` files.
- Keep the UI free of prose; short labels with a subscript for context.

To see what generic mode would build for a board without running on it:

```cmd
preview\OMI.exe --demo --board 8A25
```

and inspect `preview\omi.log`.

## Reporting a problem

Use the **Bug report** template (or **Settings → Report Issue** / `tools\support-info.cmd`) and attach `omi.log` (`%ProgramData%\OMI\omi.log` when installed under `%ProgramFiles%\OMI`, or `preview\omi.log` for demo runs — no personal data in it). If fans or temperatures did anything surprising, note when: the log shows whether Thermal Guard engaged.

See [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md) for community expectations, [SECURITY.md](SECURITY.md) for private security/hardware-safety reporting, and [AI_HANDOFF.md](AI_HANDOFF.md), [AUDIT_FINDINGS.md](AUDIT_FINDINGS.md), and [docs/AUDIT_AND_CHANGES.md](docs/AUDIT_AND_CHANGES.md) for the full architecture map and safety rules.

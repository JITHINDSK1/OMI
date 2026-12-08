# Security Policy

## Supported Versions

Security fixes are provided for the latest release line:

| Version | Supported |
| :--- | :--- |
| `2.3.x` (latest: `v2.3.2`) | Yes |
| `< 2.3.0` | No |

## Reporting a Vulnerability

**Please do not report security vulnerabilities or hardware-safety bypasses through public GitHub issues or pull requests.**

Report vulnerabilities privately through GitHub's built-in private reporting workflow:

- **GitHub Security Advisories:** [https://github.com/JITHINDSK1/OMI/security/advisories/new](https://github.com/JITHINDSK1/OMI/security/advisories/new)

When submitting a report, please include:

- OMI version, Windows version, laptop model, and baseboard ID (`Settings` or `tools\support-info.cmd` output, scrubbed of personal paths).
- Clear reproduction steps or proof-of-concept details.
- Affected subsystem (WMI/BIOS mailbox, HID `LampArray`, installer/ACL permissions, updater, or UI/IPC).

## Security & Hardware Scope

OMI runs elevated (`requireAdministrator` in `app.manifest`) so it can access HP's ACPI/WMI BIOS mailbox (`root\wmi:hpqBIntM`). Because of this privilege boundary, the following areas are explicitly in scope:

1. **Privilege Escalation & Access Control**
   - File and directory permissions under `%ProgramFiles%\OMI` and `%ProgramData%\OMI` (admin-only write ACLs).
   - Named IPC primitives (`OMI_SingleInstance`, `OMI_ShowPanel`, `OMI_Exit`), low-level keyboard hook (`WH_KEYBOARD_LL`), and `KeyCommand` execution controls.
   - Binary updates via `Update.cs` (`https://` GitHub endpoints only, `SHA256SUMS.txt` verification, and `WinVerifyTrust` Authenticode signature validation).
2. **Hardware, WMI, EC & HID Safety**
   - Unsanitized or out-of-bounds payloads sent to `root\wmi:hpqBIntM` (`0x1A` thermal modes, `0x22` GPU power, `0x29` concurrent TDP `+15 W` limit, `0x2E`/`0x27` fan controls, `0x20009` keyboard lighting) or HID `LampArray` (`0x59`) devices.
   - Bypassing the read-only gate for unlisted/unverified boards.
   - Fan-control, Thermal Guard (`95 °C` CPU / `88 °C` GPU hard ceilings, missing-sensor fail-safe), or AC/battery transition bugs that could leave hardware under-cooled.
   - Configuration, profile, or preset parsing flaws (`omi.state`, `profiles.json`, `lighting_presets.json`, `lightbar_presets.json`).

## Hardware Safety Design Boundaries

- **No Ring-0 Drivers or Overclocking:** OMI never loads third-party kernel drivers (`WinRing0`, `PawnIO`, etc.) and never writes CPU/GPU voltages, clocks, MSRs, or SMU registers.
- **Bounded Writes:** `Hardware.cs` enforces firmware ranges (`0` or `18–100` fan levels, `[BaseTdp .. BaseTdp+15]` W TDP, `65–87 °C` GPU peak temp) at the lowest layer before WMI invocation.
- **Unlisted Boards:** Unrecognized HP boards default to read-only monitoring unless explicitly opted in.
- **Privacy:** OMI sends zero telemetry, usage analytics, or hardware identifiers; the only network requests are user/launch-triggered HTTPS update checks against `github.com/JITHINDSK1/OMI`.

## Disclosure Process

Once a valid report is received, the maintainer will acknowledge it via the GitHub Security Advisory thread, assess impact and firmware/OS scope, prepare a fix on the supported `2.3.x` branch, and coordinate public disclosure alongside the patched release notes.

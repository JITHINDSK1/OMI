// SPDX-License-Identifier: GPL-3.0-or-later
// Ohman — platform profiles. Everything model-specific lives here so that adding a laptop means adding a profile,
// not touching the engine or the UI. A board that is not listed still runs: Platforms.Generic builds a profile
// from what the firmware reports about itself.
using System;
using System.Collections.Generic;
using System.Management;

namespace Ohman {

    /// <summary>What the app knows about one laptop model. Values come from the vendor app's own behaviour and logs.</summary>
    public sealed class PlatformProfile {
        public string Name;                 // human name
        public string[] Boards;             // DMI baseboard product ids this profile applies to (Win32_BaseBoard.Product)
        public int ThermalPolicy = 1;       // expected byte 3 of system-design data (1 = modes 0x30/0x31/0x50)
        public byte ModeEco = 0x30, ModeBalanced = 0x30, ModePerformance = 0x31, ModeCool = 0x50;
        public int TdpBase = 30, TdpGainMax = 15;   // concurrent CPU+GPU budget: base and the "Smart Performance Gain" range
        public byte[] GpuBase = { 0, 0, 1, 75 }, GpuBoost = { 0, 1, 1, 87 }, GpuMax = { 1, 1, 1, 87 };
        public uint KeyEventId = 29, KeyEventData = 8613;   // hpqBEvnt of the OMEN key
        // Features that not every OMEN has. A model without one keeps the row hidden and never sends the command.
        public bool HasPowerGain = true;    // 0x29 concurrent CPU+GPU budget ("Smart Performance Gain")
        public bool HasGpuPower = true;     // 0x22 cTGP / PPAB (discrete NVIDIA GPU with Dynamic Boost)
        public FanCurve Curve = FanCurve.Transcend14();
        public int RpmPerLevel = 100;       // what one fan level is worth on screen; 0 = the levels are already a percentage
        public GuardLimits Guard = new GuardLimits();
        public bool Verified = true;        // false = built at run time from the firmware's answers (generic mode)
        public bool FallbackModeProbeNeeded; // true when 0x28 was unavailable or policy >= 2: auto-adapt mode bytes if rejected
        public string Notes;
    }

    /// <summary>
    /// The software fan curve the vendor app runs on this model (OGH stores it in profiles.json). Fan level = RPM/100.
    /// Auto mode drives the fans with this because the firmware's own fallback is not reliable after software control:
    /// measured 2026-09-08, after max fan expired the firmware first reapplied the last written level (0) for minutes.
    /// </summary>
    /// <summary>When to stop trusting the curve and force the fans, and when it is safe to stop forcing them. The
    /// chassis numbers belong to this board's 0x23 sensor, so they are model data like the curve itself.</summary>
    public sealed class GuardLimits {
        public const int GuardIntervalMs = 10000;
        public const double CpuHardCeiling = 95.0;      // unconditional: overrides user fan overrides & all modes
        public const double GpuHardCeiling = 88.0;      // unconditional: overrides user fan overrides & all modes
        public const double QuietEmergencyCpu = 85.0;   // Quiet mode switches to Balanced at this threshold
        public const int MissingSensorTimeoutSec = 30;  // fail-safe timeout if a previously working sensor drops out
        public int CpuHot = 90, ChassisHot = 56;        // engage at or above either
        public int GpuHot = 86, GpuSafe = 76;           // dGPU thermal guard engage / hysteresis release
        public int CpuSafe = 78, ChassisSafe = 48;      // release after SafeSeconds below all
        public int SafeSeconds = 60;
        public int StallCpu = 70, StallLevelSum = 10;   // warm, but both fans reading under ~500 rpm
        public int MaxFanCoolBelow = 60, MaxFanCoolSeconds = 120;   // when a max-fan session hands itself back
        public int WarnAt = 80;                         // the amber temperature on the Home page
    }

    public sealed class FanCurve {
        public int[] CpuTemps = { 50, 55, 60, 65, 70, 75, 80, 85, 90 };
        public int[] CpuLevels = { 23, 23, 25, 32, 39, 46, 46, 46, 49 };
        public int[] GpuTemps = { 50, 55, 60, 65, 70, 75, 80, 85, 90 };
        public int[] GpuLevels = { 23, 25, 31, 35, 46, 46, 46, 46, 46 };
        public int[] IrTemps = { 40, 52 };           // BIOS chassis/IR sensor (0x23)
        public int[] IrLevels = { 0, 46 };
        public int Floor = 18, Ceiling = 57;         // OGH's bounds; the firmware's own table never goes below 19
        /// <summary>Whether the chassis sensor is allowed to raise the fans. Its reading is not on a scale we
        /// know on a board nobody has measured: one owner's 8BCD sits at 54 C idle, which against these
        /// thresholds pins the fans near the ceiling while the CPU is at 45. The thermal guard already refuses
        /// to trust this sensor until it has read cool once; the curve had no such caution.</summary>
        public bool UseChassis = true;
        /// <summary>False when the two fans follow their own curves. The profile curves are always linked: they
        /// describe one machine's cooling, not two independent fans. Only the user's custom curve unlinks.</summary>
        public bool Linked = true;
        public int StepPerTick = 3;                  // OGH moves ~3 levels per update
        public int Fallback = 35;                    // level used when no temperature is available at all

        static int Interp(int[] xs, int[] ys, double x) {
            if (xs.Length == 0) return 0;
            if (x <= xs[0]) return ys[0];
            for (int i = 1; i < xs.Length; i++)
                if (x <= xs[i]) { double t = (x - xs[i - 1]) / (double)(xs[i] - xs[i - 1]); return (int)Math.Round(ys[i - 1] + t * (ys[i] - ys[i - 1])); }
            return ys[ys.Length - 1];
        }

        /// <summary>Target level pair for the given temperatures (NaN = sensor unavailable).</summary>
        public int[] Target(double cpu, double gpu, double ir) {
            // without a CPU or GPU reading (first seconds after start, or sensors broken) use the conservative fallback;
            // the chassis sensor alone is not enough to judge how hot the silicon is
            bool silicon = !double.IsNaN(cpu) || !double.IsNaN(gpu);
            int c = double.IsNaN(cpu) ? 0 : Interp(CpuTemps, CpuLevels, cpu);
            int g = double.IsNaN(gpu) ? 0 : Interp(GpuTemps, GpuLevels, gpu);
            int r = (double.IsNaN(ir) || !UseChassis) ? 0 : Interp(IrTemps, IrLevels, ir);
            // Unlinked: fan 1 follows the CPU curve and fan 2 the GPU curve (0x2C reports them in that order).
            // Both were previously given the maximum of the two, so drawing a separate GPU curve changed nothing
            // and the switch appeared to do nothing at all.
            //
            // It takes both readings to honour. With one sensor missing there is no second curve to follow, and
            // leaving that fan on the chassis level alone would idle it while the other chip climbs, so the
            // linked behaviour is the safe answer there.
            if (!Linked && !double.IsNaN(cpu) && !double.IsNaN(gpu))
                return new int[] { Clamp(Math.Max(c, r)), Clamp(Math.Max(g, r)) };
            int lvl = silicon ? Math.Max(c, Math.Max(g, r)) : Math.Max(Fallback, r);
            return new int[] { Clamp(lvl), Clamp(lvl) };
        }

        /// <summary>Move one step from the current level towards the target, like OGH's smoothing.</summary>
        public int Step(int current, int target) {
            if (target <= 0) return 0;                          // off is a destination, not a level to ramp towards
            if (current < Floor) return Math.Max(Floor, Math.Min(target, Floor + StepPerTick * 2));   // coming from off/unknown: get to the floor quickly
            int d = target - current;
            if (Math.Abs(d) <= StepPerTick) return target;
            return current + Math.Sign(d) * StepPerTick;
        }

        public int Clamp(int level) { return Math.Max(Floor, Math.Min(Ceiling, level)); }
        /// <summary>Clamp, except that off stays off. The floor is the lowest speed a fan will hold, so 1..17
        /// still comes up to it, but 0 is a level the owner is allowed to ask for and HP's own tables use.</summary>
        /// Exactly 0, not "0 or less". -1 is this engine's "we have not written a level yet" sentinel and it
        /// travels: treating it as off would stop the fans on the strength of a value that means nothing is known.
        public int ClampOrOff(int level) { return (level == 0 || level == 1) ? level : Clamp(level); }
        /// <summary>OGH's own curve for the Transcend 14, read out of its profiles.json. Every unverified OMEN
        /// inherits it and rescales it to whatever its own fan table tops out at, which is the best guess available.</summary>
        public static FanCurve Transcend14() { return new FanCurve(); }
        /// <summary>Stretch the level tables to a different ceiling (models whose levels are percent rather than rpm/100).</summary>
        public void Rescale(int newCeiling) {
            if (newCeiling == Ceiling || newCeiling <= 0) return;
            double f = newCeiling / (double)Ceiling;
            for (int i = 0; i < CpuLevels.Length; i++) CpuLevels[i] = (int)Math.Round(CpuLevels[i] * f);
            for (int i = 0; i < GpuLevels.Length; i++) GpuLevels[i] = (int)Math.Round(GpuLevels[i] * f);
            for (int i = 0; i < IrLevels.Length; i++) IrLevels[i] = (int)Math.Round(IrLevels[i] * f);
            Fallback = (int)Math.Round(Fallback * f);
            Ceiling = newCeiling;
        }
    }

    /// <summary>Board families the Linux hp-wmi driver drives through the same 0x1A mode command. Used to build a
    /// generic profile for a board that has no verified entry yet; the firmware's system-design data decides the rest.</summary>
    public static class Families {
        // Boards the Linux hp-wmi driver recognises as OMEN, from BOTH of its tables: omen_thermal_profile_boards[]
        // and the later hp_wmi_feature_boards[] DMI table, whose omen_v1 entries use the same profile set
        // (HP_OMEN_V1_THERMAL_PROFILE_COOL = 0x50). Checked against drivers/platform/x86/hp/hp-wmi.c on 2026-09-13.
        public static readonly string[] Omen = { "84DA", "84DB", "84DC", "8572", "8573", "8574", "8575", "8576", "8600", "8601", "8602", "8603", "8604", "8605", "8606", "8607", "860A",
            "8746", "8747", "8748", "8749", "874A", "8786", "8787", "8788", "878A", "878B", "878C", "87B5", "87B6", "87B7", "87B8", "886B", "886C", "88C8", "88CB", "88D1", "88D2", "88EE", "88F4", "88F5",
            "88F6", "88F7", "88FD", "88FE", "88FF", "8900", "8901", "8902", "8912", "8917", "8918", "8949", "894A", "89EB", "8A15", "8A26", "8A42", "8A43", "8A4C", "8BAD", "8C58", "8E10", "8E41", "8EEC",
            // hp_wmi_feature_boards[] & verified 2023-2026 OMEN/MAX/Transcend/HyperX platforms
            "8A44", "8A4D", "8BA9", "8BAA", "8BAB", "8BAC", "8BB3", "8BB4", "8BC2", "8BCA", "8BCD", "8C76", "8C77", "8C78", "8C96", "8C97", "8C98", "8D24", "8D26", "8D2F", "8D3F", "8D40", "8D41", "8D42", "8D87", "8D88", "8DD6", "8DD7", "8E35", "8E71", "8EDD", "8F21" };
        public static readonly string[] OmenForceV0 = { "8607", "8746", "8747", "8748", "8749", "874A" };   // report v1 but want v0 bytes
        public static readonly string[] Victus = { "88D9", "88DA", "88EB", "88F8", "88F9", "8A17", "8A25", "8A26", "8A3E", "8A3F", "8BB1", "8C2F", "8C30", "8C3F", "8C40", "8D07", "8DCD", "8DCF", "8DD0", "8DD2", "8E5C", "8E5E", "8E5F" }; // 0x00 default, 0x01 performance, 0x03 quiet
        public static readonly string[] VictusS = { "8A3D", "8B2F", "8BBE", "8BD4", "8BD5", "8C99", "8C9C", "8C9D" };   // 0x00 default, 0x01 performance
        public static bool In(string[] list, string board) { foreach (var b in list) if (string.Equals(b, board, StringComparison.OrdinalIgnoreCase)) return true; return false; }
        public static bool IsOmenOrVictusModel(string model) {
            if (string.IsNullOrEmpty(model)) return false;
            return model.IndexOf("OMEN", StringComparison.OrdinalIgnoreCase) >= 0
                || model.IndexOf("Victus", StringComparison.OrdinalIgnoreCase) >= 0
                || model.IndexOf("HyperX", StringComparison.OrdinalIgnoreCase) >= 0
                || model.IndexOf("Pavilion Gaming", StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }

    public static class Platforms {
        /// <summary>Thermal-policy version for boards whose firmware refuses the 0x28 system-data query. Includes legacy
        /// 2017-2020 OMEN 15/17 boards that return rc 3 for 0x28 while answering 0x1A/0x26/0x27.</summary>
        static readonly Dictionary<string, int> PolicyWhenFirmwareWontSay = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) {
            { "84DA", 0 }, { "84DB", 0 }, { "84DC", 0 },
            { "8572", 0 }, { "8573", 0 }, { "8574", 0 }, { "8575", 0 }, { "8576", 0 },
            { "8600", 0 }, { "8601", 0 }, { "8602", 0 }, { "8603", 0 }, { "8604", 0 }, { "8605", 0 }, { "8606", 0 }, { "860A", 0 }
        };

        /// <summary>The thermal-policy version, from the best source available: the kernel's own force-v0 list,
        /// then the firmware's answer, then contributed/model heuristics when 0x28 is unavailable.</summary>
        static int PolicyVersion(string board, string model, SystemInfo info, bool hwResponds) {
            if (Families.In(Families.OmenForceV0, board)) return 0;      // the kernel decides these without asking either
            if (info != null && info.Valid) return info.ThermalPolicy;
            int v;
            if (PolicyWhenFirmwareWontSay.TryGetValue(board ?? "", out v)) return v;
            if (Families.In(Families.Victus, board) || Families.In(Families.VictusS, board)
                || (!string.IsNullOrEmpty(model) && model.IndexOf("Victus", StringComparison.OrdinalIgnoreCase) >= 0)
                || (!string.IsNullOrEmpty(model) && model.IndexOf("Pavilion", StringComparison.OrdinalIgnoreCase) >= 0)) return 0;
            if (Families.In(Families.Omen, board) || Families.IsOmenOrVictusModel(model) || hwResponds) return 1;
            return -1;
        }

        public static PlatformProfile Generic(string board, SystemInfo info) {
            return Generic(board, ReadModel(), info, false);
        }

        public static bool IsKnownFamily(string board, string model) {
            return Reported(board) || Families.In(Families.Omen, board) || Families.In(Families.Victus, board)
                || Families.In(Families.VictusS, board) || Families.IsOmenOrVictusModel(model);
        }

        public static PlatformProfile Generic(string board, string model, SystemInfo info, bool hwResponds) {
            if (IsDesktop()) return null;                                 // desktop fans hang off motherboard, not laptop firmware curves
            bool haveInfo = info != null && info.Valid;
            int policy = PolicyVersion(board, model, info, hwResponds);
            if (policy < 0) return null;                                 // no source for the mode bytes: stay read-only
            bool known = Reported(board) || Families.In(Families.Omen, board) || Families.In(Families.Victus, board) || Families.In(Families.VictusS, board);
            string displayLabel = !string.IsNullOrEmpty(model) ? model : ("OMEN/Victus " + board);
            var p = new PlatformProfile {
                Name = displayLabel + (known ? " (" + board + ")" : " (board " + board + ", auto-detected)"),
                Boards = new[] { board }, Verified = Reported(board), ThermalPolicy = policy,
                FallbackModeProbeNeeded = !haveInfo || policy >= 2
            };
            p.Curve = FanCurve.Transcend14();
            p.Curve.UseChassis = false;     // thresholds measured on one chassis; see FanCurve.UseChassis
            if (Families.In(Families.Victus, board)) { p.ModeEco = 0x03; p.ModeBalanced = 0x00; p.ModePerformance = 0x01; p.ModeCool = 0x03; p.Notes = "Victus family (hp-wmi victus_thermal_profile_boards)"; }
            else if (Families.In(Families.VictusS, board)) { p.ModeEco = 0x00; p.ModeBalanced = 0x00; p.ModePerformance = 0x01; p.ModeCool = 0x00; p.Notes = "Victus S family"; }
            else if (policy == 0 && !string.IsNullOrEmpty(model) && model.IndexOf("Victus", StringComparison.OrdinalIgnoreCase) >= 0) {
                p.ModeEco = 0x03; p.ModeBalanced = 0x00; p.ModePerformance = 0x01; p.ModeCool = 0x03;
                p.Notes = "thermal policy v0, Victus quiet byte";
            }
            else if (policy == 0) { p.ModeEco = 0x00; p.ModeBalanced = 0x00; p.ModePerformance = 0x01; p.ModeCool = 0x02; p.Notes = "thermal policy v0"; }
            else {
                // 0x50 (Cool) is documented only for the boards the kernel lists. Anywhere else, leave the
                // quieter-Eco switch writing the ordinary Eco byte rather than one we cannot source.
                bool listed = Families.In(Families.Omen, board);
                if (!listed) p.ModeCool = p.ModeEco;
                p.Notes = "thermal policy v" + policy + (listed ? ", OMEN v1/unified profile" : ", generic firmware profile");
            }
            if (!haveInfo) p.Notes += ", runtime-probed (0x28 unavailable)";
            p.TdpBase = haveInfo ? info.DefaultConcurrentTdp : 0;
            p.HasPowerGain = p.TdpBase > 0 && !Families.In(NoConcurrentBoards, board);
            p.HasGpuPower = false;                                        // the engine probes 0x21 and turns this on when the firmware answers
            return p;
        }

        // Boards verified from OMEN Gaming Hub logs to ignore or disable concurrent TDP (0x29 4th byte):
        //   8BCD (OMEN 16-xd0, Ryzen 7 7840HS): IsTppSupport = False
        //   8D26 (OMEN 16-ap0, Ryzen AI 7 350): IsTppSupport = False, clicks only send 0x1A
        static readonly string[] NoConcurrentBoards = { "8BCD", "8D26" };

        static readonly Dictionary<string, int[]> ZoneSlotOrder = new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase) {
            // OMEN 16-ap1 (Microdia keyboard, type 1). Slots 0..3 light middle, WASD, left, right (#176).
            { "8F21", new[] { 3, 0, 2, 1 } },
        };
        public static int[] ZoneSlots(string board) { int[] o; return board != null && ZoneSlotOrder.TryGetValue(board, out o) ? o : null; }

        static readonly int[] DesktopChassis = { 3, 4, 5, 6, 7, 13, 15, 16, 24, 35, 36 };
        static int desktop = -1;
        /// <summary>True when SMBIOS chassis types or model name indicate a desktop (e.g. Victus 15L / OMEN 25L–45L).</summary>
        public static bool IsDesktop() {
            if (desktop >= 0) return desktop == 1;
            bool d = ReadModel().IndexOf("Desktop", StringComparison.OrdinalIgnoreCase) >= 0;
            try {
                using (var s = new ManagementObjectSearcher("SELECT ChassisTypes FROM Win32_SystemEnclosure"))
                using (var col = s.Get())
                    foreach (ManagementObject mo in col) using (mo) {
                        var arr = mo["ChassisTypes"] as ushort[];
                        if (arr != null) foreach (ushort c in arr) if (Array.IndexOf(DesktopChassis, (int)c) >= 0) d = true;
                    }
            } catch { }
            desktop = d ? 1 : 0;
            return d;
        }

        // A verified laptop is one entry here. Everything a profile does not say has a default on PlatformProfile,
        // and anything the firmware can answer for itself (zone count, graphics modes, base TDP) is read at run time.
        public static readonly PlatformProfile[] Known = {
            new PlatformProfile {
                Name = "HP OMEN Transcend 14 (2024, 14-fb0xxx)",
                Boards = new[] { "8C58" },
                ThermalPolicy = 1,
                ModeEco = 0x30, ModeBalanced = 0x30, ModePerformance = 0x31, ModeCool = 0x50,
                TdpBase = 30, TdpGainMax = 15,
                GpuBase = new byte[] { 0, 0, 1, 75 }, GpuBoost = new byte[] { 0, 1, 1, 87 }, GpuMax = new byte[] { 1, 1, 1, 87 },
                KeyEventId = 29, KeyEventData = 8613,
                RpmPerLevel = 100,
                Notes = "Core Ultra 9 185H + RTX 4070. Modes, fans, power and GPU verified 2026-09-08 against OMEN Gaming Hub 1101.2608 logs and code; four-zone keyboard lighting verified on the device 2026-09-12."
            }
        };

        /// <summary>Boards an owner has run and reported working. The profile stays the one built from the
        /// firmware's own answers, which is the right one for them; this only records that a human confirmed it,
        /// which marks it Verified and stops asking the next owner to be the first to try it. Verified only ever
        /// widens the thermal guard — it lets the chassis sensor arm a trigger before the sensor has read cool
        /// once, and makes release stricter — so an unexpected sensor scale costs a noisy fan, never less cooling.</summary>
        static readonly string[] OwnerReported = {
            "8748", "8EEC", "8DCF", "88D2", "88EE", "8BAB", "8A26", "8BCD", "8BAD", "8787", "8E10", "8BBE", "8A4C",
            "8BB3", "8BCA", "8BD5", "8BC2", "8E35", "8C76", "8A25", "8D87", "8E5C", "8C9C", "8D2F", "8912", "8BB1",
            "8BA9", "8DD0", "8A3F", "8C99", "8600", "8DD2", "8DCD", "8E41", "8A17", "88D1", "88EB", "8603", "8BD4",
            "88FE", "88F4", "8EDD", "8E71", "8A3D", "8D41", "8C40", "8D3F", "8D24", "8E5F", "8C2F", "88F9", "8C9D",
            "8BAC"
        };
        public static bool Reported(string board) { return Families.In(OwnerReported, board); }

        static string cachedBoard, cachedModel, cachedFamily;
        public static string BoardOverride;         // --board: test aid
        /// <summary>DMI baseboard product id, e.g. "8C58". Empty when unavailable.</summary>
        public static string ReadBoard() {
            if (!string.IsNullOrEmpty(BoardOverride)) return BoardOverride;
            if (cachedBoard != null) return cachedBoard;
            try {
                using (var s = new ManagementObjectSearcher("SELECT Product FROM Win32_BaseBoard"))
                using (var col = s.Get())
                    foreach (ManagementObject mo in col) using (mo) { cachedBoard = (mo["Product"] as string ?? "").Trim(); return cachedBoard; }
            } catch { }
            cachedBoard = "";
            return cachedBoard;
        }

        public static string ReadModel() {
            if (cachedModel != null) return cachedModel;
            try {
                using (var s = new ManagementObjectSearcher("SELECT Model, SystemFamily FROM Win32_ComputerSystem"))
                using (var col = s.Get())
                    foreach (ManagementObject mo in col) using (mo) {
                        string m = (mo["Model"] as string ?? "").Trim();
                        string f = (mo["SystemFamily"] as string ?? "").Trim();
                        cachedFamily = f;
                        if (string.IsNullOrEmpty(m)) cachedModel = f;
                        else if (!Families.IsOmenOrVictusModel(m) && Families.IsOmenOrVictusModel(f)) cachedModel = m + " (" + f + ")";
                        else cachedModel = m;
                        return cachedModel;
                    }
            } catch { }
            cachedModel = "";
            return cachedModel;
        }

        public static PlatformProfile Find(string board) {
            foreach (var p in Known) foreach (var b in p.Boards) if (string.Equals(b, board, StringComparison.OrdinalIgnoreCase)) { Floor(p); return p; }
            return null;
        }
        /// <summary>Keep a profile's own curve off the 1..17 band, which is a speed no fan holds. 0 is left alone: it
        /// is off, which is a thing HP's own tables ask for.</summary>
        public static PlatformProfile Floor(PlatformProfile p) {
            if (p != null && p.Curve != null && p.Curve.Floor > 0 && p.Curve.Floor < Bios.AbsoluteFloor) p.Curve.Floor = Bios.AbsoluteFloor;
            return p;
        }
    }
}

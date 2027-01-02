// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Globalization;
using System.Management;
using System.Text;
using System.Text.RegularExpressions;

namespace Ohman {
    // A separate allowlist. Never include Support.Report, arbitrary WMI values, or log text.
    internal static class Diagnosis {
        internal static string Battery(uint design, uint full) {
            if (design == 0 || full == 0 || design > 1000000 || full > 1000000 || full > design * 1.5)
                return "capacity unavailable";
            return string.Format(CultureInfo.InvariantCulture, "{0} / {1} mWh full / design ({2:0}% estimated)",
                full, design, 100.0 * full / design);
        }

        internal static string ReadBattery() {
            try {
                using (var query = new ManagementObjectSearcher("SELECT DesignCapacity,FullChargeCapacity FROM Win32_Battery"))
                using (var rows = query.Get()) {
                    if (rows.Count == 1)
                        foreach (ManagementObject row in rows) using (row)
                            return Battery(Convert.ToUInt32(row["DesignCapacity"]), Convert.ToUInt32(row["FullChargeCapacity"]));
                }
            } catch (ManagementException) { } catch (UnauthorizedAccessException) { }
            return "capacity unavailable";
        }

        internal static string ReadBios() {
            try {
                using (var query = new ManagementObjectSearcher("SELECT SMBIOSBIOSVersion FROM Win32_BIOS"))
                using (var rows = query.Get())
                    foreach (ManagementObject row in rows) using (row)
                        return Convert.ToString(row["SMBIOSBIOSVersion"]);
            } catch (ManagementException) { } catch (UnauthorizedAccessException) { }
            return "";
        }

        static string Degrees(double value, DateTime read, DateTime now, bool fresh) {
            if (read == DateTime.MinValue || double.IsNaN(value)) return "unavailable";
            if (!fresh) return "stale or invalid, excluded";
            return string.Format(CultureInfo.InvariantCulture, "{0:0.#} °C ({1:0.#} s ago)", value, (now - read).TotalSeconds);
        }

        internal static string Feedback(int count, int[] levels) {
            if (count < 1 || count > 2 || levels == null || levels.Length < count) return "incomplete feedback";
            for (int i = 0; i < count; i++)
                if (levels[i] < 0 || levels[i] >= 255) return "invalid feedback";
            return "firmware levels " + levels[0] + (count == 2 ? " / " + levels[1] : "");
        }

        internal static string Sample(Engine e) {
            if (!e.CanReadFans) return "read unavailable";
            try { return Feedback(e.FanCount, e.Hw.GetFanLevels()); }
            catch (Exception) { return "firmware read failed"; }
        }

        internal static string Render(Engine e, SensorSnapshot s, bool skipGpu, string bios,
                                      string battery, string feedback, DateTime now) {
            var b = new StringBuilder();
            b.AppendLine("# OMI " + Meta.Version + (e.Hw.IsDemo ? " · DEMO / simulated hardware" : " · local diagnostics"));
            b.AppendLine("Snapshot " + now.ToString("u", CultureInfo.InvariantCulture));
            string board = Regex.IsMatch(e.Board ?? "", @"\A[0-9A-Fa-f]{4}\z") ? e.Board : "";
            string model = Regex.Match(e.Model ?? "", @"(?i)\b(OMEN|VICTUS)\b").Value.ToUpperInvariant();
            string series = Regex.Match(e.Model ?? "", @"(?i)\b1[4567]-[a-z]{1,2}\d{1,4}x{0,3}\b").Value;
            b.AppendLine("Family " + (model == "" ? "unknown" : model + " " + series) +
                " · board " + (board == "" ? "unknown" : board) +
                " · BIOS " + (Regex.IsMatch(bios ?? "", @"\A[A-Z]\.\d{2,3}\z") ? bios : "unavailable or withheld"));
            string block = !e.BiosOk ? "HP firmware did not respond" : e.ReadOnly ? "read-only board" : "";
            b.AppendLine("Support · " + (block != "" ? block : e.Generic ? "generic firmware profile" :
                Platforms.Reported(board) ? "owner report on file" : "profile matched, no owner report") +
                " · " + (e.Info.Valid ? "system design available" : "system design unavailable"));
            b.AppendLine("Power · " + (s.OnBattery ? "battery" : "AC or unknown") + " · " + battery);
            b.AppendLine();
            b.AppendLine("## Sensor health at capture");
            string src = s.CpuTempSource ?? "";
            if (!Regex.IsMatch(src, @"\A(Core Temp|HWiNFO|LHM|OHM|HP BIOS|MPTF|ACPI|WMI ACPI|ACPI \(static\))\z")) src = "unknown";
            b.AppendLine("CPU · " + Degrees(s.CpuTemp, s.CpuRead, now, Engine.CurrentCpu(s.CpuTemp, s.CpuRead, now)) +
                " · " + src + (src.Contains("ACPI") || src == "MPTF" || src == "HP BIOS" ? " (firmware proxy, may differ from package)" : ""));
            b.AppendLine("GPU · " + (skipGpu ? "sampling suspended" : Degrees(s.GpuTemp, s.GpuRead, now,
                s.GpuTemp > 0 && s.GpuTemp < 130 && Sensors.FreshGpu(s.GpuRead, now)) + " · NVIDIA temperature path"));
            b.AppendLine("Thermal Guard · " + (e.Emergency71Active ? "emergency" : e.GuardActive ? "active" : !e.S.Guard ? "disabled" :
                e.Hw.IsDemo ? "simulated" : block != "" ? block : "enabled"));
            b.AppendLine();
            b.AppendLine("## Controls");
            if (e.ModeIssue.Length > 0) b.AppendLine("Mode command · " + e.ModeIssue);
            if (e.PowerIssue.Length > 0) b.AppendLine("Power command · " + e.PowerIssue);
            b.AppendLine("Mode · " + e.ModeName + (block != "" ? " · " + block : e.ModeRejected ? " · firmware refused mode" : ""));
            b.AppendLine("Fans · " + (e.FanCount > 0 ? e.FanCount + " reported" : "count unknown") +
                " · requested " + e.S.Fan + " · " + (block != "" ? block : e.FanCount < 1 ? "no fan table or feedback" :
                !e.CanSetFanLevels ? "level writes refused" : "level writes not refused"));
            string fanStop = e.FanStopStatus();
            if (fanStop.Length > 0) b.AppendLine("Fan stop · " + fanStop);
            if (fanStop.Contains("direct CPU"))
                b.AppendLine("Use HWiNFO shared memory, Core Temp or a supported hardware monitor for CPU temperature.");
            b.AppendLine("Fan check · " + feedback + " (levels do not prove physical RPM)");
            b.AppendLine("Power gain · " + (block != "" ? block : !e.PowerGainAvailable ?
                (e.BaseTdp <= 0 ? "no base budget" : "unsupported by this profile") :
                e.OnBattery ? "requires AC" : !e.PowerGainAllowed ? "adapter below 90 W" : "available, +15 W cap"));
            var modes = new System.Collections.Generic.List<string>();
            for (int i = 0; i < 4; i++) if (e.GpuModeOffered(i)) modes.Add(Engine.GpuModeNames[i]);
            b.AppendLine("Graphics switch · " + (block != "" ? block : modes.Count < 2 ? "fewer than two readable modes" : string.Join(", ", modes)));
            b.AppendLine("Keyboard · " + (e.Light != null ? e.Light.Zones + " controllable zones" : e.ReadOnly ? block : "no supported lighting interface detected"));
            b.AppendLine("Chassis · " + (e.LightBar != null ? "detected" : "no supported light bar detected"));
            b.AppendLine();
            b.AppendLine("## Last 24 session events (accepted requests do not prove fan response)");
            string[] events = e.HealthEvents();
            if (events.Length == 0) b.AppendLine("No transitions recorded.");
            foreach (string entry in events) b.AppendLine("- " + entry);
            return b.ToString();
        }
    }
}

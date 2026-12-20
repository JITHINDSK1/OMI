// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Reflection;

namespace Ohman {
    internal static class BoardCompatibilityTests {
        const BindingFlags StaticFields = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        static void Check(bool condition, string description) {
            if (!condition) throw new InvalidOperationException(description);
        }

        static void AddBoards(SortedSet<string> result, IEnumerable<string> boards, string source) {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string board in boards) {
                int id;
                Check(board.Length == 4 &&
                    int.TryParse(board, System.Globalization.NumberStyles.HexNumber,
                        System.Globalization.CultureInfo.InvariantCulture, out id),
                    source + " contains invalid board ID " + board);
                Check(seen.Add(board), source + " repeats board " + board);
                result.Add(board);
            }
        }

        const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
        static void TestCooling(Engine engine, string board) {
            var auto = typeof(Engine).GetMethod("AutoTick", Hidden);
            var cpuFan = typeof(Engine).GetField("curLevel1", Hidden);
            var gpuFan = typeof(Engine).GetField("curLevel2", Hidden);
            engine.S.SyncWinPower = false;
            engine.S.Fan = FanMode.Auto;
            engine.S.ModeIndex = 0;
            engine.FanCount = 1;
            engine.CpuTemp = 37;
            engine.GpuTemp = 86;
            engine.CpuTempSource = "HWiNFO";
            auto.Invoke(engine, new object[] { true });
            Check((int)cpuFan.GetValue(engine) > 0, board + " single fan ignored hot GPU");
            engine.FanCount = 2;
            engine.CpuTemp = 90;
            engine.GpuTemp = 35;
            auto.Invoke(engine, new object[] { true });
            Check((int)gpuFan.GetValue(engine) > 0, board + " linked cooler ignored hot CPU");
            engine.CpuTemp = engine.GpuTemp = double.NaN;
            auto.Invoke(engine, new object[] { true });
            Check((int)cpuFan.GetValue(engine) > 0 && (int)gpuFan.GetValue(engine) > 0,
                board + " missing temperatures requested fan stop");
            Check((int)typeof(Engine).GetMethod("ManualFanFloor", Hidden).Invoke(engine, null) > 0,
                board + " missing temperatures allowed manual zero");
            engine.GuardActive = true;
            engine.SetFan(FanMode.Manual, 0, 0, false);
            Check(engine.GuardActive && engine.S.Fan == FanMode.Auto, board + " manual override bypassed guard");
            engine.Dispose();
        }

        static void TestSensorInputs() {
            Check(!Sensors.UsableCpu(28, "ACPI", 0, 1), "Low ACPI zone accepted");
            Check(!Sensors.UsableCpu(41, "MPTF", 5, 65), "Frozen low zone accepted under load");
            Check(Sensors.UsableCpu(93, "ACPI", 8, 70), "Hot zone discarded");
            Check(Sensors.UsableCpu(30, "HWiNFO", 0, 0), "Direct reading incorrectly suppressed");
            var now = DateTime.UtcNow;
            Check(!Sensors.FreshGpu(now.AddSeconds(-46), now) && !Sensors.FreshGpu(now.AddSeconds(1), now)
                && Sensors.FreshGpu(now.AddSeconds(-2), now), "GPU freshness");
            Check(Sensors.RetrySeconds(1) == 5 && Sensors.RetrySeconds(8) == 300, "GPU backoff");
            var s = new SensorSnapshot();
            Sensors.ParseNvidia("N/A,0,0\n38,0,5\n85,93,102.5", s, OverlayDemand.None);
            Check(s.GpuTemp == 85 && s.GpuLoad == 93 && s.GpuWatts == 102.5, "NVIDIA rows mixed");
            using (var engine = new Engine(new DemoHardware(), new Settings { NoPersist = true, SyncWinPower = false }))
            using (var sensors = new Sensors()) {
                engine.P = new PlatformProfile();
                engine.BindSensors(sensors);
                s.CpuTemp = 30;
                s.CpuRead = now.AddSeconds(-20);
                s.GpuRead = now.AddSeconds(-46);
                typeof(Engine).GetMethod("OnSensorUpdate", Hidden).Invoke(engine, new object[] { s });
                object[] values = { 0.0, 0.0 };
                typeof(Engine).GetMethod("ReadControlTemperatures", Hidden).Invoke(engine, values);
                Check(double.IsNaN((double)values[0]) && double.IsNaN((double)values[1]), "Expired samples reached fan control");
                s.CpuTemp = 98;
                s.CpuRead = DateTime.UtcNow;
                engine.S.ModeIndex = 1;
                typeof(Engine).GetMethod("OnSensorUpdate", Hidden).Invoke(engine, new object[] { s });
                typeof(Engine).GetMethod("GuardTickLocked", Hidden).Invoke(engine, null);
                Check(engine.GuardActive && engine.Emergency71Active, "Hot sample failed to trigger both holds");
            }
        }

        internal static void Run() {
            TestSensorInputs();
            var boards = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (FieldInfo field in typeof(Families).GetFields(StaticFields))
                if (field.FieldType == typeof(string[])) AddBoards(boards, (string[])field.GetValue(null), field.Name);
            foreach (FieldInfo field in typeof(Platforms).GetFields(StaticFields)) {
                if (field.FieldType == typeof(string[])) AddBoards(boards, (string[])field.GetValue(null), field.Name);
                if (field.FieldType == typeof(Dictionary<string, int>))
                    AddBoards(boards, ((Dictionary<string, int>)field.GetValue(null)).Keys, field.Name);
                if (field.FieldType == typeof(Dictionary<string, int[]>))
                    AddBoards(boards, ((Dictionary<string, int[]>)field.GetValue(null)).Keys, field.Name);
            }
            foreach (PlatformProfile profile in Platforms.Known) AddBoards(boards, profile.Boards, profile.Name);

            var desktopCache = typeof(Platforms).GetField("desktop", StaticFields);
            int original = (int)desktopCache.GetValue(null);
            try {
                desktopCache.SetValue(null, 0);
                var valid = new SystemInfo { Valid = true, ThermalPolicy = 1, DefaultConcurrentTdp = 45, AdapterWatts = 230 };
                foreach (string board in boards) {
                    Check(Platforms.Find(board) != null || Platforms.IsKnownFamily(board, ""),
                        board + " is tracked without a recognized board profile or family.");
                    var profile = Platforms.Generic(board, "", valid, true);
                    Check(profile != null && profile.Boards.Length == 1 && profile.Boards[0] == board,
                        board + " did not resolve its simulated adaptive laptop profile.");
                    var withoutFirmwareData = Platforms.Generic(board, "", new SystemInfo(), true);
                    Check(withoutFirmwareData != null && !withoutFirmwareData.HasPowerGain,
                        board + " enabled adaptive Power Gain with no base power data.");
                    if (Families.In(Families.OmenForceV0, board)) Check(profile.ThermalPolicy == 0, board + " lost its legacy thermal policy.");

                    var engine = new Engine(new DemoHardware(), new Settings { NoPersist = true }) {
                        Board = board, BiosOk = true, Supported = true, Info = valid, P = profile
                    };
                    Check(engine.MaxOffset == 15, board + " lost its +15 W cap.");
                    Check(engine.PowerGainAllowed == (board != "8BCD"), board + " has unexpected eligibility for the direct slider.");
                    engine.OnBattery = true;
                    Check(!engine.PowerGainAllowed, board + " exposed Power Gain on battery.");
                    engine.OnBattery = false;
                    engine.Info = new SystemInfo { Valid = true, DefaultConcurrentTdp = 45, AdapterWatts = 65 };
                    Check(!engine.PowerGainAllowed, board + " exposed Power Gain with a low-wattage adapter.");

                    var specific = Platforms.Find(board);
                    if (specific != null) engine.P = specific;
                    TestCooling(engine, board);
                    var slots = Platforms.ZoneSlots(board);
                    if (slots != null) {
                        Check(slots.Length == 4, board + " is missing a keyboard zone slot.");
                        var slotSet = new HashSet<int>(slots);
                        Check(slotSet.SetEquals(new[] { 0, 1, 2, 3 }), board + " has duplicate or invalid keyboard zone slots.");
                    }
                }

                Check(!Platforms.IsKnownFamily("FFFF", "") && Platforms.Generic("FFFF", "", new SystemInfo(), false) == null,
                    "An unidentified system must not acquire write support from missing firmware data.");
                desktopCache.SetValue(null, 1);
                foreach (string board in boards)
                    Check(Platforms.Generic(board, "", valid, true) == null, board + " acquired a laptop profile on desktop chassis.");
            } finally {
                desktopCache.SetValue(null, original);
            }

            Console.WriteLine("Board audit passed for {0} unique board IDs ({1} owner-reported).", boards.Count,
                ((string[])typeof(Platforms).GetField("OwnerReported", StaticFields).GetValue(null)).Length);
        }
    }
}

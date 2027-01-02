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
            engine.S.Fan = FanMode.Custom;
            engine.S.Cur.CurveLevels = new int[Engine.CurveTemps.Length];
            engine.S.Cur.GpuCurveLevels = new int[Engine.CurveTemps.Length];
            engine.S.Cur.CurveLinked = true;
            engine.CpuTemp = 85;
            engine.GpuTemp = 40;
            engine.CpuTempSource = "Core Temp";
            auto.Invoke(engine, new object[] { true });
            Check((int)cpuFan.GetValue(engine) > 0 && (int)gpuFan.GetValue(engine) > 0,
                board + " zero custom curve defeated the thermal floor");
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
            Check(Sensors.CoreTempCelsius(15, 100, false, true) == 85, "TjMax delta conversion");
            Check(Sensors.CoreTempCelsius(176, 0, true, false) == 80, "Fahrenheit conversion");
            Check(double.IsNaN(Sensors.CoreTempCelsius(15, 0, false, true)), "Delta without TjMax was treated as a reading");
            Check(double.IsNaN(Sensors.CoreTempCelsius(15, 100, true, true)), "Ambiguous delta was trusted");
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

        static void TestGuardRecovery() {
            using (var sensors = new Sensors())
            using (var e = new Engine(new DemoHardware(), new Settings { NoPersist = true, SyncWinPower = false })) {
                e.P = new PlatformProfile();
                e.BindSensors(sensors);
                e.S.Guard = true;
                e.S.ModeIndex = 1;
                var tick = typeof(Engine).GetMethod("GuardTickLocked", Hidden);
                var update = typeof(Engine).GetMethod("OnSensorUpdate", Hidden);
                var failSafe = typeof(Engine).GetField("sensorFailSafeActive", Hidden);
                var last = (SensorSnapshot)typeof(Sensors).GetField("last", Hidden).GetValue(sensors);
                typeof(Sensors).GetField("hasNvidiaGpu", Hidden).SetValue(sensors, true);
                typeof(Sensors).GetField("nvsmi", Hidden).SetValue(sensors, "simulation");
                last.GpuTemp = 55;
                last.GpuRead = DateTime.UtcNow;
                update.Invoke(e, new object[] {last});
                tick.Invoke(e, null);
                last.GpuTemp = double.NaN;
                last.GpuRead = DateTime.MinValue;
                update.Invoke(e, new object[] {last});
                typeof(Engine).GetField("lastGpuTempValidAt", Hidden).SetValue(e, DateTime.Now.AddSeconds(-60));
                tick.Invoke(e, null);
                Check(e.GuardActive && (bool)failSafe.GetValue(e), "Lost active GPU did not engage protection");
                last.GpuTemp = 50;
                last.GpuRead = DateTime.UtcNow;
                update.Invoke(e, new object[] {last});
                tick.Invoke(e, null);
                Check(!(bool)failSafe.GetValue(e) && e.GuardActive, "GPU recovery should start a cooldown even without a CPU sensor");
                typeof(Engine).GetField("guardSafeSince", Hidden).SetValue(e, DateTime.Now.AddSeconds(-65));
                tick.Invoke(e, null);
                Check(!e.GuardActive, "Guard stuck after recovery");
                e.SetFan(FanMode.Manual, 0, 0, false);
                Check(e.S.Fan == FanMode.Manual, "Controls blocked after recovery");
                Check((int)typeof(Engine).GetField("curLevel1", Hidden).GetValue(e) > 0, "Missing CPU allowed manual stop");
            }
        }

        static void TestShutdown() {
            var e = new Engine(new DemoHardware(), new Settings { NoPersist = true, SyncWinPower = false });
            using (var ran = new System.Threading.ManualResetEvent(false)) {
                e.Post(delegate { ran.Set(); });
                Check(ran.WaitOne(3000), "Engine worker never started");
                e.Dispose();
                e.Post(delegate { throw new Exception("late command"); });
                var worker = (System.Threading.Thread)typeof(Engine).GetField("worker", Hidden).GetValue(e);
                Check(!worker.IsAlive, "Worker left running");
                Check(((Queue<Action>)typeof(Engine).GetField("work", Hidden).GetValue(e)).Count == 0, "Work accepted after shutdown");
            }
        }

        static void TestDiagnosis() {
            DateTime now = DateTime.UtcNow;
            using (var e = new Engine(new DemoHardware(), new Settings { NoPersist = true, SyncWinPower = false })) {
                e.Model = @"Victus 16-r1234xx C:\Users\PRIVATE";
                e.Board = "8D26";
                e.FanCount = 1;
                e.OnBattery = true;
                var s = new SensorSnapshot { CpuTemp = 97, CpuRead = now.AddSeconds(-16), CpuTempSource = "PRIVATE",
                    GpuTemp = 89, GpuRead = now.AddSeconds(1), OnBattery = true };
                e.RecordHealth(Engine.HealthEvent.GuardEntered);
                for (int i = 0; i < 30; i++) e.RecordHealth(Engine.HealthEvent.FanRequestFailed);
                string text = Diagnosis.Render(e, s, false, "PRIVATE", Diagnosis.Battery(0, 0), Diagnosis.Sample(e), now);
                Check(!text.Contains("PRIVATE") && text.Contains("VICTUS 16-r1234xx") && text.Contains("8D26"), "Report filtering");
                Check(!text.Contains("97 °C") && !text.Contains("89 °C") && text.Contains("stale"), "Invalid clocks hidden");
                Check(e.HealthEvents().Length == 24 && !text.Contains("GuardEntered"), "Bounded history");
                Check(text.Contains("read unavailable") && text.Contains("did not respond"), "No BIOS");
                e.BiosOk = true;
                s.CpuRead = s.GpuRead = now;
                s.CpuTempSource = "WMI ACPI";
                text = Diagnosis.Render(e, s, true, "F.21", Diagnosis.Battery(50000, 40000), "not requested", now);
                Check(text.Contains("F.21") && text.Contains("80%") && text.Contains("requires AC"), "Battery limits");
                Check(text.Contains("97 °C") && text.Contains("firmware proxy") && text.Contains("sampling suspended") && !text.Contains("89 °C"), "Source and sleeping GPU");
                s.CpuTempSource = "MPTF";
                Check(Diagnosis.Render(e, s, true, "F.21", "", "", now).Contains("MPTF (firmware proxy"), "MPTF incorrectly labelled");
                Check(Diagnosis.Feedback(1, new[] { 0, -1 }) == "firmware levels 0", "Single fan idle");
                Check(Diagnosis.Feedback(2, new[] { 27, 27 }) == "firmware levels 27 / 27", "Equal feedback");
                Check(Diagnosis.Feedback(2, new[] { 27, 255 }) == "invalid feedback", "Invalid fan sentinel");
                Check(Diagnosis.Feedback(2, null) == "incomplete feedback", "No readback");
            }
            Console.WriteLine("Diagnosis privacy, freshness, fan feedback and battery checks passed.");
        }

        static void TestCustomLighting() {
            const string mix = "2:3:100:0:0,2:FF0000,!00FF00,0000FF|0:3:50:0:2:FFFFFF";
            var layers = LightLayer.Read(mix, 4);
            Check(LightLayer.Write(layers, 4) == mix, "Layer order or disabled colors lost");
            var frame = new Rgb[4];
            for (int n = 0; n < 100; n++) {
                foreach (var l in layers) l.Draw(frame, n * .12);
                Check(frame[0].Hex == "FF0000" || frame[0].Hex == "0000FF", "Unexpected cycle color");
                Check(frame[1].Hex == "000000" && frame[3].Hex == "000000", "Layer leaked to an excluded zone");
                Check(frame[2].G == 128 && frame[2].R >= 128 && frame[2].B >= 128, "Bad layer mix");
            }
            layers[0].Draw(frame, 2.5);
            Check(frame[0].Hex == "0000FF", "Cycle did not skip disabled green");
            layers[0].Reverse = true;
            layers[0].Draw(frame, 0);
            Check(frame[0].Hex == "0000FF", "Reverse order");
            layers[0].Fade = true;
            layers[0].Draw(frame, 1.2);
            Check(frame[0].Hex == "800080", "Fade midpoint");
            layers[0].Muted = true;
            layers[0].Draw(frame, 0);
            Check(frame[0].Hex == "800080", "Muted layer changed colors");
            LightLayer.Read("3:3:100:0:0,2:FF0000,0000FF", 4)[0].Draw(frame, 0);
            Check(frame[0].Hex == "FF0000" && frame[2].Hex == "0000FF", "Wave ignored active zones");
            Check(LightLayer.Read("invalid",4).Count == 1, "Malformed layer recovery");
            using (var e = new Engine(new DemoHardware(), new Settings { NoPersist = true, SyncWinPower = false })) {
                e.Light = new DemoLighting(); e.LightColors = e.Light.GetColors();
                e.LightBar = new DemoLightBar(); e.BarColors = e.LightBar.GetColors();
                e.S.LightLayers = "0:3:100:0:1:123456"; e.S.LightLevel = 100;
                e.SetLight(1, 5, false);
                Check(e.Light.GetColors()[1].Hex == "123456" && e.Light.GetColors()[0].Hex == e.LightColors[0].Hex, "Custom apply");
                Check(typeof(Engine).GetField("fx", Hidden).GetValue(e) == null, "Solid mix started timer");
                e.SyncBarWithKeyboard();
                Check(e.S.BarEffect == 0, "Custom sync started screen capture");
            }
            Console.WriteLine("Custom palettes, zones, layers, transitions, timer and bar sync passed.");
        }

        static void TestKeyboardApply() {
            using (var e = new Engine(new DemoHardware(), new Settings { NoPersist = true, SyncWinPower = false })) {
                e.Light = new DemoLighting();
                e.LightColors = e.Light.GetColors();
                e.S.Light = 1;
                e.LightColors[0] = new Rgb(255, 0, 0);
                e.LightColors[1] = new Rgb(0, 255, 0);
                e.SendKeyboardLighting(false);
                string expected = Engine.JoinColors(e.LightColors);
                Check(Engine.JoinColors(e.Light.GetColors()) == expected, "Auto-apply lost zone edits");
                e.Light.SetColors(new Rgb[4]);
                e.Light.SetBacklight(false, 0);
                e.SendKeyboardLighting(true, 100, 4);
                Check(Engine.JoinColors(e.Light.GetColors()) == expected && e.Light.GetBacklight() == 0xE4 && e.S.LightSpeed == 4, "Apply did not restore lighting");
                e.S.Light = 0;
                e.SendKeyboardLighting(true);
                Check((e.Light.GetBacklight() & 128) == 0, "Apply ignored Off");
                e.S.Light = 2;
                e.Light.SetColors(new Rgb[4]);
                e.SendKeyboardLighting(true);
                Check(Engine.JoinColors(e.Light.GetColors()) == Engine.JoinColors(new Rgb[4]), "Apply overrode Windows");
            }
            Console.WriteLine("Keyboard Apply, zone updates, Off and Windows ownership passed.");
        }

        static void TestAnimations() {
            foreach (bool initialClient in new[] { false, true })
            foreach (bool initialWindow in new[] { false, true }) {
                bool client = initialClient, window = initialWindow;
                int writes = 0;
                var policy = new AnimationPolicy(
                    area => area ? client : window,
                    (area, value) => { writes++; if (area) client = value; else window = value; return true; });
                policy.Sync(false, 60);
                policy.Sync(true, 144);
                Check(writes == 0, "Inactive animation policy wrote settings");
                foreach (int hz in new[] { 59, 60 }) {
                    Check(policy.Sync(true, hz) && !client && !window, "60 Hz suppression");
                    int previous = writes;
                    policy.Sync(true, hz);
                    Check(previous == writes, "Duplicate display notification");
                    policy.Sync(true, 165);
                    Check(client == initialClient && window == initialWindow, "Animation preferences lost");
                }
                policy.Sync(true, 60);
                policy.Sync(false, 0);
                Check(client == initialClient && window == initialWindow, "Exit restoration");
            }
            var failed = new AnimationPolicy(area => null, (area, value) => { throw new Exception("Wrote unknown value"); });
            Check(!failed.Sync(true, 60), "Read failure ignored");
            var denied = new AnimationPolicy(area => true, (area, value) => false);
            Check(!denied.Sync(true, 60) && denied.Sync(false, 0), "Failed write treated as owned");
            Console.WriteLine("Animation opt-in, refresh transitions, restore and failure tests passed.");
        }

        static void TestVictusBatteryTransition() {
            using (var e = new Engine(new DemoHardware(), new Settings { NoPersist = true, SyncWinPower = false })) {
                e.Model = "Victus Gaming Laptop";
                e.BiosOk = e.Supported = true;
                e.FanCount = 2;
                e.CpuTempSource = "Core Temp";
                e.CpuTemp = e.GpuTemp = 35;
                e.SetFan(FanMode.Manual, 0, 33, false);
                Check(e.AutoLevel1 == 0 && e.AutoLevel2 == 33, "AC split manual fixture");
                // A sensor sample can arrive before the Windows power notification.
                typeof(Engine).GetMethod("OnSensorUpdate", Hidden).Invoke(e, new object[] {
                    new SensorSnapshot { OnBattery = true, CpuTempSource = "Core Temp", CpuTemp = 60, GpuTemp = double.NaN }
                });
                e.OnPowerSource(true);
                Check(e.AutoLevel1 > 0 && e.AutoLevel2 > 0, "Victus unplug left CPU fan stopped");
                Check(e.S.Fan == FanMode.Manual && e.S.Fan1 == 0 && e.S.Fan2 == 33, "DC modified AC profile");
                e.CpuTemp = e.GpuTemp = 35;
                e.OnPowerSource(false);
                for (int i = 0; i < 8; i++) typeof(Engine).GetMethod("StepDownTick", Hidden).Invoke(e, null);
                Check(e.AutoLevel1 == 0 && e.AutoLevel2 == 33, "AC split settings did not return");
            }
            foreach (bool cpuCool in new[] { true, false })
            using (var e = new Engine(new DemoHardware(), new Settings { NoPersist = true, SyncWinPower = false })) {
                e.Board = "8A26"; // Exercise the family lookup independently of model text.
                e.BiosOk = e.Supported = true;
                e.FanCount = 2;
                e.S.Fan = FanMode.Custom;
                e.S.Cur.CurveLinked = false;
                e.S.Cur.CurveLevels = new int[Engine.CurveTemps.Length];
                e.S.Cur.GpuCurveLevels = new int[Engine.CurveTemps.Length];
                e.P.Curve.UseChassis = false;
                e.CpuTempSource = "Core Temp";
                e.CpuTemp = cpuCool ? 34 : 65;
                e.GpuTemp = cpuCool ? 65 : 34;
                e.OnPowerSource(true);
                Check(e.AutoLevel1 > 0 && e.AutoLevel2 > 0, "One-sided DC curve idle");
                Check(!e.S.Cur.CurveLinked && e.S.Fan == FanMode.Custom, "Custom profile overwritten");
                e.CpuTemp = e.GpuTemp = 34;
                typeof(Engine).GetMethod("AutoTick", Hidden).Invoke(e, new object[] {true});
                for (int i = 0; i < 8; i++) typeof(Engine).GetMethod("StepDownTick", Hidden).Invoke(e, null);
                Check(e.AutoLevel1 == 0 && e.AutoLevel2 == 0, "Genuine dual idle lost");
                e.GuardActive = true;
                e.OnPowerSource(false);
                Check(e.GuardActive && (bool)typeof(DemoHardware).GetField("max", Hidden).GetValue(e.Hw), "Guard lost on AC");
                e.GuardActive = false;
                e.Emergency71Active = true;
                e.OnPowerSource(true);
                Check((bool)typeof(DemoHardware).GetField("max", Hidden).GetValue(e.Hw), "Emergency lost on DC");
            }
            using (var e = new Engine(new DemoHardware(), new Settings { NoPersist = true, SyncWinPower = false })) {
                e.Model = "Victus";
                e.FanCount = 1;
                e.S.Fan = FanMode.Manual;
                e.OnBattery = true;
                Check(e.EffectiveFan == FanMode.Manual, "Single fan misclassified");
                e.FanCount = 2;
                e.S.ModeIndex = 3;
                e.S.Fan = FanMode.Manual;
                Check(e.EffectiveFan == FanMode.Manual, "Unleashed manual setting overridden");
                e.Model = "OMEN";
                e.S.ModeIndex = 1;
                Check(e.EffectiveFan == FanMode.Manual, "Unexpected OMEN override");
            }
            Console.WriteLine("Victus unplug, AC restore, dual idle, split curves, guard and single fan checks passed.");
        }

        sealed class FanProbe : IHardware {
            public int[] Sample;
            public bool Fail, Firmware;
            public int Commands, Reads, TdpWrites;
            public bool FailMode, FailPower;
            public bool IsDemo { get { return true; } }
            public int[] GetFanLevels() { Reads++; if (Fail) throw new InvalidOperationException(); return Sample; }
            public int GetFanCount() { Commands++; return 2; }
            public int GetFanCountPassive() { return 2; }
            public int GetFanTableMax() { return 57; }
            public int GetTemperature() { return 36; }
            public int GetMaxTemperature() { return 36; }
            public bool GetMaxFan() { return false; }
            public GpuPowerState GetGpuPower() { return new GpuPowerState(); }
            public SystemInfo GetSystemInfo() { return new SystemInfo(); }
            public void SetMode(byte m, bool firmware) { if (FailMode) throw new System.Management.ManagementException("Generic failure"); Firmware = firmware; }
            public void SetMaxFan(bool on) { Commands++; }
            public void SetFanLevels(int a, int b) { Commands++; }
            public void SetConcurrentTdp(int w) { TdpWrites++; if (FailPower) throw new System.Management.ManagementException("Generic failure"); }
            public void SetGpuPower(bool c, bool p, int t) {}
            public int GetGpuMode() { return 0; }
            public void SetGpuMode(int m) {}
        }

        static void TestFanGap() {
            var hw = new FanProbe { Sample = new[] { 0, 0 } };
            using (var e = new Engine(hw, new Settings { NoPersist = true, SyncWinPower = false }))
            using (var sensors = new Sensors()) {
                e.BindSensors(sensors);
                e.Board = "8D26"; e.FanCount = 2; e.BiosOk = e.Supported = true;
                e.S.ModeIndex = 0; e.P.Curve.UseChassis = false;
                Action<double,double> sample = delegate(double cpu, double gpu) {
                    var s = new SensorSnapshot { CpuTempSource = "Core Temp", CpuTemp = cpu, GpuTemp = gpu,
                        CpuRead = double.IsNaN(cpu) ? DateTime.MinValue : DateTime.UtcNow,
                        GpuRead = double.IsNaN(gpu) ? DateTime.MinValue : DateTime.UtcNow };
                    typeof(Engine).GetMethod("OnSensorUpdate", Hidden).Invoke(e, new object[] { s });
                };
                Action tick = delegate { typeof(Engine).GetMethod("FanTick", Hidden).Invoke(e, null); };
                sample(48, 42);
                e.SetFan(FanMode.Auto, 0, 0, false);
                int commands = hw.Commands;
                sample(double.NaN, 42);
                System.Threading.Thread.Sleep(1000);
                tick();
                Check(!e.NeedsFanRestart() && hw.Commands == commands && double.IsNaN(e.CpuTemp), "Brief CPU gap wrote fans or hid missing sensor");
                sample(49, 42); tick();
                Check(e.AutoLevel1 == 0 && e.AutoLevel2 == 0, "Gap recovery restarted fans");
                sample(49, double.NaN);
                Check(!e.NeedsFanRestart(), "Brief GPU gap restarted fans");
                sample(60, double.NaN);
                Check(e.NeedsFanRestart(), "Gap masked CPU heat");
                sample(48, 42); sample(double.NaN, 60);
                Check(e.NeedsFanRestart(), "Gap masked GPU heat");
                sample(48, 42); sample(double.NaN, double.NaN);
                System.Threading.Thread.Sleep(2600);
                sample(double.NaN, double.NaN);
                Check(e.NeedsFanRestart(), "Repeated misses extended deadline");
                tick();
                Check(e.AutoLevel1 > 0 && e.AutoLevel2 > 0, "Sustained sensor loss stranded stopped fans");
            }
            Console.WriteLine("One-second gaps, recovery, immediate heat and sustained loss passed.");
        }

        static void TestQuietAndPower() {
            var hw = new FanProbe { Sample = new[] { 18, 18 }, FailMode = true };
            using (var e = new Engine(hw, new Settings { NoPersist = true, SyncWinPower = false, EcoOnBattery = false })) {
                e.Board = "8D26"; e.FanCount = 2; e.BiosOk = e.Supported = true;
                e.Info = new SystemInfo { Valid = true, DefaultConcurrentTdp = 45, AdapterWatts = 230 };
                e.P.HasPowerGain = false; e.P.Curve.UseChassis = false;
                e.S.Modes[0].Fan = FanMode.Manual;
                e.SetMode(0, false);
                Check(e.S.Fan == FanMode.Auto && hw.Commands == 0, "Legacy Quiet Manual bypassed Auto");
                Check(hw.TdpWrites == 0 && e.ModeIssue.Contains("0x1A"), "Mode failure masked or unsolicited gain");
                hw.FailMode = false;
                e.SetMode(0, false);
                Check(e.ModeIssue == "" && hw.Firmware, "Firmware mode did not recover");
                Action tick = delegate { typeof(Engine).GetMethod("FanTick", Hidden).Invoke(e, null); };
                e.CpuTempSource = "ACPI"; e.CpuTemp = 61;
                tick();
                Check(!hw.Firmware && e.AutoLevel1 > 0 && e.AutoLevel2 > 0, "Hot proxy failed to restore cooling");
                int before = hw.Commands;
                e.CpuTemp = 35;
                tick(); tick();
                Check(hw.Firmware && hw.Commands == before, "Quiet kept issuing fallback commands after cooling");
                e.CpuTempSource = "HWiNFO"; e.CpuTemp = e.GpuTemp = 59;
                e.SetFan(FanMode.Manual, 45, 45, false);
                Check(e.S.Fan == FanMode.Auto && e.AutoLevel1 == 0 && e.AutoLevel2 == 0, "Quiet manual override");
                e.OnPowerSource(true);
                e.SetMode(1, false);
                e.SetFan(FanMode.Manual, 40, 42, false);
                Check(e.S.Fan == FanMode.Manual && e.AutoLevel1 == 40 && e.AutoLevel2 == 42 && e.ModeIndex == 1, "Battery Manual required Unleashed");
                e.SetFan(FanMode.Custom, 0, 0, false);
                Check(e.S.Fan == FanMode.Custom, "Battery custom blocked");
                e.SetFan(FanMode.Max, 0, 0, false);
                Check(e.S.Fan == FanMode.Max && e.AutoLevel1 >= 57, "Battery Max blocked");
                e.OnPowerSource(false);
                hw.FailPower = true;
                e.SetTdpOffset(5, false);
                Check(e.PowerIssue.Contains("0x29") && e.S.TdpOffset == 0, "Power failure or rollback lost");
                hw.FailPower = false;
                e.SetTdpOffset(5, false);
                e.SetMode(0, false);
                Check(hw.TdpWrites == 3 && e.PowerIssue == "", "Gain retry or baseline restore failed");
            }
            Console.WriteLine("Quiet Auto, battery control and independent HP mode and gain failures passed.");
        }

        static void TestFanStartup() {
            Check(Bios.DecodeFanLevels(new byte[] {0,255})[0] == 0 &&
                Bios.DecodeFanLevels(new byte[] {0,255})[1] == -1 &&
                Bios.DecodeFanLevels(new byte[] {35})[1] == -1, "Invalid or zero RPM decoding");
            foreach (var mode in new[] {FanMode.Auto, FanMode.Manual}) {
                var hw = new FanProbe { Fail = true };
                using (var e = new Engine(hw, new Settings { NoPersist = true, SyncWinPower = false })) {
                    e.Board = "8D26"; e.FanCount = 2; e.S.ModeIndex = mode == FanMode.Manual ? 1 : 0;
                    e.BiosOk = e.Supported = true; e.P.Curve.UseChassis = false;
                    Action tick = delegate { typeof(Engine).GetMethod("FanTick", Hidden).Invoke(e, null); };
                    e.SetFan(mode, 0, 0, false);
                    Check(hw.Firmware && hw.Reads == 1 && hw.Commands == 0, "Blind startup fan command");
                    typeof(Engine).GetMethod("RestoreOemDefaultsCore", Hidden).Invoke(e, new object[] {false});
                    Check(hw.Firmware && hw.Commands == 0, "Exit wrote fallback while waiting");
                    hw.Fail = false; hw.Sample = new[] {35,35};
                    e.CpuTempSource = "ACPI"; e.CpuTemp = 42; e.GpuTemp = 36;
                    tick();
                    Check(hw.Commands == 0 && hw.Firmware, "Proxy took over BIOS cooling");
                    e.CpuTempSource = "HWiNFO";
                    foreach (var bad in new int[][] {null, new int[0], new[] {0}, new[] {0,255}, new[] {-1,35}}) {
                        hw.Sample = bad; tick();
                        Check(hw.Commands == 0 && e.AutoLevel1 == -1, "Incomplete feedback allowed takeover");
                    }
                    hw.Sample = new[] {0,0}; tick();
                    Check(!hw.Firmware && hw.Commands > 0 && e.AutoLevel1 == 0 && e.AutoLevel2 == 0,
                        "Genuine zero feedback did not release pending stop");
                    hw.Fail = true; e.GpuTemp = double.NaN; tick();
                    Check(e.AutoLevel1 > 0 && e.AutoLevel2 > 0, "Lost readings stranded a stopped fan");
                }
            }
            using (var e = new Engine(new DemoHardware(), new Settings { NoPersist = true, SyncWinPower = false, EcoOnBattery = false })) {
                e.Board = "8D26"; e.FanCount = 2; e.S.ModeIndex = 1;
                e.BiosOk = e.Supported = true;
                e.CpuTempSource = "Core Temp"; e.CpuTemp = e.GpuTemp = 38;
                e.SetFan(FanMode.Manual, 0, 0, false);
                Check(e.AutoLevel1 == 0 && e.AutoLevel2 == 0, "AC stop fixture");
                e.GpuTemp = 82;
                e.OnPowerSource(true);
                typeof(Engine).GetMethod("FanTick", Hidden).Invoke(e, null);
                Check(e.AutoLevel1 > 0 && e.AutoLevel2 > 0, "OMEN battery restriction blocked hot restart");
                e.CpuTemp = e.GpuTemp = 38;
                e.OnPowerSource(false);
                for (int i=0; i<8; i++) typeof(Engine).GetMethod("StepDownTick", Hidden).Invoke(e, null);
                Check(e.S.Fan == FanMode.Manual && e.AutoLevel1 == 0 && e.AutoLevel2 == 0, "AC stop lost");
            }
            Console.WriteLine("Fan startup, invalid feedback, shutdown, zero readback and recovery passed.");
        }

        static void TestOmenFanStop() {
            using (var e = new Engine(new DemoHardware(), new Settings { NoPersist = true, SyncWinPower = false })) {
                e.Board = "8D26";
                e.Model = "OMEN Gaming Laptop 16-ap0xxx";
                e.BiosOk = e.Supported = true;
                e.FanCount = 2;
                e.P.Curve.UseChassis = false;
                e.S.ModeIndex = 0;
                e.CpuTempSource = "Core Temp";
                e.CpuTemp = 59.9;
                e.GpuTemp = 52;
                Action tick = delegate { typeof(Engine).GetMethod("FanTick", Hidden).Invoke(e, null); };
                Action drain = delegate {
                    for (int i=0; i<8; i++) typeof(Engine).GetMethod("StepDownTick", Hidden).Invoke(e, null);
                };
                e.SetFan(FanMode.Auto, 0, 0, false);
                drain();
                Check(e.AutoLevel1 == 0 && e.AutoLevel2 == 0, "Quiet should request zero at 59.9 C");
                e.CpuTemp = 60;
                tick();
                Check(e.AutoLevel1 > 0 && e.AutoLevel2 > 0, "Quiet failed to restart at 60 C");
                e.CpuTemp = 54;
                tick();
                drain();
                Check(e.AutoLevel1 == 0 && e.AutoLevel2 == 0, "Quiet ramp-down blocked by 45 C rule");
                e.CpuTemp = 74;
                Check(e.NeedsFanRestart(), "Quiet did not request immediate restart");
                tick();
                e.CpuTemp = 55;
                tick();
                e.GpuTemp = 60;
                drain();
                Check(e.AutoLevel1 > 0 && e.AutoLevel2 > 0, "Heated during step-down but still stopped");
                e.GpuTemp = 52;
                tick();
                drain();
                Check(e.AutoLevel1 == 0 && e.AutoLevel2 == 0, "Quiet did not recover before GPU test");
                e.GpuTemp = 60;
                tick();
                Check(e.AutoLevel1 > 0 && e.AutoLevel2 > 0, "Quiet missed GPU threshold");
                e.S.ModeIndex = 3;
                e.CpuTemp = 79;
                e.GpuTemp = 53;
                e.SetFan(FanMode.Manual, 0, 0, false);
                drain();
                Check(e.AutoLevel1 == 0 && e.AutoLevel2 == 0, "OMEN explicit stop below 80 C");
                e.CpuTemp = 80;
                Check(e.NeedsFanRestart(), "Manual 80 C restart was not scheduled");
                tick();
                Check(e.AutoLevel1 > 0 && e.AutoLevel2 > 0, "Manual failed to restart at 80 C");
                e.CpuTemp = 61;
                tick();
                drain();
                Check(e.AutoLevel1 == 0 && e.AutoLevel2 == 0, "Manual should recover without waiting for keepalive");
                e.GpuTemp = 80;
                tick();
                Check(e.AutoLevel1 > 0 && e.AutoLevel2 > 0, "Manual missed GPU trigger");
                e.GpuTemp = 40;
                tick();
                drain();
                e.GpuTemp = double.NaN;
                Check(e.NeedsFanRestart(), "Missing sensor did not request immediate restart");
                tick();
                Check(e.AutoLevel1 > 0 && e.AutoLevel2 > 0, "Missing GPU allowed stop");
                e.GpuTemp = 40;
                e.CpuTempSource = "ACPI";
                e.SetFan(FanMode.Manual, 0, 0, false);
                drain();
                Check(e.AutoLevel1 > 0 && e.AutoLevel2 > 0, "Proxy allowed forced stop");
                Check(e.FanStopStatus().Contains("direct CPU"), "Proxy reason missing");
                e.CpuTempSource = "Core Temp";
                e.Model = "Victus"; e.Board = "8A26";
                e.SetFan(FanMode.Manual, 0, 0, false);
                drain();
                Check(e.AutoLevel1 > 0 && e.AutoLevel2 > 0, "OMEN rule leaked to Victus");
            }
            Console.WriteLine("OMEN Quiet and Manual stop, restart, sensor loss and recovery passed.");
        }

        internal static void Run() {
            TestFanGap();
            TestQuietAndPower();
            TestFanStartup();
            TestOmenFanStop();
            TestVictusBatteryTransition();
            TestAnimations();
            TestCustomLighting();
            TestKeyboardApply();
            TestDiagnosis();
            TestSensorInputs();
            TestGuardRecovery();
            TestShutdown();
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

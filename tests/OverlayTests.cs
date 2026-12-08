// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;

namespace Ohman {
    internal static class OverlayTests {
        static void Require(bool condition, string description) {
            if (!condition) throw new InvalidOperationException(description);
        }

        static void TestFrames() {
            Require(OverlayFrameCapture.ValidTarget("Game, Edition.exe"), "A valid executable base name is accepted.");
            Require(!OverlayFrameCapture.ValidTarget("C:\\Games\\Game.exe") && !OverlayFrameCapture.ValidTarget("Game.exe\" --no_csv"), "Paths and injected arguments are rejected.");
            var csv = new PresentCsv();
            string stream;
            double time, duration;
            Require(!csv.TryRead("Application,ProcessID,SwapChainAddress,Runtime,SyncInterval,PresentFlags,Dropped,TimeInSeconds,msInPresentAPI,msBetweenPresents", out stream, out time, out duration), "A v1 header does not produce a sample.");
            Require(csv.TryRead("Game, Edition.exe,8,0x123,DXGI,0,0,0,0.5,0.1,16", out stream, out time, out duration)
                && stream == "8:0x123" && time == 0.5 && duration == 16, "The pinned PresentMon v1 header and comma-containing names are supported.");
            Require(!csv.TryRead("Game.exe,8,0x123,DXGI,0,0,0,1.5,0.1,Infinity", out stream, out time, out duration), "Invalid intervals are discarded.");
            Require(csv.TryRead("Game.exe,8,0x123,DXGI,0,0,0,0,0.1,0", out stream, out time, out duration)
                && double.IsNaN(duration), "The first present counts, with no manufactured interval.");

            var stats = new PresentStatistics(true, true);
            for (int i = 0; i <= 60; i++) stats.Push("8:0x123", i / 60.0, 1000.0 / 60);
            Require(Math.Abs(stats.Fps - 60) < 0.001 && stats.Count == 61, "FPS uses present count divided by measured elapsed time.");
            Require(!stats.Push("8:0x999", 1.01, 1) && !stats.Push("8:0x123", 0.8, 1), "Other active swap chains and out-of-order events do not inflate FPS.");
            Require(stats.Push("9:0x100", 4.5, 16) && double.IsNaN(stats.Fps) && stats.Count == 1, "The capture switches after a gap and resets its statistics.");
            var history = new PresentStatistics(false, false, 60, true);
            for (int i = 0; i < 99; i++) history.Push("test", i * 0.01, 10);
            Require(double.IsNaN(history.Value("frame.low1")) && double.IsNaN(history.Value("frame.low01")), "Lows require enough frame samples.");
            history.Push("test", 1, 50);
            Require(Math.Abs(history.Value("frame.low1") - 20) < 0.001, "The 1% low uses the slowest 1% of durations.");
            Require(Math.Abs(history.Value("frame.p99") - 10) < 0.001, "The nearest-rank 99th percentile is separate from the low.");
            for (int i = 101; i <= 1000; i++) history.Push("test", i * 0.01, 10);
            Require(Math.Abs(history.Value("frame.low01") - 20) < 0.001, "The 0.1% low uses the slowest 0.1% of durations.");
            Require(Math.Abs(history.Value("frame.avg") - 1000.0 / 10.04) < 0.001, "Average FPS uses cumulative frame time.");
            Require(double.IsNaN(history.Fps) && double.IsNaN(history.Count), "Optional accumulators stay inactive.");
            var frameOnly = new OverlayLayout();
            frameOnly.Items.Add(new OverlayItem(OverlayMetric.Find("frame.fps")));
            using (var readings = new OverlayReadings(frameOnly)) {
                Require(frameOnly.Demand == OverlayDemand.Frames && !readings.UsesSensors, "FPS alone subscribes only to frame telemetry.");
                Require(!readings.Sample(new SensorSnapshot()), "Frame rows ignore hardware snapshots.");
            }
        }

        [DllImport("user32.dll")]
        static extern bool IsWindow(IntPtr window);
        [DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
        [DllImport("user32.dll")]
        static extern uint GetGuiResources(IntPtr process, uint flags);

        static void TestDirectPowerGain() {
            var hardware = new DemoHardware();
            var settings = new Settings { NoPersist = true };
            var engine = new Engine(hardware, settings) { Board = "8D26", BiosOk = true, Supported = true };
            engine.Info = new SystemInfo { Valid = true, DefaultConcurrentTdp = 45, AdapterWatts = 230 };
            engine.P.HasPowerGain = false;
            var tdp = typeof(DemoHardware).GetField("tdp", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Require(engine.PowerGainAllowed, "8D26 with a firmware-reported base has a direct slider on AC.");
            engine.SetTdpOffset(100, false);
            Require(settings.TdpOffset == 15 && (int)tdp.GetValue(hardware) == 60, "The requested gain respects the firmware baseline and +15 W cap.");
            engine.OnBattery = true;
            engine.SetTdpOffset(10, false);
            Require(settings.TdpOffset == 15, "Direct gain cannot be adjusted on battery.");
            engine.OnBattery = false;
            engine.SetTdpOffset(0, false);
            Require(settings.TdpOffset == 0 && (int)tdp.GetValue(hardware) == 45, "Moving to zero restores the firmware baseline.");
            engine.Board = "8BCD";
            Require(!engine.PowerGainAvailable, "Other blocked models retain their restriction.");
            engine.Board = "8D26";
            engine.Info.Valid = false;
            Require(!engine.PowerGainAvailable, "8D26 requires valid firmware data.");
        }

        static void TestModeSwitch() {
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var settings = new Settings { NoPersist = true, OverlayShow = true };
            var profiles = new OverlayLayouts();
            profiles.Active.Items.Add(new OverlayItem(OverlayMetric.Find("ram.used")));
            settings.OverlayProfiles = profiles.Serialize();
            var engine = new Engine(new DemoHardware(), settings);
            using (var sensors = new Sensors()) {
                var constructor = typeof(CoreHost).GetConstructor(flags, null, new[] { typeof(Engine), typeof(Sensors), typeof(bool) }, null);
                var core = (CoreHost)constructor.Invoke(new object[] { engine, sensors, false });
                var hwndField = typeof(CoreHost).GetField("hwnd", flags);
                var overlayField = typeof(CoreHost).GetField("overlay", flags);
                typeof(CoreHost).GetMethod("CreateHostWindow", flags).Invoke(core, null);
                try {
                    core.UpdateOverlay();
                    var compact = (IOverlayHud)overlayField.GetValue(core);
                    Require(compact is CompactOverlayWindow && compact.IsVisible, "The normal HUD is the default.");
                    settings.OverlayAllStats = true;
                    core.UpdateOverlay();
                    var stats = (IOverlayHud)overlayField.GetValue(core);
                    Require(stats is OverlayWindow && stats.IsVisible && !compact.IsVisible, "All Stats replaces the compact HUD.");
                    settings.OverlayAllStats = false;
                    core.UpdateOverlay();
                    Require(overlayField.GetValue(core) is CompactOverlayWindow && !stats.IsVisible, "Switching back closes All Stats.");
                    settings.OverlayShow = false;
                    core.UpdateOverlay();
                    Require(overlayField.GetValue(core) == null, "Disabling the overlay closes the active HUD.");
                } finally {
                    settings.OverlayShow = false;
                    core.UpdateOverlay();
                    Win32Hud.DestroyWindow((IntPtr)hwndField.GetValue(core));
                }
            }
        }

        static void TestNativeWindows() {
            var engine = new Engine(new DemoHardware(), new Settings { NoPersist = true, OverlayPin = true });
            var layout = new OverlayLayout();
            layout.Items.Add(new OverlayItem(OverlayMetric.Find("ram.used")));
            var sensors = new Sensors();
            var handleField = typeof(OverlayWindow).GetField("hwnd", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            using (var current = System.Diagnostics.Process.GetCurrentProcess()) {
                uint before = 0;
                for (int i = 0; i < 20; i++) {
                    var window = new OverlayWindow(engine, sensors, layout, delegate { });
                    window.Show();
                    IntPtr hwnd = (IntPtr)handleField.GetValue(window);
                    try {
                        Require(window.IsVisible, "The native overlay can be recreated repeatedly.");
                        uint pid;
                        GetWindowThreadProcessId(hwnd, out pid);
                        Require(pid == (uint)current.Id, "The test process owns the overlay window.");
                    } finally { window.Close(); }
                    Require(!IsWindow(hwnd), "Closing releases the native overlay window.");
                    uint after = GetGuiResources(current.Handle, 0);
                    if (i == 0) before = after;
                    else Require(after <= before, "Repeated close does not leak GDI handles.");
                }
            }
            sensors.Dispose();
            Console.WriteLine("20 native overlay create/close cycles passed with no GDI handle growth.");
        }

        static System.Windows.Controls.Button FindButton(System.Windows.DependencyObject element, string label) {
            var candidate = element as System.Windows.Controls.Button;
            if (candidate != null && (string)candidate.Content == label) return candidate;
            foreach (object child in System.Windows.LogicalTreeHelper.GetChildren(element)) {
                var node = child as System.Windows.DependencyObject;
                if (node == null) continue;
                var result = FindButton(node, label);
                if (result != null) return result;
            }
            return null;
        }

        static void ClickDesignerButton(System.Windows.Window designer, string label) {
            var button = FindButton(designer, label);
            Require(button != null, "Designer button exists: " + label);
            button.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        }

        static void TestDesigner() {
            var owner = new System.Windows.Window { ShowInTaskbar = false, ShowActivated = false };
            var settings = new Settings { NoPersist = true };
            int commits = 0;
            owner.Show();
            try {
                var designer = new OverlayDesigner(owner, settings, delegate { commits++; });
                designer.Show();
                try {
                    ClickDesignerButton(designer, "Add Metric");
                    var fields = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                    var input = (System.Windows.Controls.TextBox)typeof(OverlayDesigner).GetField("query", fields).GetValue(designer);
                    input.Text = "RAM used";
                    Require(commits == 0 && settings.OverlayProfiles.Length == 0, "Browsing and search make no changes.");
                    ClickDesignerButton(designer, "Add selected metric");
                    var added = OverlayLayouts.Parse(settings.OverlayProfiles);
                    Require(commits == 1 && added.Active.Demand == OverlayDemand.RamUsed, "The searchable Add Metric action adds the selected metric.");
                    var timer = (System.Windows.Threading.DispatcherTimer)typeof(OverlayDesigner).GetField("previewTimer", fields).GetValue(designer);
                    Require(!timer.IsEnabled, "The disabled overlay designer preview does not start a timer.");
                    ClickDesignerButton(designer, "Remove");
                    Require(commits == 2 && OverlayLayouts.Parse(settings.OverlayProfiles).Active.Demand == OverlayDemand.None, "Removing the final metric clears its demand.");
                    ClickDesignerButton(designer, "New blank profile");
                    var profiles = OverlayLayouts.Parse(settings.OverlayProfiles);
                    Require(commits == 3 && profiles.Index == 1 && profiles.Active.Demand == OverlayDemand.None, "A new overlay profile starts blank.");
                } finally { designer.Close(); }
            } finally { owner.Close(); }
            Console.WriteLine("WPF designer search, add, remove and blank profile smoke checks passed.");
        }

        [STAThread]
        public static int Main(string[] args) {
            if (args.Length == 1 && args[0] == "--native") { TestNativeWindows(); TestModeSwitch(); TestDesigner(); }
            BoardCompatibilityTests.Run();
            TestFrames();
            TestDirectPowerGain();
            Require(Sensors.GpuPollInterval(0, false, 2000, 0) == 4000, "Disabled GPU metric preserves the normal polling interval.");
            Require(Sensors.GpuPollInterval(0, false, 1000, 500) == 1000, "Active GPU temperature can refresh once a second.");
            Require(Sensors.GpuPollInterval(3, false, 1000, 500) == 30000, "An idle GPU keeps the long polling interval.");
            Require(Sensors.GpuPollInterval(3, true, 1000, 500) == 4000, "CPU load alone does not accelerate an idle GPU.");
            var temperatures = new OverlayLayout();
            temperatures.Items.Add(new OverlayItem(OverlayMetric.Find("gpu.temp")));
            Require(temperatures.TemperatureInterval("gpu.temp") == 500, "New temperature rows default to 500 ms.");
            temperatures.Items[0].Enabled = false;
            Require(temperatures.TemperatureInterval("gpu.temp") == 0, "Disabling temperature no longer requests faster hardware polling.");
            System.Threading.Thread.CurrentThread.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
            var profiles = OverlayLayouts.Parse("");
            Require(profiles.Active.Demand == OverlayDemand.None, "A fresh overlay has no subscriptions.");
            Require(OverlayLayouts.Parse("0|broken,0,0,0,0").Active.Demand == OverlayDemand.None, "Malformed settings fall back to blank.");

            int ramReads = 0, gpuReads = 0, fanReads = 0;
            var ram = new OverlayMetric("ram.used", "Memory", "RAM", " GB", OverlayDemand.RamUsed, s => { ramReads++; return s.RamUsedGb; });
            var gpu = new OverlayMetric("gpu.temp", "GPU", "GPU temperature", " °C", OverlayDemand.Shared, s => { gpuReads++; return s.GpuTemp; });
            var layout = profiles.Active;
            layout.Items.Add(new OverlayItem(ram) { Interval = 1000 });
            layout.Items.Add(new OverlayItem(gpu) { Enabled = false });
            layout.Items.Add(new OverlayItem(OverlayMetric.Find("fan.cpu")));
            Require(layout.Demand == (OverlayDemand.RamUsed | OverlayDemand.Fans), "Only enabled dependencies are requested.");
            var sensors = new SensorSnapshot { RamUsedGb = 5 };
            using (var readings = new OverlayReadings(layout)) {
                Require(!readings.HasGraph(0) && readings.ReadGraph("ram.used") == null, "Plain metrics allocate no history.");
                Require(readings.Count == 2 && readings.UsesSensors, "Only enabled rows are allocated.");
                Require(readings.Sample(sensors, null, 0, 0, 100), "RAM publishes its first value.");
                Require(readings.ReadValue("gpu.temp") == null, "A disabled metric has no published value.");
                Require(!readings.Sample(sensors, null, 0, 0, 1099) && ramReads == 1, "Sampling respects the per-metric interval.");
                Require(!readings.Sample(sensors, null, 0, 0, 1100) && ramReads == 2, "An unchanged value does not request a repaint.");
                sensors.RamUsedGb = double.NaN;
                Require(readings.Sample(sensors, null, 0, 0, 2100) && readings.ReadValue("ram.used") == "N/A", "An invalid reading clears the old value.");
                Require(readings.Sample(null, n => { fanReads++; return n.ToString(); }, 23, 0, 2500), "A fan-only event updates the selected fan.");
                Require(fanReads == 1 && gpuReads == 0 && ramReads == 3, "No reads from unselected or unrelated providers.");
                readings.Dispose();
                Require(!readings.Sample(sensors, null, 0, 0, 5000) && ramReads == 3 && readings.ReadValue("ram.used") == null, "Disposal ends processing and preview reads.");
            }

            layout.Items[0].Sparkline = true;
            using (var chart = new OverlayReadings(layout)) {
                for (int i = 0; i < 65; i++) { sensors.RamUsedGb = i; chart.Sample(sensors, null, 0, 0, i * 1000); }
                var points = chart.ReadGraph("ram.used");
                Require(points.Length == 60 && points[0] == 0 && points[59] == 1, "Requested graph history is bounded and ordered.");
            }
            layout.Name = "Gaming, Quiet | 例";
            layout.CaptureProcess = "Game Name.exe";
            layout.X = -320; layout.Y = 82; layout.FontSize = 15; layout.Opacity = 75;
            profiles.Profiles.Add(new OverlayLayout { Name = "Blank", X = 800, Y = 200 });
            profiles.Index = 1;
            var loaded = OverlayLayouts.Parse(profiles.Serialize());
            Require(loaded.Index == 1 && loaded.Active.Items.Count == 0, "Active profile and independent blank layout survive reload.");
            var gaming = loaded.Profiles[0];
            Require(gaming.Name == layout.Name && gaming.X == -320 && gaming.Y == 82 && gaming.FontSize == 15 && gaming.Opacity == 75, "Profile appearance and signed position survive reload.");
            Require(gaming.CaptureProcess == "Game Name.exe", "The capture target belongs to its overlay profile.");
            Require(gaming.Items[0].Metric.Id == "ram.used" && gaming.Items[0].Interval == 1000 && gaming.Items[0].Sparkline && !gaming.Items[1].Enabled, "Ordering, cadence and visibility survive reload.");
            gaming.Items[0].Enabled = false;
            gaming.Items.RemoveAt(2);
            Require(gaming.Demand == OverlayDemand.None && new OverlayReadings(gaming).Count == 0, "Removing the final dependency leaves no rows or provider demand.");
            Console.WriteLine("Overlay lifecycle, sampling, formatting and persistence tests passed.");
            return 0;
        }
    }
}

// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Ohman {
    internal sealed class OverlayMetric {
        internal readonly string Id, Category, Name, Unit;
        internal readonly OverlayDemand Demand;
        internal readonly Func<SensorSnapshot, double> Read;
        internal OverlayMetric(string id, string category, string name, string unit, OverlayDemand demand, Func<SensorSnapshot, double> read) {
            Id = id; Category = category; Name = name; Unit = unit; Demand = demand; Read = read;
        }
        internal string Format(double value) {
            return double.IsNaN(value) || double.IsInfinity(value)
                ? "N/A" : value.ToString("0.#", CultureInfo.CurrentCulture) + Unit;
        }

        internal static readonly OverlayMetric[] Library = {
            new OverlayMetric("frame.fps", "Frames", "Presented FPS", " FPS", OverlayDemand.Frames, null),
            new OverlayMetric("frame.time", "Frames", "Present interval", " ms", OverlayDemand.Frames, null),
            new OverlayMetric("frame.avg", "Frames", "Rolling average FPS", " FPS", OverlayDemand.Frames, null),
            new OverlayMetric("frame.low1", "Frames", "1% low FPS", " FPS", OverlayDemand.Frames, null),
            new OverlayMetric("frame.low01", "Frames", "0.1% low FPS", " FPS", OverlayDemand.Frames, null),
            new OverlayMetric("frame.p99", "Frames", "99th percentile present interval", " ms", OverlayDemand.Frames, null),
            new OverlayMetric("frame.count", "Frames", "Captured presents", "", OverlayDemand.Frames, null),
            new OverlayMetric("cpu.load", "CPU", "CPU utilization", "%", OverlayDemand.Shared, s => s.CpuLoad),
            new OverlayMetric("cpu.temp", "CPU", "CPU temperature", " °C", OverlayDemand.Shared, s => s.CpuTemp),
            new OverlayMetric("cpu.clock", "CPU", "CPU frequency", " MHz", OverlayDemand.CpuClock, s => s.CpuMhz),
            new OverlayMetric("cpu.power", "CPU", "CPU package power", " W", OverlayDemand.CpuPower, s => s.CpuWatts),
            new OverlayMetric("gpu.load", "GPU", "GPU utilization", "%", OverlayDemand.GpuLoad, s => s.GpuLoad),
            new OverlayMetric("gpu.temp", "GPU", "GPU temperature", " °C", OverlayDemand.Shared, s => s.GpuTemp),
            new OverlayMetric("gpu.clock", "GPU", "GPU core clock", " MHz", OverlayDemand.GpuClock, s => s.GpuMhz),
            new OverlayMetric("gpu.power", "GPU", "GPU power", " W", OverlayDemand.Shared, s => s.GpuWatts),
            new OverlayMetric("gpu.mem", "GPU", "Dedicated VRAM used", " MB", OverlayDemand.Vram, s => s.VramUsedMb),
            new OverlayMetric("gpu.capacity", "GPU", "Dedicated VRAM capacity", " MB", OverlayDemand.VramCapacity, s => s.VramTotalMb),
            new OverlayMetric("ram.used", "Memory", "RAM used", " GB", OverlayDemand.RamUsed, s => s.RamUsedGb),
            new OverlayMetric("ram.total", "Memory", "Usable RAM", " GB", OverlayDemand.RamTotal, s => s.RamTotalGb),
            new OverlayMetric("ram.load", "Memory", "RAM utilization", "%", OverlayDemand.RamLoad, s => s.RamPercent),
            new OverlayMetric("fan.cpu", "Cooling", "CPU fan", "", OverlayDemand.Fans, null),
            new OverlayMetric("fan.gpu", "Cooling", "GPU fan", "", OverlayDemand.Fans, null),
            new OverlayMetric("battery.level", "Power", "Battery charge", "%", OverlayDemand.Shared, s => s.BatteryPercent >= 0 ? s.BatteryPercent : double.NaN),
            new OverlayMetric("battery.source", "Power", "Power source", "", OverlayDemand.Shared, s => s.OnBattery ? 0 : 1)
        };
        internal static OverlayMetric Find(string id) {
            foreach (var metric in Library) if (metric.Id == id) return metric;
            return null;
        }
    }

    internal sealed class OverlayItem {
        internal readonly OverlayMetric Metric;
        internal bool Enabled = true;
        internal int Interval;
        internal bool Sparkline;
        internal OverlayItem(OverlayMetric metric) { Metric = metric; Interval = metric.Id == "cpu.temp" || metric.Id == "gpu.temp" ? 500 : 2000; }
    }

    internal sealed class OverlayLayout {
        internal string Name = "Default";
        internal int X = 24, Y = 24, Opacity = 90, FontSize = 10;
        internal bool FanControls;
        internal string CaptureProcess = "";
        internal int FrameWindowSeconds = 10;
        internal readonly List<OverlayItem> Items = new List<OverlayItem>();
        internal int TemperatureInterval(string metric) {
            foreach (var item in Items) if (item.Enabled && item.Metric.Id == metric) return item.Interval;
            return 0;
        }

        internal OverlayDemand Demand {
            get {
                OverlayDemand demand = FanControls ? OverlayDemand.Fans : OverlayDemand.None;
                foreach (var item in Items) if (item.Enabled) demand |= item.Metric.Demand;
                return demand;
            }
        }
    }

    internal sealed class OverlayLayouts {
        const int MaxProfiles = 32;
        internal readonly List<OverlayLayout> Profiles = new List<OverlayLayout>();
        internal int Index;
        internal OverlayLayout Active { get { return Profiles[Index]; } }
        internal bool CanAdd { get { return Profiles.Count < MaxProfiles; } }
        internal OverlayLayouts() { Profiles.Add(new OverlayLayout()); }

        internal static OverlayLayouts Parse(string input) {
            var result = new OverlayLayouts();
            if (string.IsNullOrEmpty(input) || input.Length > 65536) return result;
            var rows = input.Split('|');
            var parsed = new List<OverlayLayout>();
            for (int i = 1; i < rows.Length && parsed.Count < MaxProfiles; i++) {
                var fields = rows[i].Split(',');
                if (fields.Length < 5) continue;
                string name;
                try { name = Encoding.UTF8.GetString(Convert.FromBase64String(fields[0])); }
                catch (FormatException) { continue; }
                if (string.IsNullOrWhiteSpace(name) || name.Length > 48) continue;
                var layout = new OverlayLayout {
                    Name = name, X = Clamp(fields[1], 24, -32768, 32767), Y = Clamp(fields[2], 24, -32768, 32767),
                    Opacity = Clamp(fields[3], 90, 10, 100), FontSize = Clamp(fields[4], 10, 8, 24)
                };
                var seen = new HashSet<string>(StringComparer.Ordinal);
                for (int j = 5; j < fields.Length; j++) {
                    if (fields[j].StartsWith("frame-window=", StringComparison.Ordinal)) {
                        layout.FrameWindowSeconds = Clamp(fields[j].Substring(13), 10, 1, 60);
                        continue;
                    }
                    if (fields[j].StartsWith("capture=", StringComparison.Ordinal)) {
                        try {
                            string target = Encoding.UTF8.GetString(Convert.FromBase64String(fields[j].Substring(8)));
                            if (OverlayFrameCapture.ValidTarget(target)) layout.CaptureProcess = target;
                        } catch (FormatException) { }
                        continue;
                    }
                    if (fields[j] == "fan-controls") { layout.FanControls = true; continue; }
                    var item = fields[j].Split(':');
                    if (item.Length != 3 && item.Length != 4) continue;
                    var metric = OverlayMetric.Find(item[0]);
                    if (metric == null || !seen.Add(metric.Id)) continue;
                    layout.Items.Add(new OverlayItem(metric) { Enabled = item[1] == "1", Interval = Clamp(item[2], 2000, 500, 60000), Sparkline = item.Length == 4 && item[3] == "1" });
                }
                parsed.Add(layout);
            }
            if (parsed.Count == 0) return result;
            result.Profiles.Clear(); result.Profiles.AddRange(parsed);
            result.Index = Clamp(rows[0], 0, 0, parsed.Count - 1);
            return result;
        }

        internal string Serialize() {
            var data = new StringBuilder().Append(Index);
            foreach (var layout in Profiles) {
                data.Append('|').Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(layout.Name)))
                    .Append(',').Append(layout.X).Append(',').Append(layout.Y).Append(',').Append(layout.Opacity).Append(',').Append(layout.FontSize);
                if (layout.FrameWindowSeconds != 10) data.Append(",frame-window=").Append(layout.FrameWindowSeconds);
                if (layout.CaptureProcess.Length > 0)
                    data.Append(",capture=").Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(layout.CaptureProcess)));
                if (layout.FanControls) data.Append(",fan-controls");
                foreach (var item in layout.Items)
                    data.Append(',').Append(item.Metric.Id).Append(':').Append(item.Enabled ? 1 : 0).Append(':').Append(item.Interval).Append(':').Append(item.Sparkline ? 1 : 0);
            }
            return data.ToString();
        }

        static int Clamp(string value, int fallback, int min, int max) {
            int n;
            return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? Math.Max(min, Math.Min(max, n)) : fallback;
        }
    }
    internal sealed class OverlayGraph {
        readonly double[] samples = new double[60];
        long next;

        internal void Add(double value) { samples[next++ % samples.Length] = value; }

        internal double[] Normalized() {
            int count = (int)Math.Min(next, samples.Length);
            var values = new double[count];
            double min = double.PositiveInfinity, max = double.NegativeInfinity;
            for (int i = 0; i < count; i++) {
                double value = samples[(next - count + i) % samples.Length];
                values[i] = value;
                if (double.IsNaN(value)) continue;
                min = Math.Min(min, value); max = Math.Max(max, value);
            }
            for (int i = 0; i < count; i++) {
                if (!double.IsNaN(values[i])) values[i] = min == max ? 0.5 : (values[i] - min) / (max - min);
            }
            return values;
        }
    }

    internal sealed class OverlayReadings : IDisposable {
        sealed class Reading {
            internal OverlayMetric Metric;
            internal int Interval;
            internal long NextSample;
            internal OverlayGraph Graph;
            internal bool GraphChanged;
            internal string Value = "N/A", LastRendered = "N/A";
        }

        readonly object gate = new object();
        readonly List<Reading> rows = new List<Reading>();
        bool disposed;
        long lastFrame;
        internal readonly bool UsesSensors;

        internal OverlayReadings(OverlayLayout layout) {
            foreach (var item in layout.Items) {
                if (!item.Enabled) continue;
                bool graph = item.Sparkline && item.Metric.Id != "battery.source" && item.Metric.Demand != OverlayDemand.Fans;
                rows.Add(new Reading { Metric = item.Metric, Interval = item.Interval,
                    Graph = graph ? new OverlayGraph() : null });
                UsesSensors |= item.Metric.Read != null;
            }
        }

        internal int Count { get { return rows.Count; } }
        internal OverlayMetric MetricAt(int index) { return rows[index].Metric; }
        internal bool HasGraph(int index) { return rows[index].Graph != null; }
        internal double[] ReadGraph(string id) {
            lock (gate) {
                if (disposed) return null;
                foreach (var row in rows) if (row.Metric.Id == id && row.Graph != null) return row.Graph.Normalized();
                return null;
            }
        }
        internal string ValueAt(int index) { lock (gate) return rows[index].Value; }
        internal string ReadValue(string id) {
            lock (gate) {
                if (disposed) return null;
                foreach (var row in rows) if (row.Metric.Id == id) return row.Value;
                return null;
            }
        }

        internal bool Sample(SensorSnapshot snapshot) { return Sample(snapshot, null, 0, 0, ClockMilliseconds()); }
        internal bool SampleFans(int first, int second, Func<int, string> format) { return Sample(null, format, first, second, ClockMilliseconds()); }

        internal bool Sample(SensorSnapshot snapshot, Func<int, string> fanFormat, int first, int second, long now) {
            lock (gate) {
                if (disposed) return false;
                bool changed = false;
                foreach (var row in rows) {
                    bool sensor = row.Metric.Read != null;
                    if (row.Metric.Demand == OverlayDemand.Frames || sensor != (snapshot != null) || now < row.NextSample) continue;
                    row.NextSample = now + row.Interval;
                    string value;
                    if (!sensor) value = fanFormat(row.Metric.Id == "fan.cpu" ? first : second);
                    else if (row.Metric.Id == "battery.source") value = snapshot.OnBattery ? "Battery" : "AC";
                    else {
                        double data = row.Metric.Read(snapshot);
                        if (row.Metric.Id == "gpu.temp" && snapshot.GpuRead != DateTime.MinValue
                            && (DateTime.UtcNow - snapshot.GpuRead).TotalMilliseconds > Math.Max(3000, row.Interval * 2))
                            data = double.NaN;
                        value = row.Metric.Format(data);
                        if (row.Graph != null) { row.Graph.Add(data); changed = true; }
                    }
                    if (value != row.Value) { row.Value = value; changed = true; }
                }
                return changed;
            }
        }

        internal void SampleFrame(PresentStatistics stats) {
            long now = ClockMilliseconds();
            lock (gate) {
                if (disposed) return;
                lastFrame = now;
                foreach (var row in rows) {
                    if (row.Metric.Demand != OverlayDemand.Frames || now < row.NextSample) continue;
                    row.NextSample = now + row.Interval;
                    double data = stats.Value(row.Metric.Id);
                    row.Value = row.Metric.Format(data);
                    if (row.Graph != null) { row.Graph.Add(data); row.GraphChanged = true; }
                }
            }
        }

        internal bool ReadFrameChanges(bool ended) {
            long now = ClockMilliseconds();
            bool changed = false;
            lock (gate) {
                foreach (var row in rows) {
                    if (row.Metric.Demand != OverlayDemand.Frames) continue;
                    if (ended || now - lastFrame > 2500) row.Value = "N/A";
                    if (row.Value == row.LastRendered && !row.GraphChanged) continue;
                    row.GraphChanged = false;
                    row.LastRendered = row.Value;
                    changed = true;
                }
            }
            return changed;
        }

        static long ClockMilliseconds() {
            return (long)(System.Diagnostics.Stopwatch.GetTimestamp() * (1000.0 / System.Diagnostics.Stopwatch.Frequency));
        }

        public void Dispose() {
            lock (gate) {
                disposed = true;
                foreach (var row in rows) row.Graph = null;
            }
        }
    }
}

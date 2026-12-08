// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;

namespace Ohman {
    internal sealed class PresentCsv {
        int pid = -1, chain = -1, interval = -1, timestamp = -1, columnCount;
        static int Column(string[] fields, string name) {
            return Array.FindIndex(fields, field => field.Equals(name, StringComparison.OrdinalIgnoreCase));
        }
        internal bool TryRead(string line, out string stream, out double time, out double milliseconds) {
            stream = null; time = milliseconds = 0;
            // PresentMon v1 writes the executable name unescaped. Any additional
            // commas are in that first column, so index the numeric fields from the end.
            var fields = line.Split(',');
            if (fields.Length == 0) return false;
            if (fields[0] == "Application") {
                columnCount = fields.Length;
                pid = Column(fields, "ProcessID");
                chain = Column(fields, "SwapChainAddress");
                interval = Column(fields, "MsBetweenPresents");
                timestamp = Column(fields, "TimeInSeconds");
                return false;
            }
            int extra = fields.Length - columnCount;
            uint processId;
            ulong swapChain;
            if (extra < 0 || pid < 0 || chain < 0 || interval < 0 || timestamp < 0 ||
                !uint.TryParse(fields[pid + extra], out processId) || processId == 0 ||
                !fields[chain + extra].StartsWith("0x", StringComparison.OrdinalIgnoreCase) ||
                !ulong.TryParse(fields[chain + extra].Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out swapChain)
                || !double.TryParse(fields[interval + extra], NumberStyles.Float, CultureInfo.InvariantCulture, out milliseconds)
                || !double.TryParse(fields[timestamp + extra], NumberStyles.Float, CultureInfo.InvariantCulture, out time)
                || !(time >= 0 && time < double.MaxValue && milliseconds >= 0 && milliseconds < double.MaxValue)) return false;
            stream = fields[pid + extra] + ":" + fields[chain + extra];
            if (milliseconds == 0) milliseconds = double.NaN;
            return true;
        }
    }

    // Fixed-capacity rolling history used only by frame statistics that need it.
    internal sealed class PresentHistory {
        const int Capacity = 8192;
        readonly double[] intervals = new double[Capacity], times = new double[Capacity];
        readonly double[] sorted;
        readonly int windowSeconds;
        int head, count, revision, sortedRevision = -1;
        double sum;

        internal PresentHistory(int windowSeconds, bool needsOrder) {
            this.windowSeconds = windowSeconds;
            if (needsOrder) sorted = new double[Capacity];
        }

        internal void Clear() { head = count = 0; sum = 0; revision++; }

        internal void Push(double time, double duration) {
            while (count != 0 && (time - times[head] > windowSeconds || count == Capacity)) {
                sum -= intervals[head];
                head = (head + 1) % Capacity;
                count--;
            }
            if (!double.IsNaN(duration)) {
                int slot = (head + count) % Capacity;
                intervals[slot] = duration; times[slot] = time;
                count++; sum += duration;
            }
            revision++;
        }

        internal double Mean { get { return count == 0 ? double.NaN : sum / count; } }

        internal double Tail(double fraction, int minimum, bool percentile) {
            if (count < minimum || sorted == null) return double.NaN;
            if (sortedRevision != revision) {
                for (int i = 0; i < count; i++) sorted[i] = intervals[(head + i) % Capacity];
                Array.Sort(sorted, 0, count);
                sortedRevision = revision;
            }
            if (percentile) return sorted[(int)Math.Ceiling((1 - fraction) * count) - 1];
            int tailCount = (int)Math.Ceiling(fraction * count);
            double tailSum = 0;
            for (int i = count - tailCount; i < count; i++) tailSum += sorted[i];
            return 1000 * tailCount / tailSum;
        }
    }

    internal sealed class PresentStatistics {
        readonly bool fpsEnabled, countEnabled;
        readonly PresentHistory history;
        string stream;
        double lastTime, windowStart;
        int presents;
        long total;
        internal double Fps = double.NaN, Duration = double.NaN, Count = double.NaN;
        internal PresentStatistics(bool fpsEnabled, bool countEnabled, int historySeconds = 0, bool needsOrder = false) {
            this.fpsEnabled = fpsEnabled; this.countEnabled = countEnabled;
            if (historySeconds > 0) history = new PresentHistory(historySeconds, needsOrder);
        }

        internal double Value(string metric) {
            switch (metric) {
                case "frame.fps": return Fps;
                case "frame.time": return Duration;
                case "frame.count": return Count;
                case "frame.avg": return history == null ? double.NaN : 1000 / history.Mean;
                case "frame.low1": return history == null ? double.NaN : history.Tail(0.01, 100, false);
                case "frame.low01": return history == null ? double.NaN : history.Tail(0.001, 1000, false);
                case "frame.p99": return history == null ? double.NaN : history.Tail(0.01, 100, true);
                default: return double.NaN;
            }
        }
        internal bool Push(string key, double timestamp, double duration) {
            if (stream != null && timestamp <= lastTime) return false;
            if (stream != key || timestamp - lastTime > 2) {
                if (stream != null && stream != key && timestamp - lastTime <= 2) return false;
                stream = key; windowStart = timestamp; presents = 0; total = 0; Fps = double.NaN;
                if (history != null) history.Clear();
            } else if (fpsEnabled) presents++;
            lastTime = timestamp;
            Duration = duration;
            if (history != null) history.Push(timestamp, duration);
            if (countEnabled) Count = ++total;
            if (fpsEnabled && timestamp - windowStart >= 1) {
                Fps = presents / (timestamp - windowStart);
                windowStart = timestamp;
                presents = 0;
            }
            return true;
        }
    }

    internal sealed class OverlayFrameCapture : IDisposable {
        internal const string ExecutableName = "PresentMon-2.3.1-x64.exe";
        const string Sha256 = "364e5d98d4d134bd54dd25c22ed2ca2f4883f8bc3ed6502bee0c151e3436d30c";
        readonly object gate = new object();
        readonly string target, session;
        readonly OverlayReadings readings;
        readonly bool fpsEnabled, countEnabled, needsOrder;
        readonly int historySeconds;
        volatile bool finished;
        internal volatile string Status = "Starting frame capture…";
        internal bool IsFinished { get { return finished; } }
        Process process;
        IntPtr captureJob;
        bool disposed;

        internal static bool ValidTarget(string target) {
            if (string.IsNullOrWhiteSpace(target) || target.Length > 96 || !target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return false;
            return target.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && target.IndexOfAny(new[] { '\r', '\n', '\t' }) < 0;
        }

        internal static string ExecutablePath {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "OMI", ExecutableName); }
        }

        internal static bool CollectorAvailable {
            get {
                if (File.Exists(ExecutablePath)) return true;
                var assembly = typeof(OverlayFrameCapture).Assembly;
                return InstalledAssembly(assembly, ExecutablePath) && assembly.GetManifestResourceInfo("OMI.PresentMon") != null;
            }
        }

        static bool InstalledAssembly(System.Reflection.Assembly assembly, string path) {
            return string.Equals(Path.GetDirectoryName(assembly.Location), Path.GetDirectoryName(path), StringComparison.OrdinalIgnoreCase);
        }

        static bool VerifiedCollector(Stream stream) {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").Equals(Sha256, StringComparison.OrdinalIgnoreCase);
        }

        static void PrepareCollector(string path) {
            if (File.Exists(path)) return;
            var assembly = typeof(OverlayFrameCapture).Assembly;
            if (!InstalledAssembly(assembly, path)) return;
            using (var resource = assembly.GetManifestResourceStream("OMI.PresentMon"))
            using (var license = assembly.GetManifestResourceStream("OMI.PresentMonLicense")) {
                if (resource == null || license == null || !VerifiedCollector(resource)) return;
                resource.Position = 0;
                string staged = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try {
                    using (var output = new FileStream(Path.Combine(Path.GetDirectoryName(path), "PresentMon-LICENSE.txt"), FileMode.Create, FileAccess.Write))
                        license.CopyTo(output);
                    using (var output = new FileStream(staged, FileMode.CreateNew, FileAccess.Write))
                        resource.CopyTo(output);
                    File.Move(staged, path);
                } finally { if (File.Exists(staged)) File.Delete(staged); }
            }
        }

        internal OverlayFrameCapture(OverlayLayout layout, OverlayReadings readings) {
            target = layout.CaptureProcess; this.readings = readings;
            fpsEnabled = readings.ReadValue("frame.fps") != null;
            countEnabled = readings.ReadValue("frame.count") != null;
            needsOrder = readings.ReadValue("frame.low1") != null || readings.ReadValue("frame.low01") != null
                || readings.ReadValue("frame.p99") != null;
            if (needsOrder || readings.ReadValue("frame.avg") != null) historySeconds = layout.FrameWindowSeconds;
            session = "OMI-PresentMon-" + Guid.NewGuid().ToString("N");
            ThreadPool.QueueUserWorkItem(Capture);
        }

        void Capture(object ignored) {
            Process child = null;
            try {
                string path = ExecutablePath;
                string dir = Path.GetDirectoryName(path);
                PrepareCollector(path);
                // Keep the verified executable open without write/delete sharing until CreateProcess returns.
                using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                    if (!VerifiedCollector(file)) {
                        Status = "PresentMon failed checksum verification.";
                        Log.Write("overlay frame capture: unexpected PresentMon checksum");
                        return;
                    }
                    lock (gate) {
                        if (disposed) return;
                        child = Process.Start(new ProcessStartInfo(path,
                            "--process_name \"" + target + "\" --session_name " + session +
                            " --output_stdout --no_console_stats --v1_metrics --no_track_display --no_track_input --no_track_gpu") {
                            WorkingDirectory = dir, UseShellExecute = false, CreateNoWindow = true,
                            RedirectStandardOutput = true, RedirectStandardError = true
                        });
                        if (child == null) return;
                        process = child;
                        captureJob = CreateKillOnCloseJob(child);
                        if (captureJob == IntPtr.Zero) {
                            Status = "Windows could not attach the capture process to its cleanup job.";
                            Log.Write("overlay frame capture: could not assign the collector to a cleanup job");
                            return;
                        }
                    }
                }
                if (child == null) return;
                Status = "Waiting for presents from " + target + "…";
                child.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs args) {
                    if (string.IsNullOrWhiteSpace(args.Data)) return;
                    if (args.Data.IndexOf("access denied", StringComparison.OrdinalIgnoreCase) >= 0) Status = "Windows denied ETW capture. Start the installed OMI app with administrator privileges.";
                    else if (args.Data.StartsWith("error:", StringComparison.OrdinalIgnoreCase)) Status = args.Data.Trim();
                    Log.Write("overlay frame capture: " + args.Data);
                };
                child.BeginErrorReadLine();
                var csv = new PresentCsv();
                var stats = new PresentStatistics(fpsEnabled, countEnabled, historySeconds, needsOrder);
                string receiving = "Receiving presents from " + target;
                string line;
                while ((line = child.StandardOutput.ReadLine()) != null) {
                    string stream;
                    double time, duration;
                    if (csv.TryRead(line, out stream, out time, out duration) && stats.Push(stream, time, duration))
                    {
                        Status = receiving;
                        readings.SampleFrame(stats);
                    }
                }
            } catch (Exception error) {
                lock (gate) if (!disposed) {
                    Status = "Frame capture unavailable: " + error.Message;
                    Log.Write("overlay frame capture unavailable: " + error.Message);
                }
            } finally {
                lock (gate) {
                    process = null;
                    if (captureJob != IntPtr.Zero) { CloseHandle(captureJob); captureJob = IntPtr.Zero; }
                }
                if (child != null) {
                    try { if (!child.HasExited) child.Kill(); } catch { }
                    child.Dispose();
                    StopTrace(session);
                }
                finished = true;
            }
        }

        public void Dispose() {
            bool stopTrace = false;
            lock (gate) {
                if (disposed) return;
                disposed = true;
                if (process != null) {
                    if (captureJob != IntPtr.Zero) { CloseHandle(captureJob); captureJob = IntPtr.Zero; }
                    else { try { if (!process.HasExited) process.Kill(); } catch { } }
                    stopTrace = true;
                }
            }
            if (stopTrace) StopTrace(session);
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr CreateJobObject(IntPtr attributes, string name);
        [DllImport("kernel32.dll")]
        static extern bool SetInformationJobObject(IntPtr job, int infoClass, IntPtr info, uint size);
        [DllImport("kernel32.dll")]
        static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr handle);

        static IntPtr CreateKillOnCloseJob(Process child) {
            IntPtr job = CreateJobObject(IntPtr.Zero, null);
            if (job == IntPtr.Zero) return job;
            bool assigned = false;
            // JOBOBJECT_EXTENDED_LIMIT_INFORMATION x64, LimitFlags at offset 16.
            const int size = 144;
            IntPtr info = Marshal.AllocHGlobal(size);
            try {
                for (int i = 0; i < size; i += 4) Marshal.WriteInt32(info, i, 0);
                Marshal.WriteInt32(info, 16, 0x2000);
                assigned = SetInformationJobObject(job, 9, info, size) && AssignProcessToJobObject(job, child.Handle);
                return assigned ? job : IntPtr.Zero;
            } finally {
                Marshal.FreeHGlobal(info);
                if (!assigned) CloseHandle(job);
            }
        }

        // EVENT_TRACE_PROPERTIES x64, followed by space for the logger name and log filename.
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        static extern uint ControlTrace(ulong trace, string name, IntPtr properties, uint code);

        static void StopTrace(string name) {
            const int propertiesSize = 120, blockSize = propertiesSize + 1024;
            IntPtr properties = Marshal.AllocHGlobal(blockSize);
            try {
                for (int i = 0; i < blockSize; i += 4) Marshal.WriteInt32(properties, i, 0);
                Marshal.WriteInt32(properties, 0, blockSize);
                Marshal.WriteInt32(properties, 112, propertiesSize + 512);
                Marshal.WriteInt32(properties, 116, propertiesSize);
                ControlTrace(0, name, properties, 1);
            } finally { Marshal.FreeHGlobal(properties); }
        }
    }
}

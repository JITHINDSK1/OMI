// SPDX-License-Identifier: GPL-3.0-or-later
// Ohman — extra sensors via zero-allocation native Windows PDH + Win32 APIs (no .NET PerformanceCounter overhead)
// and NVIDIA GPU stats via nvidia-smi (with Windows GPU Adapter Memory fallback). All reads are best-effort.
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading;

namespace Ohman {

    public sealed class SensorSnapshot {
        public double CpuTemp = double.NaN, CpuLoad = double.NaN, CpuMhz = double.NaN, CpuWatts = double.NaN;
        public DateTime GpuRead = DateTime.MinValue;
        public double GpuTemp = double.NaN, GpuLoad = double.NaN, GpuWatts = double.NaN, GpuMhz = double.NaN;
        public double RamUsedGb = double.NaN, RamTotalGb = double.NaN, RamPercent = double.NaN;
        public double VramUsedMb = double.NaN, VramTotalMb = double.NaN;
        public bool OnBattery;
        public int BatteryPercent = -1;

        public void Reset() {
            CpuTemp = CpuLoad = CpuMhz = CpuWatts = double.NaN;
            GpuRead = DateTime.MinValue;
            GpuTemp = GpuLoad = GpuWatts = GpuMhz = double.NaN;
            RamUsedGb = RamTotalGb = RamPercent = double.NaN;
            VramUsedMb = VramTotalMb = double.NaN;
            OnBattery = false;
            BatteryPercent = -1;
        }
    }

    public sealed class Sensors : IDisposable {
        const uint PDH_FMT_DOUBLE = 0x00000200;
        const int PDH_MORE_DATA = unchecked((int)0x800007D2);
        const int PDH_ITEM_SIZE = 24; // 64-bit PDH_FMT_COUNTERVALUE_ITEM_W (IntPtr szName + PDH_FMT_COUNTERVALUE)

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhOpenQuery(string szDataSource, IntPtr dwUserData, out IntPtr phQuery);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhAddEnglishCounterW(IntPtr hQuery, string szFullCounterPath, IntPtr dwUserData, out IntPtr phCounter);
        [DllImport("pdh.dll")] static extern int PdhCollectQueryData(IntPtr hQuery);
        [DllImport("pdh.dll")] static extern int PdhGetFormattedCounterValue(IntPtr hCounter, uint dwFormat, out uint lpdwType, out PDH_FMT_COUNTERVALUE pValue);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhGetFormattedCounterArrayW(IntPtr hCounter, uint dwFormat, ref uint lpdwBufferSize, out uint lpdwItemCount, IntPtr ItemBuffer);
        [DllImport("pdh.dll")] static extern int PdhCloseQuery(IntPtr hQuery);
        [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out ulong idleTime, out ulong kernelTime, out ulong userTime);

        [StructLayout(LayoutKind.Explicit, Size = 16)]
        struct PDH_FMT_COUNTERVALUE {
            [FieldOffset(0)] public uint CStatus;
            [FieldOffset(8)] public double doubleValue;
        }

        IntPtr pdhQuery, hTemp, hTempHi, hUtil, hFreq, hPerf, hPkg, hGpuMem, hGpuUtil;
        IntPtr pdhBuf;
        uint pdhBufSz;
        double cachedBaseFreq = double.NaN;
        ulong prevIdle, prevKernel, prevUser;
        bool hasPrevTimes;

        double fallbackVramTotalMb = double.NaN;
        bool hasNvidiaGpu;
        ManagementObjectSearcher wmiTempSearcher, cimTempSearcher, probeTempSearcher;
        int wmiTempFail;
        int wmiTempCooldown;
        string nvsmi;
        ProcessStartInfo nvPsi;
        int nvFail;
        int gpuQuiet;
        volatile bool forceGpuRefresh;
        DateTime lastNv = DateTime.MinValue;
        public volatile bool SkipGpu;
        const int GpuIdleMs = 30000, GpuStaleMs = 45000;
        public bool HasNvidiaGpu { get { return hasNvidiaGpu && nvsmi != null; } }
        public bool IsGpuActive { get { return HasNvidiaGpu && gpuQuiet < 3; } }
        public bool IsGpuStale { get { return HasNvidiaGpu && (lastNv == DateTime.MinValue || (DateTime.Now - lastNv).TotalMilliseconds > GpuStaleMs); } }
        public void RequestGpuRefresh() {
            if (!HasNvidiaGpu || SkipGpu) return;
            forceGpuRefresh = true;
            wake.Set();
        }
        readonly object sync = new object();
        readonly SensorSnapshot[] snaps = { new SensorSnapshot(), new SensorSnapshot(), new SensorSnapshot(), new SensorSnapshot() };
        int snapIdx;
        SensorSnapshot last = new SensorSnapshot();
        readonly MEMORYSTATUSEX memStat = new MEMORYSTATUSEX();
        Thread worker;
        volatile bool stop;
        volatile int intervalMs = 2000;
        readonly ManualResetEvent wake = new ManualResetEvent(false);
        public event Action<SensorSnapshot> Updated;
        public SensorSnapshot Current {
            get {
                lock (sync) {
                    return new SensorSnapshot {
                        CpuTemp = last.CpuTemp, CpuLoad = last.CpuLoad, CpuMhz = last.CpuMhz, CpuWatts = last.CpuWatts,
                        GpuRead = last.GpuRead, GpuTemp = last.GpuTemp, GpuLoad = last.GpuLoad, GpuWatts = last.GpuWatts, GpuMhz = last.GpuMhz,
                        RamUsedGb = last.RamUsedGb, RamTotalGb = last.RamTotalGb, RamPercent = last.RamPercent,
                        VramUsedMb = last.VramUsedMb, VramTotalMb = last.VramTotalMb,
                        OnBattery = last.OnBattery, BatteryPercent = last.BatteryPercent
                    };
                }
            }
        }

        public Sensors() { }

        static IntPtr AddCounter(IntPtr q, string path) {
            IntPtr c;
            return PdhAddEnglishCounterW(q, path, IntPtr.Zero, out c) == 0 ? c : IntPtr.Zero;
        }

        void InitCounters() {
            try {
                if (PdhOpenQuery(null, IntPtr.Zero, out pdhQuery) == 0 && pdhQuery != IntPtr.Zero) {
                    hTemp = AddCounter(pdhQuery, @"\Thermal Zone Information(*)\Temperature");
                    hTempHi = AddCounter(pdhQuery, @"\Thermal Zone Information(*)\High Precision Temperature");
                    hUtil = AddCounter(pdhQuery, @"\Processor Information(_Total)\% Processor Utility");
                    hFreq = AddCounter(pdhQuery, @"\Processor Information(_Total)\Processor Frequency");
                    hPerf = AddCounter(pdhQuery, @"\Processor Information(_Total)\% Processor Performance");
                    hPkg = AddCounter(pdhQuery, @"\Energy Meter(*)\Power");
                    pdhBufSz = 4096;
                    pdhBuf = Marshal.AllocHGlobal((int)pdhBufSz);
                }
            } catch (Exception ex) { Log.Write("pdh init: " + ex.Message); }

            foreach (string p in new string[] { Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe"), @"C:\Program Files\NVIDIA Corporation\NVSMI\nvidia-smi.exe" })
                if (File.Exists(p)) { nvsmi = p; break; }
            if (nvsmi == null) {
                try {
                    string ds = Path.Combine(Environment.SystemDirectory, @"DriverStore\FileRepository");
                    if (Directory.Exists(ds)) {
                        foreach (string dir in Directory.GetDirectories(ds, "nv*")) {
                            string cand = Path.Combine(dir, "nvidia-smi.exe");
                            if (File.Exists(cand)) { nvsmi = cand; break; }
                        }
                    }
                } catch { }
            }
            try {
                using (var s = new ManagementObjectSearcher("SELECT Name, AdapterRAM FROM Win32_VideoController"))
                using (var col = s.Get()) {
                    foreach (ManagementObject mo in col) using (mo) {
                        string gname = mo["Name"] as string ?? "";
                        if (gname.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0) hasNvidiaGpu = true;
                        try {
                            object ar = mo["AdapterRAM"];
                            if (ar != null) {
                                double mb = Convert.ToDouble(ar, CultureInfo.InvariantCulture) / (1024.0 * 1024.0);
                                if (mb > 256 && (double.IsNaN(fallbackVramTotalMb) || mb > fallbackVramTotalMb)) fallbackVramTotalMb = Math.Round(mb, 0);
                            }
                        } catch { }
                    }
                }
            } catch { }
            if (nvsmi != null && hasNvidiaGpu) {
                nvPsi = new ProcessStartInfo(nvsmi, "--query-gpu=temperature.gpu,utilization.gpu,power.draw,clocks.gr,memory.used,memory.total --format=csv,noheader,nounits") {
                    CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
                };
            } else {
                nvsmi = null;
                if (pdhQuery != IntPtr.Zero) {
                    hGpuMem = AddCounter(pdhQuery, @"\GPU Adapter Memory(*)\Dedicated Usage");
                    hGpuUtil = AddCounter(pdhQuery, @"\GPU Engine(*)\Utilization Percentage");
                }
                Log.Write("nvidia-smi unavailable or no NVIDIA GPU; using generic Windows GPU telemetry");
            }
            if (pdhQuery != IntPtr.Zero) {
                try { PdhCollectQueryData(pdhQuery); } catch { }
            }
            hasPrevTimes = GetSystemTimes(out prevIdle, out prevKernel, out prevUser);
        }

        double ReadThermalPdh(IntPtr hCounter, bool tenthKelvin) {
            double hot = double.NaN;
            uint count;
            if (EnsureArrayBuffer(hCounter, out count)) {
                long basePtr = pdhBuf.ToInt64();
                for (int i = 0; i < count; i++) {
                    long off = basePtr + i * PDH_ITEM_SIZE;
                    uint st = (uint)Marshal.ReadInt32(new IntPtr(off + 8));
                    if (st != 0) continue;
                    double raw = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(new IntPtr(off + 16)));
                    double k = (tenthKelvin && raw > 1000.0) ? raw / 10.0 : raw;
                    if (k >= 283.0 && k <= 397.0 && (double.IsNaN(hot) || k > hot)) hot = k;
                }
            }
            return hot;
        }

        double ReadThermalWmiFallback() {
            double hotC = double.NaN;
            if (wmiTempSearcher == null) {
                try { wmiTempSearcher = new ManagementObjectSearcher("root\\wmi", "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature"); } catch { }
            }
            if (wmiTempSearcher != null) {
                try {
                    using (var col = wmiTempSearcher.Get()) {
                        foreach (ManagementObject mo in col) using (mo) {
                            object raw = mo["CurrentTemperature"];
                            if (raw != null) {
                                double c = (Convert.ToDouble(raw, CultureInfo.InvariantCulture) / 10.0) - 273.15;
                                if (c >= 10.0 && c <= 124.0 && (double.IsNaN(hotC) || c > hotC)) hotC = c;
                            }
                        }
                    }
                } catch { }
            }
            if (!double.IsNaN(hotC)) return hotC;

            if (cimTempSearcher == null) {
                try { cimTempSearcher = new ManagementObjectSearcher("root\\cimv2", "SELECT Temperature, HighPrecisionTemperature FROM Win32_PerfFormattedData_Counters_ThermalZoneInformation"); } catch { }
            }
            if (cimTempSearcher != null) {
                try {
                    using (var col = cimTempSearcher.Get()) {
                        foreach (ManagementObject mo in col) using (mo) {
                            double c = double.NaN;
                            object hp = mo["HighPrecisionTemperature"];
                            if (hp != null) {
                                double rv = Convert.ToDouble(hp, CultureInfo.InvariantCulture);
                                if (rv > 1000.0) c = (rv / 10.0) - 273.15;
                                else if (rv > 280.0) c = rv - 273.15;
                            }
                            if (double.IsNaN(c)) {
                                object tp = mo["Temperature"];
                                if (tp != null) c = Convert.ToDouble(tp, CultureInfo.InvariantCulture) - 273.15;
                            }
                            if (!double.IsNaN(c) && c >= 10.0 && c <= 124.0 && (double.IsNaN(hotC) || c > hotC)) hotC = c;
                        }
                    }
                } catch { }
            }
            if (!double.IsNaN(hotC)) return hotC;

            if (probeTempSearcher == null) {
                try { probeTempSearcher = new ManagementObjectSearcher("root\\cimv2", "SELECT CurrentReading FROM Win32_TemperatureProbe"); } catch { }
            }
            if (probeTempSearcher != null) {
                try {
                    using (var col = probeTempSearcher.Get()) {
                        foreach (ManagementObject mo in col) using (mo) {
                            object cr = mo["CurrentReading"];
                            if (cr != null) {
                                double rv = Convert.ToDouble(cr, CultureInfo.InvariantCulture);
                                double c = rv > 2000.0 ? (rv / 10.0) - 273.15 : rv > 200.0 ? rv - 273.15 : rv;
                                if (c >= 10.0 && c <= 124.0 && (double.IsNaN(hotC) || c > hotC)) hotC = c;
                            }
                        }
                    }
                } catch { }
            }
            return hotC;
        }

        bool EnsureArrayBuffer(IntPtr hCounter, out uint count) {
            count = 0;
            if (hCounter == IntPtr.Zero || pdhBuf == IntPtr.Zero) return false;
            uint sz = pdhBufSz;
            int rc = PdhGetFormattedCounterArrayW(hCounter, PDH_FMT_DOUBLE, ref sz, out count, pdhBuf);
            if (rc == PDH_MORE_DATA) {
                Marshal.FreeHGlobal(pdhBuf);
                pdhBufSz = sz + 512;
                pdhBuf = Marshal.AllocHGlobal((int)pdhBufSz);
                sz = pdhBufSz;
                rc = PdhGetFormattedCounterArrayW(hCounter, PDH_FMT_DOUBLE, ref sz, out count, pdhBuf);
            }
            return rc == 0 && count > 0;
        }

        static double ReadScalar(IntPtr hCounter) {
            if (hCounter == IntPtr.Zero) return double.NaN;
            uint t; PDH_FMT_COUNTERVALUE v;
            int rc = PdhGetFormattedCounterValue(hCounter, PDH_FMT_DOUBLE, out t, out v);
            return rc == 0 && v.CStatus == 0 ? v.doubleValue : double.NaN;
        }

        double ReadCpuUtilFallback() {
            ulong idle, kernel, user;
            if (!GetSystemTimes(out idle, out kernel, out user)) return double.NaN;
            if (!hasPrevTimes) {
                prevIdle = idle; prevKernel = kernel; prevUser = user; hasPrevTimes = true;
                return double.NaN;
            }
            ulong dIdle = idle - prevIdle;
            ulong dSys = (kernel - prevKernel) + (user - prevUser);
            prevIdle = idle; prevKernel = kernel; prevUser = user;
            if (dSys == 0) return 0;
            double busy = (double)(dSys - dIdle) * 100.0 / (double)dSys;
            return Math.Max(0, Math.Min(100, busy));
        }

        public void SetInterval(int ms) {
            int now = Math.Max(500, ms);
            if (now == intervalMs) return;
            intervalMs = now;
            if (now < 3000) wake.Set();
        }

        public void Start() {
            if (worker != null) return;
            worker = new Thread(Loop) { IsBackground = true, Name = "sensors" };
            worker.Start();
        }

        void Loop() {
            InitCounters();
            int warm = 3;
            while (!stop) {
                wake.Reset();
                var s = snaps[snapIdx++ & 3];
                s.Reset();

                if (pdhQuery != IntPtr.Zero) {
                    try { PdhCollectQueryData(pdhQuery); } catch { }
                }

                // 1. CPU / ACPI thermal zones (PDH High Precision -> PDH Temperature -> MSAcpi/CIM WMI fallback)
                uint count;
                double hot = ReadThermalPdh(hTempHi, true);
                double hotStd = ReadThermalPdh(hTemp, false);
                if (double.IsNaN(hot) || (!double.IsNaN(hotStd) && hotStd > hot)) hot = hotStd;
                if (!double.IsNaN(hot)) {
                    s.CpuTemp = Math.Round(hot - 273.15, 1);
                    wmiTempFail = 0; wmiTempCooldown = 0;
                } else {
                    if (wmiTempCooldown > 0) {
                        wmiTempCooldown--;
                    } else {
                        double wHotC = ReadThermalWmiFallback();
                        if (!double.IsNaN(wHotC)) {
                            s.CpuTemp = Math.Round(wHotC, 1);
                            wmiTempFail = 0; wmiTempCooldown = 0;
                        } else {
                            wmiTempFail++;
                            if (wmiTempFail >= 3) wmiTempCooldown = Math.Min(30, 5 * (wmiTempFail - 2));
                        }
                    }
                }

                // 2. CPU Load
                double util = ReadScalar(hUtil);
                if (!double.IsNaN(util)) s.CpuLoad = Math.Max(0, Math.Min(100, util));
                else s.CpuLoad = ReadCpuUtilFallback();

                // 3. CPU Frequency
                if (double.IsNaN(cachedBaseFreq)) cachedBaseFreq = ReadScalar(hFreq);
                if (!double.IsNaN(cachedBaseFreq) && cachedBaseFreq > 0) {
                    double pct = ReadScalar(hPerf);
                    if (!double.IsNaN(pct) && pct > 1 && pct < 500) s.CpuMhz = cachedBaseFreq * pct / 100.0;
                }

                // 4. CPU Package Power (PKG first, then APU/CPU fallback for Ryzen/modern mobile chips)
                if (EnsureArrayBuffer(hPkg, out count)) {
                    long basePtr = pdhBuf.ToInt64();
                    double pkgVal = double.NaN, altVal = double.NaN;
                    for (int i = 0; i < count; i++) {
                        long off = basePtr + i * PDH_ITEM_SIZE;
                        uint st = (uint)Marshal.ReadInt32(new IntPtr(off + 8));
                        if (st != 0) continue;
                        double mw = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(new IntPtr(off + 16)));
                        if (mw <= 0) continue;
                        string name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(new IntPtr(off)));
                        if (!string.IsNullOrEmpty(name)) {
                            if (name.IndexOf("PKG", StringComparison.OrdinalIgnoreCase) >= 0) { pkgVal = mw / 1000.0; break; }
                            if (double.IsNaN(altVal) && (name.IndexOf("CPU Power", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("Apu Power", StringComparison.OrdinalIgnoreCase) >= 0))
                                altVal = mw / 1000.0;
                        }
                    }
                    double chosen = !double.IsNaN(pkgVal) ? pkgVal : altVal;
                    if (!double.IsNaN(chosen)) s.CpuWatts = Watts(chosen);
                }

                // 5. Battery & RAM
                try {
                    bool bat; int pct;
                    NativePower.ReadBattery(out bat, out pct);
                    s.OnBattery = bat;
                    s.BatteryPercent = pct;
                } catch { }
                ReadRam(s);

                // 6. GPU / VRAM
                if (nvsmi != null && nvFail < 5 && !SkipGpu && DueForGpu(s)) { lastNv = DateTime.Now; ReadNvidia(s); NoteGpuActivity(s); if (!double.IsNaN(s.GpuTemp)) s.GpuRead = DateTime.Now; }
                else if (nvsmi == null && (hGpuMem != IntPtr.Zero || hGpuUtil != IntPtr.Zero) && !SkipGpu) {
                    if (hGpuMem != IntPtr.Zero && EnsureArrayBuffer(hGpuMem, out count)) {
                        long basePtr = pdhBuf.ToInt64();
                        double bestMem = 0;
                        for (int i = 0; i < count; i++) {
                            long off = basePtr + i * PDH_ITEM_SIZE;
                            uint st = (uint)Marshal.ReadInt32(new IntPtr(off + 8));
                            if (st != 0) continue;
                            double bytes = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(new IntPtr(off + 16)));
                            if (bytes > bestMem) bestMem = bytes;
                        }
                        if (bestMem > 0) s.VramUsedMb = Math.Round(bestMem / (1024.0 * 1024.0), 0);
                        if (!double.IsNaN(fallbackVramTotalMb)) s.VramTotalMb = fallbackVramTotalMb;
                    }
                    if (hGpuUtil != IntPtr.Zero && EnsureArrayBuffer(hGpuUtil, out count)) {
                        long basePtr = pdhBuf.ToInt64();
                        double utilSum = 0;
                        for (int i = 0; i < count; i++) {
                            long off = basePtr + i * PDH_ITEM_SIZE;
                            uint st = (uint)Marshal.ReadInt32(new IntPtr(off + 8));
                            if (st != 0) continue;
                            double val = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(new IntPtr(off + 16)));
                            if (val > 0 && val <= 100.0) utilSum += val;
                        }
                        s.GpuLoad = Math.Round(Math.Max(0.0, Math.Min(100.0, utilSum)), 0);
                    }
                }
                else lock (sync) { s.GpuTemp = last.GpuTemp; s.GpuLoad = last.GpuLoad; s.GpuWatts = last.GpuWatts; s.GpuMhz = last.GpuMhz; s.VramUsedMb = last.VramUsedMb; s.VramTotalMb = last.VramTotalMb; s.GpuRead = last.GpuRead; }

                if (s.GpuRead != DateTime.MinValue && (DateTime.Now - s.GpuRead).TotalMilliseconds > GpuStaleMs) { s.GpuTemp = double.NaN; s.GpuLoad = double.NaN; s.GpuWatts = double.NaN; s.GpuMhz = double.NaN; }
                lock (sync) last = s;
                var h = Updated; if (h != null) { try { h(s); } catch { } }
                wake.WaitOne(warm > 0 ? Math.Min(1000, intervalMs) : intervalMs);
                if (warm > 0) warm--;
            }
        }

        bool DueForGpu(SensorSnapshot s) {
            if (forceGpuRefresh) { forceGpuRefresh = false; return true; }
            bool cpuBusy = !double.IsNaN(s.CpuLoad) && s.CpuLoad > 25;
            double want = gpuQuiet >= 3 && !cpuBusy ? GpuIdleMs : Math.Max(4000, intervalMs * 2);
            return (DateTime.Now - lastNv).TotalMilliseconds >= want;
        }
        void NoteGpuActivity(SensorSnapshot s) {
            bool busy = (!double.IsNaN(s.GpuLoad) && s.GpuLoad > 1) || (!double.IsNaN(s.GpuWatts) && s.GpuWatts >= 12);
            if (busy) gpuQuiet = 0;
            else if (gpuQuiet < 100) gpuQuiet++;
        }

        double wattsAvg = double.NaN;
        static readonly double WattsCeiling = 200;
        double Watts(double w) {
            if (w <= 0 || w > WattsCeiling) return wattsAvg;
            if (double.IsNaN(wattsAvg)) { wattsAvg = w; return w; }
            if (w > wattsAvg * 2.5 && w > 60) return wattsAvg;
            wattsAvg += (w - wattsAvg) * 0.45;
            return wattsAvg;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        class MEMORYSTATUSEX {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
            public MEMORYSTATUSEX() { dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX)); }
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX lpBuffer);

        void ReadRam(SensorSnapshot s) {
            try {
                if (GlobalMemoryStatusEx(memStat)) {
                    s.RamPercent = memStat.dwMemoryLoad;
                    s.RamTotalGb = Math.Round((double)memStat.ullTotalPhys / (1024 * 1024 * 1024), 1);
                    double used = (double)(memStat.ullTotalPhys - memStat.ullAvailPhys) / (1024 * 1024 * 1024);
                    s.RamUsedGb = Math.Round(used, 1);
                }
            } catch { }
        }

        void ReadNvidia(SensorSnapshot s) {
            try {
                using (var p = Process.Start(nvPsi)) {
                    string line = p.StandardOutput.ReadLine();
                    if (!p.WaitForExit(2500)) { try { p.Kill(); } catch { } nvFail++; return; }
                    if (string.IsNullOrEmpty(line)) { nvFail++; return; }
                    string[] parts = line.Split(',');
                    if (parts.Length < 4) { nvFail++; return; }
                    double v;
                    if (double.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v > 0 && v < 130) s.GpuTemp = v;
                    if (double.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v >= 0 && v <= 100) s.GpuLoad = v;
                    if (double.TryParse(parts[2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v >= 0 && v < 250) s.GpuWatts = v;
                    if (double.TryParse(parts[3].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v >= 100) s.GpuMhz = v;
                    if (parts.Length >= 6) {
                        if (double.TryParse(parts[4].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v >= 0) s.VramUsedMb = v;
                        if (double.TryParse(parts[5].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v > 0) s.VramTotalMb = v;
                    }
                    nvFail = 0;
                }
            } catch (Exception ex) { nvFail++; if (nvFail == 5) Log.Write("nvidia-smi disabled: " + ex.Message); }
        }

        public void Dispose() {
            stop = true;
            wake.Set();
            try { if (pdhQuery != IntPtr.Zero) { PdhCloseQuery(pdhQuery); pdhQuery = IntPtr.Zero; } } catch { }
            try { if (pdhBuf != IntPtr.Zero) { Marshal.FreeHGlobal(pdhBuf); pdhBuf = IntPtr.Zero; } } catch { }
            try { if (wmiTempSearcher != null) { wmiTempSearcher.Dispose(); wmiTempSearcher = null; } } catch { }
            try { if (cimTempSearcher != null) { cimTempSearcher.Dispose(); cimTempSearcher = null; } } catch { }
            try { if (probeTempSearcher != null) { probeTempSearcher.Dispose(); probeTempSearcher = null; } } catch { }
        }
    }
}

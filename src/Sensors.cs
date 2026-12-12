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

    [Flags]
    internal enum OverlayDemand { None = 0, Shared = 1, RamUsed = 2, CpuClock = 4, CpuPower = 8, GpuClock = 16, Vram = 32, GpuLoad = 64, Fans = 128, VramCapacity = 256, RamTotal = 512, RamLoad = 1024, Frames = 2048,
        Ram = RamUsed | RamTotal | RamLoad,
        Optional = Ram | CpuClock | CpuPower | GpuClock | Vram | VramCapacity | GpuLoad
    }

    public sealed class SensorSnapshot {
        public double CpuTemp = double.NaN, CpuLoad = double.NaN, CpuMhz = double.NaN, CpuWatts = double.NaN;
        public string CpuTempSource = "";
        public DateTime GpuRead = DateTime.MinValue;
        public double GpuTemp = double.NaN, GpuLoad = double.NaN, GpuWatts = double.NaN, GpuMhz = double.NaN;
        public double RamUsedGb = double.NaN, RamTotalGb = double.NaN, RamPercent = double.NaN;
        public double VramUsedMb = double.NaN, VramTotalMb = double.NaN;
        public bool OnBattery;
        public int BatteryPercent = -1;

        public void Reset() {
            CpuTemp = CpuLoad = CpuMhz = CpuWatts = double.NaN;
            CpuTempSource = "";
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

        const uint FILE_MAP_READ = 0x0004;
        const uint SYNCHRONIZE = 0x00100000;
        const uint MUTEX_MODIFY_STATE = 0x0001;
        [StructLayout(LayoutKind.Sequential)]
        struct MEMORY_BASIC_INFORMATION {
            public IntPtr BaseAddress;
            public IntPtr AllocationBase;
            public uint AllocationProtect;
            public UIntPtr RegionSize;
            public uint State;
            public uint Protect;
            public uint Type;
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr OpenFileMappingW(uint dwDesiredAccess, bool bInheritHandle, string lpName);
        [DllImport("kernel32.dll")] static extern IntPtr MapViewOfFile(IntPtr hFileMappingObject, uint dwDesiredAccess, uint dwFileOffsetHigh, uint dwFileOffsetLow, UIntPtr dwNumberOfBytesToMap);
        [DllImport("kernel32.dll")] static extern bool UnmapViewOfFile(IntPtr lpBaseAddress);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr hObject);
        [DllImport("kernel32.dll")] static extern UIntPtr VirtualQuery(IntPtr lpAddress, out MEMORY_BASIC_INFORMATION lpBuffer, UIntPtr dwLength);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr OpenMutexW(uint dwDesiredAccess, bool bInheritHandle, string lpName);
        [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);
        [DllImport("kernel32.dll")] static extern bool ReleaseMutex(IntPtr hMutex);

        [StructLayout(LayoutKind.Explicit, Size = 16)]
        struct PDH_FMT_COUNTERVALUE {
            [FieldOffset(0)] public uint CStatus;
            [FieldOffset(8)] public double doubleValue;
        }

        [DllImport("pdh.dll")] static extern int PdhRemoveCounter(IntPtr counter);
        volatile OverlayDemand optionalDemand;
        internal void SetOptionalDemand(OverlayDemand demand) {
            var removed = optionalDemand & ~demand;
            optionalDemand = demand;
            if (removed != OverlayDemand.None) SignalWake();
        }
        OverlayDemand registeredDemand;
        IntPtr pdhQuery, hTemp, hTempHi, hMptf, hUtil, hFreq, hPerf, hPkg, hGpuMem, hGpuUtil;
        IntPtr pdhBuf;
        uint pdhBufSz;
        double cachedBaseFreq = double.NaN;
        ulong prevIdle, prevKernel, prevUser;
        bool hasPrevTimes;
        double prevPdhC = double.NaN;
        int pdhFlatTicks;
        double prevWmiC = double.NaN;
        int wmiSuspectTicks;
        int wmiNsProbeTick;
        bool hasLhmNs, hasOhmNs, hasHpBiosSensorNs;
        ManagementObjectSearcher lhmSearcher, ohmSearcher, hpNumSearcher, mptfWmiSearcher;
        byte[] smBuf;

        public Func<double> BiosTempFallback;

        double fallbackVramTotalMb = double.NaN;
        bool hasNvidiaGpu;
        ManagementObjectSearcher wmiTempSearcher, cimTempSearcher, probeTempSearcher;
        bool wmiTempDead, cimTempDead, mptfWmiDead, probeTempDead;
        int wmiTempFail;
        int wmiTempCooldown;
        string nvsmi;
        ProcessStartInfo nvPsi;
        int nvFail;
        DateTime nextNvRetryUtc = DateTime.MinValue;
        int gpuQuiet;
        volatile bool forceGpuRefresh;
        DateTime lastNv = DateTime.MinValue;
        public volatile bool SkipGpu;
        internal volatile int GpuOverlayInterval;
        const int GpuIdleMs = 30000, GpuStaleMs = 45000;
        public bool HasNvidiaGpu { get { return hasNvidiaGpu && (nvmlReady || nvsmi != null); } }
        public bool IsGpuActive { get { return HasNvidiaGpu && gpuQuiet < 3; } }
        public bool IsGpuStale { get { lock (sync) return HasNvidiaGpu && (last.GpuRead == DateTime.MinValue || (DateTime.UtcNow - last.GpuRead).TotalMilliseconds > GpuStaleMs); } }
        public void RequestGpuRefresh() {
            if (!HasNvidiaGpu || SkipGpu) return;
            forceGpuRefresh = true;
            SignalWake();
        }
        readonly object sync = new object();
        readonly SensorSnapshot[] snaps = { new SensorSnapshot(), new SensorSnapshot(), new SensorSnapshot(), new SensorSnapshot() };
        int snapIdx;
        SensorSnapshot last = new SensorSnapshot();
        MEMORYSTATUSEX memStat;
        Thread worker;
        volatile bool stop;
        volatile int intervalMs = 2000;
        readonly ManualResetEvent wake = new ManualResetEvent(false);
        public event Action<SensorSnapshot> Updated;
        public SensorSnapshot Current {
            get {
                lock (sync) {
                    return new SensorSnapshot {
                        CpuTemp = last.CpuTemp, CpuTempSource = last.CpuTempSource, CpuLoad = last.CpuLoad, CpuMhz = last.CpuMhz, CpuWatts = last.CpuWatts,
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
                    hMptf = AddCounter(pdhQuery, @"\MPTF Information(*)\Temperature");
                    hUtil = AddCounter(pdhQuery, @"\Processor Information(_Total)\% Processor Utility");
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
                using (var s = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController"))
                using (var col = s.Get()) {
                    foreach (ManagementObject mo in col) using (mo) {
                        string gname = mo["Name"] as string ?? "";
                        if (gname.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0) hasNvidiaGpu = true;
                    }
                }
            } catch { }
            if (nvsmi != null && hasNvidiaGpu) {
                nvPsi = new ProcessStartInfo(nvsmi) {
                    CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
                };
            } else {
                nvsmi = null;
                Log.Write("nvidia-smi unavailable or no NVIDIA GPU; using generic Windows GPU telemetry");
            }
            if (pdhQuery != IntPtr.Zero) {
                try { PdhCollectQueryData(pdhQuery); } catch { }
            }
            hasPrevTimes = GetSystemTimes(out prevIdle, out prevKernel, out prevUser);
            ProbeWmiMonitorNamespaces();
        }

        void ProbeWmiMonitorNamespaces() {
            hasLhmNs = hasOhmNs = false;
            try {
                using (var s = new ManagementObjectSearcher("root", "SELECT Name FROM __Namespace"))
                using (var col = s.Get()) {
                    foreach (ManagementObject mo in col) using (mo) {
                        string nm = mo["Name"] as string;
                        if (string.Equals(nm, "LibreHardwareMonitor", StringComparison.OrdinalIgnoreCase)) hasLhmNs = true;
                        else if (string.Equals(nm, "OpenHardwareMonitor", StringComparison.OrdinalIgnoreCase)) hasOhmNs = true;
                        else if (string.Equals(nm, "HP", StringComparison.OrdinalIgnoreCase)) hasHpBiosSensorNs = true;
                    }
                }
            } catch { }
            if (hasHpBiosSensorNs) {
                hasHpBiosSensorNs = false;
                try {
                    using (var s = new ManagementObjectSearcher("root\\HP", "SELECT Name FROM __Namespace"))
                    using (var col = s.Get()) {
                        foreach (ManagementObject mo in col) using (mo) {
                            if (string.Equals(mo["Name"] as string, "InstrumentedBIOS", StringComparison.OrdinalIgnoreCase)) {
                                hasHpBiosSensorNs = true;
                                break;
                            }
                        }
                    }
                } catch { }
            }
        }

        static int RankCpuTempLabel(string label) {
            if (string.IsNullOrEmpty(label)) return 0;
            string low = label.Trim().ToLowerInvariant();
            if (low.IndexOf("gpu", StringComparison.Ordinal) >= 0 || low.IndexOf("nvidia", StringComparison.Ordinal) >= 0
                || low.IndexOf("radeon", StringComparison.Ordinal) >= 0 || low.IndexOf("geforce", StringComparison.Ordinal) >= 0
                || low.IndexOf("pch", StringComparison.Ordinal) >= 0 || low.IndexOf("dimm", StringComparison.Ordinal) >= 0
                || low.IndexOf("memory", StringComparison.Ordinal) >= 0 || low.IndexOf("nvme", StringComparison.Ordinal) >= 0
                || low.IndexOf("ssd", StringComparison.Ordinal) >= 0 || low.IndexOf("drive", StringComparison.Ordinal) >= 0
                || low.IndexOf("hdd", StringComparison.Ordinal) >= 0 || low.IndexOf("disk", StringComparison.Ordinal) >= 0
                || low.IndexOf("ambient", StringComparison.Ordinal) >= 0 || low.IndexOf("motherboard", StringComparison.Ordinal) >= 0
                || low.IndexOf("chipset", StringComparison.Ordinal) >= 0 || low.IndexOf("vrm", StringComparison.Ordinal) >= 0
                || low.IndexOf("mos", StringComparison.Ordinal) >= 0 || low.IndexOf("liquid", StringComparison.Ordinal) >= 0
                || low.IndexOf("acpi", StringComparison.Ordinal) >= 0 || low.IndexOf("distance", StringComparison.Ordinal) >= 0
                || low.IndexOf("limit", StringComparison.Ordinal) >= 0 || low.IndexOf("tjmax", StringComparison.Ordinal) >= 0)
                return 0;
            if (low.IndexOf("cpu package", StringComparison.Ordinal) >= 0 || low.IndexOf("core max", StringComparison.Ordinal) >= 0
                || low.IndexOf("tctl/tdie", StringComparison.Ordinal) >= 0 || low.IndexOf("cpu die", StringComparison.Ordinal) >= 0
                || low.IndexOf("cpu composite", StringComparison.Ordinal) >= 0 || low.IndexOf("cpu (tctl", StringComparison.Ordinal) >= 0
                || low == "cpu")
                return 3;
            if (low.IndexOf("p-core", StringComparison.Ordinal) >= 0 || low.IndexOf("e-core", StringComparison.Ordinal) >= 0
                || low.IndexOf("core ", StringComparison.Ordinal) >= 0 || low.IndexOf("package", StringComparison.Ordinal) >= 0
                || low.IndexOf("cpu core", StringComparison.Ordinal) >= 0 || low.IndexOf("soc", StringComparison.Ordinal) >= 0)
                return 2;
            if (low.IndexOf("cpu", StringComparison.Ordinal) >= 0) return 1;
            return 0;
        }

        static string ReadFixedCString(byte[] buf, int off, int maxLen) {
            int len = 0;
            int limit = Math.Min(maxLen, buf.Length - off);
            while (len < limit && buf[off + len] != 0) len++;
            if (len <= 0) return "";
            return System.Text.Encoding.Default.GetString(buf, off, len).Trim();
        }

        byte[] EnsureSmBuf(int need) {
            if (smBuf == null || smBuf.Length < need) smBuf = new byte[need];
            return smBuf;
        }

        static readonly DateTime UnixEpoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        double TryReadHwInfoCpuTemp() {
            IntPtr hMap = OpenFileMappingW(FILE_MAP_READ, false, "Global\\HWiNFO_SENS_SM2");
            if (hMap == IntPtr.Zero) hMap = OpenFileMappingW(FILE_MAP_READ, false, "HWiNFO_SENS_SM2");
            if (hMap == IntPtr.Zero) return double.NaN;
            IntPtr view = IntPtr.Zero;
            IntPtr mut = IntPtr.Zero;
            bool locked = false;
            try {
                mut = OpenMutexW(SYNCHRONIZE | MUTEX_MODIFY_STATE, false, "Global\\HWiNFO_SM2_MUTEX");
                if (mut == IntPtr.Zero) mut = OpenMutexW(SYNCHRONIZE | MUTEX_MODIFY_STATE, false, "HWiNFO_SM2_MUTEX");
                if (mut != IntPtr.Zero) {
                    uint w = WaitForSingleObject(mut, 25);
                    if (w == 0 || w == 0x80) locked = true;
                }
                view = MapViewOfFile(hMap, FILE_MAP_READ, 0, 0, UIntPtr.Zero);
                if (view == IntPtr.Zero) return double.NaN;
                MEMORY_BASIC_INFORMATION mbi;
                if (VirtualQuery(view, out mbi, (UIntPtr)Marshal.SizeOf(typeof(MEMORY_BASIC_INFORMATION))) == UIntPtr.Zero) return double.NaN;
                long avail = unchecked((long)mbi.RegionSize.ToUInt64());
                if (avail < 44) return double.NaN;

                byte[] hdr = EnsureSmBuf(44);
                Marshal.Copy(view, hdr, 0, 44);
                uint sig = BitConverter.ToUInt32(hdr, 0);
                if (sig != 0x53695748u) return double.NaN; // "HWiS"
                long pollTime = BitConverter.ToInt64(hdr, 12);
                double nowUnix = (DateTime.UtcNow - UnixEpoch).TotalSeconds;
                double nowLocal = (DateTime.Now - UnixEpoch).TotalSeconds;
                if (pollTime <= 0 || (Math.Abs(nowUnix - pollTime) > 120.0 && Math.Abs(nowLocal - pollTime) > 120.0)) return double.NaN;

                uint rOff = BitConverter.ToUInt32(hdr, 32);
                uint rSize = BitConverter.ToUInt32(hdr, 36);
                uint rCount = BitConverter.ToUInt32(hdr, 40);
                if (rSize < 292 || rSize > 2048 || rCount == 0 || rCount > 4096) return double.NaN;
                long endNeed = (long)rOff + (long)rSize * (long)rCount;
                if (endNeed > avail || endNeed > 4 * 1024 * 1024) return double.NaN;

                int bytesLen = (int)((long)rSize * (long)rCount);
                byte[] buf = EnsureSmBuf(bytesLen);
                Marshal.Copy(new IntPtr(view.ToInt64() + rOff), buf, 0, bytesLen);

                int bestRank = 0;
                double bestC = double.NaN;
                for (uint i = 0; i < rCount; i++) {
                    int off = (int)(i * rSize);
                    if (BitConverter.ToUInt32(buf, off) != 1u) continue; // SENSOR_TYPE_TEMP
                    string unit = ReadFixedCString(buf, off + 268, 16);
                    bool isF = unit.IndexOf('F') >= 0 || unit.IndexOf('f') >= 0;
                    if (!isF && unit.IndexOf('C') < 0 && unit.IndexOf('c') < 0) continue;
                    double val = BitConverter.ToDouble(buf, off + 284);
                    if (isF) val = (val - 32.0) * 5.0 / 9.0;
                    if (double.IsNaN(val) || val < 10.0 || val > 125.0) continue;

                    string lblOrig = ReadFixedCString(buf, off + 12, 128);
                    string lblUser = ReadFixedCString(buf, off + 140, 128);
                    int r = Math.Max(RankCpuTempLabel(lblOrig), RankCpuTempLabel(lblUser));
                    if (r > bestRank || (r > 0 && r == bestRank && (double.IsNaN(bestC) || val > bestC))) {
                        bestRank = r;
                        bestC = val;
                    }
                }
                return bestC;
            } catch { return double.NaN; }
            finally {
                if (view != IntPtr.Zero) try { UnmapViewOfFile(view); } catch { }
                if (locked && mut != IntPtr.Zero) try { ReleaseMutex(mut); } catch { }
                if (mut != IntPtr.Zero) try { CloseHandle(mut); } catch { }
                try { CloseHandle(hMap); } catch { }
            }
        }

        double TryReadCoreTempCpuTemp() {
            IntPtr hMap = OpenFileMappingW(FILE_MAP_READ, false, "CoreTempMappingObjectEx");
            if (hMap == IntPtr.Zero) hMap = OpenFileMappingW(FILE_MAP_READ, false, "CoreTempMappingObject");
            if (hMap == IntPtr.Zero) return double.NaN;
            IntPtr view = IntPtr.Zero;
            try {
                view = MapViewOfFile(hMap, FILE_MAP_READ, 0, 0, UIntPtr.Zero);
                if (view == IntPtr.Zero) return double.NaN;
                MEMORY_BASIC_INFORMATION mbi;
                if (VirtualQuery(view, out mbi, (UIntPtr)Marshal.SizeOf(typeof(MEMORY_BASIC_INFORMATION))) == UIntPtr.Zero) return double.NaN;
                long avail = unchecked((long)mbi.RegionSize.ToUInt64());
                if (avail < 2688) return double.NaN;

                byte[] buf = EnsureSmBuf(2688);
                Marshal.Copy(view, buf, 0, 2688);
                uint coreCnt = BitConverter.ToUInt32(buf, 1536);
                uint cpuCnt = BitConverter.ToUInt32(buf, 1540);
                if (coreCnt == 0 || cpuCnt == 0 || coreCnt > 256 || cpuCnt > 16) return double.NaN;
                bool isF = buf[2684] != 0;
                bool isDelta = buf[2685] != 0;
                int count = (int)Math.Min(256u, coreCnt * cpuCnt);
                double hot = double.NaN;
                for (int i = 0; i < count; i++) {
                    double t = BitConverter.ToSingle(buf, 1544 + i * 4);
                    if (isDelta && t >= 0) {
                        uint tj = BitConverter.ToUInt32(buf, 1024 + Math.Min(127, i / Math.Max(1, (int)(count / Math.Max(1u, cpuCnt)))) * 4);
                        if (tj >= 60 && tj <= 130) t = tj - t;
                    }
                    if (isF) t = (t - 32.0) * 5.0 / 9.0;
                    if (t >= 10.0 && t <= 125.0 && (double.IsNaN(hot) || t > hot)) hot = t;
                }
                return hot;
            } catch { return double.NaN; }
            finally {
                if (view != IntPtr.Zero) try { UnmapViewOfFile(view); } catch { }
                try { CloseHandle(hMap); } catch { }
            }
        }

        double TryReadMonitorWmi(ref ManagementObjectSearcher searcher, ref bool available, string scope, string query) {
            if (!available) return double.NaN;
            if (searcher == null) {
                try { searcher = new ManagementObjectSearcher(scope, query); }
                catch { available = false; return double.NaN; }
            }
            try {
                int bestRank = 0;
                double bestC = double.NaN;
                using (var col = searcher.Get()) {
                    foreach (ManagementObject mo in col) using (mo) {
                        string nm = mo["Name"] as string ?? "";
                        int r = RankCpuTempLabel(nm);
                        if (r <= 0) continue;
                        object vo = mo["Value"];
                        if (vo == null) continue;
                        double v = Convert.ToDouble(vo, CultureInfo.InvariantCulture);
                        if (v >= 10.0 && v <= 125.0 && (r > bestRank || (r == bestRank && (double.IsNaN(bestC) || v > bestC)))) {
                            bestRank = r;
                            bestC = v;
                        }
                    }
                }
                return bestC;
            } catch { available = false; return double.NaN; }
        }

        double TryReadHpNumericSensor() {
            if (!hasHpBiosSensorNs) return double.NaN;
            if (hpNumSearcher == null) {
                try { hpNumSearcher = new ManagementObjectSearcher("root\\HP\\InstrumentedBIOS", "SELECT Name, Description, CurrentReading, UnitModifier FROM HP_BIOSNumericSensor"); }
                catch { hasHpBiosSensorNs = false; return double.NaN; }
            }
            try {
                int bestRank = 0;
                double bestC = double.NaN;
                using (var col = hpNumSearcher.Get()) {
                    foreach (ManagementObject mo in col) using (mo) {
                        string nm = (mo["Name"] as string ?? "") + " " + (mo["Description"] as string ?? "");
                        int r = RankCpuTempLabel(nm);
                        if (r <= 0) continue;
                        object cr = mo["CurrentReading"];
                        if (cr == null) continue;
                        double v = Convert.ToDouble(cr, CultureInfo.InvariantCulture);
                        object um = mo["UnitModifier"];
                        if (um != null) {
                            int mod = Convert.ToInt32(um, CultureInfo.InvariantCulture);
                            if (mod >= -3 && mod <= 3 && mod != 0) v *= Math.Pow(10.0, mod);
                        }
                        if (v > 2000.0) v = (v / 10.0) - 273.15;
                        else if (v > 200.0) v = v - 273.15;
                        if (v >= 10.0 && v <= 125.0 && (r > bestRank || (r == bestRank && (double.IsNaN(bestC) || v > bestC)))) {
                            bestRank = r;
                            bestC = v;
                        }
                    }
                }
                return bestC;
            } catch { hasHpBiosSensorNs = false; return double.NaN; }
        }

        double TryReadExternalMonitorTemp(out string source) {
            source = "";
            double v = TryReadHwInfoCpuTemp();
            if (!double.IsNaN(v)) { source = "HWiNFO"; return v; }
            v = TryReadCoreTempCpuTemp();
            if (!double.IsNaN(v)) { source = "Core Temp"; return v; }
            v = TryReadMonitorWmi(ref lhmSearcher, ref hasLhmNs, "root\\LibreHardwareMonitor", "SELECT Name, Value FROM Sensor WHERE SensorType='Temperature'");
            if (!double.IsNaN(v)) { source = "LHM"; return v; }
            v = TryReadMonitorWmi(ref ohmSearcher, ref hasOhmNs, "root\\OpenHardwareMonitor", "SELECT Name, Value FROM Sensor WHERE SensorType='Temperature'");
            if (!double.IsNaN(v)) { source = "OHM"; return v; }
            v = TryReadHpNumericSensor();
            if (!double.IsNaN(v)) { source = "HP BIOS"; return v; }
            return double.NaN;
        }

        double ReadThermalPdh(IntPtr hCounter, bool tenthKelvin) {
            double hot = double.NaN;
            uint count;
            if (EnsureArrayBuffer(hCounter, out count)) {
                long basePtr = pdhBuf.ToInt64();
                for (int i = 0; i < count; i++) {
                    long off = basePtr + i * PDH_ITEM_SIZE;
                    uint st = (uint)Marshal.ReadInt32(new IntPtr(off + 8));
                    if (st != 0 && st != 1) continue;
                    double raw = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(new IntPtr(off + 16)));
                    double k = raw > 1000.0 ? raw / 10.0 : raw;
                    if (k >= 283.0 && k <= 397.0 && (double.IsNaN(hot) || k > hot)) hot = k;
                }
            }
            return hot;
        }

        double ReadThermalWmiFallback() {
            double hotC = double.NaN;
            if (!wmiTempDead) {
                if (wmiTempSearcher == null) {
                    try { wmiTempSearcher = new ManagementObjectSearcher("root\\wmi", "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature"); } catch { wmiTempDead = true; }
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
                    } catch (ManagementException) { wmiTempDead = true; } catch { }
                }
                if (!double.IsNaN(hotC)) return hotC;
            }

            if (!cimTempDead) {
                if (cimTempSearcher == null) {
                    try { cimTempSearcher = new ManagementObjectSearcher("root\\cimv2", "SELECT Temperature, HighPrecisionTemperature FROM Win32_PerfFormattedData_Counters_ThermalZoneInformation"); } catch { cimTempDead = true; }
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
                    } catch (ManagementException) { cimTempDead = true; } catch { }
                }
                if (!double.IsNaN(hotC)) return hotC;
            }

            if (!mptfWmiDead) {
                if (mptfWmiSearcher == null) {
                    try { mptfWmiSearcher = new ManagementObjectSearcher("root\\cimv2", "SELECT Temperature FROM Win32_PerfFormattedData_MicrosoftWindowsMPTFCounters_MPTFInformation"); } catch { mptfWmiDead = true; }
                }
                if (mptfWmiSearcher != null) {
                    try {
                        using (var col = mptfWmiSearcher.Get()) {
                            foreach (ManagementObject mo in col) using (mo) {
                                object tp = mo["Temperature"];
                                if (tp != null) {
                                    double rv = Convert.ToDouble(tp, CultureInfo.InvariantCulture);
                                    double c = rv > 1000.0 ? (rv / 10.0) - 273.15 : rv - 273.15;
                                    if (c >= 10.0 && c <= 124.0 && (double.IsNaN(hotC) || c > hotC)) hotC = c;
                                }
                            }
                        }
                    } catch (ManagementException) { mptfWmiDead = true; } catch { }
                }
                if (!double.IsNaN(hotC)) return hotC;
            }

            if (!probeTempDead) {
                if (probeTempSearcher == null) {
                    try { probeTempSearcher = new ManagementObjectSearcher("root\\cimv2", "SELECT CurrentReading FROM Win32_TemperatureProbe"); } catch { probeTempDead = true; }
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
                    } catch (ManagementException) { probeTempDead = true; } catch { }
                }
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
            if (now < 3000) SignalWake();
        }

        void SignalWake() { lock (lifecycle) { if (!stop) wake.Set(); } }
        readonly object lifecycle = new object();
        public void Start() {
            lock (lifecycle) {
                if (stop || worker != null) return;
                worker = new Thread(delegate() {
                    try { Loop(); } finally { ReleaseCounters(); }
                }) { IsBackground = true, Name = "sensors" };
                worker.Start();
            }
        }

        void SetOptionalCounter(ref IntPtr counter, string path, bool enabled) {
            if (enabled) counter = AddCounter(pdhQuery, path);
            else if (counter != IntPtr.Zero) { PdhRemoveCounter(counter); counter = IntPtr.Zero; }
        }

        void UpdateOptionalCounters(OverlayDemand demand) {
            if (demand == registeredDemand || pdhQuery == IntPtr.Zero) return;
            var changed = demand ^ registeredDemand;
            if ((changed & OverlayDemand.CpuClock) != 0) {
                bool enabled = (demand & OverlayDemand.CpuClock) != 0;
                SetOptionalCounter(ref hFreq, @"\Processor Information(_Total)\Processor Frequency", enabled);
                SetOptionalCounter(ref hPerf, @"\Processor Information(_Total)\% Processor Performance", enabled);
                if (!enabled) cachedBaseFreq = double.NaN;
            }
            if ((changed & OverlayDemand.CpuPower) != 0) {
                SetOptionalCounter(ref hPkg, @"\Energy Meter(*)\Power", (demand & OverlayDemand.CpuPower) != 0);
                wattsAvg = double.NaN;
            }
            if (nvsmi == null && (changed & OverlayDemand.Vram) != 0)
                SetOptionalCounter(ref hGpuMem, @"\GPU Adapter Memory(*)\Dedicated Usage", (demand & OverlayDemand.Vram) != 0);
            if (nvsmi == null && (changed & OverlayDemand.VramCapacity) != 0)
                fallbackVramTotalMb = (demand & OverlayDemand.VramCapacity) != 0 ? ReadAdapterCapacity() : double.NaN;
            if (nvsmi == null && (changed & OverlayDemand.GpuLoad) != 0)
                SetOptionalCounter(ref hGpuUtil, @"\GPU Engine(*)\Utilization Percentage", (demand & OverlayDemand.GpuLoad) != 0);
            registeredDemand = demand;
        }

        static double ReadAdapterCapacity() {
            double totalMb = double.NaN;
            try {
                var options = new EnumerationOptions { Timeout = TimeSpan.FromMilliseconds(500), ReturnImmediately = true };
                using (var query = new ManagementObjectSearcher(new ManagementScope(), new ObjectQuery("SELECT AdapterRAM FROM Win32_VideoController"), options))
                using (var results = query.Get())
                    foreach (ManagementObject adapter in results) using (adapter) {
                        object value = adapter["AdapterRAM"];
                        if (value == null) continue;
                        uint bytes = Convert.ToUInt32(value, CultureInfo.InvariantCulture);
                        if (bytes < 256 * 1024 * 1024 || bytes == uint.MaxValue) continue;
                        double mb = Math.Round(bytes / (1024.0 * 1024.0));
                        if (double.IsNaN(totalMb) || mb > totalMb) totalMb = mb;
                    }
            } catch { }
            return totalMb;
        }

        void Loop() {
            InitCounters();
            int warm = 3;
            while (!stop) {
                wake.Reset();
                if (stop) break;
                var s = snaps[snapIdx++ & 3];
                s.Reset();
                var demand = optionalDemand;
                UpdateOptionalCounters(demand);

                if (pdhQuery != IntPtr.Zero) {
                    try { PdhCollectQueryData(pdhQuery); } catch { }
                }

                // 1. CPU Load (needed first to spot frozen ACPI temperature under load)
                double util = ReadScalar(hUtil);
                if (!double.IsNaN(util)) s.CpuLoad = Math.Max(0, Math.Min(100, util));
                else s.CpuLoad = ReadCpuUtilFallback();

                // 2. CPU Temperature (On-die monitors -> PDH ACPI/MPTF -> WMI/HP BIOS fallback when ACPI is missing or stuck ~28C)
                uint count;
                string extSrc;
                double extC = TryReadExternalMonitorTemp(out extSrc);
                if (!double.IsNaN(extC)) {
                    s.CpuTemp = Math.Round(extC, 1);
                    s.CpuTempSource = extSrc;
                    pdhFlatTicks = 0; wmiTempFail = 0; wmiTempCooldown = 0; wmiSuspectTicks = 0;
                } else {
                    double hotHi = ReadThermalPdh(hTempHi, true);
                    double hotStd = ReadThermalPdh(hTemp, false);
                    double hotMptf = ReadThermalPdh(hMptf, true);
                    double hot = hotHi;
                    string osSrc = "ACPI";
                    if (double.IsNaN(hot) || (!double.IsNaN(hotStd) && hotStd > hot)) { hot = hotStd; osSrc = "ACPI"; }
                    if (double.IsNaN(hot) || (!double.IsNaN(hotMptf) && hotMptf > hot)) { hot = hotMptf; osSrc = "MPTF"; }

                    double osC = double.IsNaN(hot) ? double.NaN : (hot - 273.15);
                    if (!double.IsNaN(osC)) {
                        if (!double.IsNaN(prevPdhC) && Math.Abs(osC - prevPdhC) < 0.4) {
                            if (pdhFlatTicks < 100) pdhFlatTicks++;
                        } else {
                            prevPdhC = osC;
                            pdhFlatTicks = 0;
                        }
                    }
                    bool osSuspect = double.IsNaN(osC) || osC <= 31.5 || (pdhFlatTicks >= 4 && !double.IsNaN(s.CpuLoad) && s.CpuLoad > 12.0);
                    double bestC = osC;
                    string src = double.IsNaN(osC) ? "" : osSrc;

                    if (osSuspect) {
                        wmiNsProbeTick++;
                        if (wmiNsProbeTick >= 30) { wmiNsProbeTick = 0; ProbeWmiMonitorNamespaces(); }

                        if (wmiTempCooldown > 0) {
                            wmiTempCooldown--;
                        } else {
                            double wHotC = ReadThermalWmiFallback();
                            if (!double.IsNaN(wHotC)) {
                                bool sameFrozenWmi = !double.IsNaN(osC) && osC <= 31.5 && Math.Abs(wHotC - osC) < 0.4;
                                if (sameFrozenWmi) {
                                    wmiSuspectTicks++;
                                    if (wmiSuspectTicks >= 3) wmiTempCooldown = 15;
                                } else {
                                    wmiTempFail = 0; wmiTempCooldown = 0; wmiSuspectTicks = 0;
                                    if (double.IsNaN(bestC) || wHotC > bestC + 0.8) { bestC = wHotC; src = "WMI ACPI"; }
                                }
                                prevWmiC = wHotC;
                            } else {
                                wmiTempFail++;
                                if (wmiTempFail >= 3) wmiTempCooldown = Math.Min(30, 5 * (wmiTempFail - 2));
                            }
                        }

                        if (BiosTempFallback != null) {
                            try {
                                double biosC = BiosTempFallback();
                                if (!double.IsNaN(biosC) && biosC >= 10.0 && biosC <= 124.0) {
                                    if (double.IsNaN(bestC) || biosC > bestC + 0.5) {
                                        bestC = biosC;
                                        src = "BIOS 0x23";
                                        if (wmiTempCooldown < 15) wmiTempCooldown = 15;
                                    }
                                }
                            } catch { }
                        }
                    } else {
                        wmiTempFail = 0; wmiTempCooldown = 0; wmiSuspectTicks = 0; wmiNsProbeTick = 0;
                    }

                    if (!double.IsNaN(bestC)) {
                        s.CpuTemp = Math.Round(bestC, 1);
                        if (src == "ACPI" && osC <= 31.5 && pdhFlatTicks >= 3) src = "ACPI (static)";
                        s.CpuTempSource = src;
                    }
                }

                // 3. CPU Frequency
                if (hFreq != IntPtr.Zero && double.IsNaN(cachedBaseFreq)) cachedBaseFreq = ReadScalar(hFreq);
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
                if ((demand & OverlayDemand.Ram) != 0) ReadRam(s, demand);
                else memStat = null;

                // 6. GPU / VRAM
                if (!SkipGpu && hasNvidiaGpu && !nvmlAttempted) {
                    nvmlAttempted = true;
                    TryInitNvml();
                }
                if ((nvmlReady || nvsmi != null) && DateTime.UtcNow >= nextNvRetryUtc && !SkipGpu && DueForGpu(s)) { lastNv = DateTime.UtcNow; ReadNvidia(s, demand); if (!double.IsNaN(s.GpuTemp)) { NoteGpuActivity(s); s.GpuRead = DateTime.UtcNow; } }
                else if (!nvmlReady && nvsmi == null && (hGpuMem != IntPtr.Zero || hGpuUtil != IntPtr.Zero || (demand & OverlayDemand.VramCapacity) != 0) && !SkipGpu) {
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
                    }
                    s.VramTotalMb = fallbackVramTotalMb;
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

                if ((demand & OverlayDemand.GpuClock) == 0) s.GpuMhz = double.NaN;
                if ((demand & OverlayDemand.Vram) == 0) s.VramUsedMb = double.NaN;
                if ((demand & OverlayDemand.VramCapacity) == 0) s.VramTotalMb = double.NaN;
                if (SkipGpu || (s.GpuRead != DateTime.MinValue && (DateTime.UtcNow - s.GpuRead).TotalMilliseconds > GpuStaleMs)) {
                    s.GpuTemp = double.NaN; s.GpuLoad = double.NaN; s.GpuWatts = double.NaN; s.GpuMhz = double.NaN;
                    s.VramUsedMb = double.NaN; s.VramTotalMb = double.NaN;
                }
                lock (sync) last = s;
                var h = Updated; if (h != null) { try { h(s); } catch { } }
                wake.WaitOne(warm > 0 ? Math.Min(1000, intervalMs) : intervalMs);
                if (warm > 0) warm--;
            }
        }

        bool DueForGpu(SensorSnapshot s) {
            if (forceGpuRefresh) { forceGpuRefresh = false; return true; }
            bool cpuBusy = !double.IsNaN(s.CpuLoad) && s.CpuLoad > 25;
            int want = GpuPollInterval(gpuQuiet, cpuBusy, intervalMs, GpuOverlayInterval);
            return (DateTime.UtcNow - lastNv).TotalMilliseconds >= want;
        }
        internal static int GpuPollInterval(int quietSamples, bool cpuBusy, int baseline, int overlayInterval) {
            if (quietSamples >= 3 && !cpuBusy) return GpuIdleMs;
            int normal = Math.Max(4000, baseline * 2);
            return quietSamples < 3 && overlayInterval > 0 ? Math.Min(normal, Math.Max(1000, overlayInterval)) : normal;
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

        void ReadRam(SensorSnapshot s, OverlayDemand demand) {
            if (memStat == null) memStat = new MEMORYSTATUSEX();
            if (!GlobalMemoryStatusEx(memStat)) return;
            const double bytesPerGb = 1024.0 * 1024.0 * 1024.0;
            if ((demand & OverlayDemand.RamLoad) != 0) s.RamPercent = memStat.dwMemoryLoad;
            if ((demand & OverlayDemand.RamTotal) != 0) s.RamTotalGb = Math.Round(memStat.ullTotalPhys / bytesPerGb, 1);
            if ((demand & OverlayDemand.RamUsed) != 0 && memStat.ullAvailPhys <= memStat.ullTotalPhys)
                s.RamUsedGb = Math.Round((memStat.ullTotalPhys - memStat.ullAvailPhys) / bytesPerGb, 1);
        }

        const string NvBaseFields = "temperature.gpu,utilization.gpu,power.draw";
        const string NvCsv = " --format=csv,noheader,nounits";

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern IntPtr LoadLibraryW(string lpLibFileName);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool FreeLibrary(IntPtr hModule);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Ansi)]
        static extern IntPtr GetProcAddress(IntPtr hModule, string procName);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int NvmlInitFn();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int NvmlShutdownFn();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int NvmlDeviceGetHandleByIndexFn(uint index, out IntPtr device);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int NvmlDeviceGetTempFn(IntPtr device, uint sensorType, out uint temp);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int NvmlDeviceGetUtilFn(IntPtr device, out NvmlUtilization util);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int NvmlDeviceGetPowerFn(IntPtr device, out uint powerMw);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int NvmlDeviceGetClockFn(IntPtr device, uint clockType, out uint clockMhz);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int NvmlDeviceGetMemFn(IntPtr device, out NvmlMemory mem);

        [StructLayout(LayoutKind.Sequential)] struct NvmlUtilization { public uint gpu; public uint memory; }
        [StructLayout(LayoutKind.Sequential)] struct NvmlMemory { public ulong total; public ulong free; public ulong used; }

        IntPtr nvmlMod, nvmlDev;
        bool nvmlReady, nvmlAttempted;
        NvmlShutdownFn nvmlShutdown;
        NvmlDeviceGetTempFn nvmlGetTemp;
        NvmlDeviceGetUtilFn nvmlGetUtil;
        NvmlDeviceGetPowerFn nvmlGetPower;
        NvmlDeviceGetClockFn nvmlGetClock;
        NvmlDeviceGetMemFn nvmlGetMem;

        static T GetNvmlProc<T>(IntPtr mod, string name) where T : class {
            IntPtr p = GetProcAddress(mod, name);
            return p == IntPtr.Zero ? null : (Marshal.GetDelegateForFunctionPointer(p, typeof(T)) as T);
        }

        void TryInitNvml() {
            IntPtr mod = IntPtr.Zero;
            bool initialized = false;
            try {
                string[] cands = {
                    Path.Combine(Environment.SystemDirectory, "nvml.dll"),
                    @"C:\Program Files\NVIDIA Corporation\NVSMI\nvml.dll"
                };
                foreach (string c in cands) {
                    if (File.Exists(c)) { mod = LoadLibraryW(c); if (mod != IntPtr.Zero) break; }
                }
                if (mod == IntPtr.Zero && !string.IsNullOrEmpty(nvsmi)) {
                    string near = Path.Combine(Path.GetDirectoryName(nvsmi), "nvml.dll");
                    if (File.Exists(near)) mod = LoadLibraryW(near);
                }
                if (mod == IntPtr.Zero) return;
                var init = GetNvmlProc<NvmlInitFn>(mod, "nvmlInit_v2") ?? GetNvmlProc<NvmlInitFn>(mod, "nvmlInit");
                var getDev = GetNvmlProc<NvmlDeviceGetHandleByIndexFn>(mod, "nvmlDeviceGetHandleByIndex_v2") ?? GetNvmlProc<NvmlDeviceGetHandleByIndexFn>(mod, "nvmlDeviceGetHandleByIndex");
                nvmlShutdown = GetNvmlProc<NvmlShutdownFn>(mod, "nvmlShutdown");
                nvmlGetTemp = GetNvmlProc<NvmlDeviceGetTempFn>(mod, "nvmlDeviceGetTemperature");
                nvmlGetUtil = GetNvmlProc<NvmlDeviceGetUtilFn>(mod, "nvmlDeviceGetUtilizationRates");
                nvmlGetPower = GetNvmlProc<NvmlDeviceGetPowerFn>(mod, "nvmlDeviceGetPowerUsage");
                nvmlGetClock = GetNvmlProc<NvmlDeviceGetClockFn>(mod, "nvmlDeviceGetClockInfo");
                nvmlGetMem = GetNvmlProc<NvmlDeviceGetMemFn>(mod, "nvmlDeviceGetMemoryInfo");
                if (init == null || getDev == null || nvmlGetTemp == null || nvmlShutdown == null || init() != 0) return;
                initialized = true;
                IntPtr dev;
                if (getDev(0, out dev) != 0 || dev == IntPtr.Zero) return;
                nvmlMod = mod;
                nvmlDev = dev;
                nvmlReady = true;
            } catch {
                nvmlReady = false;
            } finally {
                if (!nvmlReady && mod != IntPtr.Zero) {
                    if (initialized) try { nvmlShutdown(); } catch { }
                    FreeLibrary(mod);
                }
            }
        }

        bool TryReadNvml(SensorSnapshot s, OverlayDemand demand) {
            if (!nvmlReady || nvmlDev == IntPtr.Zero) return false;
            try {
                uint temp;
                if (nvmlGetTemp(nvmlDev, 0, out temp) != 0) return false;
                if (temp > 0 && temp < 130) s.GpuTemp = temp;
                if (nvmlGetUtil != null) {
                    NvmlUtilization u;
                    if (nvmlGetUtil(nvmlDev, out u) == 0 && u.gpu <= 100) s.GpuLoad = u.gpu;
                }
                if (nvmlGetPower != null) {
                    uint mw;
                    if (nvmlGetPower(nvmlDev, out mw) == 0) {
                        double w = mw / 1000.0;
                        if (w >= 0 && w < 250) s.GpuWatts = Math.Round(w, 1);
                    }
                }
                if ((demand & OverlayDemand.GpuClock) != 0 && nvmlGetClock != null) {
                    uint mhz;
                    if (nvmlGetClock(nvmlDev, 0, out mhz) == 0 && mhz >= 100) s.GpuMhz = mhz;
                }
                if ((demand & (OverlayDemand.Vram | OverlayDemand.VramCapacity)) != 0 && nvmlGetMem != null) {
                    NvmlMemory m;
                    if (nvmlGetMem(nvmlDev, out m) == 0) {
                        if ((demand & OverlayDemand.Vram) != 0) s.VramUsedMb = Math.Round(m.used / (1024.0 * 1024.0), 0);
                        if ((demand & OverlayDemand.VramCapacity) != 0 && m.total > 0) s.VramTotalMb = Math.Round(m.total / (1024.0 * 1024.0), 0);
                    }
                }
                return true;
            } catch {
                return false;
            }
        }

        void NoteNvFail(string reason) {
            nvFail++;
            int backoffSec = Math.Min(300, 5 * (1 << Math.Min(nvFail - 1, 6)));
            nextNvRetryUtc = DateTime.UtcNow.AddSeconds(backoffSec);
            if (nvFail == 5 && reason != null) Log.Write("nvidia telemetry backoff (" + backoffSec + "s): " + reason);
        }

        void ReadNvidia(SensorSnapshot s, OverlayDemand demand) {
            if (nvmlReady && TryReadNvml(s, demand)) {
                nvFail = 0;
                nextNvRetryUtc = DateTime.MinValue;
                return;
            }
            if (nvPsi == null) { NoteNvFail("nvml failed and nvidia-smi unavailable"); return; }
            bool clock = (demand & OverlayDemand.GpuClock) != 0;
            bool memory = (demand & OverlayDemand.Vram) != 0;
            bool capacity = (demand & OverlayDemand.VramCapacity) != 0;
            nvPsi.Arguments = "--query-gpu=" + NvBaseFields + (clock ? ",clocks.gr" : "")
                + (memory ? ",memory.used" : "") + (capacity ? ",memory.total" : "") + NvCsv;
            try {
                using (var p = Process.Start(nvPsi)) {
                    var output = p.StandardOutput.ReadToEndAsync();
                    p.BeginErrorReadLine();
                    if (!p.WaitForExit(2500)) { try { p.Kill(); } catch { } NoteNvFail("timeout"); return; }
                    if (!output.Wait(100) || string.IsNullOrEmpty(output.Result)) { NoteNvFail("empty output"); return; }
                    string response = output.Result;
                    int newline = response.IndexOfAny(new[] { '\r', '\n' });
                    string line = newline < 0 ? response : response.Substring(0, newline);
                    string[] parts = line.Split(',');
                    if (parts.Length < 3) { NoteNvFail("malformed csv"); return; }
                    double v;
                    if (double.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v > 0 && v < 130) s.GpuTemp = v;
                    if (double.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v >= 0 && v <= 100) s.GpuLoad = v;
                    if (double.TryParse(parts[2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v >= 0 && v < 250) s.GpuWatts = v;
                    if (clock && parts.Length > 3 && double.TryParse(parts[3].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v >= 100) s.GpuMhz = v;
                    int memIndex = clock ? 4 : 3;
                    if (memory && parts.Length > memIndex && double.TryParse(parts[memIndex].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v >= 0) s.VramUsedMb = v;
                    int capIndex = memIndex + (memory ? 1 : 0);
                    if (capacity && parts.Length > capIndex && double.TryParse(parts[capIndex].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v > 0) s.VramTotalMb = v;
                    nvFail = 0;
                    nextNvRetryUtc = DateTime.MinValue;
                }
            } catch (Exception ex) { NoteNvFail(ex.Message); }
        }

        public void Dispose() {
            lock (lifecycle) {
                if (stop) return;
                stop = true;
                wake.Set();
                if (worker == null) { wake.Dispose(); return; }
            }
            if (Thread.CurrentThread != worker) worker.Join(2000);
        }

        // The sampler owns the native handles even if a driver outlasts the join.
        void ReleaseCounters() {
            lock (lifecycle) { stop = true; wake.Dispose(); }
            if (nvmlMod != IntPtr.Zero) {
                if (nvmlShutdown != null) try { nvmlShutdown(); } catch { }
                try { FreeLibrary(nvmlMod); } catch { }
                nvmlMod = IntPtr.Zero; nvmlDev = IntPtr.Zero; nvmlReady = false;
            }
            try { if (pdhQuery != IntPtr.Zero) { PdhCloseQuery(pdhQuery); pdhQuery = IntPtr.Zero; } } catch { }
            try { if (pdhBuf != IntPtr.Zero) { Marshal.FreeHGlobal(pdhBuf); pdhBuf = IntPtr.Zero; } } catch { }
            try { if (wmiTempSearcher != null) { wmiTempSearcher.Dispose(); wmiTempSearcher = null; } } catch { }
            try { if (cimTempSearcher != null) { cimTempSearcher.Dispose(); cimTempSearcher = null; } } catch { }
            try { if (mptfWmiSearcher != null) { mptfWmiSearcher.Dispose(); mptfWmiSearcher = null; } } catch { }
            try { if (probeTempSearcher != null) { probeTempSearcher.Dispose(); probeTempSearcher = null; } } catch { }
            try { if (lhmSearcher != null) { lhmSearcher.Dispose(); lhmSearcher = null; } } catch { }
            try { if (ohmSearcher != null) { ohmSearcher.Dispose(); ohmSearcher = null; } } catch { }
            try { if (hpNumSearcher != null) { hpNumSearcher.Dispose(); hpNumSearcher = null; } } catch { }
        }
    }
}

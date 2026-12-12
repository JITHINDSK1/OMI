// SPDX-License-Identifier: GPL-3.0-or-later
// Ohman — hardware layer.
// HP OMEN BIOS control through the WMI class root\wmi:hpqBIntM (requires elevation).
// Every opcode below was verified against three independent sources on 2026-09-08:
//   * OMEN Gaming Hub's own background log on this machine (payload bytes it sends),
//   * the Linux kernel driver drivers/platform/x86/hp/hp-wmi.c (enum hp_wmi_gm_commandtype),
//   * OmenMon (Hardware/BiosCtl.cs).
// Target language level: C# 5 (in-box csc.exe of .NET Framework 4.8).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;

namespace Ohman {

    public static class DataPaths {
        static string dataDir;
        public static bool IsElevated() {
            try {
                var id = System.Security.Principal.WindowsIdentity.GetCurrent();
                return id != null && new System.Security.Principal.WindowsPrincipal(id).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
            } catch { return false; }
        }
        public static void EnsureAdminAcl(string dir) {
            try {
                if (!IsElevated() || string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
                var ds = Directory.GetAccessControl(dir);
                ds.SetAccessRuleProtection(true, false);
                var admins = new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.BuiltinAdministratorsSid, null);
                var system = new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.LocalSystemSid, null);
                var users = new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.BuiltinUsersSid, null);
                var flags = System.Security.AccessControl.InheritanceFlags.ContainerInherit | System.Security.AccessControl.InheritanceFlags.ObjectInherit;
                ds.ResetAccessRule(new System.Security.AccessControl.FileSystemAccessRule(admins, System.Security.AccessControl.FileSystemRights.FullControl, flags, System.Security.AccessControl.PropagationFlags.None, System.Security.AccessControl.AccessControlType.Allow));
                ds.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(system, System.Security.AccessControl.FileSystemRights.FullControl, flags, System.Security.AccessControl.PropagationFlags.None, System.Security.AccessControl.AccessControlType.Allow));
                ds.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(users, System.Security.AccessControl.FileSystemRights.ReadAndExecute, flags, System.Security.AccessControl.PropagationFlags.None, System.Security.AccessControl.AccessControlType.Allow));
                Directory.SetAccessControl(dir, ds);
            } catch { }
        }
        public static string Dir {
            get {
                if (dataDir != null) return dataDir;
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string progFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                bool inProgFiles = !string.IsNullOrEmpty(progFiles) && baseDir.StartsWith(progFiles, StringComparison.OrdinalIgnoreCase);
                if (inProgFiles && IsElevated()) {
                    string progData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "OMI");
                    try {
                        if (!Directory.Exists(progData)) Directory.CreateDirectory(progData);
                        EnsureAdminAcl(progData);
                        dataDir = progData;
                        return dataDir;
                    } catch { }
                }
                if (!inProgFiles) {
                    try {
                        string probe = Path.Combine(baseDir, ".omi_write_test");
                        using (File.Create(probe, 1, FileOptions.DeleteOnClose)) { }
                        dataDir = baseDir;
                        return dataDir;
                    } catch { }
                }
                string local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OMI");
                try {
                    if (!Directory.Exists(local)) Directory.CreateDirectory(local);
                } catch { }
                dataDir = local;
                return dataDir;
            }
        }
        public static string Resolve(string fileName) {
            string p = Path.Combine(Dir, fileName);
            if (!File.Exists(p) && Dir != AppDomain.CurrentDomain.BaseDirectory) {
                string[] legacyDirs = {
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "OMI"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OMI"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ohman")
                };
                foreach (string d in legacyDirs) {
                    try {
                        string old = Path.Combine(d, fileName);
                        if (File.Exists(old)) { File.Copy(old, p, false); break; }
                    } catch { }
                }
            }
            return p;
        }
    }

    public static class NativePower {
        [StructLayout(LayoutKind.Sequential)]
        struct SYSTEM_POWER_STATUS {
            public byte ACLineStatus;
            public byte BatteryFlag;
            public byte BatteryLifePercent;
            public byte SystemStatusFlag;
            public uint BatteryLifeTime;
            public uint BatteryFullLifeTime;
        }
        [DllImport("kernel32.dll")]
        static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS s);

        public static bool IsOnBattery() {
            SYSTEM_POWER_STATUS st;
            return GetSystemPowerStatus(out st) && st.ACLineStatus == 0;
        }
        public static void ReadBattery(out bool onBattery, out int percent) {
            onBattery = false;
            percent = -1;
            SYSTEM_POWER_STATUS st;
            if (!GetSystemPowerStatus(out st)) return;
            onBattery = st.ACLineStatus == 0;
            percent = st.BatteryLifePercent <= 100 ? (int)st.BatteryLifePercent : -1;
        }
    }

    public static class NativeMemory {
        [StructLayout(LayoutKind.Sequential)]
        struct PROCESS_MEMORY_COUNTERS {
            public uint cb;
            public uint PageFaultCount;
            public UIntPtr PeakWorkingSetSize;
            public UIntPtr WorkingSetSize;
            public UIntPtr QuotaPeakPagedPoolUsage;
            public UIntPtr QuotaPagedPoolUsage;
            public UIntPtr QuotaPeakNonPagedPoolUsage;
            public UIntPtr QuotaNonPagedPoolUsage;
            public UIntPtr PagefileUsage;
            public UIntPtr PeakPagefileUsage;
        }
        static readonly uint CountersSize = (uint)Marshal.SizeOf(typeof(PROCESS_MEMORY_COUNTERS));
        [DllImport("psapi.dll", SetLastError = true)] static extern bool GetProcessMemoryInfo(IntPtr hProcess, out PROCESS_MEMORY_COUNTERS counters, uint size);
        [DllImport("psapi.dll")] static extern int EmptyWorkingSet(IntPtr hProcess);
        [DllImport("kernel32.dll")] static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr min, IntPtr max);
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();

        public static long WorkingSetBytes() {
            try {
                PROCESS_MEMORY_COUNTERS pmc;
                if (GetProcessMemoryInfo(GetCurrentProcess(), out pmc, CountersSize))
                    return unchecked((long)pmc.WorkingSetSize.ToUInt64());
            } catch { }
            return 0;
        }
        public static void TrimOsOnly() {
            try {
                IntPtr h = GetCurrentProcess();
                SetProcessWorkingSetSize(h, (IntPtr)(-1), (IntPtr)(-1));
                EmptyWorkingSet(h);
            } catch { }
        }
        public static void TrimFull() {
            try {
                GC.Collect(2, GCCollectionMode.Forced, true, true);
                GC.WaitForPendingFinalizers();
                GC.Collect(2, GCCollectionMode.Forced, true, true);
                TrimOsOnly();
            } catch { }
        }
    }

    /// <summary>Zero-allocation / zero-handle-leak Win32 process lookup helpers.</summary>
    public static class NativeProc {
        const uint TH32CS_SNAPPROCESS = 0x00000002;
        const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct PROCESSENTRY32W {
            public uint dwSize;
            public uint cntUsage;
            public uint th32ProcessID;
            public IntPtr th32DefaultHeapID;
            public uint th32ModuleID;
            public uint cntThreads;
            public uint th32ParentProcessID;
            public int pcPriClassBase;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szExeFile;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool Process32FirstW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool Process32NextW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool QueryFullProcessImageNameW(IntPtr hProcess, uint dwFlags, StringBuilder lpExeName, ref uint lpdwSize);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool CloseHandle(IntPtr hObject);
        [DllImport("user32.dll")]
        static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        static uint lastFgPid;
        static string lastFgName = "";

        public static string GetForegroundProcessName() {
            try {
                IntPtr hwnd = GetForegroundWindow();
                if (hwnd == IntPtr.Zero) return "";
                uint pid;
                GetWindowThreadProcessId(hwnd, out pid);
                if (pid == 0) return "";
                if (pid == lastFgPid) return lastFgName;
                IntPtr hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
                if (hProc == IntPtr.Zero) return "";
                try {
                    var sb = new StringBuilder(260);
                    uint sz = (uint)sb.Capacity;
                    if (QueryFullProcessImageNameW(hProc, 0, sb, ref sz) && sz > 0) {
                        string exe = Path.GetFileNameWithoutExtension(sb.ToString(0, (int)sz));
                        lastFgPid = pid;
                        lastFgName = exe ?? "";
                        return lastFgName;
                    }
                } finally {
                    CloseHandle(hProc);
                }
            } catch { }
            return "";
        }

        public static bool IsRunning(string procName) {
            if (string.IsNullOrEmpty(procName)) return false;
            string target = procName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? procName : procName + ".exe";
            return VisitProcesses(delegate(string name) { return string.Equals(name, target, StringComparison.OrdinalIgnoreCase); });
        }

        internal static string ProcessStem(string name) {
            return name != null && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                ? name.Substring(0, name.Length - 4) : name;
        }

        internal static void ReadProcessNames(HashSet<string> names) {
            names.Clear();
            VisitProcesses(delegate(string name) {
                names.Add(ProcessStem(name));
                return false;
            });
        }

        static bool VisitProcesses(Predicate<string> visit) {
            IntPtr snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
            if (snap == INVALID_HANDLE_VALUE || snap == IntPtr.Zero) return false;
            try {
                var pe = new PROCESSENTRY32W();
                pe.dwSize = (uint)Marshal.SizeOf(typeof(PROCESSENTRY32W));
                if (Process32FirstW(snap, ref pe)) {
                    do {
                        if (visit(pe.szExeFile)) return true;
                    } while (Process32NextW(snap, ref pe));
                }
            } catch { }
            finally { CloseHandle(snap); }
            return false;
        }
    }

    public static class Log {
        static readonly object Sync = new object();
        static bool off;                        // set by Delete: the reset is leaving, nothing more should be written
        static long approxLen = -1;             // cached file length to avoid FileInfo stat syscalls on every write
        public static bool Verbose = CheckVerbose();
        static bool CheckVerbose() {
            try {
                if (Environment.GetEnvironmentVariable("OMI_VERBOSE") == "1") return true;
                string cmd = Environment.CommandLine ?? "";
                return cmd.IndexOf("--verbose", StringComparison.OrdinalIgnoreCase) >= 0;
            } catch { return false; }
        }
        /// <summary>Remove the log and its rotated copy. The reset dialog promises the log goes with the settings,
        /// and it is the only caller. Writing is switched off first so the teardown after it cannot recreate the
        /// file we just deleted.</summary>
        public static void Delete() {
            lock (Sync) {
                off = true;
                approxLen = 0;
                try { if (File.Exists(Path)) File.Delete(Path); } catch { }
                try { if (File.Exists(Path + ".1")) File.Delete(Path + ".1"); } catch { }
            }
        }
        public static string Path = DataPaths.Resolve("omi.log");
        public static void WriteVerbose(string s) {
            if (Verbose) Write(s);
        }
        public static void Write(string s) {
            try {
                lock (Sync) {
                    if (off) return;
                    if (approxLen < 0) {
                        var fi = new FileInfo(Path);
                        approxLen = fi.Exists ? fi.Length : 0;
                    }
                    if (approxLen > 1024 * 1024) {
                        var fi = new FileInfo(Path);
                        if (fi.Exists && fi.Length > 1024 * 1024) {
                            string old = Path + ".1";
                            try { if (File.Exists(old)) File.Delete(old); fi.MoveTo(old); approxLen = 0; } catch { }
                        } else {
                            approxLen = fi.Exists ? fi.Length : 0;
                        }
                    }
                    string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) + "  " + s + Environment.NewLine;
                    File.AppendAllText(Path, line);
                    approxLen += line.Length;
                }
            } catch { }
        }
    }

    public sealed class SystemInfo {
        public bool Valid;
        public int ThermalPolicy;        // byte 3: 0 = legacy (modes 0x00/0x01/0x02), 1 = current (0x30/0x31/0x50)
        public bool SwFanControl;        // byte 4 bit 0
        public int DefaultPl4;           // byte 5 (W)
        public int DefaultConcurrentTdp; // byte 8 (W) — base for the "+15 W" slider
        public int GpuModes;             // byte 7: bitmask of graphics modes the firmware offers (1 iGPU-only, 2 Hybrid, 4 Discrete, 8 Advanced Optimus)
        public int AdapterWatts;         // byte 0: PSU/adapter limit (W)
        public byte[] Raw = new byte[0];
        public string Hex { get { return Bios.Hex(Raw, 12); } }
    }

    public sealed class GpuPowerState {
        public bool CustomTgp, Ppab;
        public int DState, PeakTemp;
        public override string ToString() { return "cTGP=" + (CustomTgp ? 1 : 0) + " PPAB=" + (Ppab ? 1 : 0) + " D" + DState + " peak=" + PeakTemp; }
    }

    public interface IHardware {
        bool IsDemo { get; }
        /// <summary>0x10. WARNING: this is also the firmware's "user-defined state" keep-alive trigger (hp-wmi.c). Only call it
        /// when you intend to hold a manual/max fan state; calling it while fans are meant to be automatic freezes them.</summary>
        int GetFanCount();
        /// <summary>Fan count from the fan table (0x2F) — a plain read with no side effects.</summary>
        int GetFanCountPassive();
        int GetFanTableMax();                       // highest level in the firmware's own fan table (0x2F); -1 when unavailable
        int[] GetFanLevels();                       // {fan1, fan2} in units of 100 RPM (0..57 on this machine)
        int GetTemperature();                       // BIOS thermal sensor (0x23), degrees C
        int GetMaxTemperature();                    // hottest responsive BIOS thermal sensor across 0x23 probes, degrees C
        bool GetMaxFan();
        GpuPowerState GetGpuPower();
        SystemInfo GetSystemInfo();
        void SetMode(byte mode, bool fanControlByBios);   // OGH sets fanControlByBios=1 on battery (BiosAutoFanControlInDc)
        void SetMaxFan(bool on);
        void SetFanLevels(int fan1, int fan2);
        void SetConcurrentTdp(int watts);
        void SetGpuPower(bool customTgp, bool ppab, int peakTemp);
        /// <summary>Graphics mode: 0 Hybrid, 1 Discrete, 2 Optimus, 3 iGPU only. Legacy mailbox (command 1 read / 2 write, type 0x52).</summary>
        int GetGpuMode();
        void SetGpuMode(int mode);                  // takes effect after a restart on every generation before HP's "26C1" cycle
    }

    /// <summary>Real BIOS access via WMI. Thread-safe (one call at a time).</summary>
    public sealed class Bios : IHardware {
        public const uint CMD_DEFAULT = 0x20008;                              // HPWMI_GM / OmenMon Cmd.Default
        static readonly byte[] SIGN = new byte[] { 0x53, 0x45, 0x43, 0x55 }; // "SECU"
        static readonly object Sync = new object();

        // CommandType opcodes (all under CMD_DEFAULT)
        public const uint OP_FAN_COUNT     = 0x10; // in {0,0,0,0} out4  -> [0]=count. Also the firmware keep-alive trigger.
        public const uint OP_SET_MODE      = 0x1A; // in {0xFF, mode, 0, 0}
        public const uint OP_GPU_POWER_GET = 0x21; // out4 {cTGP, PPAB, DState, PeakTemp}
        public const uint OP_GPU_POWER_SET = 0x22; // in  {cTGP, PPAB, DState, PeakTemp}
        // 0x23 takes a sensor index: 0 IR, 1 Ambient, 2 PCH, 3 VR (named in OGH's own device library).
        // Ohman drives from 1 and called it "chassis" for a year; it is the ambient sensor.
        public const uint OP_TEMP          = 0x23; // in {index,0,0,0} out4 -> [0]=degC
        public const uint OP_MAX_FAN_GET   = 0x26; // out4 -> [0]=1 when max
        public const uint OP_MAX_FAN_SET   = 0x27; // in {1|0}
        public const uint OP_SYSTEM_DATA   = 0x28; // out128
        public const uint OP_CPU_POWER_SET = 0x29; // in {PL1, PL2, PL4, LimitWithGpu}, 0xFF = leave unchanged
        public const uint OP_FAN_LEVEL_GET = 0x2D; // out128 -> [0]=fan1 [1]=fan2 (x100 RPM)
        public const uint OP_FAN_LEVEL_SET = 0x2E; // in {fan1, fan2, 0...}
        public const uint OP_FAN_TABLE_GET = 0x2F; // out128 -> [0]=fan count, [1]=entries, then {fan1, fan2, noise dB} triplets
        public const uint OP_FAN_TYPE = 0x2C;      // out128 -> [0] one nibble per fan; see GetFanCountPassive

        // Thermal-policy v1 mode bytes (this machine reports policy v1 in system data byte 3).
        // OGH's own SetFanMode maps: Default->0x30, Performance->0x31, Cool->0x50, Eco->0x30 (Eco is software-side: Windows power mode + GPU/TDP).

        public bool IsDemo { get { return false; } }

        public static string Hex(byte[] b, int max) {
            if (b == null) return "(null)";
            var sb = new StringBuilder();
            int n = Math.Min(b.Length, max);
            for (int i = 0; i < n; i++) { if (i > 0) sb.Append(' '); sb.Append(b[i].ToString("X2")); }
            if (b.Length > n) sb.Append(" ..");
            return sb.ToString();
        }

        static ManagementObject cached;                       // the hpqBIntM instance; found once, dropped again on any WMI error
        static ManagementClass cachedInCls;
        static readonly Dictionary<int, ManagementBaseObject> cachedInParams = new Dictionary<int, ManagementBaseObject>();

        static void ResetWmiCache() {
            try { if (cached != null) cached.Dispose(); } catch { }
            cached = null;
            try { if (cachedInCls != null) cachedInCls.Dispose(); } catch { }
            cachedInCls = null;
            foreach (var kv in cachedInParams) { try { if (kv.Value != null) kv.Value.Dispose(); } catch { } }
            cachedInParams.Clear();
        }

        static ManagementObject Interface() {
            if (cached != null) return cached;
            using (var s = new ManagementObjectSearcher("root\\wmi", "SELECT * FROM hpqBIntM"))
                foreach (ManagementObject mo in s.Get()) { cached = mo; return mo; }
            throw new InvalidOperationException("hpqBIntM WMI class has no instance (not an HP OMEN, or not elevated)");
        }

        /// <summary>Raw call. outSize must be 0, 4, 128, 1024 or 4096. Throws on rwReturnCode != 0.</summary>
        public static byte[] Call(uint commandType, byte[] data, int outSize) {
            return Call(CMD_DEFAULT, commandType, data, outSize);
        }
        public static byte[] Call(uint command, uint commandType, byte[] data, int outSize) {
            if (data == null || data.Length == 0) data = Z4;
            lock (Sync) {
                for (int attempt = 0; attempt < 2; attempt++) {
                    try { return CallLocked(command, commandType, data, outSize); }
                    catch (BiosException) { throw; }
                    catch (ManagementException) { ResetWmiCache(); if (attempt == 1) throw; }
                    catch (COMException) { ResetWmiCache(); if (attempt == 1) throw; }
                }
                return new byte[0];
            }
        }
        static byte[] CallLocked(uint command, uint commandType, byte[] data, int outSize) {
            ManagementObject intf = Interface();
            if (cachedInCls == null) cachedInCls = new ManagementClass("root\\wmi", "hpqBDataIn", null);
            ManagementBaseObject paramTmpl;
            if (!cachedInParams.TryGetValue(outSize, out paramTmpl)) {
                string methodName = "hpqBIOSInt" + outSize.ToString(CultureInfo.InvariantCulture);
                paramTmpl = intf.GetMethodParameters(methodName);
                cachedInParams[outSize] = paramTmpl;
            }
            string method = "hpqBIOSInt" + outSize.ToString(CultureInfo.InvariantCulture);
            using (ManagementBaseObject din = cachedInCls.CreateInstance())
            using (ManagementBaseObject inP = (ManagementBaseObject)paramTmpl.Clone()) {
                din["Sign"] = SIGN;
                din["Command"] = command;
                din["CommandType"] = commandType;
                din["Size"] = (uint)data.Length;
                din["hpqBData"] = data;
                inP["InData"] = din;
                using (ManagementBaseObject outP = intf.InvokeMethod(method, inP, null))
                using (var outD = (ManagementBaseObject)outP["OutData"]) {
                    uint rc = Convert.ToUInt32(outD["rwReturnCode"], CultureInfo.InvariantCulture);
                    if (rc != 0) throw new BiosException(commandType, rc);
                    if (outSize == 0) return new byte[0];
                    byte[] o = outD["Data"] as byte[];
                    return o ?? new byte[0];
                }
            }
        }

        public static readonly byte[] Z4 = new byte[] { 0, 0, 0, 0 };

        public int GetFanCount() { var d = Call(OP_FAN_COUNT, Z4, 4); return d.Length > 0 ? d[0] : -1; }
        /// <summary>How many fans this machine has. 0x2C answers with one nibble per fan (OmenMon's FanType:
        /// 0 none, 1 CPU, 2 GPU, 3 exhaust, 4 pump, 5 intake), which is the reliable source -- byte 0 of the fan
        /// table says 1 on a two-fan Victus 16-d1xxx. Falls back to the fan table when 0x2C will not answer.</summary>
        public int GetFanCountPassive() {
            int n = 0;
            try {
                var t = Call(OP_FAN_TYPE, Z4, 128);
                if (t.Length > 0) {
                    // Two nibbles in a byte, and only 1..5 are fan types. Firmware answering 0xFF instead of
                    // refusing would otherwise read as two fans and skip the fan table that knows better.
                    for (int i = 0; i < 2; i++) { int nib = (t[0] >> (i * 4)) & 0xF; if (nib >= 1 && nib <= 5) n++; }
                }
            } catch { }
            bool asked = false;
            if (n == 0) { try { var d = Call(OP_FAN_TABLE_GET, Z4, 128); if (d.Length > 0) { n = d[0]; asked = true; } } catch { } }
            // A Victus 16-d1xxx (board 8A26) declares one fan in 0x2C and one in the fan table, then reports two
            // live speeds. Also, boards that refuse 0x2C and 0x2F (rc=3) may still answer 0x2D fan levels directly.
            if (n == 0 || n == 1) {
                try {
                    var lv = Call(OP_FAN_LEVEL_GET, Z4, 128);
                    if (n == 0 && lv.Length > 0 && lv[0] >= 0) n = (lv.Length > 1 && lv[1] >= 0) ? 2 : 1;
                    else if (n == 1 && lv.Length > 1 && lv[0] > 0 && lv[1] > 0) n = 2;
                } catch { }
            }
            // asked distinguishes a firmware that answered zero from one that would not answer at all, which is
            // what this returned before the two-fan check was added in front of it.
            return n > 0 ? n : (asked ? 0 : -1);
        }
        public int GetFanTableMax() {
            try {
                var d = Call(OP_FAN_TABLE_GET, Z4, 128);
                if (d.Length < 2) return -1;
                int n = Math.Min((int)d[1], 40), top = -1;
                for (int i = 0; i < n; i++) { int o = 2 + 3 * i; if (o + 1 >= d.Length) break; top = Math.Max(top, Math.Max(d[o], d[o + 1])); }
                return top;
            } catch {
                return -1;
            }
        }

        public int[] GetFanLevels() {
            var d = Call(OP_FAN_LEVEL_GET, Z4, 128);
            return new int[] { d.Length > 0 ? d[0] : -1, d.Length > 1 ? d[1] : -1 };
        }

        static readonly byte[][] TempProbes = {
            new byte[] { 1, 0, 0, 0 }, // Ambient
            new byte[] { 0, 0, 0, 0 }, // IR / Chassis
            new byte[] { 2, 0, 0, 0 }, // PCH
            new byte[] { 3, 0, 0, 0 }, // VR
            new byte[] { 4, 0, 0, 0 },
            new byte[] { 5, 0, 0, 0 }
        };
        int workingTempIdx = -1;
        List<int> workingTempIndices;
        public int GetTemperature() {
            if (workingTempIdx >= 0) {
                try {
                    var d = Call(OP_TEMP, TempProbes[workingTempIdx], 4);
                    if (d.Length > 0 && d[0] > 10 && d[0] < 120) return d[0];
                } catch { workingTempIdx = -1; }
            }
            for (int i = 0; i < TempProbes.Length; i++) {
                try {
                    var d = Call(OP_TEMP, TempProbes[i], 4);
                    if (d.Length > 0 && d[0] > 10 && d[0] < 120) {
                        workingTempIdx = i;
                        return d[0];
                    }
                } catch { }
            }
            return -1;
        }
        public int GetMaxTemperature() {
            int max = -1;
            if (workingTempIndices == null) {
                var found = new List<int>();
                for (int i = 0; i < TempProbes.Length; i++) {
                    try {
                        var d = Call(OP_TEMP, TempProbes[i], 4);
                        if (d.Length > 0 && d[0] > 10 && d[0] < 120) {
                            found.Add(i);
                            if (d[0] > max) max = d[0];
                        }
                    } catch { }
                }
                workingTempIndices = found;
                return max;
            }
            for (int i = 0; i < workingTempIndices.Count; i++) {
                int idx = workingTempIndices[i];
                try {
                    var d = Call(OP_TEMP, TempProbes[idx], 4);
                    if (d.Length > 0 && d[0] > 10 && d[0] < 120 && d[0] > max) max = d[0];
                } catch { }
            }
            return max;
        }

        public bool GetMaxFan() { var d = Call(OP_MAX_FAN_GET, Z4, 4); return d.Length > 0 && (d[0] & 1) != 0; }

        public GpuPowerState GetGpuPower() {
            var d = Call(OP_GPU_POWER_GET, Z4, 4);
            var g = new GpuPowerState();
            if (d.Length >= 4) { g.CustomTgp = d[0] != 0; g.Ppab = d[1] != 0; g.DState = d[2]; g.PeakTemp = d[3]; }
            return g;
        }

        public SystemInfo GetSystemInfo() {
            var d = Call(OP_SYSTEM_DATA, Z4, 128);
            var s = new SystemInfo { Raw = d };
            if (d.Length >= 9) {
                s.Valid = true;
                s.AdapterWatts = d[0];
                s.ThermalPolicy = d[3];
                s.SwFanControl = (d[4] & 1) != 0;
                s.DefaultPl4 = d[5];
                s.DefaultConcurrentTdp = d[8];
                s.GpuModes = d[7];
                if (s.DefaultConcurrentTdp > 0) lastBaseTdp = s.DefaultConcurrentTdp;
            }
            return s;
        }

        int lastBaseTdp;
        // Decompiled from OGH PerformanceControlHelper.SetFanMode: {0xFF, mode, Convert.ToByte(fanControlByBios), 0}
        public void SetMode(byte mode, bool fanControlByBios) {
            if (mode != 0x00 && mode != 0x01 && mode != 0x02 && mode != 0x03 && mode != 0x30 && mode != 0x31 && mode != 0x50)
                throw new ArgumentOutOfRangeException("mode", "Unsupported BIOS mode byte 0x" + mode.ToString("X2"));
            Call(OP_SET_MODE, new byte[] { 0xFF, mode, (byte)(fanControlByBios ? 1 : 0), 0 }, 0);
        }


        public void SetMaxFan(bool on) { Call(OP_MAX_FAN_SET, new byte[] { (byte)(on ? 1 : 0) }, 0); }
        public const int AbsoluteFloor = 18;
        public const int MaxFanLevel = 100;
        static int Level(int v) { return v == 0 ? 0 : Math.Max(AbsoluteFloor, Math.Min(MaxFanLevel, v)); }
        public void SetFanLevels(int fan1, int fan2) {
            // OGH on this machine sends a 128-byte buffer with the two levels in front; mirror it exactly.
            var d = new byte[128];
            d[0] = (byte)Level(fan1);
            d[1] = (byte)Level(fan2);
            Call(OP_FAN_LEVEL_SET, d, 0);
        }

        public void SetConcurrentTdp(int watts) {
            int minW = lastBaseTdp > 0 ? lastBaseTdp : 15;
            int maxW = lastBaseTdp > 0 ? Math.Min(254, lastBaseTdp + 15) : 100;
            int clamped = Math.Max(minW, Math.Min(maxW, watts));
            Call(OP_CPU_POWER_SET, new byte[] { 0xFF, 0xFF, 0xFF, (byte)clamped }, 0);
        }

        public void SetGpuPower(bool customTgp, bool ppab, int peakTemp) {
            int clampedTemp = Math.Max(65, Math.Min(87, peakTemp));
            Call(OP_GPU_POWER_SET, new byte[] { (byte)(customTgp ? 1 : 0), (byte)(ppab ? 1 : 0), 1, (byte)clampedTemp }, 0);
        }

        // Graphics switching lives in the legacy mailbox: command 1 = read BIOS config, 2 = write; type 0x52.
        // OGH: mode = data[0] & 0x7F; on write, bit 7 set means "no reboot" and is only used on platforms from cycle 26C1 on.
        public const uint CMD_BIOS_READ = 1, CMD_BIOS_WRITE = 2, OP_GPU_MODE = 0x52;
        // Four zero bytes, not an empty buffer. hpqBDataIn sizes the input from Size, so an empty one reaches
        // the firmware as a 16 byte buffer; ACPI methods that build fields at fixed offsets then fault, and the
        // call comes back rc 3, "unknown command". Mainline hp-wmi carries a fix for exactly this - "Resolve WMI
        // query failures on some devices", found on an OMEN 15-ek0xxx - which pads every input instead. This was
        // the only read Ohman made with an empty buffer, and it is the one board 8BC2 could not use: OGH reads
        // the same command on the same machine and gets an answer.
        public int GetGpuMode() { var d = Call(CMD_BIOS_READ, OP_GPU_MODE, Z4, 4); return d.Length > 0 ? (d[0] & 0x7F) : -1; }
        public void SetGpuMode(int mode) {
            try { Call(CMD_BIOS_WRITE, OP_GPU_MODE, new byte[] { (byte)(mode & 0x7F), 0, 0, 0 }, 0); }
            catch (BiosException ex) {
                // 6 is not a refusal here. OGH sends this same payload on 8BC2, gets the same 6, writes it to its
                // log as an error, carries on to its restart prompt - and the mode has changed by the next boot.
                // It is not in hp-wmi's return codes; HP's other BIOS interface uses 6 for access denied, and on
                // this mailbox it reads as "accepted, restart to apply". Reporting it as a failure told an owner
                // his board could not switch graphics when it had just agreed to.
                if (ex.Code != 6) throw;
                Log.Write("graphics mode: rc 6, taken as accepted pending restart");
            }
        }
    }

    public sealed class BiosException : Exception {
        public readonly uint Op, Code;
        public BiosException(uint op, uint code) : base("BIOS returned " + code + " for command 0x" + op.ToString("X2")) { Op = op; Code = code; }
    }

    /// <summary>Simulated hardware for UI preview / non-elevated runs.</summary>
    public sealed class DemoHardware : IHardware {
        readonly Random rnd = new Random();
        int f1 = 27, f2 = 25, temp = 41;
        bool max;
        byte mode = 0x30;
        int tdp = 30;
        bool ppab;
        int m1 = -1, m2 = -1;
        public bool IsDemo { get { return true; } }
        public int GetFanCount() { return 2; }
        public int GetFanCountPassive() { return 2; }
        public int GetFanTableMax() { return 46; }
        public int[] GetFanLevels() {
            int t1 = max ? 57 : (m1 >= 0 ? m1 : (mode == 0x31 ? 36 : mode == 0x30 ? 28 : 22));
            int t2 = max ? 57 : (m2 >= 0 ? m2 : (mode == 0x31 ? 34 : mode == 0x30 ? 26 : 20));
            f1 += Math.Sign(t1 - f1) * Math.Min(3, Math.Abs(t1 - f1));
            f2 += Math.Sign(t2 - f2) * Math.Min(3, Math.Abs(t2 - f2));
            return new int[] { f1, f2 };
        }
        public int GetTemperature() { temp += rnd.Next(-1, 2); temp = Math.Max(34, Math.Min(52, temp)); return temp; }
        public int GetMaxTemperature() { return GetTemperature(); }
        public bool GetMaxFan() { return max; }
        public GpuPowerState GetGpuPower() { return new GpuPowerState { CustomTgp = true, Ppab = ppab, DState = 1, PeakTemp = 87 }; }
        public SystemInfo GetSystemInfo() {
            return new SystemInfo { Valid = true, ThermalPolicy = 1, SwFanControl = true, DefaultPl4 = 159, DefaultConcurrentTdp = 30, GpuModes = 15,
                Raw = new byte[] { 0x8C, 0, 0x35, 1, 1, 0x9F, 0, 3, 0x1E } };
        }
        public void SetMode(byte m, bool byBios) { mode = m; }
        public void SetMaxFan(bool on) { max = on; }
        // 0 is a level, not the absence of one: the firmware stops the fan on it and owners can now ask for it.
        // Treating it as "no override" here made the simulated machine ignore the one setting hardest to check
        // on a real one, so a preview of a stopped fan showed it spinning at the mode's own speed.
        public void SetFanLevels(int a, int b) { m1 = a >= 0 ? a : -1; m2 = b >= 0 ? b : -1; }
        public void SetConcurrentTdp(int w) { tdp = w; }
        public void SetGpuPower(bool c, bool p, int t) { ppab = p; }
        int gpuMode = 0;
        public int GetGpuMode() { return gpuMode; }
        public void SetGpuMode(int m) { gpuMode = m; }
    }
}


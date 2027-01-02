// SPDX-License-Identifier: GPL-3.0-or-later
// Ohman — control engine: settings, apply logic, keep-alive heartbeat, OMEN key watcher, OGH suppression.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Ohman {

    // The editor and the effect worker parse separate snapshots. Only the
    // compact string crosses threads, never a mutable list of colours.
    internal sealed class LightLayer {
        internal const int MaxLayers = 8, MaxColors = 24;
        internal const string Default = "2:3:100:0::FF3030,FF8000,FFCC00,80FF00,00FF66,00FFCC,00CCFF,0070FF,6633FF,AA33FF,FF00CC,FF0066";
        internal int Effect = 2, Speed = 3, Strength = 100;
        internal bool Reverse, Fade, Muted;
        internal int[] Zones;
        internal readonly List<Rgb> Colors = new List<Rgb>();
        internal readonly List<bool> Enabled = new List<bool>();
        readonly List<Rgb> active = new List<Rgb>();
        internal static List<LightLayer> Read(string data, int count) {
            var result = new List<LightLayer>();
            foreach (string item in (data ?? "").Split('|')) {
                if (result.Count == MaxLayers) break;
                var p = item.Split(':');
                int effect, speed, strength, flags;
                if (p.Length != 6 || !int.TryParse(p[0], out effect) || effect < 0 || effect > 3 ||
                    !int.TryParse(p[1], out speed) || speed < 1 || speed > 5 ||
                    !int.TryParse(p[2], out strength) || strength < 1 || strength > 100 ||
                    !int.TryParse(p[3], out flags)) continue;
                var layer = new LightLayer { Effect = effect, Speed = speed, Strength = strength,
                    Reverse = (flags & 1) != 0, Fade = (flags & 2) != 0, Muted = (flags & 4) != 0,
                    Zones = Engine.ParseZoneIndices(p[4], count) };
                if (p[4].Length > 0 && layer.Zones == null)
                    layer.Zones = new int[0]; // a missing zone must never expand to all lamps
                foreach (string token in p[5].Split(',')) {
                    Rgb c;
                    if (!Rgb.TryParse(token.TrimStart('!'), out c)) continue;
                    bool enabled = token[0] != '!';
                    layer.Colors.Add(c);
                    layer.Enabled.Add(enabled);
                    if (enabled) layer.active.Add(c);
                    if (layer.Colors.Count == MaxColors) break;
                }
                if (layer.active.Count > 0) result.Add(layer);
            }
            return result.Count > 0 ? result : Read(Default, count);
        }
        internal static string Write(List<LightLayer> layers, int count) {
            var s = new StringBuilder();
            foreach (var l in layers) {
                if (s.Length > 0) s.Append('|');
                s.Append(l.Effect).Append(':').Append(l.Speed).Append(':').Append(l.Strength).Append(':')
                    .Append((l.Reverse ? 1 : 0) | (l.Fade ? 2 : 0) | (l.Muted ? 4 : 0)).Append(':')
                    .Append(l.Zones != null && l.Zones.Length == 0 ? "-" : Engine.FormatZoneIndices(l.Zones, count)).Append(':');
                for (int i = 0; i < l.Colors.Count; i++) {
                    if (i > 0) s.Append(',');
                    if (!l.Enabled[i]) s.Append('!');
                    s.Append(l.Colors[i].Hex);
                }
            }
            return s.ToString();
        }
        static Rgb Mix(Rgb a, Rgb b, double t) {
            return new Rgb((byte)Math.Round(a.R + (b.R-a.R)*t), (byte)Math.Round(a.G + (b.G-a.G)*t), (byte)Math.Round(a.B + (b.B-a.B)*t));
        }
        internal bool Animated { get { return !Muted && (Zones == null || Zones.Length > 0) &&
            (Effect == 1 || (Effect != 0 && active.Count > 1)); } }
        internal void Draw(Rgb[] frame, double phase) {
            if (Muted) return;
            int n = Zones == null ? frame.Length : Zones.Length;
            double time = phase * Engine.SpeedFactor(Speed) / 2.4;
            for (int k = 0; k < n; k++) {
                int i = Zones == null ? k : Zones[k];
                double t = Effect == 0 ? 0 : time + (Effect == 3 ? k * (double)active.Count / n : 0);
                int step = (int)Math.Floor(t);
                double part = t - step;
                int a = step % active.Count, b = (a+1) % active.Count;
                if (Reverse) { a = active.Count-1-a; b = active.Count-1-b; }
                Rgb color = Fade ? Mix(active[a], active[b], part) : active[a];
                if (Effect == 1) color = color.Scale(0.15 + 0.85 * Math.Pow(Math.Sin(Math.PI * part), 2));
                frame[i] = Strength == 100 ? color : Mix(frame[i], color, Strength / 100.0);
            }
        }
    }


    public enum FanMode { Auto = 0, Max = 1, Manual = 2, Custom = 3, Turbo6200 = 4 }   // Custom = the user's own curve, per mode
    public enum KeyAction { Cycle = 0, Show = 1, MaxFan = 2, Off = 3 }
    public enum GpuLevel { Base = 0, Boost = 1, Max = 2 }   // {cTGP,PPAB} = {0,0} / {0,1} / {1,1} — the three payloads OGH sends

    /// <summary>Fan, power-gain and GPU choices are remembered per performance mode (like tabs): switching to a mode applies its own set.</summary>
    public sealed class ModeProfile {
        public FanMode Fan = FanMode.Auto;
        public int Fan1 = 30, Fan2 = 30;
        public int[] CurveLevels;                   // fan level at Engine.CurveTemps, the CPU fan (both when linked); null until seeded from the profile
        public int[] GpuCurveLevels;                // the GPU fan's own curve, used when CurveLinked is off
        public bool CurveLinked = true;             // one curve for both fans (the hotter chip wins)
        public int CurveFloor = 0;                  // lowest level the curve may drive (0 = the profile's own floor)
        public int CurveRamp = 5;                   // seconds per 300 rpm step when following the curve (1 = at once, 10 = very gentle)
        public int TdpOffset = 0;
        public GpuLevel Gpu = GpuLevel.Boost;
        public bool GpuAuto = true;                 // follow the mode: Eco->Base, Balanced->Boost, Performance->Max (what OGH does)
        public void Apply(string k, string v) {
            int n;
            bool b;
            switch (k) {
                case "Fan": if (Settings.TryInt(v, out n)) Fan = (FanMode)Math.Max(0, Math.Min(4, n)); break;
                case "Curve": { var lv = ParseCurve(v); if (lv != null) CurveLevels = lv; break; }
                case "GpuCurve": { var lv = ParseCurve(v); if (lv != null) GpuCurveLevels = lv; break; }
                case "CurveLink": if (bool.TryParse(v, out b)) CurveLinked = b; break;
                case "CurveFloor": if (Settings.TryInt(v, out n)) CurveFloor = Math.Max(0, Math.Min(99, n)); break;
                case "CurveRamp": if (Settings.TryInt(v, out n)) CurveRamp = Math.Max(1, Math.Min(10, n)); break;
                case "Fan1": if (Settings.TryInt(v, out n)) Fan1 = n; break;
                case "Fan2": if (Settings.TryInt(v, out n)) Fan2 = n; break;
                case "TdpOffset": if (Settings.TryInt(v, out n)) TdpOffset = Math.Max(0, Math.Min(15, n)); break;   // 0..15 W (engine clamps to MaxOffset)
                case "Gpu": if (Settings.TryInt(v, out n)) Gpu = (GpuLevel)Math.Max(0, Math.Min(2, n)); break;
                case "GpuAuto": if (bool.TryParse(v, out b)) GpuAuto = b; break;
            }
        }
        static int[] ParseCurve(string v) {
            var parts = v.Split(',');
            if (parts.Length != Engine.CurveTemps.Length) return null;
            var lv = new int[parts.Length];
            for (int i = 0; i < parts.Length; i++) if (!Settings.TryInt(parts[i].Trim(), out lv[i])) return null;
            return lv;
        }
        static string JoinCurve(int[] lv) { return string.Join(",", Array.ConvertAll(lv, delegate(int x) { return x.ToString(); })); }
        public void Write(StringBuilder sb, string prefix) {
            sb.AppendLine(prefix + "Fan=" + (int)Fan);
            sb.AppendLine(prefix + "Fan1=" + Fan1);
            sb.AppendLine(prefix + "Fan2=" + Fan2);
            sb.AppendLine(prefix + "TdpOffset=" + TdpOffset);
            sb.AppendLine(prefix + "Gpu=" + (int)Gpu);
            sb.AppendLine(prefix + "GpuAuto=" + GpuAuto);
            if (CurveLevels != null) sb.AppendLine(prefix + "Curve=" + JoinCurve(CurveLevels));
            if (GpuCurveLevels != null) sb.AppendLine(prefix + "GpuCurve=" + JoinCurve(GpuCurveLevels));
            sb.AppendLine(prefix + "CurveLink=" + CurveLinked);
            sb.AppendLine(prefix + "CurveFloor=" + CurveFloor);
            sb.AppendLine(prefix + "CurveRamp=" + CurveRamp);
        }
    }

    public sealed class Settings {
        public int ModeIndex = 1;                   // 0 Quiet, 1 Balanced, 2 Performance, 3 Unleashed
        // one profile per mode; Performance & Unleashed default to OGH's +15 W gain, the others to +0
        public readonly ModeProfile[] Modes = {
            new ModeProfile(),
            new ModeProfile(),
            new ModeProfile { TdpOffset = 15 },
            new ModeProfile { TdpOffset = 15, Fan = FanMode.Manual }
        };
        public ModeProfile Cur { get { return Modes[Math.Max(0, Math.Min(3, ModeIndex))]; } }
        public FanMode Fan {
            get { return ModeIndex == 0 && Cur.Fan == FanMode.Manual ? FanMode.Auto : Cur.Fan; }
            set { Cur.Fan = ModeIndex == 0 && value == FanMode.Manual ? FanMode.Auto : value; }
        }
        public int Fan1 { get { return Cur.Fan1; } set { Cur.Fan1 = value; } }
        public int Fan2 { get { return Cur.Fan2; } set { Cur.Fan2 = value; } }
        public int TdpOffset { get { return Cur.TdpOffset; } set { Cur.TdpOffset = value; } }
        public GpuLevel Gpu { get { return Cur.Gpu; } set { Cur.Gpu = value; } }
        public bool GpuAuto { get { return Cur.GpuAuto; } set { Cur.GpuAuto = value; } }
        public KeyAction Key = KeyAction.Show;      // what the OMEN key does; Shift+F11 (a normal hotkey) cycles modes
        public uint KeyId = 0, KeyData = 0;         // hpqBEvnt EventID / EventData of the OMEN key; 0 = use the platform profile's values
        public bool SuppressOgh = true;
        public bool Hotkeys = true;
        public bool EcoOnBattery = false;
        public bool SyncWinPower = true;            // mirror mode into the Windows power-mode overlay
        public bool EcoCool = false;                // true: Eco uses the BIOS "cool" fan policy (0x50). Off = exactly what OGH sends for Eco (0x30).
        public int HeartbeatSec = 45;               // firmware forgets fan settings after 120 s without a call
        public bool MaxBackWhenCool = true;         // leave max fan once the CPU has been below 60 C for two minutes
        public int MaxStopAfterMin = 30;            // leave max fan after this many minutes (0 = never)
        public bool ManualLinked = true;            // the two manual sliders move together
        public bool EmeConfirmed = false;           // first-time Unleashed mode confirmation accepted
        public long UpdateChecked = 0;              // ticks of the last successful update check
        public string CheckedFrom = "";             // the build that did that check; a different one means the cache is not ours
        public string LatestVersion = "";           // newest release tag GitHub reported
        public int WinX = -1, WinY = -1;
        public bool OverlayShow = false, OverlayPin = false;
        public volatile bool OverlayAllStats;
        internal volatile string OverlayProfiles = "";
        public int OverlayX = -1, OverlayY = -1;
        public bool StartHidden = false;
        public string Name = "";                    // display name shown in the window/tray (empty = "OMI")
        public int Light = -1;                      // keyboard: 0 off, 1 Ohman's colours, 2 Windows Dynamic Lighting; -1 = not chosen yet
        public string LightColors = "";             // zone colours RRGGBB,RRGGBB,... (seeded from the firmware on first run)
        public int LightLevel = 100;                // brightness 0..200 (101..200 = LED overdrive boost via RGB channel push)
        public string LightLayers = LightLayer.Default;
        public int LightEffect = 0;                 // 0 static, 1 breathe, 2 cycle, 3 wave, 4 screen, 5 custom (software effects, ~8 frames/s)
        public int LightSpeed = 3;                  // 1..5
        public string LightEffectZones = "";        // CSV of 0-based zone/lamp indices participating in effects; "" = all
        public bool DiskLogging, ReduceAnimationsAt60;
        public int RefreshHz = 0;                   // chosen panel refresh rate (0 = leave Windows alone)
        public bool LowHzOnBattery = false;         // lowest refresh rate on battery, back to RefreshHz (or the highest) on AC
        public bool TrayTemp = true;                // CPU temperature drawn on the tray icon
        public int PollMs = 2000;                   // sensor refresh while the window is open
        public bool TookWinLighting = false;        // we switched Windows Dynamic Lighting off and owe it back
        public bool TookWinBarLighting = false;     // we switched Windows Dynamic Lighting off on the light bar
        public int BarLight = -1;                   // light bar: 0 off, 1 OMI, 2 Windows Dynamic Lighting; -1 = not chosen
        public string BarColors = "";               // hex colors for light bar segments
        public int BarLevel = 100;                  // 0..100
        public int BarEffect = 0;                   // 0 static, 1 breathe, 2 cycle, 3 wave, 4 screen
        public int BarSpeed = 3;                    // 1..5
        public string BarEffectZones = "";          // CSV of 0-based LED indices participating in effects; "" = all
        public bool PerKeyReset = false;            // the one-time clear of the all-white per-key array
        public int FanBeforeMax = 0;                // FanMode that Max interrupted; survives a restart
        public bool InfoDismissed = false;          // the first-on-this-board note, closed by the user
        public bool Guard = true;                   // thermal guard: force max fan when the machine runs away
        public bool CleanExit = true;               // false while running; detects crash/kill on next startup
        public bool AllowUnverifiedWrites = false;  // explicit opt-in for unknown/unlisted boards
        public bool ExtremeFanConfirmed = false;    // one-time disclosure for Turbo6200 / >4800 RPM
        public bool UpdateOnLaunch = true;          // ask GitHub for the latest release when Ohman starts (once a day)
        public string KeyCommand = "";              // KeyAction.Run: command line the OMEN key starts
        public bool KeyRemapEnabled = true;         // global keyboard remapping toggle
        public string KeyRemaps = "";               // format: "VK_SRC:VK_DST,..."
        public string PerKeyColors = "";            // format: "KEY_IDX:HEX,..."
        public bool NoPersist;                      // set when --set overrides are in effect: never write them back to the file
        public int SavedModeOverride = -1;          // while battery forces Eco, the file keeps the user's own mode

        static readonly string File_ = DataPaths.Resolve(Program.FileStem + ".state");

        public bool FirstRun;                       // no state file yet: first launch on this machine
        public int Ver;                             // version of the file this was read from; 0 = written before versioning
        public const int FileVer = 2;
        public static Settings Load() {
            var s = new Settings();
            try {
                string src = File_;
                if (!File.Exists(src)) {
                    string bak = File_ + ".bak";
                    if (File.Exists(bak)) { src = bak; Log.Write("settings load: recovering from backup"); }
                    else { s.FirstRun = true; return s; }
                }
                string rawText = File.ReadAllText(src);
                bool recovered = string.IsNullOrWhiteSpace(rawText) && src == File_ && File.Exists(File_ + ".bak");
                if (recovered) {
                    rawText = File.ReadAllText(File_ + ".bak");
                    Log.Write("settings load: main file empty, recovered from backup");
                }
                if (src == File_ && !recovered) s.lastSavedText = rawText;
                foreach (string raw in rawText.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None)) {
                    string line = raw.Trim();
                    int eq = line.IndexOf('=');
                    if (line.Length == 0 || line[0] == '#' || eq < 1) continue;
                    s.Apply(line.Substring(0, eq).Trim(), line.Substring(eq + 1).Trim());
                }
                s.Migrate();
            } catch (Exception ex) {
                Log.Write("settings load: " + ex.Message);
                try {
                    string bak = File_ + ".bak";
                    if (File.Exists(bak)) {
                        string rawBak = File.ReadAllText(bak);
                        foreach (string raw in rawBak.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None)) {
                            string line = raw.Trim();
                            int eq = line.IndexOf('=');
                            if (line.Length == 0 || line[0] == '#' || eq < 1) continue;
                            s.Apply(line.Substring(0, eq).Trim(), line.Substring(eq + 1).Trim());
                        }
                        s.Migrate();
                        Log.Write("settings load: recovered from backup after error");
                    }
                } catch { }
            }
            return s;
        }

        /// <summary>Carry an older file forward. A default that changes is invisible to anyone who already has a file:
        /// the old default is sitting in it as if they had chosen it. Each step here undoes exactly one such change.</summary>
        void Migrate() {
            if (Modes[0].Fan == FanMode.Manual) Modes[0].Fan = FanMode.Auto;
            // v1: the OMEN key defaulted to Cycle. It now opens the window (Shift+F11 cycles), so a file that never
            // saw the new default and still says Cycle is the old default, not a choice.
            if (Ver < 2 && Key == KeyAction.Cycle) { Key = KeyAction.Show; Log.Write("settings: OMEN key moved to the new default (open the window)"); }
            if (Ver != FileVer) { Ver = FileVer; Save(); }
        }

        /// <summary>Apply one key=value pair (used by Load and by the --set command-line override).</summary>
        public void Apply(string k, string v) {
            var s = this;
            try {
                // per-mode keys: M0.Fan=… M1.TdpOffset=… (M0 Quiet, M1 Balanced, M2 Performance, M3 Unleashed)
                if (k.Length > 3 && k[0] == 'M' && char.IsDigit(k[1]) && k[2] == '.') { int mi = k[1] - '0'; if (mi >= 0 && mi < 4) Modes[mi].Apply(k.Substring(3), v); return; }
                // un-prefixed keys apply to every mode (handy for hand edits and --set)
                if (k == "Fan" || k == "Fan1" || k == "Fan2" || k == "TdpOffset" || k == "Gpu" || k == "GpuAuto" || k == "Curve") { foreach (var m in Modes) m.Apply(k, v); return; }
                {
                    int n;
                    bool b;
                    switch (k) {
                        case "Ver": if (TryInt(v, out n)) s.Ver = n; break;
                        case "ModeIndex": if (TryInt(v, out n)) s.ModeIndex = Math.Max(0, Math.Min(3, n)); break;
                        case "EcoCool": if (bool.TryParse(v, out b)) s.EcoCool = b; break;
                        case "EmeConfirmed":
                        case "UnleashedConfirmed": if (bool.TryParse(v, out b)) s.EmeConfirmed = b; break;
                        case "Key": if (TryInt(v, out n)) s.Key = (KeyAction)Math.Max(0, Math.Min(3, n == 4 ? 1 : n)); break;
                        case "KeyId": if (TryInt(v, out n)) s.KeyId = (uint)n; break;
                        case "KeyData": if (TryInt(v, out n)) s.KeyData = (uint)n; break;
                        case "SuppressOgh": if (bool.TryParse(v, out b)) s.SuppressOgh = b; break;
                        case "Hotkeys": if (bool.TryParse(v, out b)) s.Hotkeys = b; break;
                        case "EcoOnBattery": if (bool.TryParse(v, out b)) s.EcoOnBattery = b; break;
                        case "SyncWinPower": if (bool.TryParse(v, out b)) s.SyncWinPower = b; break;
                        case "HeartbeatSec": if (TryInt(v, out n)) s.HeartbeatSec = Math.Max(10, Math.Min(110, n)); break;
                        case "MaxBackWhenCool": if (bool.TryParse(v, out b)) s.MaxBackWhenCool = b; break;
                        case "MaxStopAfterMin": if (TryInt(v, out n)) s.MaxStopAfterMin = Math.Max(0, Math.Min(240, n)); break;
                        case "ManualLinked": if (bool.TryParse(v, out b)) s.ManualLinked = b; break;
                        case "UpdateChecked": { long l; if (long.TryParse(v, out l)) s.UpdateChecked = l; break; }
                        case "CheckedFrom": s.CheckedFrom = v; break;
                        case "PollMs": { int pm; if (int.TryParse(v, out pm) && pm >= 500 && pm <= 5000) s.PollMs = pm; break; }
                        case "TookWinLighting": if (bool.TryParse(v, out b)) s.TookWinLighting = b; break;
                        case "TookWinBarLighting": if (bool.TryParse(v, out b)) s.TookWinBarLighting = b; break;
                        case "BarLight": if (TryInt(v, out n)) s.BarLight = Math.Max(-1, Math.Min(2, n)); break;
                        case "BarColors": s.BarColors = v; break;
                        case "BarLevel": if (TryInt(v, out n)) s.BarLevel = Math.Max(0, Math.Min(200, n)); break;
                        case "BarEffect": if (TryInt(v, out n)) s.BarEffect = Math.Max(0, Math.Min(4, n)); break;
                        case "BarSpeed": if (TryInt(v, out n)) s.BarSpeed = Math.Max(1, Math.Min(5, n)); break;
                        case "BarEffectZones": s.BarEffectZones = v; break;
                        case "PerKeyReset": if (bool.TryParse(v, out b)) s.PerKeyReset = b; break;
                        case "FanBeforeMax": if (TryInt(v, out n)) s.FanBeforeMax = Math.Max(0, Math.Min(3, n)); break;
                        case "LatestVersion": s.LatestVersion = v.Length > 24 ? v.Substring(0, 24) : v; break;
                        case "WinX": if (TryInt(v, out n)) s.WinX = n; break;
                        case "WinY": if (TryInt(v, out n)) s.WinY = n; break;
                        case "OverlayAllStats": if (bool.TryParse(v, out b)) s.OverlayAllStats = b; break;
                        case "OverlayProfiles": if (v.Length <= 65536) s.OverlayProfiles = v; break;
                        case "OverlayShow": if (bool.TryParse(v, out b)) s.OverlayShow = b; break;
                        case "OverlayPin": if (bool.TryParse(v, out b)) s.OverlayPin = b; break;
                        case "OverlayX": if (TryInt(v, out n)) s.OverlayX = n; break;
                        case "OverlayY": if (TryInt(v, out n)) s.OverlayY = n; break;
                        case "StartHidden": if (bool.TryParse(v, out b)) s.StartHidden = b; break;
                        case "Name": s.Name = v.Length > 24 ? v.Substring(0, 24) : v; break;
                        case "Light": if (TryInt(v, out n)) s.Light = Math.Max(-1, Math.Min(2, n)); break;
                        case "LightColors": s.LightColors = v; break;
                        case "LightLevel": if (TryInt(v, out n)) s.LightLevel = Math.Max(0, Math.Min(200, n)); break;
                        case "LightLayers": s.LightLayers = v; break;
                        case "LightEffect":
                            if (v == "Custom") s.LightEffect = 5;
                            else if (TryInt(v, out n)) s.LightEffect = Math.Max(0, Math.Min(5, n));
                            break;
                        case "LightSpeed": if (TryInt(v, out n)) s.LightSpeed = Math.Max(1, Math.Min(5, n)); break;
                        case "LightEffectZones": s.LightEffectZones = v; break;
                        case "DiskLogging": if (bool.TryParse(v, out b)) DiskLogging = b; break;
                        case "ReduceAnimationsAt60": if (bool.TryParse(v, out b)) ReduceAnimationsAt60 = b; break;
                        case "RefreshHz": if (TryInt(v, out n)) s.RefreshHz = Math.Max(0, Math.Min(500, n)); break;
                        case "LowHzOnBattery": if (bool.TryParse(v, out b)) s.LowHzOnBattery = b; break;
                        case "TrayTemp": if (bool.TryParse(v, out b)) s.TrayTemp = b; break;
                        case "Guard": if (bool.TryParse(v, out b)) s.Guard = b; break;
                        case "CleanExit": if (bool.TryParse(v, out b)) s.CleanExit = b; break;
                        case "AllowUnverifiedWrites": if (bool.TryParse(v, out b)) s.AllowUnverifiedWrites = b; break;
                        case "ExtremeFanConfirmed": if (bool.TryParse(v, out b)) s.ExtremeFanConfirmed = b; break;
                        case "UpdateOnLaunch": if (bool.TryParse(v, out b)) s.UpdateOnLaunch = b; break;
                        case "KeyCommand": s.KeyCommand = v; break;
                        case "KeyRemapEnabled": if (bool.TryParse(v, out b)) s.KeyRemapEnabled = b; break;
                        case "KeyRemaps": s.KeyRemaps = v; break;
                        case "PerKeyColors": s.PerKeyColors = v; break;
                    }
                }
            } catch (Exception ex) { Log.Write("settings apply " + k + ": " + ex.Message); }
        }

        internal static bool TryInt(string v, out int n) {
            if (v.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) return int.TryParse(v.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out n);
            return int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n);
        }

        static readonly object saveSync = new object();
        string lastSavedText;
        /// <summary>Remove the settings file. Only the reset uses this: it has just undone everything the file
        /// described, and leaving it would put all of it back the moment anything ran again.</summary>
        public void Delete() {
            NoPersist = true;
            lastSavedText = null;
            lock (saveSync) {
                try {
                    File.Delete(File_ + ".bak");
                    File.Delete(File_);
                } catch (Exception ex) { Log.Write("settings reset: " + ex.Message); }
            }
        }

        public void Save() {
            if (NoPersist) return;
            try {
                lock (saveSync) { if (!NoPersist) WriteFile(); }
            } catch (Exception ex) { Log.Write("save settings: " + ex.Message); }
        }
        void WriteFile() {
            {
                var sb = new StringBuilder();
                sb.AppendLine("# " + Program.AppName + " settings (edited by the app; safe to hand-edit while it is closed)");
                sb.AppendLine("Ver=" + FileVer);
                sb.AppendLine("ModeIndex=" + (SavedModeOverride >= 0 ? SavedModeOverride : ModeIndex));
                sb.AppendLine("EcoCool=" + EcoCool);
                sb.AppendLine("# per-mode profiles: M0 = Quiet, M1 = Balanced, M2 = Performance, M3 = Unleashed");
                for (int i = 0; i < 4; i++) Modes[i].Write(sb, "M" + i + ".");
                sb.AppendLine("UnleashedConfirmed=" + EmeConfirmed);
                sb.AppendLine("Key=" + (int)Key);
                sb.AppendLine("KeyId=" + KeyId);
                sb.AppendLine("KeyData=" + KeyData);
                sb.AppendLine("SuppressOgh=" + SuppressOgh);
                sb.AppendLine("Hotkeys=" + Hotkeys);
                sb.AppendLine("EcoOnBattery=" + EcoOnBattery);
                sb.AppendLine("SyncWinPower=" + SyncWinPower);
                sb.AppendLine("HeartbeatSec=" + HeartbeatSec);
                sb.AppendLine("Light=" + Light);
                sb.AppendLine("LightColors=" + LightColors);
                sb.AppendLine("LightLevel=" + LightLevel);
                // Older builds clamp numeric 5 to Screen Sync. A named mode falls back to Static.
                sb.AppendLine("LightEffect=" + (LightEffect == 5 ? "Custom" : LightEffect.ToString(CultureInfo.InvariantCulture)));
                sb.AppendLine("LightLayers=" + LightLayers);
                sb.AppendLine("LightSpeed=" + LightSpeed);
                sb.AppendLine("LightEffectZones=" + LightEffectZones);
                sb.AppendLine("DiskLogging=" + DiskLogging);
                sb.AppendLine("ReduceAnimationsAt60=" + ReduceAnimationsAt60);
                sb.AppendLine("RefreshHz=" + RefreshHz);
                sb.AppendLine("LowHzOnBattery=" + LowHzOnBattery);
                sb.AppendLine("TrayTemp=" + TrayTemp);
                sb.AppendLine("KeyCommand=" + KeyCommand);
                sb.AppendLine("Guard=" + Guard);
                sb.AppendLine("CleanExit=" + CleanExit);
                sb.AppendLine("AllowUnverifiedWrites=" + AllowUnverifiedWrites);
                sb.AppendLine("ExtremeFanConfirmed=" + ExtremeFanConfirmed);
                sb.AppendLine("UpdateOnLaunch=" + UpdateOnLaunch);
                sb.AppendLine("KeyRemapEnabled=" + KeyRemapEnabled);
                sb.AppendLine("KeyRemaps=" + KeyRemaps);
                sb.AppendLine("PerKeyColors=" + PerKeyColors);
                sb.AppendLine("MaxBackWhenCool=" + MaxBackWhenCool);
                sb.AppendLine("MaxStopAfterMin=" + MaxStopAfterMin);
                sb.AppendLine("ManualLinked=" + ManualLinked);
                sb.AppendLine("UpdateChecked=" + UpdateChecked);
                sb.AppendLine("LatestVersion=" + LatestVersion);
                sb.AppendLine("CheckedFrom=" + CheckedFrom);
                sb.AppendLine("PollMs=" + PollMs);
                sb.AppendLine("TookWinLighting=" + TookWinLighting);
                sb.AppendLine("TookWinBarLighting=" + TookWinBarLighting);
                sb.AppendLine("BarLight=" + BarLight);
                sb.AppendLine("BarColors=" + BarColors);
                sb.AppendLine("BarLevel=" + BarLevel);
                sb.AppendLine("BarEffect=" + BarEffect);
                sb.AppendLine("BarSpeed=" + BarSpeed);
                sb.AppendLine("BarEffectZones=" + BarEffectZones);
                sb.AppendLine("PerKeyReset=" + PerKeyReset);
                sb.AppendLine("FanBeforeMax=" + FanBeforeMax);
                sb.AppendLine("WinX=" + WinX);
                sb.AppendLine("WinY=" + WinY);
                sb.AppendLine("OverlayAllStats=" + OverlayAllStats);
                if (OverlayProfiles.Length != 0) sb.AppendLine("OverlayProfiles=" + OverlayProfiles);
                sb.AppendLine("OverlayShow=" + OverlayShow);
                sb.AppendLine("OverlayPin=" + OverlayPin);
                sb.AppendLine("OverlayX=" + OverlayX);
                sb.AppendLine("OverlayY=" + OverlayY);
                sb.AppendLine("StartHidden=" + StartHidden);
                sb.AppendLine("# Name=   (optional: a different display name for the window and tray; no rebuild needed)");
                if (!string.IsNullOrEmpty(Name)) sb.AppendLine("Name=" + Name);
                string text = sb.ToString();
                if (string.Equals(text, lastSavedText, StringComparison.Ordinal) && File.Exists(File_)) return;
                string dir = Path.GetDirectoryName(File_);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                string tmp = File_ + ".tmp";
                File.WriteAllText(tmp, text);
                if (File.Exists(File_)) File.Replace(tmp, File_, new FileInfo(File_).Length == 0 ? null : File_ + ".bak", true);
                else File.Move(tmp, File_);
                lastSavedText = text;
            }
        }
    }

    public sealed class Engine : IDisposable {
        public readonly IHardware Hw;
        public readonly Settings S;
        public SystemInfo Info = new SystemInfo();
        public int FanCount = -1;
        public bool BiosOk;
        public string LastError = "";
        public DateTime LastHeartbeat = DateTime.MinValue;
        public volatile bool Learning;
        public uint LastEventId, LastEventData;
        public DateTime LastEventTime = DateTime.MinValue;

        public event Action StateChanged;                 // any setting applied (may fire on a worker thread)
        public event Action<string, bool> Toast;          // (message, isError)
        public event Action<KeyAction> KeyPressed;        // OMEN key matched
        public event Action<uint, uint> AnyKeyEvent;      // every hpqBEvnt
        public event Action<Rgb[]> FrameChanged;           // an effect frame was written to the keyboard (worker thread)
        public event Action<Rgb[]> BarFrameChanged;        // an effect frame was written to the light bar (worker thread)

        public static readonly string[] ModeNames = { "Quiet", "Balanced", "Performance", "Unleashed" };
        public byte[] ModeBytes { get { return new byte[] { S.EcoCool ? P.ModeCool : P.ModeEco, P.ModeBalanced, P.ModePerformance, P.ModePerformance }; } }
        // Sensor state can change before the power notification. Track the last
        // applied transition separately so a sample cannot consume the event.
        bool appliedBattery;
        public volatile bool OnBattery;
        public bool IsEme { get { return ModeIndex == 3; } }

        // ---------- platform ----------
        public PlatformProfile P = new PlatformProfile { Name = "(detecting)", Boards = new string[0] };   // replaced by Init
        public string Board = "", Model = "";
        public bool Supported;                              // false = unknown board: read-only, no BIOS writes
        public bool Generic;                                // true = profile built at run time from the firmware (unverified model)
        public int GpuMode = -1;                            // graphics mode the firmware reports (0 Hybrid, 1 Discrete, 2 Optimus, 3 iGPU only), -1 unknown
        public int GpuModePending = -1;                     // mode written this session, live after a restart
        public static readonly string[] GpuModeNames = { "Hybrid", "Discrete", "Advanced Optimus", "iGPU only" };
        /// <summary>Modes the firmware offers (system-design byte 7): 1 iGPU only, 2 Hybrid, 4 Discrete, 8 Advanced Optimus.</summary>
        bool graphicsReadable;
        public bool GpuModeOffered(int mode) {
            if (!graphicsReadable && !Hw.IsDemo) return false;
            int bit = mode == 3 ? 1 : mode == 0 ? 2 : mode == 1 ? 4 : 8;
            return (Info.GpuModes & bit) != 0;
        }
        public ILighting Light;                             // null = this keyboard has no controllable lighting (or read-only board)
        public Rgb[] LightColors = new Rgb[0];              // what the app believes the zones show
        public ILighting LightBar;                          // null = no chassis/front HID light bar detected
        public Rgb[] BarColors = new Rgb[0];                // left-to-right colors on the light bar
        public bool ReadOnly { get { return !Supported && !Hw.IsDemo; } }
        public bool UnverifiedBoardCanOptIn { get; private set; }
        public void EnableUnverifiedWrites() {
            S.AllowUnverifiedWrites = true;
            S.Save();
            Supported = true;
            UnverifiedBoardCanOptIn = false;
            Log.Write("USER OPT-IN: enabled experimental firmware writes on unverified board '" + Board + "'");
            ApplyAll(true);
            Changed();
        }

        int cachedHwFanTop = -2;
        public int HardwareFanTableMax {
            get {
                if (cachedHwFanTop == -2) {
                    try { cachedHwFanTop = Hw.GetFanTableMax(); }
                    catch { cachedHwFanTop = -1; }
                }
                return cachedHwFanTop > 0 ? cachedHwFanTop : (P != null && P.Curve != null ? P.Curve.Ceiling : 46);
            }
        }
        public bool Supports5700Rpm { get { return true; } }
        int guardBusy, hotCheckQueued, restartQueued;
        Sensors boundSensors;
        bool cpuTempEverValid, gpuTempEverValid;
        DateTime lastCpuTempValidAt = DateTime.MinValue, lastGpuTempValidAt = DateTime.MinValue;
        DateTime engineStartAt = DateTime.Now;
        bool missingSensorWarned, sensorFailSafeActive;
        int fanReadFailCount;
        public string CpuTempSource = "";
        public void BindSensors(Sensors s) {
            if (boundSensors != null) {
                boundSensors.Updated -= OnSensorUpdate;
                boundSensors.BiosTempFallback = null;
            }
            lock (temperatureSync) {
                boundSensors = s;
                gapDeadline = 0;
            }
            if (boundSensors != null) {
                boundSensors.BiosTempFallback = delegate {
                    if (Hw == null || !BiosOk || Hw.IsDemo) return double.NaN;
                    int t = Hw.GetMaxTemperature();
                    return t > 0 ? (double)t : double.NaN;
                };
                boundSensors.Updated += OnSensorUpdate;
            }
        }
        readonly object temperatureSync = new object();
        // Only fixed event names enter the export. Never enqueue messages from providers.
        internal enum HealthEvent { CpuAvailable, CpuLost, GpuAvailable, GpuLost,
            FanRequestAccepted, FanRequestFailed, FanFeedbackMissing, FanFeedbackRestored,
            GuardEntered, GuardReleased, EmergencyEntered, EmergencyReleased }
        readonly Queue<string> healthEvents = new Queue<string>();
        internal void RecordHealth(HealthEvent item) {
            lock (healthEvents) {
                if (healthEvents.Count == 24) healthEvents.Dequeue();
                healthEvents.Enqueue(DateTime.UtcNow.ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture) + " UTC  " + item);
            }
        }
        internal string[] HealthEvents() { lock (healthEvents) return healthEvents.ToArray(); }
        internal bool ModeRejected { get { return modeRefused; } }
        internal bool CanReadFans { get { return !stopping && BiosOk && !ReadOnly && FanCount > 0; } }
        internal static bool CurrentCpu(double value, DateTime read, DateTime now) {
            return value >= 10 && value <= 125 && read <= now && (now - read).TotalSeconds <= 15;
        }
        DateTime cpuRead, gpuRead;
        double boardTemp = double.NaN;
        void ReadControlTemperatures(out double cpu, out double gpu) {
            lock (temperatureSync) {
                DateTime now = DateTime.UtcNow;
                cpu = CpuTemp;
                gpu = GpuTemp;
                if (!(cpu >= 10 && cpu <= 125) || (boundSensors != null &&
                    !CurrentCpu(cpu, cpuRead, now))) cpu = double.NaN;
                if (!(gpu > 0 && gpu < 130) || (boundSensors != null &&
                    (boundSensors.SkipGpu || !Sensors.FreshGpu(gpuRead, now)))) gpu = double.NaN;
            }
        }
        bool ReadFanTemperatures(out double cpu, out double gpu) {
            lock (temperatureSync) {
                ReadControlTemperatures(out cpu, out gpu);
                return IsDirectCpuSource(CpuTempSource);
            }
        }
        // Only delay a restart of already stopped fans. Keep the actual
        // readings and timestamps untouched for the display and Thermal Guard.
        long gapDeadline;
        bool BriefFanGap() {
            lock (temperatureSync) {
                return gapDeadline != 0 && Stopwatch.GetTimestamp() < gapDeadline &&
                    boundSensors != null && !boundSensors.SkipGpu && (QuietAuto || ExplicitOmenStop) &&
                    curLevel1 == 0 && curLevel2 == 0;
            }
        }
        void CheckFanGap(SensorSnapshot snap) {
            if (stopping || boundSensors == null || boundSensors.SkipGpu || curLevel1 != 0 || curLevel2 != 0 ||
                (!QuietAuto && !ExplicitOmenStop) || snap.CpuTemp >= QuietRestart || snap.GpuTemp >= QuietRestart ||
                snap.BoardTemp >= QuietRestart || (!double.IsNaN(snap.CpuTemp) && !double.IsNaN(snap.GpuTemp))) {
                gapDeadline = 0;
                return;
            }
            if (gapDeadline != 0) return; // repeated misses cannot extend the window
            DateTime now = DateTime.UtcNow;
            double cpu, gpu;
            if (!ReadFanTemperatures(out cpu, out gpu) || !(cpu < QuietRestart && gpu < QuietRestart) ||
                (now - cpuRead).TotalSeconds > 6 || (now - gpuRead).TotalSeconds > 6) return;
            gapDeadline = Stopwatch.GetTimestamp() + Stopwatch.Frequency * 5 / 2;
            // Reuse the fan timer so a stalled sensor worker cannot postpone restart.
            try { if (fanTimer != null) fanTimer.Change(2550, 5000); }
            catch (ObjectDisposedException) { gapDeadline = 0; }
        }
        void OnSensorUpdate(SensorSnapshot snap) {
            lock (temperatureSync) {
                if ((cpuRead == DateTime.MinValue) != (snap.CpuRead == DateTime.MinValue))
                    RecordHealth(snap.CpuRead == DateTime.MinValue ? HealthEvent.CpuLost : HealthEvent.CpuAvailable);
                if ((gpuRead == DateTime.MinValue) != (snap.GpuRead == DateTime.MinValue))
                    RecordHealth(snap.GpuRead == DateTime.MinValue ? HealthEvent.GpuLost : HealthEvent.GpuAvailable);
                CheckFanGap(snap);
                boardTemp = snap.BoardTemp;
                cpuRead = snap.CpuRead;
                gpuRead = snap.GpuRead;
                CpuTemp = snap.CpuTemp;
                CpuTempSource = snap.CpuTempSource ?? "";
                GpuTemp = snap.GpuTemp;
            }
            if (OnBattery != snap.OnBattery) {
                if (snap.OnBattery || Hw.IsDemo) OnBattery = snap.OnBattery; // only restore AC limits after the OS confirms AC
                if (!Hw.IsDemo && !stopping) Post(RefreshPowerSource);
            }
            // React to a hot sample without waiting for the ten-second watchdog.
            if (!stopping && S.Guard && !Hw.IsDemo && BiosOk && !ReadOnly &&
                !GuardActive && !Emergency71Active && P != null &&
                (snap.CpuTemp >= (ModeIndex == 0 ? GuardLimits.QuietEmergencyCpu : P.Guard.CpuHot)
                    || snap.GpuTemp >= P.Guard.GpuHot) && Interlocked.CompareExchange(ref hotCheckQueued, 1, 0) == 0)
                Post(delegate { try { GuardTick(); } finally { Interlocked.Exchange(ref hotCheckQueued, 0); } });

            // Don't wait for a 5 s fan tick if a stopped fan needs to restart.
            if (!stopping && !Hw.IsDemo && BiosOk && !ReadOnly && !GuardActive && !Emergency71Active &&
                NeedsFanRestart() && Interlocked.CompareExchange(ref restartQueued, 1, 0) == 0) {
                Post(delegate {
                    try {
                        lock (applySync) {
                            if (!stopping && NeedsFanRestart()) FanTick();
                        }
                    } finally { Interlocked.Exchange(ref restartQueued, 0); }
                });
            }
        }

        ManagementEventWatcher watcher;
        System.Threading.Timer heartbeat;
        DateTime lastKey = DateTime.MinValue;
        readonly object applySync = new object();
        bool ecoForcedByBattery;
        int modeBeforeBattery = 1;

        public Engine(IHardware hw, Settings s) { Hw = hw; S = s; }

        public int ModeIndex { get { return Math.Max(0, Math.Min(3, S.ModeIndex)); } }
        public byte ModeByte { get { return ModeBytes[ModeIndex]; } }
        public string ModeName { get { return ModeNames[ModeIndex]; } }
        public int BaseTdp { get { return Info.Valid && Info.DefaultConcurrentTdp > 0 ? Info.DefaultConcurrentTdp : P.TdpBase; } }
        public int MaxOffset { get { return P.TdpGainMax; } }
        public int CurrentTdp { get { return BaseTdp + Math.Max(0, Math.Min(MaxOffset, S.TdpOffset)); } }   // clamped here too: the file is hand-editable
        public uint KeyId { get { return S.KeyId != 0 ? S.KeyId : P.KeyEventId; } }       // learned value wins, else the profile's
        public uint KeyData { get { return S.KeyId != 0 ? S.KeyData : P.KeyEventData; } }
        public GpuLevel EffectiveGpu { get { return S.GpuAuto ? GpuForMode(ModeIndex) : S.Gpu; } }
        public static GpuLevel GpuForMode(int modeIndex) { return modeIndex == 0 ? GpuLevel.Base : modeIndex == 1 ? GpuLevel.Boost : GpuLevel.Max; }

        // ---------- lifecycle ----------
        public DateTime LastUpdateCheck { get { return S.UpdateChecked == 0 ? DateTime.MinValue : new DateTime(S.UpdateChecked); } }
        public string LatestVersion { get { return S.LatestVersion; } }
        public bool UpdateAvailable { get { return Update.Newer(S.LatestVersion, Program.Version); } }
        /// <summary>Ask GitHub for the newest release tag. force = the user pressed the button; otherwise at most once a day.</summary>
        public void CheckForUpdate(bool force) {
            // A cached answer belongs to the build that fetched it. Version numbers do not only go up: this one
            // went 1.2 -> 1.0 when it was renumbered for release, so a tag cached by an older build compares as
            // newer than anything we could actually offer and the update badge never clears. If the running build
            // is not the one that did the check, the cache is stale by definition and the day's wait is skipped.
            bool otherBuild = S.CheckedFrom != Program.Version;
            if (!force && !otherBuild && S.UpdateChecked != 0 && (DateTime.Now - LastUpdateCheck).TotalHours < 24) return;
            Release rel = Update.Latest();
            string tag = rel == null ? null : rel.Tag;
            S.UpdateChecked = DateTime.Now.Ticks;
            // Only a check that actually reached GitHub may claim the cache for this build. Stamping it on a
            // failed fetch spends the new-build recheck on nothing and leaves a stale tag for another day.
            if (tag != null) { S.LatestVersion = tag; S.CheckedFrom = Program.Version; }
            S.Save();
            if (force) Say(tag == null ? "Update check failed" : Update.Newer(tag, Program.Version) ? "Version " + tag + " is available" : "OMI is up to date");
            Changed();
            // Fetch it now rather than when the owner asks. This runs on a background thread already, and the
            // point of doing it here is that "restart to update" is offered only once there is something on disk
            // to restart into: a button that begins a download after it is pressed can fail after the promise.
            // Compare against what is already staged, not merely whether something is. Testing for presence meant
            // that once 1.0.6 was waiting, 1.0.7 was never fetched and the row went on offering the older build.
            // Gated on the switch as well: it promises a background download, so turning it off has to stop one,
            // and a forced check from an owner who opted out should still only tell them.
            string have = Staged ?? Program.Version;
            if (rel != null && S.UpdateOnLaunch && Update.Newer(rel.Tag, have) && Update.Stage(rel)) { RefreshStaged(); Changed(); }
        }
        volatile string staged;
        /// <summary>The version downloaded and waiting to go in, or null. Read from the field: the UI asks on
        /// every refresh and the answer costs a file open.</summary>
        public string Staged { get { return staged; } }
        public void RefreshStaged() { staged = Update.Staged(); }
        /// <summary>Put the staged build in place and hand over to it. The window exits straight after.</summary>
        public bool StartUpdate(out string error) { return Update.Swap(out error); }

        /// <summary>Explicit user-initiated download & staging of latest release for in-app update.</summary>
        public bool DownloadAndStageUpdate(out string error) {
            error = "";
            Release rel = Update.Latest();
            if (rel == null) { error = "Could not reach GitHub releases"; return false; }
            S.UpdateChecked = DateTime.Now.Ticks;
            S.LatestVersion = rel.Tag;
            S.CheckedFrom = Program.Version;
            S.Save();
            if (!Update.Newer(rel.Tag, Staged ?? Program.Version)) {
                Changed();
                return true;
            }
            if (Update.Stage(rel)) {
                RefreshStaged();
                Say("Update " + rel.Tag + " ready — click Restart to install");
                Changed();
                return true;
            }
            error = string.IsNullOrEmpty(Update.LastError) ? "Could not stage update package" : Update.LastError;
            Changed();
            return false;
        }

        public void Init() { Init(true); }

        /// <summary>apply=false detects the board and the keyboard and stops there. Used by the support report,
        /// which must not kill the vendor app, move the refresh rate, write a mode byte or start a fan timer --
        /// and which can run while another Ohman is already doing all four.</summary>
        public void Init(bool apply) {
            RefreshStaged();        // a build downloaded in an earlier session is still there to be offered
            try { OnBattery = NativePower.IsOnBattery(); } catch { }
            Board = Platforms.ReadBoard();
            Model = Platforms.ReadModel();
            var prof = Platforms.Find(Board);
            Supported = prof != null || Hw.IsDemo;
            if (prof != null) P = prof;
            Log.Write("platform: model='" + Model + "' board='" + Board + "' -> " + (prof != null ? prof.Name : "no verified profile"));
            try {
                bool hwResponds = false;
                // The fan table (0x2F) is not in every firmware's command set: probe each opcode independently so a
                // board that lacks 0x2F or 0x28 still works for modes, fans, or lighting.
                try { FanCount = Hw.GetFanCountPassive(); if (FanCount >= 0) hwResponds = true; }   // never the 0x10 query here: it is the keep-alive trigger
                catch (Exception ex) { FanCount = -1; Log.Write("no fan table (" + ex.Message + "): fan readout unavailable"); }
                try { Info = Hw.GetSystemInfo(); if (Info.Valid) hwResponds = true; }
                catch (Exception ex) { Info = new SystemInfo(); Log.Write("system data (0x28) unavailable: " + ex.Message); }
                if (FanCount <= 0 && !Hw.IsDemo) {
                    try { var lv = Hw.GetFanLevels(); if (lv != null && lv.Length > 0 && lv[0] >= 0) { FanCount = (lv.Length > 1 && lv[1] >= 0) ? 2 : 1; hwResponds = true; } } catch { }
                }
                if (!hwResponds && !Hw.IsDemo) {
                    try { Hw.GetMaxFan(); hwResponds = true; } catch { }
                    if (!hwResponds) try { if (Hw.GetTemperature() > 0) hwResponds = true; } catch { }
                }
                BiosOk = Hw.IsDemo || hwResponds || Info.Valid;
                if (!Info.Valid) Log.Write("no system data (0x28): adapting via runtime probing");
                if (Supported && !Hw.IsDemo && Info.Valid && Info.ThermalPolicy != P.ThermalPolicy) {
                    Log.Write("thermal policy v" + Info.ThermalPolicy + " differs from static profile (v" + P.ThermalPolicy + "); switching to adaptive firmware profile");
                    prof = null;
                }
                if (prof == null && (!Hw.IsDemo || Platforms.BoardOverride != null)) {
                    // Build a compatible profile from firmware data, model family, and runtime probes
                    var g = Platforms.Generic(Board, Model, Info, hwResponds);
                    if (g != null) {
                        try { Hw.GetGpuPower(); g.HasGpuPower = true; } catch (Exception ex) { Log.Write("generic: no GPU power control (" + ex.Message + ")"); }
                        try {
                            int top = Hw.GetFanTableMax();
                            if (top >= 90) {
                                g.RpmPerLevel = 0;
                                g.Curve.Rescale(top);
                            } else if (top > g.Curve.Ceiling) {
                                g.Curve.Rescale(top);
                            }
                        } catch { }
                        P = g;
                        bool knownFam = Platforms.IsKnownFamily(Board, Model);
                        if (!knownFam && !S.AllowUnverifiedWrites) {
                            Supported = false;
                            UnverifiedBoardCanOptIn = hwResponds;
                            Log.Write("unverified board '" + Board + "': defaulting to read-only monitoring (opt-in required to enable writes)");
                        } else {
                            Supported = true;
                            if (!knownFam) Log.Write("unverified board '" + Board + "': writes enabled via user opt-in");
                        }
                        Generic = true;
                        Log.Write("adaptive profile: " + g.Notes + " · modes " + g.ModeEco.ToString("X2") + "/" + g.ModeBalanced.ToString("X2") + "/" + g.ModePerformance.ToString("X2") + " · powerGain=" + g.HasPowerGain + " (base " + g.TdpBase + " W) · gpuPower=" + g.HasGpuPower + " · fan ceiling " + g.Curve.Ceiling + (g.RpmPerLevel == 0 ? "%" : " (x" + g.RpmPerLevel + " rpm)"));
                    } else Log.Write("adaptive profile not possible (no hpqBIntM OMEN/Victus match); read-only");
                }
                // Byte 7 advertises which graphics modes exist, but 8BC2 advertises them and then refuses 0x52
                // both ways: rc 3 reading, rc 6 writing. Its owner could pick a mode and nothing happened, so a
                // firmware that will not say which mode it is in does not get to be asked to change it.
                try { GpuMode = Hw.GetGpuMode(); graphicsReadable = true; }
                catch (Exception ex) { Log.Write("graphics mode read: " + ex.Message + " - graphics switching not offered"); }
                Log.Write("BIOS ok: fans=" + FanCount + " policy=v" + Info.ThermalPolicy + " swFan=" + Info.SwFanControl + " defPL4=" + Info.DefaultPl4 + "W baseTdp=" + Info.DefaultConcurrentTdp + "W raw=" + Info.Hex + (Hw.IsDemo ? " (DEMO)" : ""));
                Log.Write("opcodes enabled: readOnly=" + ReadOnly + " 0x1A=" + (!modeRefused && !ReadOnly) + " 0x21/0x22=" + (P.HasGpuPower && !ReadOnly) + " 0x28=" + Info.Valid + " 0x29=" + PowerGainAvailable + " 0x2E/0x27=" + (!ReadOnly && FanCount > 0) + " 0x2F=" + (FanCount >= 0) + " 0x52=" + graphicsReadable);
            } catch (Exception ex) { BiosOk = false; LastError = ex.Message; Log.Write("BIOS self-test FAILED: " + ex.Message); }
            // Everything above only looked. Everything below changes the machine, and the support report wants the
            // first half without the second: it must describe this laptop, not reconfigure it.
            if (!apply) { InitLight(); Log.Write("probe only: nothing was applied"); return; }
            if (!S.CleanExit && BiosOk && !Hw.IsDemo && !ReadOnly) {
                Log.Write("previous run did not exit cleanly; restoring OEM defaults first");
                RestoreOemDefaults(true);
            }
            if (!S.NoPersist) { S.CleanExit = false; S.Save(); }
            // take the key over only where we can also take over the fans; on an unknown board OGH stays in charge
            if (S.SuppressOgh && !Hw.IsDemo && Supported) { KillOgh(); new Thread(delegate() { SetOghTasks(true); }) { IsBackground = true }.Start(); }
            if (S.EcoOnBattery && OnBattery && ModeIndex != 0) { ecoForcedByBattery = true; modeBeforeBattery = ModeIndex; S.SavedModeOverride = modeBeforeBattery; S.ModeIndex = 0; Log.Write("on battery at start: Eco (user mode " + ModeNames[modeBeforeBattery] + " kept)"); }
            // a mode's custom curve starts as this model's own curve; before the profile is known there is nothing to copy
            foreach (var m in S.Modes) {
                if (m.CurveLevels == null) m.CurveLevels = VendorCurveAt(false);
                if (m.GpuCurveLevels == null) m.GpuCurveLevels = VendorCurveAt(true);
            }
            InitLight();
            appliedBattery = OnBattery;
            ApplyRefreshRate(OnBattery);
            NoteFanMode(S.Fan);
            ApplyAll(false);
            StartKeyWatcher();
            heartbeat = new System.Threading.Timer(delegate { Heartbeat(); }, null, S.HeartbeatSec * 1000, S.HeartbeatSec * 1000);
            guard = new System.Threading.Timer(delegate { GuardTick(); }, null, GuardLimits.GuardIntervalMs, GuardLimits.GuardIntervalMs);
            fanTimer = new System.Threading.Timer(delegate { FanTick(); }, null, 5000, 5000);
        }

        System.Threading.Timer fanTimer;
        // ---------- max fan: a session with a length, and two ways to end by itself ----------
        public const int ExtremeFanMaxMinutes = 20;
        DateTime maxSince = DateTime.MinValue, maxCoolSince = DateTime.MinValue;
        DateTime extremeSince = DateTime.MinValue, extremeCoolSince = DateTime.MinValue;
        string maxStopReason = "";
        public int MaxMinutes { get { return maxSince == DateTime.MinValue ? 0 : (int)(DateTime.Now - maxSince).TotalMinutes; } }
        public TimeSpan MaxLeft {
            get {
                if (S.MaxStopAfterMin <= 0 || maxSince == DateTime.MinValue) return TimeSpan.Zero;
                var left = TimeSpan.FromMinutes(S.MaxStopAfterMin) - (DateTime.Now - maxSince);
                return left > TimeSpan.Zero ? left : TimeSpan.Zero;
            }
        }
        /// <summary>The max-fan session starts wherever the fans actually go to maximum: an explicit choice, a mode whose
        /// remembered setting is Max, or a restored setting at startup. Otherwise "stop after" would never fire for those.</summary>
        void NoteFanMode(FanMode mode) {
            if (mode == FanMode.Max) { if (maxSince == DateTime.MinValue) { maxSince = DateTime.Now; maxCoolSince = DateTime.MinValue; } }
            else { maxSince = DateTime.MinValue; maxCoolSince = DateTime.MinValue; }
            if (mode == FanMode.Turbo6200 || (mode == FanMode.Manual && (S.Fan1 > 48 || S.Fan2 > 48))) {
                if (extremeSince == DateTime.MinValue) { extremeSince = DateTime.Now; extremeCoolSince = DateTime.MinValue; }
            } else {
                extremeSince = DateTime.MinValue; extremeCoolSince = DateTime.MinValue;
            }
        }
        /// <summary>True when the max-fan session has run its course: the chips are cool again, or the timer expired.</summary>
        bool MaxShouldStop() {
            if (maxSince == DateTime.MinValue) return false;
            if (S.MaxStopAfterMin > 0 && (DateTime.Now - maxSince).TotalMinutes >= S.MaxStopAfterMin) { maxStopReason = S.MaxStopAfterMin + " min elapsed"; return true; }
            if (!S.MaxBackWhenCool) { maxCoolSince = DateTime.MinValue; return false; }
            double t = CoolingTemperature();
            if (double.IsNaN(t) || t >= P.Guard.MaxFanCoolBelow) { maxCoolSince = DateTime.MinValue; return false; }
            if (maxCoolSince == DateTime.MinValue) { maxCoolSince = DateTime.Now; return false; }
            if ((DateTime.Now - maxCoolSince).TotalSeconds < P.Guard.MaxFanCoolSeconds) return false;
            maxStopReason = "below " + P.Guard.MaxFanCoolBelow + "° for " + (P.Guard.MaxFanCoolSeconds / 60) + " minutes";
            return true;
        }
        double CoolingTemperature() {
            double cpu, gpu;
            ReadControlTemperatures(out cpu, out gpu);
            if (double.IsNaN(cpu) || (double.IsNaN(gpu) && boundSensors != null && boundSensors.IsGpuActive))
                return double.NaN;
            return double.IsNaN(gpu) ? cpu : Math.Max(cpu, gpu);
        }

        bool DualVictus {
            get { return FanCount == 2 && ((!string.IsNullOrEmpty(Model) &&
                Model.IndexOf("Victus", StringComparison.OrdinalIgnoreCase) >= 0) ||
                Families.In(Families.Victus, Board) || Families.In(Families.VictusS, Board)); }
        }

        bool ReapplyFansOnPowerChange {
            get { return DualVictus || (S.Fan == FanMode.Manual && (S.Fan1 == 0 || S.Fan2 == 0) && OmenLaptop); }
        }
        internal FanMode EffectiveFan { get { return S.Fan; } }

        void FanTick() {
            if (!BiosOk && !Hw.IsDemo) return;
            bool leaveMax = false;
            try {
                lock (applySync) {
                    if (stopping || Emergency71Active || GuardActive) return;
                    if (BriefFanGap()) return;
                    if (waitingForFans) { ApplyFanCore(); return; }
                    switch (EffectiveFan) {
                        case FanMode.Auto: case FanMode.Custom: AutoTick(false); break;
                        case FanMode.Turbo6200: {
                            if (extremeSince == DateTime.MinValue) extremeSince = DateTime.Now;
                            bool timeUp = (DateTime.Now - extremeSince).TotalMinutes >= ExtremeFanMaxMinutes;
                            bool coolDown = false;
                            if (S.MaxBackWhenCool) {
                                double ct = CoolingTemperature();
                                if (!double.IsNaN(ct) && ct < P.Guard.MaxFanCoolBelow) {
                                    if (extremeCoolSince == DateTime.MinValue) extremeCoolSince = DateTime.Now;
                                    else if ((DateTime.Now - extremeCoolSince).TotalSeconds >= P.Guard.MaxFanCoolSeconds) coolDown = true;
                                } else extremeCoolSince = DateTime.MinValue;
                            }
                            if (timeUp || coolDown) {
                                string reason = timeUp ? ExtremeFanMaxMinutes + " min limit" : "below " + P.Guard.MaxFanCoolBelow + "°C";
                                Log.Write("Heat Wipe (6200 RPM) auto-exited (" + reason + "); returning to Auto");
                                Fire(Toast, "Heat Wipe ended (" + reason + ") · fans Auto", false);
                                S.Fan = FanMode.Auto;
                                NoteFanMode(FanMode.Auto);
                                S.Save();
                                ApplyFanCore();
                                Changed();
                                break;
                            }
                            if ((DateTime.Now - lastFanWrite).TotalSeconds >= 30) {
                                WriteLevels(62, 62, "Heat Wipe (6200 RPM) overdrive");
                                lastFanWrite = DateTime.Now;
                            }
                            break;
                        }
                        case FanMode.Manual:
                            if ((S.Fan1 > 48 || S.Fan2 > 48)) {
                                if (extremeSince == DateTime.MinValue) extremeSince = DateTime.Now;
                                else if ((DateTime.Now - extremeSince).TotalMinutes >= ExtremeFanMaxMinutes) {
                                    S.Fan1 = Math.Min(48, S.Fan1);
                                    S.Fan2 = Math.Min(48, S.Fan2);
                                    extremeSince = DateTime.MinValue;
                                    S.Save();
                                    WriteLevels(S.Fan1, S.Fan2, "Extreme manual fan timeout");
                                    lastFanWrite = DateTime.Now;
                                    Log.Write("Manual >4800 RPM auto-capped to 4800 RPM after " + ExtremeFanMaxMinutes + " min");
                                    Fire(Toast, "Extreme fan speed capped to 4800 RPM (20 min limit)", false);
                                    Changed();
                                    break;
                                }
                            }
                            // Re-evaluate a saved stop as soon as temperatures recover, instead
                            // of waiting for the 30-second keepalive after a safety override.
                            if (ExplicitOmenStop) {
                                int demand = ManualFanFloor();
                                if (curLevel1 != demand || curLevel2 != demand ||
                                    (DateTime.Now - lastFanWrite).TotalSeconds >= 30) {
                                    WriteLevels(demand, demand, "Manual fan stop");
                                }
                                break;
                            }
                            if (curLevel1 == 0 || curLevel2 == 0) {
                                int floor = ManualFanFloor();
                                if (floor > 0) {
                                    int r1 = curLevel1 == 0 ? floor : curLevel1;
                                    int r2 = curLevel2 == 0 ? floor : curLevel2;
                                    WriteLevels(r1, r2, "Thermal safety: restarting stopped fan");
                                    Say("Fan restarted: high or unavailable temperature");
                                    break;
                                }
                            }
                            if ((DateTime.Now - lastFanWrite).TotalSeconds >= 30) { WriteLevels(S.Fan1, S.Fan2, "Fan level"); lastFanWrite = DateTime.Now; }
                            break;
                        case FanMode.Max:
                            int maxLvl = Math.Max(57, P.Curve.Ceiling);
                            if ((DateTime.Now - lastFanWrite).TotalSeconds >= 30) {
                                WriteLevels(maxLvl, maxLvl, "Max fan (5700 RPM)");
                                lastFanWrite = DateTime.Now;
                            }
                            if (MaxShouldStop()) { Log.Write("max fan: " + maxStopReason + ", back to auto"); leaveMax = true; }
                            break;
                    }
                }
            } catch (Exception ex) { Log.Write("fan tick: " + ex.Message); }
            if (leaveMax) { Say("Max fan off · " + maxStopReason); SetFan(fanBeforeMax, S.Fan1, S.Fan2, false); }
        }

        // Work the UI hands over runs on one thread in the order it was posted. The thread pool does not promise that,
        // and applySync only serialises: two quick clicks could otherwise leave the firmware holding the first one.
        readonly Queue<Action> work = new Queue<Action>();
        readonly AutoResetEvent workReady = new AutoResetEvent(false);
        Thread worker;
        volatile bool stopping;
        public void Post(Action a) {
            if (a == null) return;
            lock (work) {
                if (stopping) return;
                work.Enqueue(a);
                if (worker == null) { worker = new Thread(WorkLoop) { IsBackground = true, Name = "omi-work" }; worker.Start(); }
                workReady.Set();
            }
        }
        void WorkLoop() {
            while (!stopping) {
                workReady.WaitOne();
                for (; ; ) {
                    Action a;
                    lock (work) { if (stopping || work.Count == 0) break; a = work.Dequeue(); }
                    try { a(); } catch (Exception ex) { Log.Write("work: " + ex); }
                }
            }
        }
        /// <summary>Put the machine back the way it was, then let the caller quit. Everything Ohman changes
        /// outside its own folder is undone here, vendor software first so the laptop has its own tools back.
        ///
        /// This exists because an owner panicked. He could not get his keyboard back, uninstalling did not help,
        /// and he had no route to the software he already knew. Anything that writes to firmware and switches off
        /// the vendor's own tools owes people a way out that does not depend on the author shipping a fix in time.
        ///
        /// The graphics mode is deliberately not reverted: changing it needs a restart and it is an explicit
        /// choice somebody made, so the dialog names it rather than silently undoing it.</summary>
        public string FactoryReset() {
            var done = new List<string>();
            try { SetOghTasks(false); done.Add("re-enabled OMEN Gaming Hub's tasks"); }
            catch (Exception ex) { Log.Write("reset ogh tasks: " + ex.Message); }
            try {
                if (!Hw.IsDemo && S.TookWinLighting && WinLighting.Present) {
                    WinLighting.SetControl(true);
                    S.TookWinLighting = false;
                    done.Add("gave the keyboard back to Windows Dynamic Lighting");
                }
                if (!Hw.IsDemo && S.TookWinBarLighting && WinLighting.PresentBar) {
                    WinLighting.SetBarControl(true);
                    S.TookWinBarLighting = false;
                    done.Add("gave the light bar back to Windows Dynamic Lighting");
                }
            } catch (Exception ex) { Log.Write("reset lighting: " + ex.Message); }
            try {
                int top = Display.HighestHz();
                if (top > 0 && (S.RefreshHz > 0 || S.LowHzOnBattery) && Display.CurrentHz() != top) {
                    Display.SetHz(top);
                    done.Add("put the refresh rate back to " + top + " Hz");
                }
            } catch (Exception ex) { Log.Write("reset refresh: " + ex.Message); }
            if (BiosOk && !Hw.IsDemo && !ReadOnly) {
                try {
                    lock (applySync) {
                        RestoreOemDefaultsCore(true);
                    }
                    done.Add("set mode to balanced, reset 0x29 TDP & 0x22 GPU power, and handed fans back");
                } catch (Exception ex) { Log.Write("reset firmware: " + ex.Message); }
            }
            try {
                if (Light != null && !Hw.IsDemo) {
                    TryLight(delegate { Light.SetBacklight(true, 100); }, "Reset backlight");
                    done.Add("turned the keyboard backlight back on");
                }
            } catch (Exception ex) { Log.Write("reset backlight: " + ex.Message); }
            var sb = new StringBuilder();
            foreach (string d in done) sb.AppendLine("  - " + d);
            Log.Write("factory reset: " + string.Join("; ", done.ToArray()));
            return sb.ToString();
        }

        /// <summary>Leave the fans somewhere they can survive being left. We hold them by refreshing the
        /// firmware's user-defined state; stop refreshing and the firmware keeps the last level we wrote for
        /// about 120 s before its own curve resumes (research.md §4). Quitting at an idle level and then
        /// starting a game would therefore leave the fans idle while the chips climb. Fallback is the level
        /// the curve uses when it cannot see a temperature at all, which is exactly the situation we are about
        /// to be in, so it is the right number to leave behind. Never writes lower than what is already set.</summary>
        void RestoreOemDefaultsCore(bool quiet) {
            Try(delegate { Hw.SetMode(P.ModeBalanced, OnBattery || waitingForFans); }, "Restore OEM mode");
            if (PowerGainAvailable && BaseTdp > 0 && (P.HasPowerGain || directGainActive)) Try(delegate { Hw.SetConcurrentTdp(BaseTdp); }, "Restore OEM TDP");
            if (P.HasGpuPower) Try(delegate { Hw.SetGpuPower(P.GpuBase[0] != 0, P.GpuBase[1] != 0, P.GpuBase[3]); }, "Restore OEM GPU power");
            if (waitingForFans && !GuardActive && !Emergency71Active && !sensorFailSafeActive) return;
            MaxFan(false, "Max fan off");
            int cur = Math.Max(curLevel1, curLevel2);
            int want = quiet && cur >= 0 ? cur : Math.Max(P.Curve.Fallback, cur);
            WriteLevels(want, want, "Restore OEM fan level");
        }

        public void RestoreOemDefaults(bool quiet) {
            if (!BiosOk || Hw.IsDemo || ReadOnly) return;
            try {
                lock (applySync) RestoreOemDefaultsCore(quiet);
                Log.Write("restored OEM defaults (mode=Balanced, 0x29=" + BaseTdp + "W, 0x22=GpuBase, maxFan=off)");
            } catch (Exception ex) { Log.Write("restore OEM defaults: " + ex.Message); }
        }

        public void RestoreOemNow() {
            S.ModeIndex = 1;
            S.Modes[1].Fan = FanMode.Auto;
            S.Modes[1].TdpOffset = 0;
            S.Modes[1].Gpu = GpuLevel.Base;
            S.Modes[1].GpuAuto = true;
            S.Save();
            RestoreOemDefaults(false);
            Fire(Toast, "Restored OEM defaults (Balanced · " + BaseTdp + " W · BIOS auto fans)", false);
            Changed();
        }

        void StopWork() {
            lock (work) {
                if (stopping) return;
                stopping = true;
                work.Clear();
                workReady.Set();
            }
            SyncAnimations();
            if (worker != null && worker != Thread.CurrentThread) worker.Join(2000);
        }

        public void Park() { Park(false); }
        /// <param name="quiet">Nothing is going to need the parting level raised: Windows is logging off or
        /// restarting, or a replacement build is starting this second. The level we leave behind is replayed by
        /// the firmware for about two minutes, which on a restart is most of the next boot: an owner who quit at
        /// idle got Fallback back at the login screen and read it as the fans maxing out.</param>
        public void Park(bool quiet) {
            StopWork();
            // Give the keyboard back before anything else. To paint it at all we switch Windows Dynamic Lighting
            // off, and we were never switching it back: quitting left the keyboard frozen on the last thing we
            // wrote, with Windows told to keep out of it. One owner uninstalled Ohman, rebooted, and still had
            // our colours, because nothing left on the machine was allowed to change them.
            try {
                if (!Hw.IsDemo && S.TookWinLighting && WinLighting.Present) {
                    WinLighting.SetControl(true);
                    S.TookWinLighting = false;
                    Log.Write("handed the keyboard back to Windows Dynamic Lighting");
                }
                if (!Hw.IsDemo && S.TookWinBarLighting && WinLighting.PresentBar) {
                    WinLighting.SetBarControl(true);
                    S.TookWinBarLighting = false;
                    Log.Write("handed the light bar back to Windows Dynamic Lighting");
                }
            } catch (Exception ex) { Log.Write("release lighting: " + ex.Message); }
            RestoreOemDefaults(quiet);
            if (!S.NoPersist) { S.CleanExit = true; S.Save(); }
        }

        public void Dispose() {
            StopWork();
            if (worker == null || !worker.IsAlive) workReady.Dispose();
            BindSensors(null);
            try { if (fx != null) fx.Dispose(); } catch { }
            try { if (fanTimer != null) fanTimer.Dispose(); } catch { }
            try { if (stepDownTimer != null) stepDownTimer.Dispose(); } catch { }
            try { if (heartbeat != null) heartbeat.Dispose(); } catch { }
            try { if (guard != null) guard.Dispose(); } catch { }
            try { if (watcher != null) { watcher.Stop(); watcher.Dispose(); } } catch { }
        }

        // ---------- apply ----------
        /// <summary>Lighting lives behind a different command id (0x20009) from everything else (0x20008), and the
        /// two are not supported together. Board 8574 answers every lighting call and returns rc 3 for every
        /// performance one, so gating the backlight on whether we understand the board's fan and mode bytes hid a
        /// keyboard that works. Nothing here writes a performance byte, so ReadOnly has no say over it.</summary>
        bool TryLight(Action a, string what) {
            try { a(); return true; }
            catch (Exception ex) { Log.Write("FAIL " + what + ": " + ex.Message); Fire(Toast, what + " failed: " + ex.Message, true); return false; }
        }

        bool Try(Action a, string what) {
            if (ReadOnly) { Log.Write("read-only (unsupported board '" + Board + "'): skipped " + what); return false; }
            try { a(); LastError = ""; return true; }
            catch (Exception ex) { LastError = ex.Message; Log.Write("FAIL " + what + ": " + ex.Message); Fire(Toast, what + " failed: " + ex.Message, true); return false; }
        }
        void Fire(Action<string, bool> h, string m, bool err) { if (h != null) { try { h(m, err); } catch { } } }
        void Changed() { var h = StateChanged; if (h != null) { try { h(); } catch { } } }
        /// <summary>A line for the user. Only for things they did not just ask for: the guard, a battery switch, an
        /// update result. Echoing a change back at the person who made it is noise, so every "announce" from a
        /// button, menu item or hotkey is false — the control they used already shows the new state.</summary>
        void Say(string m) { Log.Write(m); Fire(Toast, m, false); }

        bool modeRefused;
        internal string ModeIssue = "", PowerIssue = "";
        static string FirmwareError(Exception ex) {
            var wmi = ex as ManagementException;
            int code = wmi == null ? ex.HResult : (int)wmi.ErrorCode;
            return ex.Message.Trim() + " (0x" + code.ToString("X8") + ")";
        }
        bool SetBiosMode(bool fanControlByBios) {
            bool ok = TryBiosMode(fanControlByBios);
            if (ok) { modeRefused = false; ModeIssue = ""; }
            else if (!ReadOnly) {
                string error = ModeName + " mode (HP 0x1A) · " + LastError;
                if (error != ModeIssue) Fire(Toast, error, true);
                ModeIssue = error;
            }
            return ok;
        }
        bool TryBiosMode(bool fanControlByBios) {
            if (ReadOnly) return false;
            try {
                Hw.SetMode(ModeByte, fanControlByBios);
                LastError = "";
                P.FallbackModeProbeNeeded = false;
                return true;
            } catch (BiosException ex) {
                if (P.FallbackModeProbeNeeded) {
                    P.FallbackModeProbeNeeded = false;
                    // Firmware rejected initial guess; try alternate policy bytes (v1 <-> v0) once
                    if (P.ModeBalanced == 0x30) {
                        P.ThermalPolicy = 0;
                        bool isVictus = !string.IsNullOrEmpty(Model) && Model.IndexOf("Victus", StringComparison.OrdinalIgnoreCase) >= 0;
                        P.ModeEco = isVictus ? (byte)0x03 : (byte)0x00;
                        P.ModeBalanced = 0x00;
                        P.ModePerformance = 0x01;
                        P.ModeCool = isVictus ? (byte)0x03 : (byte)0x02;
                    } else {
                        P.ThermalPolicy = 1;
                        P.ModeEco = 0x30;
                        P.ModeBalanced = 0x30;
                        P.ModePerformance = 0x31;
                        P.ModeCool = 0x50;
                    }
                    Log.Write("mode fallback: 0x" + ex.Op.ToString("X2") + " rc=" + ex.Code + " -> switched to policy v" + P.ThermalPolicy + " (" + P.ModeEco.ToString("X2") + "/" + P.ModeBalanced.ToString("X2") + "/" + P.ModePerformance.ToString("X2") + ")");
                    try {
                        Hw.SetMode(ModeByte, fanControlByBios);
                        LastError = "";
                        return true;
                    } catch (Exception ex2) {
                        ex = ex2 as BiosException ?? ex;
                    }
                }
                if (ex.Code == 3 && ModeIndex == 3 && P.ModeCool != P.ModeEco) {
                    byte prevCool = P.ModeCool;
                    P.ModeCool = P.ModePerformance;
                    Log.Write("mode fallback: Unleashed 0x" + prevCool.ToString("X2") + " unsupported -> using 0x" + P.ModeCool.ToString("X2"));
                    try { Hw.SetMode(ModeByte, fanControlByBios); LastError = ""; return true; }
                    catch (BiosException ex3) { ex = ex3; }
                    catch { }
                }
                if (ex.Code == 3 && !modeRefused) {
                    modeRefused = true;
                    Log.Write("mode switching (0x1A) unsupported on this firmware; continuing with fan/lighting controls");
                }
                LastError = ex.Message;
                Log.Write("FAIL Set mode: " + ex.Message);
                return false;
            } catch (Exception ex) {
                LastError = FirmwareError(ex);
                Log.Write("FAIL Set mode: " + LastError);
                return false;
            }
        }

        public void ApplyAll(bool announce) {
            lock (applySync) {
                if (stopping || (!BiosOk && !Hw.IsDemo)) return;
                ApplyFanCore(true);
                ApplyPowerCore();
                ApplyGpuCore();
                if (S.SyncWinPower) SetWinPowerOverlay(ModeIndex);
                LastHeartbeat = DateTime.Now;
                ApplyLightCore();
                ApplyBarCore();
            }
            if (announce) Say("Applied " + ModeName + " · +" + S.TdpOffset + " W");
            Changed();
        }

        // Fan semantics, measured on this machine on 2026-09-08 (see docs/research.md):
        //  * The 0x10 fan-count query is the keep-alive trigger: it holds the firmware in user-defined thermal/fan state.
        //  * Fan level 0 switches a fan off. Written with the trigger repeated, the fans read 0 rpm indefinitely (the incident).
        //  * When user-defined state expires, the firmware first re-applies the last written level (it went back to 0 for
        //    minutes after max fan expired) before its own curve resumes. So "hand back to the firmware" is not safe either.
        //  * Therefore every mode drives the fans explicitly and never below the curve floor. Auto = the vendor app's own
        //    curve (P.Curve) stepped every 5 s; Manual = the slider levels; Max = the max-fan flag. All with the trigger.
        int curLevel1 = -1, curLevel2 = -1;                // last accepted request, never RPM feedback
        public int AutoLevel1 { get { return curLevel1; } }
        public int AutoLevel2 { get { return curLevel2; } }
        public double GpuTemp = double.NaN, IrTemp = double.NaN;   // GpuTemp fed by the UI sensor loop; IrTemp read here
        int fanWriteFailures;

        /// <summary>Whether this firmware still takes fan levels. Driven by what it does, not by what it says.
        ///
        /// HP's "software fan control supported" flag - system-design byte 4 bit 0 - looked like the answer for
        /// 878A, which clears it and refuses 0x2E with rc 46 once a minute forever. It is not the answer: 8A26
        /// clears the same bit and takes fan levels perfectly, on a board whose owner verified it as a full OGH
        /// replacement. Identical byte, opposite behaviour, so the claim does not predict anything and gating on
        /// it would have broken working fan control.
        ///
        /// So count the refusals instead and stop asking once the firmware has made itself clear. Max fan and the
        /// performance modes go through their own commands and are unaffected.</summary>
        public bool CanSetFanLevels { get { return !fanLevelsRefused; } }
        const int FanWriteGiveUp = 8;
        bool fanLevelsRefused;

        int ClampLevel(int level, int ceiling) {
            if (level == 0 || level == 1) return level;
            return Math.Max(P.Curve.Floor, Math.Min(ceiling, level));
        }

        System.Threading.Timer stepDownTimer;
        int targetFan1 = -1, targetFan2 = -1;

        void StartStepDownTimer() {
            if (stepDownTimer == null)
                stepDownTimer = new System.Threading.Timer(delegate { StepDownTick(); }, null, 1500, Timeout.Infinite);
            else
                try { stepDownTimer.Change(1500, Timeout.Infinite); } catch { }
        }

        void StopStepDown() {
            if (stepDownTimer != null)
                try { stepDownTimer.Change(Timeout.Infinite, Timeout.Infinite); } catch { }
        }

        static int NextStepDown(int cur, int target) {
            if (target >= cur) return target;
            if (cur > 57) return Math.Max(target, 57);
            if (cur > 48) return Math.Max(target, 48);
            if (cur > 33) return Math.Max(target, 33);
            if (cur > 23) return Math.Max(target, 23);
            if (cur > 18) return Math.Max(target, 18);
            return target;
        }

        void StepDownTick() {
            lock (applySync) {
                if (waitingForFans || stopping || Emergency71Active || GuardActive) {
                    StopStepDown();
                    return;
                }
                if (ReapplyFansOnPowerChange && appliedBattery != OnBattery) { StopStepDown(); return; }
                if ((EffectiveFan == FanMode.Auto || EffectiveFan == FanMode.Custom) && (targetFan1 == 0 || targetFan2 == 0)) {
                    double cpu, gpu;
                    bool direct = ReadFanTemperatures(out cpu, out gpu);
                    if (double.IsNaN(cpu) || double.IsNaN(gpu) || !direct
                        || (targetFan1 == 0 && !AutoIdleTemperature(cpu)) || (targetFan2 == 0 && !AutoIdleTemperature(gpu))) {
                        StopStepDown();
                        AutoTick(true);
                        return;
                    }
                }
                if (curLevel1 > targetFan1 || curLevel2 > targetFan2) {
                    int next1 = NextStepDown(curLevel1, targetFan1);
                    int next2 = NextStepDown(curLevel2, targetFan2);
                    Log.Write("fan step-down: " + curLevel1 + "/" + curLevel2 + " -> " + next1 + "/" + next2 + " (target " + targetFan1 + "/" + targetFan2 + ")");
                    WriteLevelsRaw(next1, next2, "Fan step-down (" + Rpm(next1) + "/" + Rpm(next2) + ")");
                    Changed();
                    if (curLevel1 > targetFan1 || curLevel2 > targetFan2) {
                        StartStepDownTimer();
                    } else {
                        StopStepDown();
                    }
                } else {
                    StopStepDown();
                }
            }
        }

        bool WriteLevels(int l1, int l2, string what) {
            if (fanLevelsRefused) return false;
            int ceiling = (S.Fan == FanMode.Turbo6200 || l1 > 57 || l2 > 57) ? Math.Max(62, P.Curve.Ceiling) : Math.Max(57, P.Curve.Ceiling);
            l1 = ClampLevel(l1, ceiling);
            l2 = ClampLevel(l2, ceiling);

            // Initial write (before any level has been written) or uninitialized
            if (curLevel1 < 0 || curLevel2 < 0) {
                targetFan1 = l1; targetFan2 = l2;
                StopStepDown();
                return WriteLevelsRaw(l1, l2, what);
            }

            // Both fans maintaining or increasing speed: write immediately without step-down delay
            if (l1 >= curLevel1 && l2 >= curLevel2) {
                targetFan1 = l1; targetFan2 = l2;
                StopStepDown();
                return WriteLevelsRaw(l1, l2, what);
            }

            // If a step-down towards this exact target is already underway, let the timer sequence proceed
            if (l1 == targetFan1 && l2 == targetFan2 && (curLevel1 > targetFan1 || curLevel2 > targetFan2)) {
                return true;
            }

            // At least one fan is decreasing: step down sequentially (e.g. 6200 -> 5700 -> 4800 -> 3300 -> 2300 -> 1800 -> 0)
            targetFan1 = l1;
            targetFan2 = l2;

            int next1 = NextStepDown(curLevel1, targetFan1);
            int next2 = NextStepDown(curLevel2, targetFan2);

            Log.Write("fan step-down start: " + curLevel1 + "/" + curLevel2 + " -> " + next1 + "/" + next2 + " (target " + targetFan1 + "/" + targetFan2 + ")");
            bool ok = WriteLevelsRaw(next1, next2, what + " step (" + Rpm(next1) + "/" + Rpm(next2) + ")");
            Changed();

            if (curLevel1 > targetFan1 || curLevel2 > targetFan2) {
                StartStepDownTimer();
            } else {
                StopStepDown();
            }
            return ok;
        }

        bool OmenLaptop {
            get {
                return !DualVictus && (Model ?? "").IndexOf("Victus", StringComparison.OrdinalIgnoreCase) < 0
                    && Families.In(Families.Omen, Board);
            }
        }
        bool QuietAuto { get { return ModeIndex == 0 && EffectiveFan == FanMode.Auto && !ReadOnly; } }
        bool ExplicitOmenStop { get { return EffectiveFan == FanMode.Manual && S.Fan1 == 0 && S.Fan2 == 0 && OmenLaptop; } }
        const double QuietRestart = 60, ManualRestart = 80;
        bool AutoIdleTemperature(double value) {
            return QuietAuto ? value < QuietRestart : value <= 45;
        }
        internal bool NeedsFanRestart() {
            if (curLevel1 != 0 && curLevel2 != 0) return false;
            if (!QuietAuto && !ExplicitOmenStop) return false;
            lock (temperatureSync) {
                double cpu, gpu;
                ReadControlTemperatures(out cpu, out gpu);
                if (BriefFanGap()) return false;
                return double.IsNaN(cpu) || double.IsNaN(gpu) || !IsDirectCpuSource(CpuTempSource) ||
                    Math.Max(cpu, gpu) >= (QuietAuto ? QuietRestart : ManualRestart);
            }
        }
        internal string FanStopStatus() {
            if (GuardActive || Emergency71Active || sensorFailSafeActive) return "Thermal protection active";
            if (BriefFanGap()) return "Waiting for the next temperature sample";
            if (waitingForFans && ModeIssue.Length > 0) return "BIOS cooling request failed · check diagnostics";
            if (waitingForFans && missingFanFeedback) return "BIOS cooling · waiting for fan readings";
            if (!QuietAuto && !ExplicitOmenStop) return "";
            if (ReadOnly || !BiosOk || fanLevelsRefused) return "Firmware fan control unavailable";
            double cpu, gpu;
            ReadControlTemperatures(out cpu, out gpu);
            if (waitingForFans) return !IsDirectCpuSource(CpuTempSource) ? "BIOS cooling · waiting for direct CPU temperature" : "BIOS cooling · waiting for fresh CPU and GPU";
            if (missingFanFeedback) return "Fan stop blocked: fan reading unavailable";
            if (double.IsNaN(cpu)) return "Fan stop blocked: CPU reading missing or stale";
            if (!IsDirectCpuSource(CpuTempSource)) return "Fan stop needs direct CPU temperature";
            if (double.IsNaN(gpu)) return "Fan stop blocked: GPU reading missing or stale";
            if (QuietAuto && P.Curve.UseChassis && P.Curve.IrTemps.Length > 0 && IrTemp > P.Curve.IrTemps[0])
                return "Fan stop blocked: warm chassis";
            double limit = QuietAuto ? QuietRestart : ManualRestart;
            if (Math.Max(cpu, gpu) >= limit) return "Cooling required at " + limit + "°C";
            return (curLevel1 == 0 && curLevel2 == 0 ? "0 RPM requested" : "Fan stop pending") + " · restart at " + limit + "°C";
        }
        int ManualFanFloor() {
            double cpu, gpu;
            bool direct = ReadFanTemperatures(out cpu, out gpu);
            if (double.IsNaN(cpu) || double.IsNaN(gpu) || !direct) {
                int[] safe = P.Curve.Target(cpu, gpu, IrTemp);
                return Math.Max(P.Curve.Clamp(P.Curve.Fallback), Math.Max(safe[0], safe[1]));
            }
            if (OnBattery && DualVictus && (S.Fan1 == 0) != (S.Fan2 == 0)) {
                int[] cooling = P.Curve.Target(cpu, gpu, IrTemp);
                return Math.Max(P.Curve.Floor, Math.Max(cooling[0], cooling[1]));
            }
            if (ExplicitOmenStop) {
                if (Math.Max(cpu, gpu) < ManualRestart) return 0;
                int[] demand = P.Curve.Target(cpu, gpu, IrTemp);
                return Math.Max(demand[0], demand[1]);
            }
            return Math.Max(cpu, gpu) >= (ModeIndex == 0 ? QuietRestart : 50.0) ? P.Curve.Floor : 0;
        }

        bool WriteLevelsRaw(int l1, int l2, string what) {
            if (fanLevelsRefused) return false;
            if ((l1 == 0 || l2 == 0) && (QuietAuto || ExplicitOmenStop) && !ReadFanFeedback()) {
                if (curLevel1 < 0) {
                    waitingForFans = true;
                    SetBiosMode(true);
                    return false;
                }
                // Do not start a stop without feedback. Never keep an existing
                // zero latched when a fan sensor disappears.
                StopStepDown();
                targetFan1 = curLevel1;
                targetFan2 = curLevel2;
                if (curLevel1 != 0 && curLevel2 != 0) return false;
                l1 = l2 = targetFan1 = targetFan2 = Math.Max(P.Curve.Fallback, ManualFanFloor());
            }
            if (EffectiveFan == FanMode.Manual && (l1 == 0 || l2 == 0)) {
                int minimum = ManualFanFloor();
                if (l1 == 0) l1 = minimum;
                if (l2 == 0) l2 = minimum;
                if (minimum > 0 && targetFan1 == 0) targetFan1 = minimum;
                if (minimum > 0 && targetFan2 == 0) targetFan2 = minimum;
            }
            int ceiling = (S.Fan == FanMode.Turbo6200 || l1 > 57 || l2 > 57) ? Math.Max(62, P.Curve.Ceiling) : Math.Max(57, P.Curve.Ceiling);
            l1 = ClampLevel(l1, ceiling);
            l2 = ClampLevel(l2, ceiling);
            if (Try(delegate { Hw.GetFanCount(); Hw.SetFanLevels(l1, l2); }, what)) {
                if (fanWriteFailures != 0 || curLevel1 != l1 || curLevel2 != l2) RecordHealth(HealthEvent.FanRequestAccepted);
                curLevel1 = l1; curLevel2 = l2;
                fanWriteFailures = 0; fanFailureShown = false;
                lastFanWrite = DateTime.Now;
                return true;
            }
            if (fanWriteFailures++ == 0) RecordHealth(HealthEvent.FanRequestFailed);
            if (fanWriteFailures >= FanWriteGiveUp) {
                fanLevelsRefused = true;
                Log.Write("giving up on fan levels after " + fanWriteFailures + " refusals; this firmware will not take them. Max fan and the modes are unaffected.");
                Fire(Toast, "This firmware will not take fan levels; its own curve stays in charge", true);
            } else if (fanWriteFailures >= 3 && !fanFailureShown) {
                fanFailureShown = true;
                Fire(Toast, "Fan writes failing; firmware curve will take over", true);
            }
            return false;
        }
        bool fanFailureShown;
        FanMode fanBeforeMax { get { return (FanMode)S.FanBeforeMax; } set { S.FanBeforeMax = (int)value; } }

        /// <summary>Max-fan flag with the keep-alive trigger in front of it, the pair every fan path uses.</summary>
        void MaxFan(bool on, string what) { Try(delegate { Hw.GetFanCount(); Hw.SetMaxFan(on); }, what); }

        volatile bool waitingForFans, missingFanFeedback;
        bool ValidFanLevels(int[] f) {
            return f != null && f.Length > 0 && f[0] >= 0 && f[0] <= Bios.MaxFanLevel &&
                (FanCount == 1 || (f.Length > 1 && f[1] >= 0 && f[1] <= Bios.MaxFanLevel));
        }
        bool ReadFanFeedback() {
            try { missingFanFeedback = !ValidFanLevels(Hw.GetFanLevels()); }
            catch { missingFanFeedback = true; }
            return !missingFanFeedback;
        }
        // Before the first command, leave cooling with firmware. Once we own
        // the fans, lost sensors must still restart a previously stopped fan.
        bool WaitForFanInput() {
            if (GuardActive || Emergency71Active || sensorFailSafeActive) return false;
            // Never leave a previously commanded stop behind on sensor loss.
            if (curLevel1 >= 0 && (!QuietAuto || curLevel1 == 0 || curLevel2 == 0)) return false;
            if (EffectiveFan != FanMode.Auto && EffectiveFan != FanMode.Custom &&
                !(EffectiveFan == FanMode.Manual && S.Fan1 == 0 && S.Fan2 == 0)) return false;
            double cpu, gpu;
            bool direct = ReadFanTemperatures(out cpu, out gpu);
            bool feedback = ReadFanFeedback();
            double restart = ExplicitOmenStop && direct && !double.IsNaN(cpu) && !double.IsNaN(gpu)
                ? ManualRestart : QuietRestart;
            if (cpu >= restart || gpu >= restart) return false;
            return !feedback || ((QuietAuto || ExplicitOmenStop) &&
                (!direct || double.IsNaN(cpu) || double.IsNaN(gpu)));
        }

        bool ApplyFanCore(bool applyMode = false) {
            bool wasWaiting = waitingForFans;
            waitingForFans = WaitForFanInput();
            bool modeOk = true;
            if (applyMode || wasWaiting != waitingForFans) modeOk = SetBiosMode(waitingForFans);
            if (waitingForFans && !modeOk && curLevel1 >= 0) {
                // A failed handoff cannot safely replace an active controller.
                waitingForFans = false;
            }
            if (waitingForFans) {
                StopStepDown();
                targetFan1 = curLevel1;
                targetFan2 = curLevel2;
                return modeOk;
            }
            if (wasWaiting) curLevel1 = curLevel2 = -1;
            if (Emergency71Active || GuardActive || sensorFailSafeActive) {
                MaxFan(true, "Guard max fan");
                return modeOk;
            }      // the guard owns the fans until it releases
            switch (EffectiveFan) {
                case FanMode.Turbo6200:
                    MaxFan(false, "Max fan off");
                    WriteLevels(62, 62, "Heat Wipe (6200 RPM) overdrive");
                    break;
                case FanMode.Max:
                    int maxLvl = Math.Max(57, P.Curve.Ceiling);
                    WriteLevels(maxLvl, maxLvl, "Max fan (5700 RPM)");
                    break;
                case FanMode.Manual:
                    MaxFan(false, "Max fan off");
                    WriteLevels(S.Fan1, S.Fan2, "Fan level");
                    break;
                default:
                    MaxFan(false, "Max fan off");
                    AutoTick(true);
                    break;
            }
            return modeOk;
        }

        // A CPU temperature at idle swings several degrees every few seconds. Feeding that straight into the curve
        // makes the fans hunt audibly and writes the firmware every tick, so the curve follows a smoothed reading and
        // ignores a target that has not moved far enough to be worth hearing.
        double smoothCpu = double.NaN, smoothGpu = double.NaN;
        int cpuGone, gpuGone;
        const double Smoothing = 0.4;       // per 5 s tick: ~4 ticks to travel 85 % of a step
        const int Deadband = 2;             // 200 rpm
        /// <summary>gone counts consecutive ticks with no reading: a couple are a hiccup and the last value still stands,
        /// but a sensor that has really stopped must go back to NaN so Target falls back instead of trusting old numbers.</summary>
        static double Smooth(double now, double was, ref int gone) {
            if (double.IsNaN(now)) { gone++; return gone >= 3 ? double.NaN : was; }
            gone = 0;
            if (double.IsNaN(was)) return now;
            if (now > was) return now;                                  // rising: follow at once, cooling can wait
            return was + (now - was) * Smoothing;
        }
        bool cpuZeroRpmActive = false;
        bool gpuZeroRpmActive = false;
        static bool IsDirectCpuSource(string source) {
            return source == "HWiNFO" || source == "Core Temp" || source == "LHM" || source == "OHM";
        }
        void AutoTick(bool immediate) {
            if (waitingForFans || (EffectiveFan != FanMode.Auto && EffectiveFan != FanMode.Custom) || GuardActive || Emergency71Active || stopping || ReadOnly) return;
            if (fanWriteFailures >= 3 && (DateTime.Now - lastFanWrite).TotalSeconds < 60) return;   // back off; retry once a minute
            try { IrTemp = Hw.GetTemperature(); } catch { IrTemp = double.NaN; }
            double cpu, gpu;
            bool direct = ReadFanTemperatures(out cpu, out gpu);
            // A hot reading can start cooling while sensors are still coming
            // online. Return to BIOS once the heat clears instead of pinning 35.
            if (!immediate && QuietAuto && curLevel1 > 0 && curLevel2 > 0 &&
                (!direct || double.IsNaN(cpu) || double.IsNaN(gpu)) &&
                !(cpu >= QuietRestart || gpu >= QuietRestart) && ModeIssue.Length == 0) {
                ApplyFanCore();
                return;
            }
            smoothCpu = immediate || double.IsNaN(cpu) ? cpu : Smooth(cpu, smoothCpu, ref cpuGone);
            smoothGpu = immediate || double.IsNaN(gpu) ? gpu : Smooth(gpu, smoothGpu, ref gpuGone);
            FanCurve curve = S.Fan == FanMode.Custom ? CustomCurve() : P.Curve;
            double board;
            lock (temperatureSync) board = boardTemp;
            int[] target = curve.Target(smoothCpu, smoothGpu, IrTemp);
            if (board > 0 && double.IsNaN(cpu)) {
                // A hot board can raise cooling demand, never clear a missing CPU sensor.
                int extra = curve.Target(board, double.NaN, IrTemp)[0];
                target[0] = Math.Max(target[0], extra);
                target[1] = Math.Max(target[1], extra);
            }

            // A shared cooler cannot idle one side while the other chip needs airflow.
            bool complete = !double.IsNaN(cpu) && !double.IsNaN(gpu);
            bool linked = QuietAuto || curve.Linked || FanCount != 2;
            bool chassisWarm = curve.UseChassis && curve.IrTemps.Length > 0 && IrTemp > curve.IrTemps[0];
            bool canIdle = complete && !chassisWarm && direct;
            cpuZeroRpmActive = canIdle && AutoIdleTemperature(cpu) && (QuietAuto || smoothCpu <= 45);
            gpuZeroRpmActive = canIdle && AutoIdleTemperature(gpu) && (QuietAuto || smoothGpu <= 45);
            if (linked) {
                target[0] = target[1] = Math.Max(target[0], target[1]);
                cpuZeroRpmActive = gpuZeroRpmActive = cpuZeroRpmActive && gpuZeroRpmActive;
            }
            if (!complete || !direct) {
                int floor = curve.Clamp(curve.Fallback);
                target[0] = Math.Max(target[0], floor);
                target[1] = Math.Max(target[1], floor);
            }
            // Keep independent positive speeds, but do not stop only one side
            // of a dual-fan Victus on battery while the other needs airflow.
            if (OnBattery && DualVictus && cpuZeroRpmActive != gpuZeroRpmActive)
                cpuZeroRpmActive = gpuZeroRpmActive = false;
            if (cpuZeroRpmActive) target[0] = 0;
            if (gpuZeroRpmActive) target[1] = 0;

            int n1 = immediate ? target[0] : curve.Step(curLevel1, target[0]);
            int n2 = immediate ? target[1] : curve.Step(curLevel2, target[1]);
            bool changed = n1 != curLevel1 || n2 != curLevel2;
            bool refresh = (DateTime.Now - lastFanWrite).TotalSeconds >= 30;     // keep-alive even when steady
            // a change smaller than the deadband is not worth a write, unless it is on its way up, refreshing, or either fan is dropping to 0 (off)
            if (changed && !immediate && !refresh && curLevel1 > 0 && n1 <= curLevel1 && n2 <= curLevel2
                && n1 > 0 && n2 > 0
                && Math.Abs(n1 - curLevel1) < Deadband && Math.Abs(n2 - curLevel2) < Deadband) changed = false;
            if (!changed && !refresh) return;
            bool ok = WriteLevels(n1, n2, "Fan curve");
            lastFanWrite = DateTime.Now;
            if (changed && ok) Log.Write("curve " + n1 + "/" + n2 + " (target " + target[0] + ", cpu " + Fmt(smoothCpu) + " gpu " + Fmt(smoothGpu) + " ir " + Fmt(IrTemp) + ")");
        }
        DateTime lastFanWrite = DateTime.MinValue;
        public static readonly int[] CurveTemps = { 30, 40, 50, 60, 70, 80, 90 };
        /// <summary>The mode's own curve as a FanCurve: the same six points for CPU and GPU, the vendor's chassis table and bounds.</summary>
        FanCurve CustomCurve() {
            var lv = S.Cur.CurveLevels;
            var gl = S.Cur.CurveLinked ? lv : S.Cur.GpuCurveLevels;
            if (lv == null || gl == null || lv.Length != CurveTemps.Length || gl.Length != CurveTemps.Length)
                return P.Curve;
            // the floor slider raises the lowest level the curve may drive; the ramp is how many levels a 5 s tick may move (5 s per step = the vendor's 3)
            // A zero setting inherits the board floor. Only the fresh, cool
            // sample checks in AutoTick may explicitly stop a fan.
            int floor = P.Curve.Clamp(S.Cur.CurveFloor);
            int step = Math.Max(1, Math.Min(P.Curve.Ceiling, (int)Math.Round(P.Curve.StepPerTick * 5.0 / Math.Max(1, S.Cur.CurveRamp))));
            // UseChassis has to come across too. It is false on a board nobody has measured, and leaving it to
            // the field default meant Custom mode quietly went back to letting an uncalibrated chassis sensor
            // raise the fans -- on the one board whose owner reported that exact problem, in the one mode he uses.
            return new FanCurve { CpuTemps = CurveTemps, CpuLevels = lv, GpuTemps = CurveTemps, GpuLevels = gl, IrTemps = P.Curve.IrTemps, IrLevels = P.Curve.IrLevels,
                Floor = floor, Ceiling = P.Curve.Ceiling, StepPerTick = step, Fallback = Math.Max(floor, P.Curve.Fallback),
                UseChassis = P.Curve.UseChassis, Linked = S.Cur.CurveLinked };
        }
        /// <summary>The vendor curve sampled at the editor's temperatures, for the dashed reference line.</summary>
        public int[] VendorCurveAt(bool gpu) {
            var r = new int[CurveTemps.Length];
            for (int i = 0; i < r.Length; i++) r[i] = gpu ? P.Curve.Target(double.NaN, CurveTemps[i], double.NaN)[0] : P.Curve.Target(CurveTemps[i], double.NaN, double.NaN)[0];
            return r;
        }
        /// <summary>The mode's own six points for the CPU fan, or for the GPU fan when the curves are unlinked.</summary>
        public void SetCurve(int[] levels, bool gpu) {
            if (levels == null || levels.Length != CurveTemps.Length) return;
            var lv = new int[levels.Length];
            for (int i = 0; i < lv.Length; i++) lv[i] = P.Curve.ClampOrOff(levels[i]);
            if (gpu) S.Cur.GpuCurveLevels = lv;
            else S.Cur.CurveLevels = lv;
            S.Save();
            if (S.Fan == FanMode.Custom && !GuardActive) lock (applySync) { AutoTick(true); lastFanWrite = DateTime.Now; }
            Changed();
        }
        public void SetCurveFloor(int level) {
            S.Cur.CurveFloor = level <= P.Curve.Floor ? 0 : P.Curve.Clamp(level);
            S.Save();
            if (S.Fan == FanMode.Custom && !GuardActive) lock (applySync) { AutoTick(true); lastFanWrite = DateTime.Now; }
            Changed();
        }
        public void SetCurveRamp(int seconds) { S.Cur.CurveRamp = Math.Max(1, Math.Min(10, seconds)); S.Save(); Changed(); }
        public void SetMaxBackWhenCool(bool on) { S.MaxBackWhenCool = on; if (!on) maxCoolSince = DateTime.MinValue; S.Save(); Changed(); }
        public void SetMaxStopAfter(int minutes) { S.MaxStopAfterMin = Math.Max(0, minutes); S.Save(); Changed(); }
        public void SetManualLinked(bool on) { S.ManualLinked = on; S.Save(); Changed(); }
        /// <summary>Start a custom curve from this model's own points (the "Edit as curve" link on the Auto page).</summary>
        public void SeedCurveFromVendor() {
            S.Cur.CurveLevels = VendorCurveAt(false);
            S.Cur.GpuCurveLevels = VendorCurveAt(true);
            S.Save();
            SetFan(FanMode.Custom, S.Fan1, S.Fan2, false);
        }
        public void SetCurveLinked(bool linked) {
            if (S.Cur.CurveLinked == linked) return;
            if (!linked) S.Cur.GpuCurveLevels = (int[])S.Cur.CurveLevels.Clone();     // unlinking starts the GPU curve where the shared one is
            S.Cur.CurveLinked = linked;
            S.Save();
            if (S.Fan == FanMode.Custom && !GuardActive) lock (applySync) { AutoTick(true); lastFanWrite = DateTime.Now; }
            Changed();
        }
        static string Fmt(double v) { return double.IsNaN(v) ? "?" : v.ToString("0"); }
        /// <summary>A fan level as the user should read it: this model's rpm, or a percentage when levels are already one.</summary>
        public string Rpm(int level) {
            if (level < 0) return "--";
            if (level == 0) return "0 rpm";
            if (P.RpmPerLevel <= 0) return Math.Min(100, level).ToString(CultureInfo.InvariantCulture) + "% speed";
            if (level == 1) return "40 rpm";
            return (level * P.RpmPerLevel).ToString(CultureInfo.InvariantCulture) + " rpm";
        }
        public string Percent(int level) {
            if (level <= 0) return "0%";
            if (P != null && P.RpmPerLevel <= 0) return Math.Min(100, level).ToString(CultureInfo.InvariantCulture) + "%";
            double pct = (level * 100.0) / 48.0;
            if (Math.Abs(pct - Math.Round(pct)) < 0.05) return ((int)Math.Round(pct)) + "%";
            return pct.ToString("0.##") + "%";
        }
        public bool PowerGainAvailable {
            get {
                // The 8D26 owner uses the direct slider from v2.3.3. Require a
                // firmware-reported base budget for this board's manual write path.
                bool reported8D26 = string.Equals(Board, "8D26", StringComparison.OrdinalIgnoreCase)
                    && Info.Valid && Info.DefaultConcurrentTdp > 0;
                return BiosOk && !ReadOnly && BaseTdp > 0 && (P.HasPowerGain || reported8D26);
            }
        }
        public bool PowerGainAllowed {
            get {
                if (!PowerGainAvailable || OnBattery) return false;
                if (Info.Valid && Info.AdapterWatts > 0 && Info.AdapterWatts < 90) return false;
                return true;
            }
        }
        bool directGainActive;
        int failedGainTarget = -1;
        bool ApplyPowerCore(bool explicitRequest = false) {
            if (!PowerGainAvailable) return false;
            int targetW = PowerGainAllowed ? CurrentTdp : BaseTdp;
            // The 8D26 slider is an explicit compatibility path. A reported
            // budget alone does not imply support for background 0x29 writes.
            if (!explicitRequest && !P.HasPowerGain && !directGainActive && targetW == BaseTdp) {
                failedGainTarget = -1;
                PowerIssue = "";
                return true;
            }
            if (!explicitRequest && targetW == failedGainTarget && targetW > BaseTdp) return false;
            try {
                Hw.SetConcurrentTdp(targetW);
                directGainActive = targetW > BaseTdp;
                PowerIssue = "";
                failedGainTarget = -1;
                return true;
            } catch (Exception ex) {
                failedGainTarget = targetW;
                string error = "Power gain (HP 0x29, " + targetW + " W) · " + FirmwareError(ex);
                if (explicitRequest || PowerIssue != error) Fire(Toast, error, true);
                PowerIssue = LastError = error;
                Log.Write(error);
                return false;
            }
        }

        void ApplyGpuCore() {
            if (!P.HasGpuPower) return;
            // payloads come from the platform profile (Transcend 14: Base {0,0,1,75}, Boost {0,1,1,87}, Max {1,1,1,87} as OGH sends them)
            GpuLevel g = OnBattery ? GpuLevel.Base : EffectiveGpu;
            byte[] p = g == GpuLevel.Max ? P.GpuMax : g == GpuLevel.Boost ? P.GpuBoost : P.GpuBase;
            Try(delegate { Hw.SetGpuPower(p[0] != 0, p[1] != 0, p[3]); }, "GPU power");
        }

        public void SetMode(int index, bool announce) {
            if (ecoForcedByBattery) { ecoForcedByBattery = false; S.SavedModeOverride = -1; }   // an explicit choice ends the battery override
            SetModeCore(index, announce);
        }
        void SetModeCore(int index, bool announce) {
            index = Math.Max(0, Math.Min(3, index));
            lock (applySync) {
                if (stopping) return;
                S.ModeIndex = index;
                S.Save();
                NoteFanMode(S.Fan);
                // the mode's own profile comes with it: fans, power gain and GPU power are remembered per mode
                if (ApplyFanCore(true) && announce) Say(ModeName + " mode");
                if (!GuardActive) lastFanWrite = DateTime.Now;
                ApplyPowerCore();
                ApplyGpuCore();
                if (S.SyncWinPower) SetWinPowerOverlay(index);
            }
            Changed();
        }

        public void SetEcoCool(bool on) {
            S.EcoCool = on;
            S.Save();
            if (ModeIndex == 0) lock (applySync) SetBiosMode(waitingForFans);
            Changed();
        }
        public void SetFan(FanMode mode, int f1, int f2, bool announce) {
            lock (applySync) {
                if (ModeIndex == 0 && mode == FanMode.Manual) mode = FanMode.Auto;
                if (stopping || GuardActive || Emergency71Active || sensorFailSafeActive) return;
                // Max fan is a detour, not a destination: remember what it interrupted so leaving it puts the fans
                // back under the curve the owner drew rather than handing them to the firmware's own.
                if (mode == FanMode.Max && S.Fan != FanMode.Max) { maxSince = DateTime.MinValue; fanBeforeMax = S.Fan; }
                NoteFanMode(mode);
                S.Fan = mode;
                int ceiling = (mode == FanMode.Turbo6200 || f1 > 57 || f2 > 57) ? Math.Max(62, P.Curve.Ceiling) : Math.Max(57, P.Curve.Ceiling);
                S.Fan1 = ClampLevel(f1, ceiling);
                S.Fan2 = ClampLevel(f2, ceiling);
                NoteFanMode(mode);

                ApplyFanCore();
                lastFanWrite = DateTime.Now;
            }
            S.Save();
            if (announce && waitingForFans) Say(FanStopStatus());
            else if (announce) Say(mode == FanMode.Turbo6200 ? "Heat Wipe (6200 RPM) active" : mode == FanMode.Max ? "Max fan" : mode == FanMode.Manual ? "Fans " + Rpm(S.Fan1) + " / " + Rpm(S.Fan2) : mode == FanMode.Custom ? "Fans on your curve" : "Fans auto");
            Changed();
        }
        public void ToggleMaxFan() { SetFan(S.Fan == FanMode.Max ? fanBeforeMax : FanMode.Max, S.Fan1, S.Fan2, false); }

        public void SetTdpOffset(int off, bool announce) {
            lock (applySync) {
                if (stopping) return;
                if (PowerGainAllowed || (PowerGainAvailable && P.HasPowerGain)) {
                    int previous = S.TdpOffset;
                    S.TdpOffset = Math.Max(0, Math.Min(MaxOffset, off));
                    if (!ApplyPowerCore(true)) S.TdpOffset = previous;
                    else {
                        S.Save();
                        if (announce) Say("Power gain request +" + S.TdpOffset + " W · " + CurrentTdp + " W budget");
                    }
                }
            }
            Changed();
        }

        public void SetGpu(GpuLevel lvl, bool auto, bool announce) {
            S.Gpu = lvl;
            S.GpuAuto = auto;
            S.Save();
            lock (applySync) ApplyGpuCore();
            if (announce) Say("GPU " + (auto ? "auto" : lvl.ToString()));
            Changed();
        }

        public void SetKey(KeyAction a) { S.Key = a; S.Save(); Changed(); }
        public void SetKeyCommand(string cmd) { S.KeyCommand = (cmd ?? "").Trim(); S.Save(); Changed(); }
        public void SetHotkeys(bool on) { S.Hotkeys = on; S.Save(); Changed(); }
        public void SetEcoOnBattery(bool on) { S.EcoOnBattery = on; S.Save(); Changed(); }
        public void SetSyncWinPower(bool on) { S.SyncWinPower = on; S.Save(); if (on) SetWinPowerOverlay(ModeIndex); Changed(); }
        public void SetLowHzOnBattery(bool on) { S.LowHzOnBattery = on; S.Save(); Changed(); }
        public void SetTrayTemp(bool on) { S.TrayTemp = on; S.Save(); Changed(); }
        public void SetUpdateOnLaunch(bool on) { S.UpdateOnLaunch = on; S.Save(); Changed(); }

        // ---------- heartbeat ----------
        bool oghUiWasRunning = false;
        void Heartbeat() {
            if (stopping) return;
            try {
                if (!BiosOk && !Hw.IsDemo) return;
                
                bool oghUiRunning = NativeProc.IsRunning("OmenCommandCenter");
                
                if (S.SuppressOgh && !Hw.IsDemo && Supported) {
                    if (oghUiRunning && !oghUiWasRunning) {
                        oghUiWasRunning = true;
                        Log.Write("OGH UI detected, temporarily allowing OGH background tasks");
                        new Thread(delegate() { SetOghTasks(false); }) { IsBackground = true }.Start();
                    } else if (!oghUiRunning && oghUiWasRunning) {
                        oghUiWasRunning = false;
                        Log.Write("OGH UI closed, resuming OGH suppression");
                        KillOgh();
                        new Thread(delegate() { SetOghTasks(true); }) { IsBackground = true }.Start();
                    } else if (!oghUiRunning) {
                        KillOgh();
                    }
                }
                
                if (oghUiRunning && S.SuppressOgh) {
                    lock (applySync) {
                        if (stopping) return;
                        if (Emergency71Active || GuardActive) MaxFan(true, "Guard max fan");
                    }
                    return;
                }
                
                lock (applySync) {
                    if (stopping) return;
                    if (Emergency71Active || GuardActive) MaxFan(true, "Guard max fan");
                    if (!waitingForFans || GuardActive || Emergency71Active) SetBiosMode(false);
                    else if (ModeIssue.Length > 0) SetBiosMode(true);
                    ApplyPowerCore();
                    LastHeartbeat = DateTime.Now;
                }
            } catch (Exception ex) { Log.Write("heartbeat: " + ex.Message); }
        }

        // ---------- thermal guard ----------
        // Independent of everything above: every 10 s read the fans and the chassis sensor; with the CPU temperature the UI
        // feeds in, force max fan when the CPU is >= 90 C, the chassis sensor >= 56 C, or the fans read stalled while warm.
        // Release only after 60 s of cool readings. Would have caught the 2026-09-08 incident within a minute.
        public volatile bool GuardActive;
        public volatile bool Emergency71Active;
        DateTime emergency71SafeSince = DateTime.MinValue;
        public double CpuTemp = double.NaN;               // set by the UI sensor loop
        public int GuardChassis = -1;
        DateTime guardSafeSince = DateTime.MinValue;
        bool chassisScaleKnown;            // the 0x23 sensor has read below the release threshold at least once, so it is on the scale the profile assumes
        System.Threading.Timer guard;

        /// <summary>Turning the guard off releases it at once; turning it on lets the next tick judge the machine.</summary>
        public void SetGuard(bool on) {
            S.Guard = on;
            S.Save();
            if (!on) lock (applySync) { if (!stopping && !S.Guard) GuardTickLocked(); }
            Changed();
        }
        void GuardTick() {
            if (stopping || !BiosOk || Hw.IsDemo || ReadOnly) return;      // read-only boards: nothing to force, the firmware's own limits apply
            if (Interlocked.CompareExchange(ref guardBusy, 1, 0) != 0) return;
            try {
                lock (applySync) { if (!stopping) GuardTickLocked(); }
            } finally { Interlocked.Exchange(ref guardBusy, 0); }
        }
        void GuardTickLocked() {
            if (!S.Guard) {
                bool changedOff = false;
                if (GuardActive || Emergency71Active || sensorFailSafeActive) {
                    if (GuardActive) RecordHealth(HealthEvent.GuardReleased);
                    GuardActive = false;
                    if (Emergency71Active) RecordHealth(HealthEvent.EmergencyReleased);
                    Emergency71Active = false;
                    sensorFailSafeActive = false;
                    guardSafeSince = DateTime.MinValue;
                    emergency71SafeSince = DateTime.MinValue;
                    curLevel1 = curLevel2 = -1;
                    ApplyFanCore();
                    lastFanWrite = DateTime.Now;
                    changedOff = true;
                }
                if (changedOff) Changed();
                return;
            }
            DateTime now = DateTime.Now;
            double t, g;
            bool cpuKnown, gpuKnown, lostReading;
            lock (temperatureSync) {
                ReadControlTemperatures(out t, out g);
                cpuKnown = !double.IsNaN(t);
                gpuKnown = !double.IsNaN(g);
                lostReading = (cpuTempEverValid && !cpuKnown) ||
                    (gpuTempEverValid && !gpuKnown && boundSensors != null && boundSensors.IsGpuActive);
                if (cpuKnown) { cpuTempEverValid = true; lastCpuTempValidAt = boundSensors == null ? now : cpuRead.ToLocalTime(); }
                if (gpuKnown) { gpuTempEverValid = true; lastGpuTempValidAt = boundSensors == null ? now : gpuRead.ToLocalTime(); }
            }

            // If dGPU is active and reading is stale/missing, request an immediate refresh without waking an idle dGPU.
            if (boundSensors != null && boundSensors.IsGpuActive && (!gpuKnown || boundSensors.IsGpuStale)) {
                boundSensors.RequestGpuRefresh();
            }

            // Hard thermal ceiling takes priority across modes while Guard is enabled.
            bool hardCeilingHit = (cpuKnown && t >= GuardLimits.CpuHardCeiling) || (gpuKnown && g >= GuardLimits.GpuHardCeiling);

            // Missing-sensor fail-safe:
            // - Previously worked in this session -> max fan + visible warning if missing > MissingSensorTimeoutSec.
            // - Never worked on this board -> conservative fan floor + warning once (never max fan).
            bool cpuLost = cpuTempEverValid && !cpuKnown && (now - lastCpuTempValidAt).TotalSeconds >= GuardLimits.MissingSensorTimeoutSec;
            bool gpuLostWhileActive = boundSensors != null && boundSensors.IsGpuActive && gpuTempEverValid && (!gpuKnown || boundSensors.IsGpuStale)
                && (now - lastGpuTempValidAt).TotalSeconds >= GuardLimits.MissingSensorTimeoutSec;
            if (cpuLost || gpuLostWhileActive) {
                guardSafeSince = emergency71SafeSince = DateTime.MinValue;
                if (!sensorFailSafeActive) {
                    sensorFailSafeActive = true;
                    if (!GuardActive) RecordHealth(HealthEvent.GuardEntered);
                    GuardActive = true;
                    StopStepDown();
                    string which = cpuLost ? "CPU" : "GPU";
                    Log.Write("SENSOR FAIL-SAFE engaged: " + which + " temperature lost > " + GuardLimits.MissingSensorTimeoutSec + "s");
                    Fire(Toast, which + " temperature sensor lost: fans set to max", true);
                    MaxFan(true, "Sensor fail-safe max fan");
                    Changed();
                } else {
                    MaxFan(true, "Sensor fail-safe max fan");
                }
                return;
            }
            if (sensorFailSafeActive && !lostReading) {
                sensorFailSafeActive = false;
                Log.Write("sensor fail-safe cleared: readings recovered");
            }
            if (!cpuTempEverValid && !cpuKnown && (now - engineStartAt).TotalSeconds >= GuardLimits.MissingSensorTimeoutSec && !missingSensorWarned) {
                missingSensorWarned = true;
                Log.Write("CPU temperature sensor unavailable on this board; using conservative curve fallback");
                Fire(Toast, "CPU temp unavailable: using conservative fan floor", true);
            }

            try {
                int[] f = null;
                int c = -1;
                bool fanReadOk = false;
                try {
                    f = Hw.GetFanLevels(); c = Hw.GetTemperature();
                    fanReadOk = ValidFanLevels(f);
                    if (fanReadOk && fanReadFailCount > 0) RecordHealth(HealthEvent.FanFeedbackRestored);
                    if (!fanReadOk && fanReadFailCount == 0) RecordHealth(HealthEvent.FanFeedbackMissing);
                    if (fanReadOk) fanReadFailCount = 0; else fanReadFailCount++;
                } catch (Exception fex) {
                    if (fanReadFailCount++ == 0) RecordHealth(HealthEvent.FanFeedbackMissing);
                    Log.Write("guard sensor read (" + fanReadFailCount + "): " + fex.Message);
                }
                if (!fanReadOk && fanReadFailCount >= 3 && cpuKnown && t >= P.Guard.StallCpu) {
                    if (!GuardActive) {
                        if (!GuardActive) RecordHealth(HealthEvent.GuardEntered);
                        GuardActive = true;
                        guardSafeSince = DateTime.MinValue;
                        StopStepDown();
                        Log.Write("FAN SENSOR FAIL-SAFE engaged: fan read failed " + fanReadFailCount + "x at cpu=" + t.ToString("0") + "°C");
                        Fire(Toast, "Fan read failed at " + t.ToString("0") + "°: fans to max", true);
                    }
                    MaxFan(true, "Fan sensor fail-safe");
                    Changed();
                    return;
                }
                GuardChassis = c;

                double emergThresh = (S.ModeIndex == 0) ? GuardLimits.QuietEmergencyCpu : P.Guard.CpuHot;
                bool emergencyHot = (cpuKnown && t >= emergThresh) || hardCeilingHit;
                if (emergencyHot && !Emergency71Active) {
                    if (!Emergency71Active) RecordHealth(HealthEvent.EmergencyEntered);
                    Emergency71Active = true;
                    emergency71SafeSince = DateTime.MinValue;
                    StopStepDown();
                    Log.Write("EMERGENCY GUARD engaged: cpu=" + (cpuKnown ? t.ToString("0") : "?") + "°C gpu=" + (gpuKnown ? g.ToString("0") : "?") + "°C");
                    Fire(Toast, "Emergency " + (int)emergThresh + "°C: fans to max", true);
                    if (S.ModeIndex == 0) {
                        Log.Write("Emergency: switching Quiet -> Balanced");
                        Fire(Toast, "Thermal event: Switching Quiet to Balanced", true);
                        SetModeCore(1, false);
                    }
                    MaxFan(true, "Emergency max fan");
                    Changed();
                } else if (Emergency71Active) {
                    if (emergencyHot || lostReading) {
                        emergency71SafeSince = DateTime.MinValue;
                        MaxFan(true, "Emergency max fan");
                    } else {
                        if (emergency71SafeSince == DateTime.MinValue) emergency71SafeSince = now;
                        else if ((now - emergency71SafeSince).TotalSeconds >= P.Guard.SafeSeconds) {
                            if (Emergency71Active) RecordHealth(HealthEvent.EmergencyReleased);
                            Emergency71Active = false;
                            Log.Write("Emergency guard released");
                            Fire(Toast, "Emergency guard released", false);
                            if (!GuardActive) {
                                curLevel1 = curLevel2 = Math.Max(57, P.Curve.Ceiling);
                                ApplyFanCore(); lastFanWrite = now;
                            }
                            Changed();
                        }
                    }
                }

                // On a board nobody has verified, the chassis sensor may not mean what the profile's thresholds assume.
                // Wait until it has read cool once; until then the CPU, GPU and stall test carry the guard on their own.
                if (c >= 0 && c < P.Guard.ChassisSafe) chassisScaleKnown = true;
                bool chassisUsable = P.Verified || chassisScaleKnown;
                bool hot = (cpuKnown && t >= P.Guard.CpuHot)
                    || (gpuKnown && g >= P.Guard.GpuHot)
                    || (chassisUsable && c >= P.Guard.ChassisHot)
                    || hardCeilingHit;
                bool stalled = fanReadOk && cpuKnown && t >= P.Guard.StallCpu && (FanCount == 1
                    ? (f[0] >= 0 && f[0] < Math.Max(4, P.Guard.StallLevelSum / 2))
                    : (f[0] >= 0 && f[1] >= 0 && (f[0] == 0 || f[1] == 0 || (f[0] + f[1]) < P.Guard.StallLevelSum)));
                if ((hot || stalled) && !GuardActive) {
                    if (!GuardActive) RecordHealth(HealthEvent.GuardEntered);
                    GuardActive = true;
                    guardSafeSince = DateTime.MinValue;
                    StopStepDown();
                    Log.Write("THERMAL GUARD engaged: cpu=" + (cpuKnown ? t.ToString("0") : "?") + " gpu=" + (gpuKnown ? g.ToString("0") : "?") + " chassis=" + c + " fans=" + (fanReadOk ? f[0] + "/" + (f.Length > 1 ? f[1].ToString() : "-") : "?/?") + (stalled ? " (stalled)" : ""));
                    Fire(Toast, "Thermal guard: fans to max (" + (cpuKnown ? "CPU " + t.ToString("0") + "°" : "?") + (gpuKnown ? ", GPU " + g.ToString("0") + "°" : "") + ")", true);
                    MaxFan(true, "Guard max fan");
                    Changed();
                } else if (GuardActive) {
                    bool safe = !lostReading && !stalled && !hot && (!cpuKnown || t < P.Guard.CpuSafe)
                        && (!gpuKnown || g < P.Guard.GpuSafe)
                        && (!chassisUsable || (c >= 0 && c < P.Guard.ChassisSafe));
                    if (!safe) { guardSafeSince = DateTime.MinValue; MaxFan(true, "Guard max fan"); }
                    else if (guardSafeSince == DateTime.MinValue) guardSafeSince = now;
                    else if ((now - guardSafeSince).TotalSeconds >= P.Guard.SafeSeconds) {
                        if (GuardActive) RecordHealth(HealthEvent.GuardReleased);
                        GuardActive = false;
                        Log.Write("thermal guard released; fan mode back to " + S.Fan);
                        Fire(Toast, "Thermal guard released", false);
                        curLevel1 = curLevel2 = Math.Max(57, P.Curve.Ceiling);         // were at max fan; step down gracefully if cooling allows
                        ApplyFanCore(); lastFanWrite = now;   // the current mode's own fan setting, nothing saved
                        Changed();
                    }
                }
            } catch (Exception ex) { Log.Write("guard: " + ex.Message); }
        }

        public void OnResume() {
            // firmware state is lost across sleep / Modern Standby; re-read AC/DC state and re-apply after WMI is back
            new Thread(delegate() {
                Thread.Sleep(4000);
                if (stopping) return;
                RefreshPowerSource();
                SyncAnimations();
                Log.Write("resume: re-applying (onBattery=" + OnBattery + ")");
                ApplyAll(false);
                GuardTick();
            }) { IsBackground = true }.Start();
        }

        public void RefreshPowerSource() {
            bool battery;
            if (!stopping && NativePower.TryReadSource(out battery)) OnPowerSource(battery);
        }
        public void OnPowerSource(bool onBattery) {
            if (stopping) return;
            lock (applySync) {
                if (stopping) return;
                ApplyPowerTransition(onBattery);
            }
            if (!stopping) ApplyRefreshRate(onBattery);
        }
        void ApplyPowerTransition(bool onBattery) {
            bool changed = appliedBattery != onBattery;
            appliedBattery = onBattery;
            if (changed && ReapplyFansOnPowerChange) {
                StopStepDown();
                targetFan1 = curLevel1;
                targetFan2 = curLevel2;
                lastFanWrite = DateTime.MinValue;
            }
            OnBattery = onBattery;
            if (S.EcoOnBattery) {
                // forced Eco is temporary: the file keeps the user's own mode (SavedModeOverride) and it comes back when plugged in
                if (onBattery && !ecoForcedByBattery && ModeIndex != 0) { ecoForcedByBattery = true; modeBeforeBattery = ModeIndex; S.SavedModeOverride = modeBeforeBattery; Say("On battery → Eco"); SetModeCore(0, false); return; }
                if (!onBattery && ecoForcedByBattery) { ecoForcedByBattery = false; S.SavedModeOverride = -1; SetModeCore(modeBeforeBattery, false); Say("Plugged in → " + ModeName); return; }
            }
            if (!changed || !BiosOk || ReadOnly) return;
            if (!GuardActive && !Emergency71Active && !sensorFailSafeActive) SetBiosMode(waitingForFans);
            if (ReapplyFansOnPowerChange) ApplyFanCore();
            ApplyPowerCore();
            ApplyGpuCore();
            Changed();
        }

        // ---------- OGH suppression ----------
        // OGH's key handler (OmenCommandCenterBackground) is launched at logon by HP's "OmenInstallMonitor" scheduled
        // tasks (its own startup task is disabled). Taking over the key = stop both processes now and disable those
        // tasks so they do not come back at the next logon. Turning the switch off re-enables the tasks.
        public void KillOgh() {
            foreach (string name in new string[] { "OmenCommandCenterBackground", "OmenInstallMonitor" }) {
                try {
                    foreach (var p in Process.GetProcessesByName(name)) {
                        using (p) { try { p.Kill(); Log.Write("stopped " + name + " (pid " + p.Id + ")"); } catch (Exception ex) { Log.Write("kill " + name + ": " + ex.Message); } }
                    }
                } catch { }
            }
        }

        public void SetOghTasks(bool disable) {
            if (Hw.IsDemo) return;
            try {
                string schtasks = System.IO.Path.Combine(Environment.SystemDirectory, "schtasks.exe");
                var psi = new ProcessStartInfo(schtasks, "/Query /FO CSV /NH") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true };
                string csv = "";
                var outLines = new System.Text.StringBuilder();
                using (var q = new Process()) {
                    q.StartInfo = psi;
                    q.OutputDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) lock (outLines) outLines.Append(e.Data).Append("\n"); };
                    q.Start();
                    q.BeginOutputReadLine();
                    if (q.WaitForExit(5000)) { q.WaitForExit(); csv = outLines.ToString(); }
                    else { try { q.Kill(); } catch { } q.WaitForExit(2000); if (!q.HasExited) Log.Write("could not stop schtasks query"); Log.Write("schtasks query timed out"); }
                }
                int n = 0;
                foreach (string line in csv.Split('\n')) {
                    if (!line.StartsWith("\"\\OmenInstallMonitor", StringComparison.OrdinalIgnoreCase)) continue;
                    string task = line.Split('"')[1];
                    if (task.IndexOfAny(new[] { '"', '&', '|', ';', '<', '>', '\r', '\n' }) >= 0) continue;
                    using (var c = Process.Start(new ProcessStartInfo(schtasks, "/Change /TN \"" + task + "\" " + (disable ? "/DISABLE" : "/ENABLE")) { CreateNoWindow = true, UseShellExecute = false })) {
                        if (c.WaitForExit(5000)) { if (c.ExitCode == 0) n++; else Log.Write("schtasks " + task + " rc=" + c.ExitCode); }
                        else { try { c.Kill(); } catch { } c.WaitForExit(2000); if (!c.HasExited) Log.Write("could not stop " + task); Log.Write("schtasks " + task + " timed out"); }
                    }
                }
                Log.Write((disable ? "disabled " : "re-enabled ") + n + " OmenInstallMonitor task(s)");
            } catch (Exception ex) { Log.Write("OGH tasks: " + ex.Message); }
        }

        public void SetOghSuppression(bool on) {
            S.SuppressOgh = on;
            S.Save();
            if (Hw.IsDemo) { Say("Simulated hardware: OMEN Gaming Hub is left alone"); Changed(); return; }
            if (ReadOnly) { Say("Unsupported board: OMEN Gaming Hub keeps the key"); Changed(); return; }
            if (on) { KillOgh(); SetOghTasks(true); Say("The OMEN key now belongs to " + Program.DisplayName); }
            else { SetOghTasks(false); Say("OMEN Gaming Hub's launcher restored at next logon"); }
        }

        // ---------- OMEN key ----------
        void StartKeyWatcher() {
            try {
                var w = new ManagementEventWatcher(new ManagementScope("root\\wmi"), new WqlEventQuery("SELECT * FROM hpqBEvnt"));
                w.EventArrived += OnBiosEvent;
                w.Start();
                watcher = w;
                Log.Write("hpqBEvnt watcher started");
            } catch (Exception ex) { Log.Write("hpqBEvnt watcher failed: " + ex.Message); }
        }

        void OnBiosEvent(object s, EventArrivedEventArgs e) {
            uint id = 0, data = 0;
            try { id = Convert.ToUInt32(e.NewEvent["EventID"]); data = Convert.ToUInt32(e.NewEvent["EventData"]); } catch { return; }
            LastEventId = id;
            LastEventData = data;
            LastEventTime = DateTime.Now;
            Log.Write("hpqBEvnt id=" + id + " data=" + data);
            var any = AnyKeyEvent; if (any != null) { try { any(id, data); } catch { } }
            if (Learning) {
                if (id == 131073) return;               // power/AC notification, not a key
                Learning = false;
                S.KeyId = id;
                S.KeyData = data;
                S.Save();
                Say("OMEN key bound to event " + id + "/" + data);
                Changed();
                return;
            }
            if (id == 13 && Light != null && S.Light != 2) {      // Fn backlight key: the firmware already toggled, mirror it (OGH: EventID 13)
                S.Light = data == 0 ? 0 : 1;
                S.Save();
                Changed();
                return;
            }
            if (id != KeyId || data != KeyData) return;
            if ((DateTime.Now - lastKey).TotalMilliseconds < 400) return;   // the key fires twice per press
            lastKey = DateTime.Now;
            if (S.SuppressOgh && !Hw.IsDemo && Supported) KillOgh();
            if (S.Key == KeyAction.Off) return;
            var h = KeyPressed; if (h != null) { try { h(S.Key); } catch { } }
        }

        // ---------- graphics mode ----------
        /// <summary>Writes the graphics mode the way OGH does on this generation; the firmware applies it at the next restart.</summary>
        public bool SetGpuMode(int mode) {
            if (mode < 0 || mode > 3 || !GpuModeOffered(mode)) return false;
            bool ok; lock (applySync) ok = Try(delegate { Hw.SetGpuMode(mode); }, "Graphics mode");
            if (ok) { GpuModePending = mode; Log.Write("graphics mode " + GpuModeNames[mode] + " written; live after a restart"); }
            Changed();
            return ok;
        }

        // ---------- display refresh rate ----------
        readonly AnimationPolicy animations = new AnimationPolicy();
        public void SyncAnimations() {
            if (Hw.IsDemo) return;
            bool ok;
            lock (animations) {
                bool active = !stopping && S.ReduceAnimationsAt60;
                ok = animations.Sync(active, active ? Display.CurrentHz() : 0);
            }
            if (!ok) Fire(Toast, "Could not update Windows animations", true);
        }
        public void SetReduceAnimations(bool on) {
            S.ReduceAnimationsAt60 = on;
            S.Save();
            SyncAnimations();
            Changed();
        }
        public void SetDiskLogging(bool on) {
            S.DiskLogging = on;
            Log.Enabled = on;
            S.Save();
            if (on) Log.Write("Diagnostic logging enabled");
            Changed();
        }
        void ApplyRefreshRate(bool onBattery) {
            try {
                int[] rates = Display.Rates();
                if (rates.Length < 2) return;
                int want = S.LowHzOnBattery && onBattery ? Display.BatteryHz()
                         : S.RefreshHz > 0 ? S.RefreshHz
                         : S.LowHzOnBattery ? Display.HighestHz()   // we lowered it, so we put it back
                         : 0;
                if (want > 0 && Display.CurrentHz() != want) Display.SetHz(want);
            } catch (Exception ex) { Log.Write("refresh rate: " + ex.Message); } finally { SyncAnimations(); }
        }
        public void SetRefreshRate(int hz) {
            S.RefreshHz = hz;
            S.Save();
            if (Display.SetHz(hz)) { SyncAnimations(); Say(hz + " Hz"); }
            else Fire(Toast, "Could not switch to " + hz + " Hz", true);
            Changed();
        }

        // ---------- keyboard lighting ----------
        void InitLight() {
            try {
                Light = Hw.IsDemo ? (ILighting)new DemoLighting() : (BiosOk ? BiosLighting.Detect() : null);   // not !ReadOnly: see TryLight
                // A per-key board answers the firmware calls and lights nothing by them, or a USB HID / Dynamic Lighting
                // keyboard has no 0x20009 BIOS entry: look for a HID LampArray keyboard before giving up.
                if (!Hw.IsDemo && (Light == null || Light.Inert)) {
                    var la = LampArray.FindKeyboard();
                    if (la != null) Light = new PerKeyLighting(la);
                    else if (Light != null && Light.Inert) Log.Write("per-key board with no HID lighting interface we can drive; colours left to Windows");
                }
                if (Light == null) return;
                var biosL = Light as BiosLighting;
                if (biosL != null) biosL.Slots = Platforms.ZoneSlots(Board);
                // One-time repair. Before this build a per-key keyboard was initialised to white for every lamp,
                // and InitLight then saved that array as the owner's own colours. It is the right length, so it
                // parses cleanly and would be painted straight back. Drop it once and let the new default stand.
                if (Light.Kind == LightKind.PerKey && !S.PerKeyReset) {
                    S.LightColors = "";
                    S.PerKeyReset = true;
                    S.Save();
                    Log.Write("cleared the saved per-key colours once; they were the old all-white default");
                }
                var fw = Light.GetColors();
                LightColors = ParseColors(S.LightColors, Light.Zones);
                if (LightColors == null) { LightColors = fw; S.LightColors = JoinColors(fw); }    // first run: keep what the keyboard shows now
                if (S.Light < 0) S.Light = (WinLighting.Present && WinLighting.HasControl) ? 2 : ((Light.GetBacklight() & BiosLighting.ON_FLAG) != 0 ? 1 : 0);
                RebuildLightMask();
                Log.Write("lighting: " + Light.Describe + ", mode " + S.Light + ", effect " + S.LightEffect + ", level " + S.LightLevel + (WinLighting.Present ? ", Windows Dynamic Lighting present" + (WinLighting.HasControl ? " (in control)" : "") : ""));
            } catch (Exception ex) { Log.Write("lighting init: " + ex.Message); Light = null; }
            InitBarLight();
        }

        void InitBarLight() {
            try {
                if (Hw.IsDemo) {
                    LightBar = new DemoLightBar();
                } else {
                    var la = LampArray.FindLightBar();
                    if (la != null) LightBar = new LightBarLighting(la);
                }
                if (LightBar == null) {
                    if (WinLighting.PresentBar) Log.Write("light bar: Windows Dynamic Lighting device present (not programmable via HID LampArray)");
                    return;
                }
                var def = LightBar.GetColors();
                BarColors = ParseBarColors(S.BarColors, LightBar.Zones, def);
                if (string.IsNullOrEmpty(S.BarColors)) S.BarColors = JoinColors(BarColors);
                if (S.BarLight < 0) S.BarLight = (WinLighting.PresentBar && WinLighting.HasBarControl) ? 2 : 1;
                RebuildBarMask();
                Log.Write("light bar: " + LightBar.Describe + ", mode " + S.BarLight + ", effect " + S.BarEffect + ", level " + S.BarLevel);
            } catch (Exception ex) { Log.Write("light bar init: " + ex.Message); LightBar = null; }
        }

        static Rgb[] ParseBarColors(string s, int n, Rgb[] fallback) {
            if (n <= 0) return new Rgb[0];
            if (string.IsNullOrEmpty(s)) return fallback != null && fallback.Length == n ? fallback : FillGradient(n, new Rgb(0xFF, 0x1E, 0x27), new Rgb(0x00, 0xE5, 0xFF));
            var parts = s.Split(',');
            var parsed = new List<Rgb>();
            foreach (string raw in parts) { Rgb c; if (Rgb.TryParse(raw.Trim(), out c)) parsed.Add(c); }
            if (parsed.Count == 0) return fallback != null ? fallback : new Rgb[n];
            var outArr = new Rgb[n];
            if (parsed.Count == n) { parsed.CopyTo(outArr); return outArr; }
            for (int i = 0; i < n; i++) {
                double t = n == 1 ? 0 : (i / (double)(n - 1)) * (parsed.Count - 1);
                int lo = (int)Math.Floor(t), hi = Math.Min(parsed.Count - 1, lo + 1);
                double f = t - lo;
                outArr[i] = new Rgb(
                    (byte)Math.Round(parsed[lo].R + (parsed[hi].R - parsed[lo].R) * f),
                    (byte)Math.Round(parsed[lo].G + (parsed[hi].G - parsed[lo].G) * f),
                    (byte)Math.Round(parsed[lo].B + (parsed[hi].B - parsed[lo].B) * f));
            }
            return outArr;
        }

        public static Rgb[] FillGradient(int n, Rgb left, Rgb right) {
            var r = new Rgb[Math.Max(1, n)];
            for (int i = 0; i < r.Length; i++) {
                double t = r.Length == 1 ? 0 : i / (double)(r.Length - 1);
                r[i] = new Rgb((byte)Math.Round(left.R + (right.R - left.R) * t), (byte)Math.Round(left.G + (right.G - left.G) * t), (byte)Math.Round(left.B + (right.B - left.B) * t));
            }
            return r;
        }
        public static Rgb[] ParseColors(string s, int n) {
            if (string.IsNullOrEmpty(s)) return null;
            var parts = s.Split(',');
            var r = new Rgb[n];
            for (int i = 0; i < n; i++) { Rgb c; if (i < parts.Length && Rgb.TryParse(parts[i].Trim(), out c)) r[i] = c; else return null; }
            return r;
        }
        public static string JoinColors(Rgb[] c) { var s = new List<string>(); foreach (var x in c) s.Add(x.Hex); return string.Join(",", s.ToArray()); }
        bool[] lightEffectMask;
        int lightEffectMaskCount;
        bool[] barEffectMask;
        int barEffectMaskCount;

        public static int[] ParseZoneIndices(string csv, int count) {
            if (count <= 0 || string.IsNullOrEmpty(csv)) return null;
            var set = new List<int>();
            var parts = csv.Split(',');
            foreach (string raw in parts) {
                int idx;
                if (int.TryParse(raw.Trim(), out idx) && idx >= 0 && idx < count && !set.Contains(idx)) set.Add(idx);
            }
            if (set.Count == 0 || set.Count >= count) return null;
            set.Sort();
            return set.ToArray();
        }
        public static string FormatZoneIndices(int[] zones, int count) {
            if (count <= 0 || zones == null || zones.Length == 0) return "";
            var set = new List<int>();
            foreach (int z in zones) if (z >= 0 && z < count && !set.Contains(z)) set.Add(z);
            if (set.Count == 0 || set.Count >= count) return "";
            set.Sort();
            var s = new string[set.Count];
            for (int i = 0; i < set.Count; i++) s[i] = set[i].ToString(System.Globalization.CultureInfo.InvariantCulture);
            return string.Join(",", s);
        }
        static bool[] BuildZoneMask(string csv, int count, out int activeCount, out string normalized) {
            activeCount = count;
            normalized = "";
            var idx = ParseZoneIndices(csv, count);
            if (idx == null) return null;
            var mask = new bool[count];
            for (int i = 0; i < idx.Length; i++) mask[idx[i]] = true;
            activeCount = idx.Length;
            normalized = FormatZoneIndices(idx, count);
            return mask;
        }
        void RebuildLightMask() {
            int n = Light != null ? Light.Zones : 0;
            string norm;
            lightEffectMask = BuildZoneMask(S.LightEffectZones, n, out lightEffectMaskCount, out norm);
            S.LightEffectZones = norm;
        }
        void RebuildBarMask() {
            int n = LightBar != null ? LightBar.Zones : 0;
            string norm;
            barEffectMask = BuildZoneMask(S.BarEffectZones, n, out barEffectMaskCount, out norm);
            S.BarEffectZones = norm;
        }
        public int[] GetLightEffectZones() { return ParseZoneIndices(S.LightEffectZones, Light != null ? Light.Zones : 0); }
        public int[] GetBarEffectZones() { return ParseZoneIndices(S.BarEffectZones, LightBar != null ? LightBar.Zones : 0); }
        public void SetLightEffectZones(int[] zones) {
            int n = Light != null ? Light.Zones : 0;
            S.LightEffectZones = FormatZoneIndices(zones, n);
            RebuildLightMask();
            S.Save();
            lock (applySync) { if (S.Light == 1) ApplyLightCore(); }
            Changed();
        }
        public void SetBarEffectZones(int[] segs) {
            int n = LightBar != null ? LightBar.Zones : 0;
            S.BarEffectZones = FormatZoneIndices(segs, n);
            RebuildBarMask();
            S.Save();
            lock (applySync) { if (S.BarLight == 1) ApplyBarCore(); }
            Changed();
        }
        static Rgb[] ScaledAt(Rgb[] c, int level) {
            var r = new Rgb[c.Length];
            double f = Math.Max(0.05, level / 100.0);
            for (int i = 0; i < c.Length; i++) r[i] = c[i].Boost(f);
            return r;
        }
        Rgb[] Scaled(Rgb[] c) { return ScaledAt(c, S.LightLevel); }

        bool KeyboardAnimating {
            get {
                if (Light == null || S.Light != 1 || S.LightEffect == 0) return false;
                if (S.LightEffect != 5 || layers == null) return true;
                foreach (var layer in layers) if (layer.Animated) return true;
                return false;
            }
        }
        internal volatile Rgb[] LastCustomFrame;
        void SendCustomFrame() {
            var frame = new Rgb[LightColors.Length];
            DrawLayers(LightColors, frame, fxPhase);
            var scaled = Scaled(frame);
            Light.SetColors(scaled);
            LastCustomFrame = scaled;
            if (fxScaled.Length == scaled.Length) Array.Copy(scaled, fxScaled, scaled.Length);
            var cb = FrameChanged;
            if (cb != null) cb(scaled);
        }
        void SyncEffectTimer() {
            bool need = KeyboardAnimating
                     || (LightBar != null && S.BarLight == 1 && S.BarEffect != 0);
            if (need) StartEffect(); else StopEffect();
        }

        /// <summary>Push the chosen lighting state to the keyboard. Caller holds applySync.</summary>
        bool ApplyLightCore() {
            if (Light == null) { SyncEffectTimer(); return false; }
            if (S.Light == 2) {
                if (!Hw.IsDemo && WinLighting.Present) WinLighting.SetControl(true);
                SyncEffectTimer();
                return Hw.IsDemo || WinLighting.HasControl;
            }
            if (!Hw.IsDemo && WinLighting.Present && WinLighting.HasControl) { S.TookWinLighting = true; S.Save(); WinLighting.SetControl(false); }
            bool sent = TryLight(delegate {
                if (S.Light == 1 && S.LightEffect == 5) SendCustomFrame();
                else if (S.Light == 1) Light.SetColors(Scaled(LightColors));
                Light.SetBacklight(S.Light == 1, 100);
            }, "Keyboard lighting");
            SyncEffectTimer();
            return sent;
        }

        // Paint already updated the zone buffer. Never resolve the selection again
        // at timer expiry, when the user may have moved to a different key.
        internal void SendKeyboardLighting(bool manual, int level = -1, int speed = -1) {
            bool sent;
            lock (applySync) {
                if (stopping || Light == null || Light.Inert || S.Light == 2) return;
                if (level >= 0) S.LightLevel = Math.Min(200, level);
                if (speed >= 1) S.LightSpeed = Math.Min(5, speed);
                S.LightColors = JoinColors(LightColors);
                S.Save();
                sent = ApplyLightCore();
            }
            if (manual && sent) Fire(Toast, Hw.IsDemo ? "Keyboard lighting simulated" : "Keyboard lighting sent", false);
            Changed();
        }

        void ApplyBarCore() {
            if (LightBar == null) { SyncEffectTimer(); return; }
            if (S.BarLight == 2) {
                var lb = LightBar as LightBarLighting;
                if (lb != null) lb.ReleaseControl();
                if (!Hw.IsDemo && WinLighting.PresentBar) WinLighting.SetBarControl(true);
                SyncEffectTimer();
                return;
            }
            if (!Hw.IsDemo && WinLighting.PresentBar && WinLighting.HasBarControl) { S.TookWinBarLighting = true; S.Save(); WinLighting.SetBarControl(false); }
            var lbOurs = LightBar as LightBarLighting;
            if (lbOurs != null && S.BarLight == 1) lbOurs.Device.TakeOver(true);
            TryLight(delegate {
                if (S.BarLight == 1) LightBar.SetColors(ScaledAt(BarColors, S.BarLevel));
                LightBar.SetBacklight(S.BarLight == 1, 100);
            }, "Light bar");
            SyncEffectTimer();
        }

        public void SetLight(int mode, int effect, bool announce) {
            S.Light = Math.Max(0, Math.Min(2, mode));
            S.LightEffect = Math.Max(0, Math.Min(5, effect));
            S.Save();
            lock (applySync) ApplyLightCore();
            if (announce) Say(S.Light == 2 ? "Keyboard: Windows Dynamic Lighting" : S.Light == 0 ? "Keyboard off" : new[] { "Keyboard static", "Keyboard breathe", "Keyboard cycle", "Keyboard wave", "Keyboard screen sync", "Keyboard custom" }[S.LightEffect]);
            Changed();
        }
        /// <summary>zones = null: every zone.</summary>
        public void SetLightColor(int[] zones, Rgb c) {
            if (Light == null) return;
            for (int i = 0; i < LightColors.Length; i++) if (zones == null || Array.IndexOf(zones, i) >= 0) LightColors[i] = c;
            S.LightColors = JoinColors(LightColors);
            if (S.Light != 1) S.Light = 1;
            S.Save();
            lock (applySync) ApplyLightCore();
            Changed();
        }
        static readonly double[] speedFactors = { 0.35, 0.6, 1.0, 1.6, 2.4 };
        public static double SpeedFactor(int speed) { return speedFactors[Math.Max(0, Math.Min(4, speed - 1))]; }
        public void SetLightSpeed(int speed) { S.LightSpeed = Math.Max(1, Math.Min(5, speed)); S.Save(); Changed(); }
        public void SetLightLevel(int level) {
            S.LightLevel = Math.Max(0, Math.Min(200, level));
            S.Save();
            lock (applySync) {
                if (S.Light == 1 && Light != null) {
                    if (S.LightEffect == 5) TryLight(SendCustomFrame, "Custom brightness");
                    else if (S.LightEffect == 0) TryLight(delegate { Light.SetColors(Scaled(LightColors)); }, "Keyboard brightness");
                    if (S.LightLevel > 100 && Light is BiosLighting) TryLight(delegate { Light.SetBacklight(true, 100); }, "Keyboard backlight");
                }
            }
            Changed();
        }

        public void SetBarLight(int mode, int effect, bool announce) {
            S.BarLight = Math.Max(0, Math.Min(2, mode));
            S.BarEffect = Math.Max(0, Math.Min(4, effect));
            S.Save();
            lock (applySync) ApplyBarCore();
            if (announce) Say(S.BarLight == 2 ? "Light Bar: Windows Dynamic Lighting" : S.BarLight == 0 ? "Light Bar off" : new[] { "Light Bar static", "Light Bar breathe", "Light Bar cycle", "Light Bar wave", "Light Bar screen sync" }[S.BarEffect]);
            Changed();
        }
        public void SetBarColor(int[] segs, Rgb c) {
            if (LightBar == null) return;
            for (int i = 0; i < BarColors.Length; i++) if (segs == null || Array.IndexOf(segs, i) >= 0) BarColors[i] = c;
            S.BarColors = JoinColors(BarColors);
            if (S.BarLight != 1) S.BarLight = 1;
            S.Save();
            lock (applySync) ApplyBarCore();
            Changed();
        }
        public void SetBarGradient(Rgb left, Rgb right) {
            if (LightBar == null) return;
            BarColors = FillGradient(LightBar.Zones, left, right);
            S.BarColors = JoinColors(BarColors);
            if (S.BarLight != 1) S.BarLight = 1;
            S.Save();
            lock (applySync) ApplyBarCore();
            Changed();
        }
        public void SetBarColorsList(string colorCsv) {
            if (LightBar == null) return;
            BarColors = ParseBarColors(colorCsv, LightBar.Zones, BarColors);
            S.BarColors = JoinColors(BarColors);
            S.Save();
            lock (applySync) ApplyBarCore();
            Changed();
        }
        public void SyncBarWithKeyboard() {
            if (LightBar == null || LightColors == null || LightColors.Length == 0) return;
            // Custom layers use keyboard lamp IDs. Copy a static snapshot to
            // the bar instead of clamping effect 5 to Screen Sync (4).
            var source = LightColors;
            if (S.LightEffect == 5) {
                source = new Rgb[LightColors.Length];
                lock (applySync) DrawLayers(LightColors, source, fxPhase);
            }
            SetBarColorsList(JoinColors(source));
            SetBarLight(S.Light >= 0 ? S.Light : 1, S.LightEffect == 5 ? 0 : S.LightEffect, false);
        }
        public void SetBarSpeed(int speed) { S.BarSpeed = Math.Max(1, Math.Min(5, speed)); S.Save(); Changed(); }
        public void SetBarLevel(int level) {
            S.BarLevel = Math.Max(0, Math.Min(200, level));
            S.Save();
            lock (applySync) { if (S.BarLight == 1 && LightBar != null && S.BarEffect == 0) TryLight(delegate { LightBar.SetColors(ScaledAt(BarColors, S.BarLevel)); }, "Light bar brightness"); }
            Changed();
        }

        /// <summary>Colour of zone i at a given phase for an effect. Shared with the editor's preview.</summary>
        public static Rgb EffectFrame(int effect, double phase, Rgb[] baseColors, int i) {
            return EffectFrame(effect, phase, baseColors, i, i, baseColors != null ? baseColors.Length : 1);
        }
        public static Rgb EffectFrame(int effect, double phase, Rgb[] baseColors, int i, int wavePos, int waveTotal) {
            switch (effect) {
                case 1: return baseColors[i].Scale(0.15 + 0.85 * (0.5 + 0.5 * Math.Sin(phase * 1.6)));                 // breathe
                case 2: return Rgb.FromHue(phase * 25);                                                                  // cycle: active zones through the spectrum
                case 3: return Rgb.FromHue(phase * 25 + wavePos * (360.0 / Math.Max(1, waveTotal)));                   // wave: active zones offset
                default: return baseColors[i];
            }
        }
        // software effects: a frame every 120 ms through one shared timer
        System.Threading.Timer fx;
        double fxPhase, barPhase;
        int fxFailures, barFailures;
        Rgb[] fxFrame = new Rgb[0], fxScaled = new Rgb[0];
        Rgb[] barFrame = new Rgb[0], barScaled = new Rgb[0];
        ScreenSampler screenSampler;
        void StartEffect() { fxFailures = 0; barFailures = 0; if (fx == null) fx = new System.Threading.Timer(delegate { EffectTick(); }, null, 20, 120); else fx.Change(20, 120); }
        void StopEffect() {
            if (fx != null) fx.Change(Timeout.Infinite, Timeout.Infinite);
            if (screenSampler != null) { try { screenSampler.Dispose(); } catch { } screenSampler = null; }
        }
        static byte LerpByte(byte a, byte b, double t) { return (byte)Math.Round(a + (b - a) * t); }
        Rgb SampleScreenZone(ILighting dev, int i, int len, bool isBar) {
            if (screenSampler == null) return new Rgb(0, 0, 0);
            if (isBar) {
                int x = (int)Math.Floor((i + 0.5) * 16.0 / Math.Max(1, len));
                return screenSampler.SampleRegion(x - 1, x + 1, 2, 7);
            }
            var pk = dev as PerKeyLighting;
            if (pk != null && pk.Device != null && pk.Device.WidthMicrometres > 0 && pk.Device.HeightMicrometres > 0 && i < pk.Device.LampCount) {
                int x = (int)Math.Round(pk.Device.X[i] * 15.0 / pk.Device.WidthMicrometres);
                int y = (int)Math.Round(pk.Device.Y[i] * 8.0 / pk.Device.HeightMicrometres);
                return screenSampler.SampleRegion(x - 1, x + 1, y - 1, y + 1);
            }
            if (len == 4) {
                if (i == 2) return screenSampler.SampleRegion(0, 5, 1, 7);   // Left
                if (i == 1) return screenSampler.SampleRegion(6, 9, 1, 7);   // Middle
                if (i == 0) return screenSampler.SampleRegion(10, 15, 1, 7); // Right
                return screenSampler.SampleRegion(2, 6, 2, 7);               // WASD
            }
            return screenSampler.SampleRegion(1, 14, 1, 7);
        }
        string cachedLayers;
        int layerZones;
        List<LightLayer> layers;
        void DrawLayers(Rgb[] colors, Rgb[] frame, double phase) {
            string source = S.LightLayers;
            if (layers == null || cachedLayers != source || layerZones != frame.Length) {
                layers = LightLayer.Read(source, frame.Length);
                cachedLayers = source;
                layerZones = frame.Length;
            }
            Array.Copy(colors, frame, frame.Length);
            foreach (var layer in layers) layer.Draw(frame, phase);
        }
        void StepDeviceEffect(ILighting dev, Rgb[] baseCols, int effect, int speed, int level, bool[] activeMask, int activeCount, bool isBar, bool screenOk, ref double phase, ref Rgb[] frameBuf, ref Rgb[] scaledBuf, ref int failures, Action<Rgb[]> cb, string tag) {
            if (dev == null || baseCols == null || baseCols.Length == 0) return;
            int len = baseCols.Length;
            if (frameBuf.Length != len) { frameBuf = new Rgb[len]; scaledBuf = new Rgb[len]; }
            phase += 0.12 * SpeedFactor(speed);
            double f = Math.Max(0.05, level / 100.0);
            double screenAlpha = Math.Max(0.25, Math.Min(0.92, 0.16 + 0.15 * speed));
            bool filtered = activeMask != null && activeMask.Length == len && activeCount > 0 && activeCount < len;
            int waveTotal = filtered ? activeCount : len;
            int wavePos = 0;
            bool changed = effect != 5 || failures > 0;
            if (effect == 5) DrawLayers(baseCols, frameBuf, phase);
            for (int i = 0; i < len; i++) {
                Rgb col;
                if (effect == 5) col = frameBuf[i];
                else if (filtered && !activeMask[i]) {
                    col = baseCols[i];
                } else if (effect == 4) {
                    if (screenOk) {
                        Rgb target = SampleScreenZone(dev, i, len, isBar);
                        Rgb prev = frameBuf[i];
                        col = new Rgb(LerpByte(prev.R, target.R, screenAlpha), LerpByte(prev.G, target.G, screenAlpha), LerpByte(prev.B, target.B, screenAlpha));
                    } else {
                        col = frameBuf[i];
                    }
                    wavePos++;
                } else {
                    col = EffectFrame(effect, phase, baseCols, i, wavePos, waveTotal);
                    wavePos++;
                }
                frameBuf[i] = col;
                Rgb next = col.Boost(f);
                if (!changed && (next.R != scaledBuf[i].R || next.G != scaledBuf[i].G || next.B != scaledBuf[i].B)) changed = true;
                scaledBuf[i] = next;
            }
            if (!changed) return;
            try { dev.SetColors(scaledBuf); failures = 0; if (cb != null) cb(scaledBuf); }
            catch (Exception ex) { if (++failures >= 5) { Log.Write(tag + " effect stopped: " + ex.Message); } }
        }
        void EffectTick() {
            if (!Monitor.TryEnter(applySync, 50)) return;
            try {
                bool kbdOn = KeyboardAnimating;
                bool barOn = LightBar != null && S.BarLight == 1 && S.BarEffect != 0;
                if (!kbdOn && !barOn) { StopEffect(); return; }
                bool needScreen = (kbdOn && S.LightEffect == 4 && fxFailures < 5) || (barOn && S.BarEffect == 4 && barFailures < 5);
                bool screenOk = false;
                if (needScreen) {
                    if (screenSampler == null) screenSampler = new ScreenSampler();
                    screenOk = screenSampler.Capture();
                } else if (screenSampler != null) {
                    try { screenSampler.Dispose(); } catch { }
                    screenSampler = null;
                }
                if (kbdOn && fxFailures < 5) StepDeviceEffect(Light, LightColors, S.LightEffect, S.LightSpeed, S.LightLevel, lightEffectMask, lightEffectMaskCount, false, screenOk, ref fxPhase, ref fxFrame, ref fxScaled, ref fxFailures, FrameChanged, "lighting");
                if (barOn && barFailures < 5) StepDeviceEffect(LightBar, BarColors, S.BarEffect, S.BarSpeed, S.BarLevel, barEffectMask, barEffectMaskCount, true, screenOk, ref barPhase, ref barFrame, ref barScaled, ref barFailures, BarFrameChanged, "lightbar");
                if ((!kbdOn || fxFailures >= 5) && (!barOn || barFailures >= 5)) StopEffect();
            } finally { Monitor.Exit(applySync); }
        }

                // ---------- Windows power-mode overlay ----------
        static readonly Guid OverlayEfficiency = new Guid("961cc777-2547-4f9d-8174-7d86181b8a7a");
        static readonly Guid OverlayBalanced = Guid.Empty;
        static readonly Guid OverlayPerformance = new Guid("ded574b5-45a0-4f42-8737-46345c09c238");
        [DllImport("powrprof.dll")] static extern uint PowerSetActiveOverlayScheme(ref Guid overlay);
        public void SetWinPowerOverlay(int modeIndex) {
            try {
                Guid g = modeIndex == 0 ? OverlayEfficiency : modeIndex == 2 ? OverlayPerformance : OverlayBalanced;
                uint rc = PowerSetActiveOverlayScheme(ref g);
                if (rc != 0) Log.Write("PowerSetActiveOverlayScheme rc=" + rc);
            } catch (Exception ex) { Log.Write("power overlay: " + ex.Message); }
        }

        // ---------- diagnostics ----------
        public string Diagnostics() {
            var sb = new StringBuilder();
            sb.AppendLine(Program.AppName + " diagnostics " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("hardware: " + (Hw.IsDemo ? "DEMO (simulated)" : "BIOS via root\\wmi hpqBIntM"));
            sb.AppendLine("platform: " + Model + " board " + Board + " -> " + (Supported ? P.Name + (Generic ? " [generic, unverified]" : "") : "UNSUPPORTED (read-only)"));
            if (ModeIssue.Length > 0) sb.AppendLine(ModeIssue);
            if (PowerIssue.Length > 0) sb.AppendLine(PowerIssue);
            sb.AppendLine("bios ok: " + BiosOk + (LastError.Length > 0 ? "  last error: " + LastError : ""));
            sb.AppendLine("fans: " + FanCount + "   system data: " + Info.Hex + "   policy v" + Info.ThermalPolicy + "  swFan=" + Info.SwFanControl + "  PL4=" + Info.DefaultPl4 + "W  baseTdp=" + Info.DefaultConcurrentTdp + "W");
            try { var f = Hw.GetFanLevels(); sb.AppendLine("fan levels: " + f[0] + " / " + f[1] + "  (x100 RPM)"); } catch (Exception ex) { sb.AppendLine("fan levels: " + ex.Message); }
            try { sb.AppendLine("bios temp sensor: " + Hw.GetTemperature() + " C (max 0x23: " + Hw.GetMaxTemperature() + " C, source: " + CpuTempSource + ")"); } catch (Exception ex) { sb.AppendLine("temp: " + ex.Message); }
            try { sb.AppendLine("max fan: " + Hw.GetMaxFan()); } catch (Exception ex) { sb.AppendLine("max fan: " + ex.Message); }
            try { sb.AppendLine("gpu power: " + Hw.GetGpuPower()); } catch (Exception ex) { sb.AppendLine("gpu power: " + ex.Message); }
            sb.AppendLine("settings: mode=" + ModeName + " (BIOS 0x" + ModeByte.ToString("X2") + (OnBattery ? ", DC" : ", AC") + ") fan=" + S.Fan + " " + S.Fan1 + "/" + S.Fan2 + " tdp=" + CurrentTdp + "W gpu=" + EffectiveGpu + (S.GpuAuto ? "(auto)" : "") + " key=" + KeyId + "/" + KeyData + "→" + S.Key + " ecoCool=" + S.EcoCool);
            sb.AppendLine("graphics: " + (GpuMode >= 0 && GpuMode < 4 ? GpuModeNames[GpuMode] : "unknown") + " (offered mask 0x" + Info.GpuModes.ToString("X2") + ")" + (GpuModePending >= 0 ? " -> " + GpuModeNames[GpuModePending] + " after restart" : ""));
            sb.AppendLine("lighting: " + (Light == null ? "none" : Light.Describe + " mode=" + S.Light + " level=" + S.LightLevel + " colours=" + S.LightColors + " windowsControl=" + WinLighting.HasControl));
            sb.AppendLine("fan drive: written " + curLevel1 + "/" + curLevel2 + "  cpu " + Fmt(CpuTemp) + "  gpu " + Fmt(GpuTemp) + "  ir " + Fmt(IrTemp) + "  guard=" + GuardActive + "  writeFailures=" + fanWriteFailures);
            sb.AppendLine("last heartbeat: " + (LastHeartbeat == DateTime.MinValue ? "never" : LastHeartbeat.ToString("HH:mm:ss")) + "   last key event: " + (LastEventTime == DateTime.MinValue ? "none" : LastEventId + "/" + LastEventData + " at " + LastEventTime.ToString("HH:mm:ss")));
            return sb.ToString();
        }
    }

    /// <summary>Zero-allocation 16x9 Win32 GDI screen downsampler for real-time Screen Sync lighting.</summary>
    sealed class ScreenSampler : IDisposable {
        const int W = 16, H = 9, SRCCOPY = 0x00CC0020, COLORONCOLOR = 3;
        const int SM_CXSCREEN = 0, SM_CYSCREEN = 1;

        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFOHEADER {
            public int biSize, biWidth, biHeight;
            public short biPlanes, biBitCount;
            public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
        }

        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int nIndex);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER pbmi, uint iUsage, out IntPtr ppvBits, IntPtr hSection, uint dwOffset);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr hObject);
        [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr hdc, int mode);
        [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr hdcDest, int xDest, int yDest, int wDest, int hDest, IntPtr hdcSrc, int xSrc, int ySrc, int wSrc, int hSrc, int rop);
        [DllImport("gdi32.dll")] static extern bool GdiFlush();

        IntPtr memDc, hBmp, oldBmp, bitsPtr;
        readonly int[] pixels = new int[W * H];

        bool EnsureSurface() {
            if (memDc != IntPtr.Zero && hBmp != IntPtr.Zero && bitsPtr != IntPtr.Zero) return true;
            IntPtr scr = GetDC(IntPtr.Zero);
            if (scr == IntPtr.Zero) return false;
            try {
                memDc = CreateCompatibleDC(scr);
                if (memDc == IntPtr.Zero) return false;
                var bi = new BITMAPINFOHEADER {
                    biSize = Marshal.SizeOf(typeof(BITMAPINFOHEADER)),
                    biWidth = W,
                    biHeight = -H,
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0
                };
                hBmp = CreateDIBSection(memDc, ref bi, 0, out bitsPtr, IntPtr.Zero, 0);
                if (hBmp == IntPtr.Zero || bitsPtr == IntPtr.Zero) { Dispose(); return false; }
                oldBmp = SelectObject(memDc, hBmp);
                SetStretchBltMode(memDc, COLORONCOLOR);
                return true;
            } finally { ReleaseDC(IntPtr.Zero, scr); }
        }

        public bool Capture() {
            if (!EnsureSurface()) return false;
            int sw = GetSystemMetrics(SM_CXSCREEN), sh = GetSystemMetrics(SM_CYSCREEN);
            if (sw <= 0 || sh <= 0) return false;
            IntPtr scr = GetDC(IntPtr.Zero);
            if (scr == IntPtr.Zero) return false;
            bool ok;
            try {
                ok = StretchBlt(memDc, 0, 0, W, H, scr, 0, 0, sw, sh, SRCCOPY);
                if (ok) GdiFlush();
            } finally { ReleaseDC(IntPtr.Zero, scr); }
            if (!ok) return false;
            Marshal.Copy(bitsPtr, pixels, 0, pixels.Length);
            return true;
        }

        public Rgb SampleRegion(int x0, int x1, int y0, int y1) {
            x0 = Math.Max(0, Math.Min(W - 1, x0));
            x1 = Math.Max(x0, Math.Min(W - 1, x1));
            y0 = Math.Max(0, Math.Min(H - 1, y0));
            y1 = Math.Max(y0, Math.Min(H - 1, y1));
            double sumR = 0, sumG = 0, sumB = 0, sumW = 0;
            for (int y = y0; y <= y1; y++) {
                int row = y * W;
                for (int x = x0; x <= x1; x++) {
                    int px = pixels[row + x];
                    int r = (px >> 16) & 0xFF, g = (px >> 8) & 0xFF, b = px & 0xFF;
                    int max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
                    double w = 0.25 + (max - min) / 255.0 * 1.4 + max / 255.0 * 0.45;
                    sumR += r * w; sumG += g * w; sumB += b * w; sumW += w;
                }
            }
            if (sumW <= 0) return new Rgb(0, 0, 0);
            var raw = new Rgb((byte)Math.Round(sumR / sumW), (byte)Math.Round(sumG / sumW), (byte)Math.Round(sumB / sumW));
            double h, sat, val;
            raw.ToHsv(out h, out sat, out val);
            if (sat > 0.08 && sat < 0.85) sat = Math.Min(1.0, sat * 1.25);
            return Rgb.FromHsv(h, sat, val);
        }

        public void Dispose() {
            if (memDc != IntPtr.Zero) {
                if (oldBmp != IntPtr.Zero) { SelectObject(memDc, oldBmp); oldBmp = IntPtr.Zero; }
                if (hBmp != IntPtr.Zero) { DeleteObject(hBmp); hBmp = IntPtr.Zero; }
                DeleteDC(memDc);
                memDc = IntPtr.Zero;
            } else if (hBmp != IntPtr.Zero) {
                DeleteObject(hBmp);
                hBmp = IntPtr.Zero;
            }
            bitsPtr = IntPtr.Zero;
        }
    }
}


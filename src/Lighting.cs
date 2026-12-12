// SPDX-License-Identifier: GPL-3.0-or-later
// Ohman — keyboard lighting.
// HP laptops expose the keyboard backlight through the same BIOS mailbox as the performance controls, under a
// second command id (0x20009). Zone colours sit in a 128-byte table, brightness/backlight in one byte whose bit 7
// is the "on" flag. Which keyboard a model has comes from the performance mailbox (0x20008 / 0x2B).
// Layout from OMEN Gaming Hub's own lighting module (HP.Omen.Background.FourZone), cross-checked with OmenMon.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace Ohman {

    public enum LightKind { None = 0, Zones = 1, PerKey = 2 }

    public struct Rgb {
        public byte R, G, B;
        public Rgb(byte r, byte g, byte b) { R = r; G = g; B = b; }
        public string Hex { get { return R.ToString("X2") + G.ToString("X2") + B.ToString("X2"); } }
        public static bool TryParse(string s, out Rgb c) {
            c = new Rgb();
            int v;
            if (s == null || s.Length != 6 || !int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v)) return false;
            c = new Rgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
            return true;
        }
        /// <summary>Hue 0..360 at full saturation and value.</summary>
        public static Rgb FromHue(double h) {
            h = ((h % 360) + 360) % 360;
            double x = 1 - Math.Abs((h / 60) % 2 - 1);
            double r = 0, g = 0, b = 0;
            if (h < 60) { r = 1; g = x; } else if (h < 120) { r = x; g = 1; } else if (h < 180) { g = 1; b = x; }
            else if (h < 240) { g = x; b = 1; } else if (h < 300) { r = x; b = 1; } else { r = 1; b = x; }
            return new Rgb((byte)Math.Round(r * 255), (byte)Math.Round(g * 255), (byte)Math.Round(b * 255));
        }
        public static Rgb FromHsv(double h, double sat, double val) {
            h = ((h % 360) + 360) % 360;
            sat = Math.Max(0, Math.Min(1, sat));
            val = Math.Max(0, Math.Min(1, val));
            double c = val * sat, x = c * (1 - Math.Abs((h / 60) % 2 - 1)), m = val - c, r = 0, g = 0, b = 0;
            if (h < 60) { r = c; g = x; } else if (h < 120) { r = x; g = c; } else if (h < 180) { g = c; b = x; }
            else if (h < 240) { g = x; b = c; } else if (h < 300) { r = x; b = c; } else { r = c; b = x; }
            return new Rgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
        }
        public void ToHsv(out double h, out double sat, out double val) {
            double r = R / 255.0, g = G / 255.0, b = B / 255.0, max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
            val = max;
            sat = max <= 0 ? 0 : d / max;
            h = Hue;
        }
        public Rgb Scale(double f) { f = Math.Max(0, Math.Min(1, f)); return new Rgb((byte)Math.Round(R * f), (byte)Math.Round(G * f), (byte)Math.Round(B * f)); }
        /// <summary>Scales brightness from 0..1 linearly, and for f in (1..2] pushes peak drive, gamma, and sub-LED luminance toward 255 for brighter physical output.</summary>
        public Rgb Boost(double f) {
            if (f <= 1.0) return Scale(f);
            if (R == 0 && G == 0 && B == 0) return this;
            double t = Math.Max(0.0, Math.Min(1.0, f - 1.0));
            int peak = Math.Max(R, Math.Max(G, B));
            double gain = 1.0 + ((255.0 / peak) - 1.0) * Math.Min(1.0, t * 2.0);
            double gamma = 1.0 - 0.35 * t;
            double lum = t * 0.55;
            return new Rgb(BoostChan(R, gain, gamma, lum), BoostChan(G, gain, gamma, lum), BoostChan(B, gain, gamma, lum));
        }
        static byte BoostChan(byte c, double gain, double gamma, double lum) {
            double v = Math.Min(1.0, (c * gain) / 255.0);
            v = Math.Pow(v, gamma);
            v = v + (1.0 - v) * lum;
            return (byte)Math.Max(0, Math.Min(255, (int)Math.Round(v * 255.0)));
        }
        public double Hue {
            get {
                double r = R / 255.0, g = G / 255.0, b = B / 255.0, max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
                if (d < 1e-6) return 0;
                double h = max == r ? ((g - b) / d) % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
                return ((h * 60) + 360) % 360;
            }
        }
    }

    public interface ILighting {
        LightKind Kind { get; }
        int Zones { get; }                 // addressable colour groups (1 or 4 on HP firmware)
        /// <summary>The firmware answers every lighting call but does not drive this keyboard. True on the per-key
        /// boards: they keep the four-zone colour table and the backlight byte, both of which change nothing on the
        /// hardware. Colours there need the keyboard's own USB HID interface, which Ohman does not speak yet.</summary>
        bool Inert { get; }
        bool Numpad { get; }               // layout hint for the drawing
        string Describe { get; }           // "4 zones", "1 zone", "per-key"
        Rgb[] GetColors();
        void SetColors(Rgb[] zones);
        /// <summary>Backlight byte: bit 7 = on, low bits = level 0..100 (OGH itself only ever writes 100).</summary>
        int GetBacklight();
        void SetBacklight(bool on, int level);
    }

    /// <summary>The firmware path: 0x20008/0x2B for the keyboard type, 0x20009 for colours and backlight.</summary>
    public sealed class BiosLighting : ILighting {
        public const uint CMD = 0x20009;                        // WMI_CMD_LED_LIGHTING_CONTROL in OGH
        public const uint OP_KBD_TYPE = 0x2B;                   // under 0x20008: out4 [0] = keyboard type (see KbdType)
        public const uint OP_PLATFORM_INFO = 0x01;              // legacy models: out128 [0] bit 0 = lighting supported
        public const uint OP_COLOR_GET = 0x02, OP_COLOR_SET = 0x03, OP_LIGHT_GET = 0x04, OP_LIGHT_SET = 0x05;
        public const int COLOR_OFFSET = 25;                     // zone i = bytes 25+3i .. 27+3i (R, G, B)
        public const int ON_FLAG = 0x80;
        // keyboard type byte (OGH NbKeyboardLightingType): 0 none, 1/2 four zones (with/without numpad), 3 per-key RGB, 4/5 one zone
        public readonly int KbdType;
        readonly LightKind kind;
        readonly int zones;
        public LightKind Kind { get { return kind; } }
        public int Zones { get { return zones; } }
        public string Describe { get { return WhiteOnly ? "white backlight" : kind == LightKind.PerKey ? "per-key" : zones == 1 ? "1 zone" : zones + " zones"; } }
        public bool Numpad { get { return KbdType == 1 || KbdType == 4; } }
        public bool Inert { get { return kind == LightKind.PerKey; } }
        public bool WhiteOnly { get; private set; }
        public int[] Slots;
        int SlotOf(int zone) { return Slots != null && zones == 4 && Slots.Length == 4 && zone >= 0 && zone < 4 ? Slots[zone] : zone; }

        BiosLighting(int kbdType, LightKind k, int z) { KbdType = kbdType; kind = k; zones = z; }

        /// <summary>Asks the firmware what keyboard this is. Read-only. Null when there is nothing to control.</summary>
        public static BiosLighting Detect() {
            // There are two independent questions here and we used to ask only one of them.
            //
            // 0x20009/0x01 bit 0 is whether this keyboard has a controllable backlight at all. OmenMon's
            // HasBacklight() and OpenRGB's isLightingSupported() both read exactly that bit, and both ignore the
            // BIOS return code while doing it. 0x2B is the keyboard *layout* -- OmenMon names the values
            // Standard / WithNumPad / TenKeyLess / PerKeyRgb -- and both projects fall back to 0 ("standard") when
            // the call fails. We were treating 0x2B as the capability and bailing out on type 0, so every board
            // reporting a standard layout lost its keyboard page before we ever asked whether it had a backlight.
            bool declared = false;
            int sup0 = -1, sup1 = -1;
            try { var d = Bios.Call(CMD, OP_PLATFORM_INFO, Bios.Z4, 128); if (d.Length > 0) { declared = (d[0] & 1) != 0; sup0 = d[0]; } if (d.Length > 1) sup1 = d[1]; }
            catch (Exception ex) { Log.Write("lighting support probe: " + ex.Message); }

            int type = 0;                                  // what both reference implementations assume on failure
            bool typeAnswered = false;
            try { var d = Bios.Call(Bios.CMD_DEFAULT, OP_KBD_TYPE, Bios.Z4, 4); if (d.Length > 0) { type = (sbyte)d[0]; typeAnswered = true; } }
            catch (Exception ex) { Log.Write("keyboard type query: " + ex.Message + "; assuming standard layout"); }
            if (type < 0) type = 0;                        // -1 arrives as 0xFF and means the same thing as 0 here

            LightKind k;
            int z;
            // Type 3 keeps the four-zone table and the backlight byte, and neither does anything: reported by three
            // separate owners (OMEN 17-ck, board 88FE, Transcend 16) and confirmed by OmenMon's maintainer. The real
            // interface is the keyboard's own USB HID device. See docs/research.md, "Per-key keyboards".
            if (type == 3) { k = LightKind.PerKey; z = 4; }
            else if (type == 4 || type == 5) { k = LightKind.Zones; z = 1; }
            else { k = LightKind.Zones; z = 4; }           // 0 standard, 1 numpad, 2 tenkeyless: all four-zone boards

            var l = new BiosLighting(type, k, z);
            // The colour table is the final word in both directions, which is what keeps a board with no lighting
            // from being handed an editor: it has to actually answer. A board that answers while declaring nothing
            // plainly has lighting -- board 8574 returns rc 3 for every 0x20008 command and still answers 0x20009.
            try {
                var c = l.GetColors();
                int b = l.GetBacklight();
                try {
                    bool black = true;
                    foreach (var x in c) if (x.R != 0 || x.G != 0 || x.B != 0) black = false;
                    int t0 = l.Table()[0];
                    l.WhiteOnly = typeAnswered && type == 0
                        && ((sup0 == 0x01 && sup1 == 0 && t0 == 0 && black) || sup0 == 0x06);
                } catch (Exception ex) { Log.Write("keyboard lighting: white-only check skipped: " + ex.Message); }
                // Open question, deliberately not guessed at. Firmware with no lighting could in principle answer
                // 0x20009/0x02 with rc 0 and a buffer of zeros, and since type 0 now means "standard layout"
                // rather than "none", nothing would catch it. The obvious veto -- reject when the support bit is
                // 0, the layout is standard, the colours are black and the backlight is off -- describes board
                // 8574 exactly, and that board answers every lighting call while refusing every 0x20008 one. So
                // the veto would re-break the machine this change was written for. The support report now records
                // the bit for every reporter; decide it when a board that genuinely has no lighting turns up.
                Log.Write("keyboard lighting: type " + type + " -> " + l.Describe + ", firmware "
                    + (declared ? "declares support" : "declares no support") + ", colours " + Join(c) + ", backlight 0x" + b.ToString("X2"));
            } catch (Exception ex) {
                Log.Write("keyboard lighting: none (type " + type + ", support bit " + (declared ? "1" : "0") + ", colour table: " + ex.Message + ")");
                return null;
            }
            if (k == LightKind.PerKey) Log.Write("keyboard lighting: type 3 (per-key). The firmware interface answers but drives nothing on these boards; colours are left to Windows Dynamic Lighting.");
            return l;
        }

        static string Join(Rgb[] c) { var s = new List<string>(); foreach (var x in c) s.Add(x.Hex); return string.Join(",", s.ToArray()); }

        byte[] Table() { var d = Bios.Call(CMD, OP_COLOR_GET, new byte[] { 0 }, 128); if (d.Length < COLOR_OFFSET + 3 * zones) throw new InvalidOperationException("short colour table (" + d.Length + " bytes)"); return d; }

        public Rgb[] GetColors() {
            var d = Table();
            var c = new Rgb[zones];
            for (int i = 0; i < zones; i++) { int t = SlotOf(i); c[i] = new Rgb(d[COLOR_OFFSET + 3 * t], d[COLOR_OFFSET + 3 * t + 1], d[COLOR_OFFSET + 3 * t + 2]); }
            return c;
        }

        public void SetColors(Rgb[] c) {
            var d = Table();                                     // read-modify-write, exactly as OGH does; bytes 0..24 are left alone
            var buf = new byte[128];
            Array.Copy(d, buf, Math.Min(d.Length, 128));
            for (int i = 0; i < zones && i < c.Length; i++) { int t = SlotOf(i); buf[COLOR_OFFSET + 3 * t] = c[i].R; buf[COLOR_OFFSET + 3 * t + 1] = c[i].G; buf[COLOR_OFFSET + 3 * t + 2] = c[i].B; }
            Bios.Call(CMD, OP_COLOR_SET, buf, 4);
        }

        public int GetBacklight() { var d = Bios.Call(CMD, OP_LIGHT_GET, new byte[] { 0 }, 128); return d.Length > 0 ? d[0] : -1; }

        public void SetBacklight(bool on, int level) {
            int v = Math.Max(0, Math.Min(100, level)) | (on ? ON_FLAG : 0);   // OGH writes 0xE4 (on) / 0x64 (off)
            Bios.Call(CMD, OP_LIGHT_SET, new byte[] { (byte)v, 0, 0, 0 }, 4);
        }
    }

    /// <summary>Simulated keyboard for the preview build.</summary>
    public sealed class DemoLighting : ILighting {
        // Zone ids are HP's (0 right, 1 middle, 2 left, 3 WASD), so written in that order this is a blue ramp
        // running light on the left to deep on the right, with the WASD cluster picked out in near-white.
        Rgb[] colors = { new Rgb(0x2E, 0x6B, 0xFF), new Rgb(0x33, 0xA5, 0xE6), new Rgb(0x5F, 0xCB, 0xE0), new Rgb(0xF2, 0xEC, 0xE6) };
        int light = 0xE4;
        public LightKind Kind { get { return LightKind.Zones; } }
        public bool Inert { get { return false; } }
        public int Zones { get { return 4; } }
        public string Describe { get { return "4 zones"; } }
        public bool Numpad { get { return false; } }
        public Rgb[] GetColors() { return (Rgb[])colors.Clone(); }
        public void SetColors(Rgb[] c) { for (int i = 0; i < 4 && i < c.Length; i++) colors[i] = c[i]; }
        public int GetBacklight() { return light; }
        public void SetBacklight(bool on, int level) { light = Math.Max(0, Math.Min(100, level)) | (on ? 0x80 : 0); }
    }

    /// <summary>Simulated 12-segment OMEN MAX light bar for preview and non-hardware testing.</summary>
    public sealed class DemoLightBar : ILighting {
        readonly Rgb[] colors = new Rgb[12];
        int light = 0xE4;
        public DemoLightBar() {
            var left = new Rgb(0xFF, 0x1E, 0x27);
            var mid = new Rgb(0x8A, 0x2B, 0xE2);
            var right = new Rgb(0x00, 0xE5, 0xFF);
            for (int i = 0; i < 12; i++) {
                double t = i / 11.0;
                colors[i] = t < 0.5 ? Lerp(left, mid, t * 2.0) : Lerp(mid, right, (t - 0.5) * 2.0);
            }
        }
        static Rgb Lerp(Rgb a, Rgb b, double t) {
            return new Rgb((byte)Math.Round(a.R + (b.R - a.R) * t), (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t));
        }
        public LightKind Kind { get { return LightKind.Zones; } }
        public bool Inert { get { return false; } }
        public int Zones { get { return 12; } }
        public string Describe { get { return "12 LED bar"; } }
        public bool Numpad { get { return false; } }
        public Rgb[] GetColors() { return (Rgb[])colors.Clone(); }
        public void SetColors(Rgb[] c) { if (c != null) for (int i = 0; i < colors.Length && i < c.Length; i++) colors[i] = c[i]; }
        public int GetBacklight() { return light; }
        public void SetBacklight(bool on, int level) { light = Math.Max(0, Math.Min(100, level)) | (on ? 0x80 : 0); }
    }

    /// <summary>Windows Dynamic Lighting owns the keyboard when its per-device "ambient" switch is on; OGH and Ohman
    /// take the keyboard by clearing that switch (the same registry value the Settings toggle writes) and give it back
    /// by setting it. Only HP's virtual lighting device (VHF) is touched, never external LampArray peripherals.</summary>
    public static class WinLighting {
        const string Root = @"Software\Microsoft\Lighting";

        /// <summary>Device interface paths of the LampArray devices that are keyboards, cached: enumerating HID opens
        /// every lighting device and is not something HasControl should do on every call.
        ///
        /// The registry subkey name is the device interface path without its \\?\ prefix, so a LampArray path maps
        /// straight onto one.</summary>
        static string[] keyboards;
        static string[] Keyboards() {
            if (keyboards != null) return keyboards;
            var r = new List<string>();
            try {
                foreach (var la in LampArray.All()) {
                    try {
                        if (la.Kind == LampArray.KindKeyboard && !string.IsNullOrEmpty(la.Path))
                            r.Add(la.Path.StartsWith(@"\\?\") ? la.Path.Substring(4) : la.Path);
                    } finally { try { la.Dispose(); } catch { } }
                }
            } catch (Exception ex) { Log.Write("keyboard lighting devices: " + ex.Message); }
            keyboards = r.ToArray();
            return keyboards;
        }

        /// <summary>Drop the cached HID enumeration. The device set is not fixed for the life of the process and
        /// Ohman sits in the tray for days: a dock, an undock or an external RGB keyboard being plugged in changes
        /// it, and the failure is silent — we do not take a keyboard that has appeared and Windows repaints it
        /// against us with nothing to say why. There is no WM_DEVICECHANGE hook in the app, so this hangs off the
        /// power-mode events, which is where a dock or a resume already shows up.</summary>
        public static void Forget() { keyboards = null; }

        /// <summary>Every Dynamic Lighting entry Windows holds for a VHF device, unfiltered. Registry only: this is
        /// all Present needs, and Present is read while building the keyboard page, where a HID enumeration would
        /// run inline on the UI thread.</summary>
        static List<string> AllVhfKeys() {
            var all = new List<string>();
            try {
                using (var k = Registry.CurrentUser.OpenSubKey(Root + @"\Devices"))
                    if (k != null) foreach (string n in k.GetSubKeyNames()) if (n.IndexOf("HID_DEVICE_SYSTEM_VHF", StringComparison.OrdinalIgnoreCase) >= 0) all.Add(n);
            } catch { }
            return all;
        }

        /// <summary>The Dynamic Lighting entries this application should take, which is the laptop keyboard and
        /// nothing else.
        ///
        /// Every VHF entry used to be taken. On a machine with one that is the same thing, which is why it went
        /// unnoticed: the Transcend's VHF device is the keyboard. An OMEN MAX 16 has more than one, and the front
        /// light bar is among them, so taking the keyboard also took the bar away from Windows and dropped it onto
        /// its own firmware effect. That is the shape of the light bar reports.
        ///
        /// Falling back to every VHF entry when no keyboard can be identified keeps the old behaviour on any
        /// machine this cannot work out, rather than quietly letting Windows fight us for the keyboard.</summary>
        static string[] DeviceKeys() {
            var all = AllVhfKeys();
            var kb = Keyboards();
            if (kb.Length == 0 || all.Count <= 1) return all.ToArray();
            var mine = new List<string>();
            foreach (string n in all)
                foreach (string k in kb)
                    if (string.Equals(n, k, StringComparison.OrdinalIgnoreCase)) { mine.Add(n); break; }
            if (mine.Count == 0) return all.ToArray();
            if (mine.Count != all.Count) Log.Write("dynamic lighting: taking " + mine.Count + " of " + all.Count + " devices (the keyboard, not the rest)");
            return mine.ToArray();
        }
        static string[] BarDeviceKeys() {
            var all = AllVhfKeys();
            var kb = DeviceKeys();
            var bar = new List<string>();
            foreach (string n in all) {
                bool isKb = false;
                foreach (string k in kb) if (string.Equals(n, k, StringComparison.OrdinalIgnoreCase)) { isKb = true; break; }
                if (!isKb) bar.Add(n);
            }
            return bar.ToArray();
        }
        public static bool PresentBar { get { return BarDeviceKeys().Length > 0; } }
        public static bool HasBarControl {
            get {
                try {
                    using (var g = Registry.CurrentUser.OpenSubKey(Root)) if (g != null && Convert.ToInt32(g.GetValue("AmbientLightingEnabled", 1)) == 0) return false;
                    foreach (string n in BarDeviceKeys()) using (var k = Registry.CurrentUser.OpenSubKey(Root + @"\Devices\" + n)) if (k != null && Convert.ToInt32(k.GetValue("AmbientLightingEnabled", 1)) != 0) return true;
                } catch { }
                return false;
            }
        }
        public static void SetBarControl(bool windows) {
            int target = windows ? 1 : 0;
            foreach (string n in BarDeviceKeys()) {
                try {
                    using (var r = Registry.CurrentUser.OpenSubKey(Root + @"\Devices\" + n))
                        if (r != null) {
                            object cur = r.GetValue("AmbientLightingEnabled");
                            if (cur != null && Convert.ToInt32(cur) == target) continue;
                        }
                    using (var k = Registry.CurrentUser.CreateSubKey(Root + @"\Devices\" + n)) k.SetValue("AmbientLightingEnabled", target, RegistryValueKind.DWord);
                } catch (Exception ex) { Log.Write("dynamic bar lighting switch: " + ex.Message); }
            }
        }

        /// <summary>True when Windows has a Dynamic Lighting entry for a VHF device (HP's HyperX Lighting driver
        /// present). Deliberately unfiltered: which entry is the keyboard only matters when we go to take one.</summary>
        public static bool Present { get { return AllVhfKeys().Count > 0; } }
        public static bool HasControl {
            get {
                try {
                    using (var g = Registry.CurrentUser.OpenSubKey(Root)) if (g != null && Convert.ToInt32(g.GetValue("AmbientLightingEnabled", 1)) == 0) return false;
                    foreach (string n in DeviceKeys()) using (var k = Registry.CurrentUser.OpenSubKey(Root + @"\Devices\" + n)) if (k != null && Convert.ToInt32(k.GetValue("AmbientLightingEnabled", 1)) != 0) return true;
                } catch { }
                return false;
            }
        }
        public static void SetControl(bool windows) {
            int target = windows ? 1 : 0;
            foreach (string n in DeviceKeys()) {
                try {
                    using (var r = Registry.CurrentUser.OpenSubKey(Root + @"\Devices\" + n))
                        if (r != null) {
                            object cur = r.GetValue("AmbientLightingEnabled");
                            if (cur != null && Convert.ToInt32(cur) == target) continue;
                        }
                    using (var k = Registry.CurrentUser.CreateSubKey(Root + @"\Devices\" + n)) k.SetValue("AmbientLightingEnabled", target, RegistryValueKind.DWord);
                } catch (Exception ex) { Log.Write("dynamic lighting switch: " + ex.Message); }
            }
        }
    }

    /// <summary>A complete, savable keyboard lighting preset.</summary>
    public sealed class LightPreset {
        public string Id = Guid.NewGuid().ToString("N");
        public string Name = "Preset";
        public int Mode = 1;          // 0 Off, 1 OMI, 2 Windows Dynamic Lighting
        public int Effect = 0;        // 0 Static, 1 Breathe, 2 Cycle, 3 Wave, 4 Screen
        public int Speed = 3;         // 1..5
        public int Level = 100;       // 0..100
        public string Colors = "";    // RRGGBB,RRGGBB,...
        public string PerKeyColors = "";
        public string EffectZones = ""; // CSV of 0-based active zone/segment indices for effects; "" = all
        public bool IsBuiltIn;
        public string PreviewHex = "#00E5FF";

        public LightPreset Clone() {
            return new LightPreset {
                Id = Guid.NewGuid().ToString("N"),
                Name = Name,
                Mode = Mode,
                Effect = Effect,
                Speed = Speed,
                Level = Level,
                Colors = Colors,
                PerKeyColors = PerKeyColors,
                EffectZones = EffectZones,
                IsBuiltIn = false,
                PreviewHex = PreviewHex
            };
        }
    }

    /// <summary>Manages built-in and user-customized keyboard lighting presets.</summary>
    public static class LightPresetManager {
        static readonly string PresetsFile = DataPaths.Resolve("lighting_presets.json");

        public static List<LightPreset> GetBuiltIns() {
            return new List<LightPreset> {
                new LightPreset {
                    Id = "p_cyberpunk",
                    Name = "Cyberpunk",
                    Mode = 1, Effect = 0, Speed = 3, Level = 100,
                    Colors = "FF007F,00F0FF,7928CA,00F0FF",
                    PreviewHex = "#FF007F",
                    IsBuiltIn = true
                },
                new LightPreset {
                    Id = "p_matrix",
                    Name = "Matrix",
                    Mode = 1, Effect = 0, Speed = 3, Level = 100,
                    Colors = "00FF41,00FF41,00FF41,00FF41",
                    PreviewHex = "#00FF41",
                    IsBuiltIn = true
                },
                new LightPreset {
                    Id = "p_fire",
                    Name = "Fire Ember",
                    Mode = 1, Effect = 0, Speed = 3, Level = 100,
                    Colors = "FF0033,FF4500,FFA500,FFD700",
                    PreviewHex = "#FF4500",
                    IsBuiltIn = true
                },
                new LightPreset {
                    Id = "p_ice",
                    Name = "Ice Glacier",
                    Mode = 1, Effect = 0, Speed = 3, Level = 100,
                    Colors = "00D2FF,00FFFF,80E5FF,E0F7FA",
                    PreviewHex = "#00D2FF",
                    IsBuiltIn = true
                },
                new LightPreset {
                    Id = "p_sunset",
                    Name = "Sunset",
                    Mode = 1, Effect = 0, Speed = 3, Level = 100,
                    Colors = "8A2387,E94057,F27121,8A2387",
                    PreviewHex = "#E94057",
                    IsBuiltIn = true
                },
                new LightPreset {
                    Id = "p_white",
                    Name = "Pure White",
                    Mode = 1, Effect = 0, Speed = 3, Level = 100,
                    Colors = "FFFFFF,FFFFFF,FFFFFF,FFFFFF",
                    PreviewHex = "#FFFFFF",
                    IsBuiltIn = true
                },
                new LightPreset {
                    Id = "p_rainbow",
                    Name = "Rainbow Wave",
                    Mode = 1, Effect = 3, Speed = 3, Level = 100,
                    Colors = "FF0000,00FF00,0000FF,FFFF00",
                    PreviewHex = "#9B5DE5",
                    IsBuiltIn = true
                },
                new LightPreset {
                    Id = "p_breathe",
                    Name = "Cyan Breathe",
                    Mode = 1, Effect = 1, Speed = 3, Level = 100,
                    Colors = "00E5FF,00E5FF,00E5FF,00E5FF",
                    PreviewHex = "#00E5FF",
                    IsBuiltIn = true
                },
                new LightPreset {
                    Id = "p_stealth",
                    Name = "Stealth Off",
                    Mode = 0, Effect = 0, Speed = 1, Level = 0,
                    Colors = "000000,000000,000000,000000",
                    PreviewHex = "#333333",
                    IsBuiltIn = true
                }
            };
        }

        static string lastSavedJson;

        public static List<LightPreset> Load() {
            var list = GetBuiltIns();
            if (File.Exists(PresetsFile)) {
                try {
                    string json = File.ReadAllText(PresetsFile, Encoding.UTF8);
                    lastSavedJson = json;
                    var userList = ParsePresetsJson(json);
                    foreach (var u in userList) {
                        u.IsBuiltIn = false;
                        list.Add(u);
                    }
                } catch { }
            }
            return list;
        }

        public static void Save(List<LightPreset> all) {
            try {
                var userOnly = new List<LightPreset>();
                foreach (var p in all) if (!p.IsBuiltIn) userOnly.Add(p);

                var sb = new StringBuilder();
                sb.AppendLine("[");
                for (int i = 0; i < userOnly.Count; i++) {
                    var p = userOnly[i];
                    sb.AppendLine("  {");
                    sb.AppendLine("    \"Id\": \"" + EscapeJson(p.Id) + "\",");
                    sb.AppendLine("    \"Name\": \"" + EscapeJson(p.Name) + "\",");
                    sb.AppendLine("    \"Mode\": " + p.Mode + ",");
                    sb.AppendLine("    \"Effect\": " + p.Effect + ",");
                    sb.AppendLine("    \"Speed\": " + p.Speed + ",");
                    sb.AppendLine("    \"Level\": " + p.Level + ",");
                    sb.AppendLine("    \"Colors\": \"" + EscapeJson(p.Colors) + "\",");
                    sb.AppendLine("    \"PerKeyColors\": \"" + EscapeJson(p.PerKeyColors) + "\",");
                    sb.AppendLine("    \"EffectZones\": \"" + EscapeJson(p.EffectZones) + "\",");
                    sb.AppendLine("    \"PreviewHex\": \"" + EscapeJson(p.PreviewHex) + "\"");
                    sb.Append("  }");
                    if (i < userOnly.Count - 1) sb.AppendLine(",");
                    else sb.AppendLine();
                }
                sb.AppendLine("]");
                string json = sb.ToString();
                if (!string.Equals(json, lastSavedJson, StringComparison.Ordinal)) {
                    File.WriteAllText(PresetsFile, json, Encoding.UTF8);
                    lastSavedJson = json;
                }
            } catch { }
        }

        static List<LightPreset> ParsePresetsJson(string json) {
            var list = new List<LightPreset>();
            if (string.IsNullOrEmpty(json)) return list;
            var lines = json.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            LightPreset cur = null;
            foreach (var raw in lines) {
                string l = raw.Trim();
                if (l.StartsWith("{")) {
                    cur = new LightPreset();
                } else if (l.StartsWith("}") || l.StartsWith("},")) {
                    if (cur != null && !string.IsNullOrEmpty(cur.Name)) {
                        cur.Mode = Math.Max(0, Math.Min(2, cur.Mode));
                        cur.Effect = Math.Max(0, Math.Min(4, cur.Effect));
                        cur.Speed = Math.Max(1, Math.Min(5, cur.Speed));
                        cur.Level = Math.Max(0, Math.Min(200, cur.Level));
                        list.Add(cur);
                    }
                    cur = null;
                } else if (cur != null) {
                    if (l.StartsWith("\"Id\":", StringComparison.OrdinalIgnoreCase)) cur.Id = GetJsonVal(l);
                    else if (l.StartsWith("\"Name\":", StringComparison.OrdinalIgnoreCase)) cur.Name = GetJsonVal(l);
                    else if (l.StartsWith("\"Mode\":", StringComparison.OrdinalIgnoreCase)) { int v; if (int.TryParse(GetJsonVal(l), out v)) cur.Mode = v; }
                    else if (l.StartsWith("\"Effect\":", StringComparison.OrdinalIgnoreCase)) { int v; if (int.TryParse(GetJsonVal(l), out v)) cur.Effect = v; }
                    else if (l.StartsWith("\"Speed\":", StringComparison.OrdinalIgnoreCase)) { int v; if (int.TryParse(GetJsonVal(l), out v)) cur.Speed = v; }
                    else if (l.StartsWith("\"Level\":", StringComparison.OrdinalIgnoreCase)) { int v; if (int.TryParse(GetJsonVal(l), out v)) cur.Level = v; }
                    else if (l.StartsWith("\"Colors\":", StringComparison.OrdinalIgnoreCase)) cur.Colors = GetJsonVal(l);
                    else if (l.StartsWith("\"PerKeyColors\":", StringComparison.OrdinalIgnoreCase)) cur.PerKeyColors = GetJsonVal(l);
                    else if (l.StartsWith("\"EffectZones\":", StringComparison.OrdinalIgnoreCase)) cur.EffectZones = GetJsonVal(l);
                    else if (l.StartsWith("\"PreviewHex\":", StringComparison.OrdinalIgnoreCase)) cur.PreviewHex = GetJsonVal(l);
                }
            }
            return list;
        }

        static string GetJsonVal(string line) {
            int colon = line.IndexOf(':');
            if (colon < 0) return "";
            string val = line.Substring(colon + 1).Trim().TrimEnd(',');
            if (val.StartsWith("\"") && val.EndsWith("\"") && val.Length >= 2) {
                return val.Substring(1, val.Length - 2);
            }
            return val;
        }

        static string EscapeJson(string s) {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "\\r");
        }
    }

    /// <summary>Built-in and user presets for the chassis/front RGB Light Bar (e.g. OMEN MAX 16).</summary>
    public static class LightBarPresetManager {
        static readonly string FilePath = DataPaths.Resolve("lightbar_presets.json");

        public static List<LightPreset> GetBuiltIns() {
            return new List<LightPreset> {
                new LightPreset { Id = "lb_plasma", Name = "OMEN Plasma", Mode = 1, Effect = 3, Speed = 3, Level = 100, Colors = "FF1E27,D4226A,8A2BE2,4587F0,00E5FF", PreviewHex = "#FF1E27", IsBuiltIn = true },
                new LightPreset { Id = "lb_cyberpunk", Name = "Cyberpunk", Mode = 1, Effect = 0, Speed = 3, Level = 100, Colors = "FF007F,B016C4,7928CA,00F0FF", PreviewHex = "#FF007F", IsBuiltIn = true },
                new LightPreset { Id = "lb_crimson", Name = "OMEN Crimson", Mode = 1, Effect = 0, Speed = 3, Level = 100, Colors = "FF1E27,E32636,B31217,FF3B4A", PreviewHex = "#E32636", IsBuiltIn = true },
                new LightPreset { Id = "lb_aurora", Name = "Aurora Flow", Mode = 1, Effect = 3, Speed = 2, Level = 100, Colors = "00FF87,00E5FF,3B82F6,7B2FF7", PreviewHex = "#00FF87", IsBuiltIn = true },
                new LightPreset { Id = "lb_fire", Name = "Fire Ember", Mode = 1, Effect = 1, Speed = 3, Level = 100, Colors = "FF0033,FF4500,FF8C00,FFA500", PreviewHex = "#FF4500", IsBuiltIn = true },
                new LightPreset { Id = "lb_ice", Name = "Ice Glacier", Mode = 1, Effect = 0, Speed = 3, Level = 100, Colors = "00D2FF,38BDF8,80E5FF,E0F7FA", PreviewHex = "#00D2FF", IsBuiltIn = true },
                new LightPreset { Id = "lb_white", Name = "Pure White", Mode = 1, Effect = 0, Speed = 3, Level = 100, Colors = "FFFFFF,FFFFFF,FFFFFF,FFFFFF", PreviewHex = "#FFFFFF", IsBuiltIn = true },
                new LightPreset { Id = "lb_cycle", Name = "Spectrum Cycle", Mode = 1, Effect = 2, Speed = 3, Level = 100, Colors = "FF0000,00FF00,0000FF,FFFF00", PreviewHex = "#9B5DE5", IsBuiltIn = true },
                new LightPreset { Id = "lb_stealth", Name = "Stealth Off", Mode = 0, Effect = 0, Speed = 1, Level = 0, Colors = "000000,000000,000000,000000", PreviewHex = "#333333", IsBuiltIn = true }
            };
        }

        public static List<LightPreset> Load() {
            var list = GetBuiltIns();
            if (!File.Exists(FilePath)) return list;
            try {
                string json = File.ReadAllText(FilePath, Encoding.UTF8);
                var lines = json.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                LightPreset cur = null;
                foreach (var raw in lines) {
                    string l = raw.Trim();
                    if (l.StartsWith("{")) cur = new LightPreset();
                    else if ((l.StartsWith("}") || l.StartsWith("},")) && cur != null) {
                        if (!string.IsNullOrEmpty(cur.Name)) {
                            cur.Mode = Math.Max(0, Math.Min(2, cur.Mode));
                            cur.Effect = Math.Max(0, Math.Min(4, cur.Effect));
                            cur.Speed = Math.Max(1, Math.Min(5, cur.Speed));
                            cur.Level = Math.Max(0, Math.Min(200, cur.Level));
                            cur.IsBuiltIn = false;
                            list.Add(cur);
                        }
                        cur = null;
                    } else if (cur != null) {
                        int colon = l.IndexOf(':');
                        if (colon < 0) continue;
                        string key = l.Substring(0, colon).Trim().Trim('"');
                        string val = l.Substring(colon + 1).Trim().TrimEnd(',');
                        if (val.StartsWith("\"") && val.EndsWith("\"") && val.Length >= 2) val = val.Substring(1, val.Length - 2);
                        int v;
                        if (string.Equals(key, "Id", StringComparison.OrdinalIgnoreCase)) cur.Id = val;
                        else if (string.Equals(key, "Name", StringComparison.OrdinalIgnoreCase)) cur.Name = val;
                        else if (string.Equals(key, "Mode", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, out v)) cur.Mode = v;
                        else if (string.Equals(key, "Effect", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, out v)) cur.Effect = v;
                        else if (string.Equals(key, "Speed", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, out v)) cur.Speed = v;
                        else if (string.Equals(key, "Level", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, out v)) cur.Level = v;
                        else if (string.Equals(key, "Colors", StringComparison.OrdinalIgnoreCase)) cur.Colors = val;
                        else if (string.Equals(key, "EffectZones", StringComparison.OrdinalIgnoreCase)) cur.EffectZones = val;
                        else if (string.Equals(key, "PreviewHex", StringComparison.OrdinalIgnoreCase)) cur.PreviewHex = val;
                    }
                }
            } catch { }
            return list;
        }

        public static void Save(List<LightPreset> all) {
            try {
                var userOnly = new List<LightPreset>();
                foreach (var p in all) if (!p.IsBuiltIn) userOnly.Add(p);
                var sb = new StringBuilder();
                sb.AppendLine("[");
                for (int i = 0; i < userOnly.Count; i++) {
                    var p = userOnly[i];
                    sb.AppendLine("  {");
                    sb.AppendLine("    \"Id\": \"" + Esc(p.Id) + "\",");
                    sb.AppendLine("    \"Name\": \"" + Esc(p.Name) + "\",");
                    sb.AppendLine("    \"Mode\": " + p.Mode + ",");
                    sb.AppendLine("    \"Effect\": " + p.Effect + ",");
                    sb.AppendLine("    \"Speed\": " + p.Speed + ",");
                    sb.AppendLine("    \"Level\": " + p.Level + ",");
                    sb.AppendLine("    \"Colors\": \"" + Esc(p.Colors) + "\",");
                    sb.AppendLine("    \"EffectZones\": \"" + Esc(p.EffectZones) + "\",");
                    sb.AppendLine("    \"PreviewHex\": \"" + Esc(p.PreviewHex) + "\"");
                    sb.Append("  }");
                    if (i < userOnly.Count - 1) sb.AppendLine(","); else sb.AppendLine();
                }
                sb.AppendLine("]");
                string json = sb.ToString();
                if (!string.Equals(json, lastSavedBarJson, StringComparison.Ordinal)) {
                    File.WriteAllText(FilePath, json, Encoding.UTF8);
                    lastSavedBarJson = json;
                }
            } catch { }
        }
        static string lastSavedBarJson;
        static string Esc(string s) { return string.IsNullOrEmpty(s) ? "" : s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "\\r"); }
    }
}

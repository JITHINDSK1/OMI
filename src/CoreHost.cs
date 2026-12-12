// SPDX-License-Identifier: GPL-3.0-or-later
// OMI — Pure Win32 core host (Tray, Hotkeys, WH_KEYBOARD_LL, Overlay, OSD, Power/Session lifecycle, Lazy WPF launcher).
// Runs < 5 MB WS in background and < 10 MB WS with Overlay ON by keeping WPF completely unloaded until ShowPanel().
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace Ohman {

    public static class IconMark {
        static readonly FontFamily MarkFontFamily = new FontFamily("Segoe UI");
        public static readonly Color[] ModeColors = {
            Color.FromArgb(54, 217, 137),   // Quiet / Eco
            Color.FromArgb(227, 38, 54),    // Balanced
            Color.FromArgb(255, 59, 74),    // Performance
            Color.FromArgb(255, 30, 39)     // Unleashed
        };

        public static IntPtr MakeHicon(Color c, int size, string label = null) {
            using (var bmp = DrawMark(c, size, label)) return bmp.GetHicon();
        }
        public static Bitmap DrawMark(Color c, int size) { return DrawMark(c, size, null); }
        public static Bitmap DrawMark(Color c, int size, string label) {
            var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp)) {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                float mid = size / 2f;
                float side = size * 0.74f;
                float radius = side * (label == null ? 0.15f : 0.11f);
                float half = side * 0.71f;
                using (var path = RoundSquare(mid, side, radius, mid))
                using (var b = new LinearGradientBrush(new PointF(0, mid - half - 1), new PointF(0, mid + half + 1), Shade(c, 0.24f), Shade(c, -0.28f)))
                    g.FillPath(b, path);
                if (label == null) return bmp;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                float em = size * (label.Length >= 3 ? 0.46f : 0.68f);
                using (var path = new GraphicsPath()) {
                    path.AddString(label, MarkFontFamily, (int)FontStyle.Bold, em, new PointF(0, 0), StringFormat.GenericTypographic);
                    var bounds = path.GetBounds();
                    using (var m = new Matrix()) { m.Translate(mid - bounds.X - bounds.Width / 2, mid - bounds.Y - bounds.Height / 2); path.Transform(m); }
                    using (var fill = new SolidBrush(Color.White)) g.FillPath(fill, path);
                }
            }
            return bmp;
        }
        public static void WriteIco(string path, Color c) {
            int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
            var blobs = new List<byte[]>();
            foreach (int s in sizes) {
                using (var bmp = DrawMark(c, s)) {
                    if (s >= 256) { using (var ms = new MemoryStream()) { bmp.Save(ms, ImageFormat.Png); blobs.Add(ms.ToArray()); } }
                    else blobs.Add(Dib32(bmp));
                }
            }
            using (var fs = File.Create(path))
            using (var w = new BinaryWriter(fs)) {
                w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++) {
                    int s = sizes[i];
                    w.Write((byte)(s >= 256 ? 0 : s)); w.Write((byte)(s >= 256 ? 0 : s));
                    w.Write((byte)0); w.Write((byte)0); w.Write((short)1); w.Write((short)32);
                    w.Write(blobs[i].Length); w.Write(offset);
                    offset += blobs[i].Length;
                }
                foreach (var b in blobs) w.Write(b);
            }
        }
        static byte[] Dib32(Bitmap bmp) {
            int w = bmp.Width, h = bmp.Height, maskRow = ((w + 31) / 32) * 4;
            using (var ms = new MemoryStream())
            using (var bw = new BinaryWriter(ms)) {
                bw.Write(40); bw.Write(w); bw.Write(h * 2); bw.Write((short)1); bw.Write((short)32);
                bw.Write(0); bw.Write(w * h * 4 + maskRow * h); bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0);
                for (int y = h - 1; y >= 0; y--)
                    for (int x = 0; x < w; x++) { var p = bmp.GetPixel(x, y); bw.Write(p.B); bw.Write(p.G); bw.Write(p.R); bw.Write(p.A); }
                bw.Write(new byte[maskRow * h]); bw.Flush(); return ms.ToArray();
            }
        }
        static Color Shade(Color c, float t) {
            int to = t > 0 ? 255 : 0; float k = Math.Abs(t);
            return Color.FromArgb(c.A, (int)Math.Round(c.R + (to - c.R) * k), (int)Math.Round(c.G + (to - c.G) * k), (int)Math.Round(c.B + (to - c.B) * k));
        }
        static GraphicsPath RoundSquare(float center, float side, float radius, float rotateAbout) {
            var p = new GraphicsPath();
            float x = center - side / 2, y = center - side / 2, d = radius * 2;
            p.AddArc(x, y, d, d, 180, 90); p.AddArc(x + side - d, y, d, d, 270, 90);
            p.AddArc(x + side - d, y + side - d, d, d, 0, 90); p.AddArc(x, y + side - d, d, d, 90, 90);
            p.CloseFigure();
            using (var m = new Matrix()) { m.RotateAt(45f, new PointF(rotateAbout, rotateAbout)); p.Transform(m); }
            return p;
        }
    }

    public interface IUiHost {
        void ShowPanel();
        void HideToTray();
        void UpdateFans(int[] levels);
        void UpdateKeyboard();
        void Shutdown();
    }

    public sealed class CoreHost {
        public static CoreHost Instance { get; private set; }

        public readonly Engine E;
        public readonly Sensors Sensors;
        readonly bool openSettingsOnStart;

        IntPtr hwnd;
        Win32Hud.WndProcDelegate wndProc;
        static ushort hostClass;
        bool trayAdded, hotkeysRegistered, exiting, resetting, quietExit;
        volatile bool uiVisible, uiThreadStarted, onBattery, readingFans, pendingUiOpen;

        volatile IOverlayHud overlay;
        readonly NativeOsd osd = new NativeOsd();
        readonly IntPtr[] modeIcons = new IntPtr[4];
        IntPtr trayTempHicon = IntPtr.Zero;
        int trayTempShown = int.MinValue;
        int lastFansRead1 = -1, lastFansRead2 = -1;

        // Keyboard lock, remapping & hotkeys (pure Win32)
        IntPtr llHook;
        LowLevelKeyboardProc llProc;
        bool keyboardLocked, winOHeld, fnQHeld, altWHeld;
        readonly Dictionary<uint, uint> remapTable = new Dictionary<uint, uint>();
        readonly object remapSync = new object();
        Action<uint> captureCallback;
        bool is5700Active;
        int modeBefore5700 = 1;
        FanMode fanBefore5700 = FanMode.Auto;
        int fan1Before5700 = 30, fan2Before5700 = 30;
        DateTime lockExpiresAt = DateTime.MinValue;

        // WPF UI STA thread state (lazy initialized on first ShowPanel)
        readonly object uiSync = new object();
        IUiHost uiHost;
        Thread listenThread;
        readonly ManualResetEvent stopListen = new ManualResetEvent(false);

        const uint WM_TRAY = Win32Hud.WM_APP + 10;
        const uint WM_APP_SHOW = Win32Hud.WM_APP + 11;
        const uint WM_APP_EXIT = Win32Hud.WM_APP + 12;
        const uint WM_APP_OVERLAY = Win32Hud.WM_APP + 13;
        const uint WM_APP_TRAY_ICON = Win32Hud.WM_APP + 14;
        const uint WM_APP_OSD = Win32Hud.WM_APP + 15;
        const uint WM_APP_TOGGLE = Win32Hud.WM_APP + 16;
        const uint WM_APP_POLL_RATE = Win32Hud.WM_APP + 17;

        const uint WM_HOTKEY = 0x0312, WM_COMMAND = 0x0111, WM_POWERBROADCAST = 0x0218, WM_WTSSESSION_CHANGE = 0x02B1;
        const uint WM_QUERYENDSESSION = 0x0011, WM_ENDSESSION = 0x0016, WM_DESTROY = 0x0002;
        const uint PBT_APMPOWERSTATUSCHANGE = 0x000A, PBT_APMRESUMEAUTOMATIC = 0x0012, PBT_POWERSETTINGCHANGE = 0x8013;
        const int WTS_SESSION_LOCK = 0x7, WTS_SESSION_UNLOCK = 0x8;
        IntPtr hDisplayNotify = IntPtr.Zero;
        bool wtsRegistered = false;
        bool displayOff = false, sessionLocked = false;

        [DllImport("user32.dll", SetLastError = true)]
        static extern IntPtr RegisterPowerSettingNotification(IntPtr hRecipient, ref Guid PowerSettingGuid, int Flags);
        [DllImport("user32.dll", SetLastError = true)]
        static extern bool UnregisterPowerSettingNotification(IntPtr Handle);
        [DllImport("wtsapi32.dll", SetLastError = true)]
        static extern bool WTSRegisterSessionNotification(IntPtr hWnd, int dwFlags);
        [DllImport("wtsapi32.dll", SetLastError = true)]
        static extern bool WTSUnRegisterSessionNotification(IntPtr hWnd);
        [StructLayout(LayoutKind.Sequential)]
        struct POWERBROADCAST_SETTING {
            public Guid PowerSetting;
            public int DataLength;
            public byte Data;
        }
        const int WM_LBUTTONUP = 0x0202, WM_RBUTTONUP = 0x0205, WM_CONTEXTMENU = 0x007B;
        const int WH_KEYBOARD_LL = 13, WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101, WM_SYSKEYDOWN = 0x0104, WM_SYSKEYUP = 0x0105;
        const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_SHIFT = 4, MOD_WIN = 8;
        const uint VK_F11 = 0x7A;
        const int VK_CONTROL = 0x11, VK_MENU = 0x12, VK_SHIFT = 0x10, VK_LWIN = 0x5B, VK_RWIN = 0x5C;

        const int TIMER_FANS = 1, TIMER_WS_TRIM = 2, TIMER_LOCK_CHECK = 3, TIMER_REMAP_UNSTICK = 4;
        const uint NIF_MESSAGE = 0x01, NIF_ICON = 0x02, NIF_TIP = 0x04;
        const uint NIM_ADD = 0x00, NIM_MODIFY = 0x01, NIM_DELETE = 0x02;
        const uint MF_STRING = 0x0000, MF_SEPARATOR = 0x0800, MF_POPUP = 0x0010, MF_CHECKED = 0x0008, MF_GRAYED = 0x0001;
        const uint TPM_RIGHTBUTTON = 0x0002, TPM_RETURNCMD = 0x0100, TPM_NONOTIFY = 0x0080;

        static readonly string[] ModeSubs = { "Quiet & cool · base TDP", "Dynamic power & cooling", "High performance · +15 W", "Unleashed · full thermal headroom" };

        delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);
        [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public Win32Hud.POINT pt; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct NOTIFYICONDATAW {
            public int cbSize;
            public IntPtr hWnd;
            public int uID;
            public uint uFlags;
            public uint uCallbackMessage;
            public IntPtr hIcon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
            public int dwState, dwStateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
            public int uTimeoutOrVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
            public int dwInfoFlags;
        }

        [DllImport("user32.dll")] static extern int GetMessageW(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);
        [DllImport("user32.dll")] static extern bool TranslateMessage(ref MSG lpMsg);
        [DllImport("user32.dll")] static extern IntPtr DispatchMessageW(ref MSG lpMsg);
        [DllImport("user32.dll")] static extern void PostQuitMessage(int nExitCode);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll")] static extern IntPtr SetWindowsHookExW(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vKey);
        [DllImport("user32.dll")] static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, IntPtr dwExtraInfo);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr hIcon);
        [DllImport("user32.dll")] static extern IntPtr CreatePopupMenu();
        [DllImport("user32.dll")] static extern bool DestroyMenu(IntPtr hMenu);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool AppendMenuW(IntPtr hMenu, uint uFlags, UIntPtr uIDNewItem, string lpNewItem);
        [DllImport("user32.dll")] static extern int TrackPopupMenuEx(IntPtr hmenu, uint fuFlags, int x, int y, IntPtr hwnd, IntPtr lptpm);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATAW lpData);

        public static void Run(Engine engine, Sensors sensors, bool showWindowOnStart, bool openSettings) {
            var host = new CoreHost(engine, sensors, openSettings);
            Instance = host;
            host.RunLoop(showWindowOnStart);
        }

        CoreHost(Engine engine, Sensors sensors, bool openSettings) {
            E = engine;
            Sensors = sensors;
            openSettingsOnStart = openSettings;
            onBattery = engine.OnBattery;
        }

        void RunLoop(bool showWindowOnStart) {
            CreateHostWindow();
            for (int i = 0; i < 4; i++) modeIcons[i] = IconMark.MakeHicon(IconMark.ModeColors[i], 32);
            AddTrayIcon();
            ReloadRemaps();
            ProfileManager.Instance.Initialize(E, Flash);

            if (E.S.Hotkeys) RegisterHotkeys();
            else if (E.S.KeyRemapEnabled) InstallKeyboardHook();

            E.StateChanged += OnEngineStateChanged;
            E.KeyPressed += OnOmenKeyPressed;
            Sensors.Updated += OnSensorsUpdated;

            UpdateOverlay();
            PollRate();
            StartShowListener();
            try {
                Guid dispGuid = new Guid("6FE69556-704A-47A0-8F24-C28D936FDA47"); // GUID_CONSOLE_DISPLAY_STATE
                hDisplayNotify = RegisterPowerSettingNotification(hwnd, ref dispGuid, 0);
                wtsRegistered = WTSRegisterSessionNotification(hwnd, 0);
            } catch { }

            if (!showWindowOnStart) Win32Hud.SetTimer(hwnd, new IntPtr(TIMER_WS_TRIM), 1200, IntPtr.Zero);
            if (showWindowOnStart) ShowPanel();
            else {
                NativeMemory.TrimFull();
            }

            MSG msg;
            while (GetMessageW(out msg, IntPtr.Zero, 0, 0) > 0) {
                TranslateMessage(ref msg);
                DispatchMessageW(ref msg);
            }
        }

        void CreateHostWindow() {
            wndProc = WndProc;
            IntPtr hInst = Win32Hud.GetModuleHandleW(null);
            if (hostClass == 0) {
                var wc = new Win32Hud.WNDCLASSEXW {
                    cbSize = (uint)Marshal.SizeOf(typeof(Win32Hud.WNDCLASSEXW)),
                    lpfnWndProc = wndProc, hInstance = hInst, lpszClassName = "OmiCoreHostWnd"
                };
                hostClass = Win32Hud.RegisterClassExW(ref wc);
            }
            hwnd = Win32Hud.CreateWindowExW(0, "OmiCoreHostWnd", Program.AppName, 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, hInst, IntPtr.Zero);
        }

        void AddTrayIcon() {
            var nid = new NOTIFYICONDATAW {
                cbSize = Marshal.SizeOf(typeof(NOTIFYICONDATAW)),
                hWnd = hwnd, uID = 1,
                uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
                uCallbackMessage = WM_TRAY,
                hIcon = modeIcons[E.ModeIndex],
                szTip = TrayTooltip()
            };
            trayAdded = Shell_NotifyIconW(NIM_ADD, ref nid);
        }

        string TrayTooltip() {
            string tip = Program.DisplayName + " \u00b7 " + E.ModeName + " \u00b7 " + E.CurrentTdp + " W" + (E.S.Fan == FanMode.Max ? " \u00b7 max fan" : "");
            return tip.Length > 120 ? tip.Substring(0, 120) : tip;
        }

        void RefreshTrayIcon() {
            if (!trayAdded || hwnd == IntPtr.Zero) return;
            IntPtr ic = (E.S.TrayTemp && trayTempHicon != IntPtr.Zero) ? trayTempHicon : modeIcons[E.ModeIndex];
            var nid = new NOTIFYICONDATAW {
                cbSize = Marshal.SizeOf(typeof(NOTIFYICONDATAW)),
                hWnd = hwnd, uID = 1,
                uFlags = NIF_ICON | NIF_TIP,
                hIcon = ic,
                szTip = TrayTooltip()
            };
            Shell_NotifyIconW(NIM_MODIFY, ref nid);
        }

        void UpdateTrayTemp(double cpu) {
            if (!E.S.TrayTemp || double.IsNaN(cpu)) {
                if (trayTempShown != int.MinValue) {
                    trayTempShown = int.MinValue;
                    if (trayTempHicon != IntPtr.Zero) { DestroyIcon(trayTempHicon); trayTempHicon = IntPtr.Zero; }
                    RefreshTrayIcon();
                }
                return;
            }
            int t = (int)Math.Round(cpu);
            int key = t * 4 + E.ModeIndex;
            if (key == trayTempShown) return;
            trayTempShown = key;
            IntPtr old = trayTempHicon;
            trayTempHicon = IconMark.MakeHicon(IconMark.ModeColors[E.ModeIndex], 32, t.ToString(CultureInfo.InvariantCulture));
            RefreshTrayIcon();
            if (old != IntPtr.Zero) DestroyIcon(old);
        }

        // ---------- Context Menu (pure Win32 CreatePopupMenu) ----------
        void ShowTrayMenu() {
            IntPtr menu = CreatePopupMenu();
            IntPtr fanSub = CreatePopupMenu();
            IntPtr scrSub = CreatePopupMenu();
            var actions = new Dictionary<int, Action>();
            int nextId = 100;

            AppendMenuW(menu, MF_STRING | MF_GRAYED, UIntPtr.Zero, Program.DisplayName + "  " + Program.Version);
            AppendMenuW(menu, MF_SEPARATOR, UIntPtr.Zero, null);
            for (int i = 0; i < 4; i++) {
                int idx = i;
                int id = nextId++;
                uint fl = MF_STRING | (E.ModeIndex == i ? MF_CHECKED : 0);
                AppendMenuW(menu, fl, new UIntPtr((uint)id), Engine.ModeNames[i]);
                actions[id] = delegate { ThreadPool.QueueUserWorkItem(delegate { E.SetMode(idx, false); }); };
            }
            AppendMenuW(menu, MF_SEPARATOR, UIntPtr.Zero, null);

            for (int i = 0; i < Choice.Fan.Length; i++) {
                if (Choice.FanModes[i] == FanMode.Turbo6200) continue;
                FanMode m = Choice.FanModes[i];
                int id = nextId++;
                uint fl = MF_STRING | (E.S.Fan == m ? MF_CHECKED : 0);
                AppendMenuW(fanSub, fl, new UIntPtr((uint)id), Choice.Fan[i]);
                actions[id] = delegate { ThreadPool.QueueUserWorkItem(delegate { E.SetFan(m, E.S.Fan1, E.S.Fan2, false); }); };
            }
            AppendMenuW(menu, MF_POPUP, new UIntPtr((ulong)fanSub.ToInt64()), "Fan");

            int[] hzList = Display.Choices();
            int hzNow = Display.CurrentHz();
            foreach (int hz in hzList) {
                int h = hz; int id = nextId++;
                AppendMenuW(scrSub, MF_STRING | (hzNow == h ? MF_CHECKED : 0), new UIntPtr((uint)id), h + " Hz refresh rate");
                actions[id] = delegate { ThreadPool.QueueUserWorkItem(delegate { E.SetRefreshRate(h); }); };
            }
            var gfxModes = new List<int>();
            foreach (int m in new[] { 0, 1, 2, 3 }) if (E.GpuModeOffered(m)) gfxModes.Add(m);
            if (gfxModes.Count >= 2) {
                if (hzList.Length > 0) AppendMenuW(scrSub, MF_SEPARATOR, UIntPtr.Zero, null);
                int curGfx = E.GpuModePending >= 0 ? E.GpuModePending : E.GpuMode;
                foreach (int m in gfxModes) {
                    int gm = m; int id = nextId++;
                    AppendMenuW(scrSub, MF_STRING | (curGfx == gm ? MF_CHECKED : 0), new UIntPtr((uint)id), Engine.GpuModeNames[gm] + " graphics");
                    actions[id] = delegate { SwitchGraphicsNative(gm); };
                }
            }
            if (hzList.Length > 0 || gfxModes.Count >= 2) AppendMenuW(menu, MF_POPUP, new UIntPtr((ulong)scrSub.ToInt64()), "Screen");

            if (E.Light != null) {
                int idL = nextId++;
                AppendMenuW(menu, MF_STRING | (E.S.Light != 0 ? MF_CHECKED : 0), new UIntPtr((uint)idL), "Keyboard lighting");
                actions[idL] = delegate {
                    int fx = E.S.LightEffect;
                    int lm = E.S.Light == 0 ? 1 : 0;
                    ThreadPool.QueueUserWorkItem(delegate { E.SetLight(lm, fx, false); });
                };
            }

            AppendMenuW(menu, MF_SEPARATOR, UIntPtr.Zero, null);
            int idOem = nextId++; AppendMenuW(menu, MF_STRING, new UIntPtr((uint)idOem), "Restore OEM defaults");
            actions[idOem] = delegate { ThreadPool.QueueUserWorkItem(delegate { E.RestoreOemNow(); }); };
            int idShow = nextId++; AppendMenuW(menu, MF_STRING, new UIntPtr((uint)idShow), "Show " + Program.DisplayName);
            actions[idShow] = ShowPanel;
            int idExit = nextId++; AppendMenuW(menu, MF_STRING, new UIntPtr((uint)idExit), "Exit");
            actions[idExit] = delegate { ExitApp(false); };

            Win32Hud.POINT pt;
            Win32Hud.GetCursorPos(out pt);
            SetForegroundWindow(hwnd);
            int picked = TrackPopupMenuEx(menu, TPM_RETURNCMD | TPM_NONOTIFY | TPM_RIGHTBUTTON, pt.X, pt.Y, hwnd, IntPtr.Zero);
            DestroyMenu(fanSub); DestroyMenu(scrSub); DestroyMenu(menu);
            Action act;
            if (picked > 0 && actions.TryGetValue(picked, out act)) act();
        }

        public void SwitchGraphicsNative(int m) {
            int current = E.GpuModePending >= 0 ? E.GpuModePending : E.GpuMode;
            if (m == current) return;
            int r = Win32Hud.MessageBoxW(IntPtr.Zero,
                "Switch graphics to " + Engine.GpuModeNames[m] + "?\n\nThe change is written now and takes effect after a restart.\n\nRestart now?",
                Program.DisplayName, 0x00000023); // MB_YESNOCANCEL | MB_ICONQUESTION
            if (r == 2) return; // IDCANCEL
            if (!E.SetGpuMode(m)) return;
            if (r == 6) {
                try { Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), "/r /t 5 /c \"" + Program.DisplayName + ": graphics mode change\"") { CreateNoWindow = true, UseShellExecute = false }); }
                catch { }
            }
        }

        // ---------- Lazy WPF MainWindow ----------
        public void ShowPanel() {
            if (exiting) return;
            if (hwnd != IntPtr.Zero && Thread.CurrentThread.ManagedThreadId != threadId) {
                Win32Hud.PostMessageW(hwnd, WM_APP_SHOW, IntPtr.Zero, IntPtr.Zero);
                return;
            }
            EnsureUiThread();
            lock (uiSync) {
                if (uiHost != null) uiHost.ShowPanel();
                else pendingUiOpen = true;
            }
        }
        public void TogglePanel() {
            if (uiVisible) {
                lock (uiSync) { if (uiHost != null) uiHost.HideToTray(); }
            } else ShowPanel();
        }

        int threadId = Thread.CurrentThread.ManagedThreadId;

        void EnsureUiThread() {
            lock (uiSync) {
                if (uiThreadStarted) return;
                uiThreadStarted = true;
                var t = new Thread(delegate() {
                    WpfLauncher.RunUiLoop(E, Sensors, openSettingsOnStart, delegate(IUiHost host) {
                        lock (uiSync) { uiHost = host; }
                    }, delegate() {
                        lock (uiSync) {
                            bool open = pendingUiOpen;
                            pendingUiOpen = false;
                            return open;
                        }
                    });
                }) { IsBackground = true, Name = "omi-wpf-ui" };
                t.SetApartmentState(ApartmentState.STA);
                t.Start();
            }
        }

        public void SetUiVisible(bool vis) {
            if (uiVisible == vis) return;
            uiVisible = vis;
            if (hwnd != IntPtr.Zero) {
                if (vis) Win32Hud.KillTimer(hwnd, new IntPtr(TIMER_WS_TRIM));
                else Win32Hud.SetTimer(hwnd, new IntPtr(TIMER_WS_TRIM), 1200, IntPtr.Zero);
            }
            PollRate();
            if (vis) {
                if (dashboardTelemetry) Sensors.RequestGpuRefresh();
                if (panelFanTelemetry) ReadFansAsync();
            } else {
                ThreadPool.QueueUserWorkItem(delegate { Thread.Sleep(250); if (!uiVisible) NativeMemory.TrimFull(); });
            }
        }

        // ---------- Overlay & OSD ----------
        string appliedOverlayProfiles;
        bool appliedAllStats;
        volatile OverlayDemand overlayDemand;
        int overlayCpuTempInterval, overlayGpuTempInterval;
        internal string FrameCaptureStatus { get { var window = overlay as OverlayWindow; return window == null ? null : window.FrameCaptureStatus; } }

        internal string ReadOverlayValue(string id) {
            var window = overlay as OverlayWindow;
            return window == null ? null : window.ReadValue(id);
        }

        internal double[] ReadOverlayGraph(string id) {
            var window = overlay as OverlayWindow;
            return window == null ? null : window.ReadGraph(id);
        }

        public void UpdateOverlay() {
            if (hwnd == IntPtr.Zero) return;
            if (Thread.CurrentThread.ManagedThreadId != threadId) { Win32Hud.PostMessageW(hwnd, WM_APP_OVERLAY, IntPtr.Zero, IntPtr.Zero); return; }
            string config = E.S.OverlayProfiles;
            bool allStats = E.S.OverlayAllStats;
            if (!E.S.OverlayShow || appliedAllStats != allStats || (allStats && appliedOverlayProfiles != config)) {
                if (overlay != null) { overlay.Close(); overlay = null; }
                overlayDemand = OverlayDemand.None;
                overlayCpuTempInterval = overlayGpuTempInterval = 0;
            }
            if (E.S.OverlayShow && overlay == null && !allStats) {
                var compact = new CompactOverlayWindow(E, Sensors);
                compact.Show();
                if (compact.IsVisible) {
                    overlay = compact;
                    overlayDemand = OverlayDemand.Shared | OverlayDemand.GpuLoad | OverlayDemand.Fans;
                    if (lastFansRead1 >= 0) compact.UpdateFans(new[] { lastFansRead1, lastFansRead2 });
                    ReadFansAsync();
                } else compact.Close();
            } else if (E.S.OverlayShow && overlay == null && allStats && (!appliedAllStats || appliedOverlayProfiles != config)) {
                var profiles = OverlayLayouts.Parse(config);
                var layout = profiles.Active;
                if (layout.Demand != OverlayDemand.None) {
                    overlay = new OverlayWindow(E, Sensors, layout, delegate(int x, int y) {
                        lock (E.S) {
                            if (E.S.OverlayProfiles != appliedOverlayProfiles) return;
                            layout.X = x; layout.Y = y;
                            appliedOverlayProfiles = E.S.OverlayProfiles = profiles.Serialize();
                            E.S.Save();
                        }
                    });
                    overlay.Show();
                    if (overlay.IsVisible) {
                        overlayDemand = layout.Demand;
                        overlayCpuTempInterval = layout.TemperatureInterval("cpu.temp");
                        overlayGpuTempInterval = layout.TemperatureInterval("gpu.temp");
                        if ((overlayDemand & OverlayDemand.Fans) != 0) ReadFansAsync();
                    } else {
                        overlay.Close();
                        overlay = null;
                    }
                }
            }
            appliedAllStats = allStats;
            appliedOverlayProfiles = E.S.OverlayShow ? config : null;
            if (overlay != null) overlay.ApplyPin(E.S.OverlayPin);
            PollRate();
        }

        public void Flash(string title, string detail, int mode, int durationMs = 1400) {
            Color c = mode >= 0 && mode < IconMark.ModeColors.Length ? IconMark.ModeColors[mode] : IconMark.ModeColors[1];
            string arg = title + "\n" + (detail ?? "") + "\n" + c.ToArgb() + "\n" + durationMs;
            if (hwnd != IntPtr.Zero && Thread.CurrentThread.ManagedThreadId != threadId) {
                lock (pendingOsdLock) pendingOsd = arg;
                Win32Hud.PostMessageW(hwnd, WM_APP_OSD, IntPtr.Zero, IntPtr.Zero);
                return;
            }
            osd.Flash(title, detail, c, durationMs);
        }
        readonly object pendingOsdLock = new object();
        string pendingOsd;

        // ---------- Sensor & Fan Sync ----------
        void OnEngineStateChanged() {
            if (hwnd != IntPtr.Zero) Win32Hud.PostMessageW(hwnd, WM_APP_TRAY_ICON, IntPtr.Zero, IntPtr.Zero);
        }
        void OnSensorsUpdated(SensorSnapshot s) {
            onBattery = s.OnBattery;
            if (hwnd != IntPtr.Zero && E.S.TrayTemp) Win32Hud.PostMessageW(hwnd, WM_APP_TRAY_ICON, IntPtr.Zero, IntPtr.Zero);
        }
        volatile bool dashboardTelemetry = true, panelFanTelemetry = true;
        internal void SetPanelTelemetry(bool dashboard, bool fans) {
            bool refreshGpu = dashboard && !dashboardTelemetry && uiVisible;
            dashboardTelemetry = dashboard;
            panelFanTelemetry = fans;
            PollRate();
            if (refreshGpu) Sensors.RequestGpuRefresh();
        }

        bool NeedsFanReadout {
            get { return (uiVisible && panelFanTelemetry) || (overlayDemand & OverlayDemand.Fans) != 0; }
        }

        bool fanPollTimerActive;
        public void PollRate() {
            if (hwnd != IntPtr.Zero && Thread.CurrentThread.ManagedThreadId != threadId) {
                Win32Hud.PostMessageW(hwnd, WM_APP_POLL_RATE, IntPtr.Zero, IntPtr.Zero);
                return;
            }
            var optional = overlayDemand & OverlayDemand.Optional;
            if (uiVisible && dashboardTelemetry) optional |= OverlayDemand.Optional;
            Sensors.SetOptionalDemand(optional);
            bool uiActive = (uiVisible && (dashboardTelemetry || panelFanTelemetry)) || overlay is CompactOverlayWindow;
            Sensors.SkipGpu = E.GpuMode == 3 || (onBattery && !uiActive);
            // Keep sensor polling accurate and timely even in background (2-5s max instead of 15-30s).
            int ms = uiActive ? E.S.PollMs
                   : onBattery ? Math.Max(3000, E.S.PollMs)
                   :             Math.Max(2000, E.S.PollMs);
            // An FPS-only or blank overlay leaves hardware polling at its baseline cadence.
            if (overlayCpuTempInterval > 0) ms = Math.Min(ms, overlayCpuTempInterval);
            if (!Sensors.SkipGpu && overlayGpuTempInterval > 0) ms = Math.Min(ms, Math.Max(1000, overlayGpuTempInterval));
            Sensors.GpuOverlayInterval = overlayGpuTempInterval;
            Sensors.SetInterval(ms);
            if (hwnd != IntPtr.Zero) {
                bool fansNeeded = NeedsFanReadout;
                if (fansNeeded != fanPollTimerActive) {
                    if (fansNeeded) fanPollTimerActive = Win32Hud.SetTimer(hwnd, new IntPtr(TIMER_FANS), 2000, IntPtr.Zero) != IntPtr.Zero;
                    else { Win32Hud.KillTimer(hwnd, new IntPtr(TIMER_FANS)); fanPollTimerActive = false; }
                }
            }
        }
        void ReadFansAsync() {
            if (!NeedsFanReadout || readingFans || (!E.BiosOk && !E.Hw.IsDemo)) return;
            readingFans = true;
            ThreadPool.QueueUserWorkItem(delegate {
                try {
                    if (!NeedsFanReadout) return;
                    int[] f = E.Hw.GetFanLevels();
                    if (f != null && f.Length > 0) {
                        lastFansRead1 = f[0];
                        lastFansRead2 = f.Length > 1 ? f[1] : f[0];
                        var window = overlay;
                        if (window != null && (overlayDemand & OverlayDemand.Fans) != 0) window.UpdateFans(f);
                        lock (uiSync) {
                            if (uiHost != null && uiVisible && panelFanTelemetry) uiHost.UpdateFans(f);
                        }
                    }
                } catch { }
                finally { readingFans = false; }
            });
        }

        void CheckWorkingSet() {
            bool ovVis = overlay != null && overlay.IsVisible;
            long cap = uiVisible ? (15L * 1024L * 1024L)
                     : ovVis     ? (6L * 1024L * 1024L)
                     :             (3584L * 1024L);
            if (NativeMemory.WorkingSetBytes() > cap) {
                // While MainWindow is open, trim cold OS pages ONLY (zero GC pauses -> smooth 60fps animations).
                NativeMemory.TrimOsOnly();
            }
        }

        // ---------- Hotkeys, Remapping & Keyboard Lock ----------
        public bool IsKeyboardLocked { get { return keyboardLocked; } }
        public void SetKeyboardLocked(bool locked) {
            keyboardLocked = locked;
            if (locked) {
                lockExpiresAt = DateTime.Now.AddMinutes(10);
                if (hwnd != IntPtr.Zero) Win32Hud.SetTimer(hwnd, new IntPtr(TIMER_LOCK_CHECK), 5000, IntPtr.Zero);
            } else {
                lockExpiresAt = DateTime.MinValue;
                if (hwnd != IntPtr.Zero) Win32Hud.KillTimer(hwnd, new IntPtr(TIMER_LOCK_CHECK));
            }
            Flash(locked ? "Keyboard Locked" : "Keyboard Restored", locked ? "Ctrl+Alt+K or 10 min auto-unlock" : "Input active", E.ModeIndex, 1600);
            lock (uiSync) { if (uiHost != null && uiVisible) uiHost.UpdateKeyboard(); }
        }
        public void SetKeyCapture(Action<uint> cb) { captureCallback = cb; }
        public void ReloadRemaps() {
            lock (remapSync) {
                remapTable.Clear();
                if (string.IsNullOrEmpty(E.S.KeyRemaps)) return;
                foreach (string pair in E.S.KeyRemaps.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)) {
                    int col = pair.IndexOf(':');
                    if (col > 0) {
                        uint s, d;
                        if (uint.TryParse(pair.Substring(0, col), out s) && uint.TryParse(pair.Substring(col + 1), out d) && s > 0 && d > 0)
                            remapTable[s] = d;
                    }
                }
            }
        }
        public void RegisterHotkeys() {
            if (hotkeysRegistered || hwnd == IntPtr.Zero) return;
            RegisterHotKey(hwnd, 1, MOD_CONTROL | MOD_ALT, (uint)'E');
            RegisterHotKey(hwnd, 2, MOD_CONTROL | MOD_ALT, (uint)'B');
            RegisterHotKey(hwnd, 3, MOD_CONTROL | MOD_ALT, (uint)'P');
            RegisterHotKey(hwnd, 4, MOD_CONTROL | MOD_ALT, (uint)'X');
            RegisterHotKey(hwnd, 5, MOD_CONTROL | MOD_ALT, (uint)'M');
            RegisterHotKey(hwnd, 6, MOD_CONTROL | MOD_ALT, (uint)'O');
            RegisterHotKey(hwnd, 7, MOD_SHIFT, VK_F11);
            RegisterHotKey(hwnd, 8, MOD_WIN, (uint)'O');
            RegisterHotKey(hwnd, 9, MOD_ALT, (uint)'Q');
            RegisterHotKey(hwnd, 10, MOD_ALT, (uint)'W');
            InstallKeyboardHook();
            hotkeysRegistered = true;
        }
        public void UnregisterHotkeys() {
            if (hotkeysRegistered && hwnd != IntPtr.Zero) {
                for (int i = 1; i <= 10; i++) UnregisterHotKey(hwnd, i);
                hotkeysRegistered = false;
            }
            if (llHook != IntPtr.Zero) { UnhookWindowsHookEx(llHook); llHook = IntPtr.Zero; llProc = null; }
        }
        public void InstallKeyboardHook() {
            if (llHook != IntPtr.Zero) return;
            llProc = GlobalKeyHook;
            llHook = SetWindowsHookExW(WH_KEYBOARD_LL, llProc, Win32Hud.GetModuleHandleW(null), 0);
        }

        IntPtr GlobalKeyHook(int nCode, IntPtr wParam, IntPtr lParam) {
            if (nCode >= 0) {
                int msg = wParam.ToInt32();
                if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN || msg == WM_KEYUP || msg == WM_SYSKEYUP) {
                    uint vk = (uint)Marshal.ReadInt32(lParam);
                    uint flags = (uint)Marshal.ReadInt32(lParam, 8);

                    var cap = captureCallback;
                    if (cap != null && (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN)) {
                        captureCallback = null;
                        ThreadPool.QueueUserWorkItem(delegate { cap(vk); });
                        return new IntPtr(1);
                    }
                    if ((flags & 0x10) == 0 && E.S.KeyRemapEnabled) {
                        uint targetVk = 0;
                        bool found;
                        lock (remapSync) found = remapTable.TryGetValue(vk, out targetVk);
                        if (found) {
                            bool isExt = (flags & 1) != 0 || targetVk == 0x25 || targetVk == 0x26 || targetVk == 0x27 || targetVk == 0x28 || targetVk == 0x2D || targetVk == 0x2E || targetVk == 0xA3 || targetVk == 0xA5;
                            uint ext = isExt ? 1u : 0u;
                            if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN) keybd_event((byte)targetVk, 0, ext, IntPtr.Zero);
                            else keybd_event((byte)targetVk, 0, ext | 2u, IntPtr.Zero);
                            return new IntPtr(1);
                        }
                    }
                    if (vk == (uint)'K' && (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN)) {
                        if ((GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0 && (GetAsyncKeyState(VK_MENU) & 0x8000) != 0) {
                            bool nextLock = !keyboardLocked;
                            ThreadPool.QueueUserWorkItem(delegate { SetKeyboardLocked(nextLock); });
                            return new IntPtr(1);
                        }
                    }
                    if (keyboardLocked) {
                        bool winDown = (GetAsyncKeyState(VK_LWIN) & 0x8000) != 0 || (GetAsyncKeyState(VK_RWIN) & 0x8000) != 0;
                        bool altDown = (GetAsyncKeyState(VK_MENU) & 0x8000) != 0;
                        if (!((vk == (uint)'O' && winDown) || (vk == (uint)'Q' && altDown))) return new IntPtr(1);
                    }
                    if (E.S.Hotkeys) {
                        if (vk == (uint)'O') {
                            if (msg == WM_KEYUP || msg == WM_SYSKEYUP) winOHeld = false;
                            else {
                                bool winDown = (GetAsyncKeyState(VK_LWIN) & 0x8000) != 0 || (GetAsyncKeyState(VK_RWIN) & 0x8000) != 0;
                                bool other = (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0 || (GetAsyncKeyState(VK_MENU) & 0x8000) != 0 || (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0;
                                if (winDown && !other) {
                                    if (!winOHeld) { winOHeld = true; ThreadPool.QueueUserWorkItem(delegate { CycleOverlayWithFlash(); }); }
                                    return new IntPtr(1);
                                }
                            }
                        } else if (vk == (uint)'Q') {
                            if (msg == WM_KEYUP || msg == WM_SYSKEYUP) fnQHeld = false;
                            else {
                                bool alt = (GetAsyncKeyState(VK_MENU) & 0x8000) != 0, ctrl = (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0, sh = (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0;
                                bool win = (GetAsyncKeyState(VK_LWIN) & 0x8000) != 0 || (GetAsyncKeyState(VK_RWIN) & 0x8000) != 0;
                                if (alt && !ctrl && !sh && !win) {
                                    if (!fnQHeld) { fnQHeld = true; ThreadPool.QueueUserWorkItem(delegate { Toggle5700WithFlash(); }); }
                                    return new IntPtr(1);
                                }
                            }
                        } else if (vk == (uint)'W') {
                            if (msg == WM_KEYUP || msg == WM_SYSKEYUP) altWHeld = false;
                            else {
                                bool alt = (GetAsyncKeyState(VK_MENU) & 0x8000) != 0, ctrl = (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0, sh = (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0;
                                bool win = (GetAsyncKeyState(VK_LWIN) & 0x8000) != 0 || (GetAsyncKeyState(VK_RWIN) & 0x8000) != 0;
                                if (alt && !ctrl && !sh && !win) {
                                    if (!altWHeld) { altWHeld = true; ThreadPool.QueueUserWorkItem(delegate { ProfileManager.Instance.CycleNextProfile(); }); }
                                    return new IntPtr(1);
                                }
                            }
                        }
                    }
                }
            }
            return CallNextHookEx(llHook, nCode, wParam, lParam);
        }

        void OnOmenKeyPressed(KeyAction a) {
            switch (a) {
                case KeyAction.Cycle: CycleWithFlash(); break;
                case KeyAction.Show: TogglePanel(); break;
                case KeyAction.MaxFan: ToggleMaxWithFlash(); break;
            }
        }
        bool EnsureEmeConfirmedNative() {
            if (E.S.EmeConfirmed) return true;
            int r = Win32Hud.MessageBoxW(IntPtr.Zero,
                "Unleashed removes HP's normal battery fan restrictions so you can run up to 5,700 RPM anytime.\n\nSwitch to Unleashed now?",
                Program.DisplayName, 0x00000034);
            if (r != 6) return false;
            E.S.EmeConfirmed = true; E.S.Save(); return true;
        }
        string TempSummary() {
            string c = double.IsNaN(E.CpuTemp) ? "--" : ((int)Math.Round(E.CpuTemp)) + "\u00b0C";
            string g = double.IsNaN(E.GpuTemp) ? "--" : ((int)Math.Round(E.GpuTemp)) + "\u00b0C";
            return "CPU " + c + " \u00b7 GPU " + g;
        }
        void CycleWithFlash() {
            int next = (E.ModeIndex + 1) % 4;
            if (next == 3 && !EnsureEmeConfirmedNative()) return;
            Flash(Engine.ModeNames[next] + " mode", ModeSubs[next], next);
            is5700Active = false;
            E.SetMode(next, false);
        }
        void CycleOverlayWithFlash() {
            int next = (E.ModeIndex + 1) % 4;
            if (next == 3 && !EnsureEmeConfirmedNative()) return;
            is5700Active = false; modeBefore5700 = next;
            Flash(Engine.ModeNames[next] + " mode", TempSummary() + " \u00b7 " + ModeSubs[next], next, 5000);
            E.SetMode(next, false);
        }
        void ToggleMaxWithFlash() {
            bool toMax = E.S.Fan != FanMode.Max;
            Flash(toMax ? "Max fan" : "Fans auto", toMax ? "Cooling to max" : "Back to curve", E.ModeIndex);
            E.ToggleMaxFan();
        }
        void Toggle5700WithFlash() {
            bool currentIs5700 = is5700Active || (E.IsEme && (E.S.Fan == FanMode.Max || (E.S.Fan == FanMode.Manual && E.S.Fan1 >= 57 && (E.FanCount < 2 || E.S.Fan2 >= 57))));
            if (!currentIs5700) {
                if (!EnsureEmeConfirmedNative()) return;
                modeBefore5700 = E.ModeIndex;
                fanBefore5700 = (E.S.Fan == FanMode.Max || (E.S.Fan == FanMode.Manual && E.S.Fan1 >= 57)) ? FanMode.Auto : E.S.Fan;
                fan1Before5700 = E.S.Fan1 >= 57 ? 30 : E.S.Fan1;
                fan2Before5700 = E.S.Fan2 >= 57 ? 30 : E.S.Fan2;
                is5700Active = true;
                E.SetMode(3, false);
                E.SetFan(FanMode.Manual, 57, 57, false);
                Flash("5700 RPM Fans Enabled", TempSummary() + " \u00b7 Unleashed Turbo", 3);
            } else {
                is5700Active = false;
                int restoreMode = modeBefore5700;
                E.SetMode(restoreMode, false);
                E.SetFan(fanBefore5700, fan1Before5700, fan2Before5700, false);
                Flash("5700 RPM Fans Disabled", TempSummary() + " \u00b7 Restored " + Engine.ModeNames[restoreMode], restoreMode);
            }
        }

        // ---------- IPC Wait Handle & Shutdown ----------
        void StartShowListener() {
            listenThread = new Thread(delegate() {
                var handles = new List<WaitHandle>();
                if (Program.ShowEvent != null) handles.Add(Program.ShowEvent);
                if (Program.ExitEvent != null) handles.Add(Program.ExitEvent);
                if (handles.Count == 0) return;
                handles.Add(stopListen);
                var arr = handles.ToArray();
                while (!exiting) {
                    try {
                        int i = WaitHandle.WaitAny(arr, Timeout.Infinite);
                        if (arr[i] == stopListen) break;
                        if (arr[i] == Program.ExitEvent) {
                            Log.Write("exit requested by another instance");
                            Win32Hud.PostMessageW(hwnd, WM_APP_EXIT, IntPtr.Zero, IntPtr.Zero);
                            break;
                        }
                        ShowPanel();
                    } catch { break; }
                }
            }) { IsBackground = true, Name = "show-listener" };
            listenThread.Start();
        }

        public void RequestExit(bool quiet, bool reset) {
            resetting = reset;
            quietExit = quiet;
            if (hwnd != IntPtr.Zero) Win32Hud.PostMessageW(hwnd, WM_APP_EXIT, IntPtr.Zero, IntPtr.Zero);
        }

        public void ExitApp(bool quiet) {
            if (exiting) return;
            exiting = true;
            if (quiet) quietExit = true;
            try {
                stopListen.Set();
                if (listenThread == null || listenThread.Join(1000)) stopListen.Close();
            } catch { }
            if (hwnd != IntPtr.Zero) {
                try { Win32Hud.KillTimer(hwnd, new IntPtr(TIMER_WS_TRIM)); } catch { }
                try { Win32Hud.KillTimer(hwnd, new IntPtr(TIMER_FANS)); } catch { }
                try { Win32Hud.KillTimer(hwnd, new IntPtr(TIMER_LOCK_CHECK)); } catch { }
                try { if (hDisplayNotify != IntPtr.Zero) { UnregisterPowerSettingNotification(hDisplayNotify); hDisplayNotify = IntPtr.Zero; } } catch { }
                try { if (wtsRegistered) { WTSUnRegisterSessionNotification(hwnd); wtsRegistered = false; } } catch { }
            }
            if (resetting) { try { E.S.Delete(); } catch { } }
            UnregisterHotkeys();
            if (trayAdded && hwnd != IntPtr.Zero) {
                var nid = new NOTIFYICONDATAW { cbSize = Marshal.SizeOf(typeof(NOTIFYICONDATAW)), hWnd = hwnd, uID = 1 };
                Shell_NotifyIconW(NIM_DELETE, ref nid);
                trayAdded = false;
            }
            foreach (var h in modeIcons) if (h != IntPtr.Zero) DestroyIcon(h);
            if (trayTempHicon != IntPtr.Zero) { DestroyIcon(trayTempHicon); trayTempHicon = IntPtr.Zero; }
            try { if (overlay != null) { overlay.Close(); overlay = null; } } catch { }
            try { osd.Dispose(); } catch { }
            lock (uiSync) {
                if (uiHost != null) uiHost.Shutdown();
            }
            try { E.Park(quietExit); } catch { }
            try { E.Dispose(); } catch { }
            try { Sensors.Dispose(); } catch { }
            Log.Write("exit");
            if (resetting) { try { Log.Delete(); } catch { } }
            PostQuitMessage(0);
        }

        IntPtr WndProc(IntPtr h, uint msg, IntPtr wParam, IntPtr lParam) {
            if (msg == WM_TRAY) {
                int ev = (int)(lParam.ToInt64() & 0xFFFF);
                if (ev == WM_LBUTTONUP) TogglePanel();
                else if (ev == WM_RBUTTONUP || ev == WM_CONTEXTMENU) ShowTrayMenu();
                return IntPtr.Zero;
            }
            if (msg == WM_APP_SHOW) { ShowPanel(); return IntPtr.Zero; }
            if (msg == WM_APP_EXIT) { ExitApp(quietExit); return IntPtr.Zero; }
            if (msg == WM_APP_POLL_RATE) { PollRate(); return IntPtr.Zero; }
            if (msg == WM_APP_OVERLAY) { UpdateOverlay(); return IntPtr.Zero; }
            if (msg == WM_APP_TRAY_ICON) { UpdateTrayTemp(E.CpuTemp); RefreshTrayIcon(); return IntPtr.Zero; }
            if (msg == WM_APP_OSD) {
                string raw; lock (pendingOsdLock) { raw = pendingOsd; }
                if (!string.IsNullOrEmpty(raw)) {
                    var parts = raw.Split('\n');
                    if (parts.Length >= 4) {
                        int argb, ms;
                        if (int.TryParse(parts[2], out argb) && int.TryParse(parts[3], out ms))
                            osd.Flash(parts[0], parts[1], Color.FromArgb(argb), ms);
                    }
                }
                return IntPtr.Zero;
            }
            if (msg == WM_HOTKEY) {
                int id = wParam.ToInt32();
                if (id >= 1 && id <= 4) {
                    int m = id - 1;
                    if (m != 3 || EnsureEmeConfirmedNative()) {
                        Flash(Engine.ModeNames[m] + " mode", ModeSubs[m], m);
                        ThreadPool.QueueUserWorkItem(delegate { E.SetMode(m, false); });
                    }
                }
                else if (id == 5) ThreadPool.QueueUserWorkItem(delegate { ToggleMaxWithFlash(); });
                else if (id == 6) TogglePanel();
                else if (id == 7) ThreadPool.QueueUserWorkItem(delegate { CycleWithFlash(); });
                else if (id == 8) ThreadPool.QueueUserWorkItem(delegate { CycleOverlayWithFlash(); });
                else if (id == 9) ThreadPool.QueueUserWorkItem(delegate { Toggle5700WithFlash(); });
                else if (id == 10) ThreadPool.QueueUserWorkItem(delegate { ProfileManager.Instance.CycleNextProfile(); });
                return IntPtr.Zero;
            }
            if (msg == Win32Hud.WM_TIMER) {
                int tid = wParam.ToInt32();
                if (tid == TIMER_FANS) ReadFansAsync();
                else if (tid == TIMER_WS_TRIM) CheckWorkingSet();
                else if (tid == TIMER_LOCK_CHECK && keyboardLocked && DateTime.Now >= lockExpiresAt) {
                    Log.Write("keyboard lock auto-unlocked after 10 min timeout");
                    SetKeyboardLocked(false);
                }
                return IntPtr.Zero;
            }
            if (msg == WM_POWERBROADCAST) {
                int ev = wParam.ToInt32();
                if (ev == PBT_APMRESUMEAUTOMATIC) E.OnResume();
                else if (ev == PBT_APMPOWERSTATUSCHANGE) {
                    onBattery = NativePower.IsOnBattery();
                    PollRate();
                    ThreadPool.QueueUserWorkItem(delegate { E.OnPowerSource(onBattery); });
                } else if (ev == PBT_POWERSETTINGCHANGE && lParam != IntPtr.Zero) {
                    try {
                        var ps = (POWERBROADCAST_SETTING)Marshal.PtrToStructure(lParam, typeof(POWERBROADCAST_SETTING));
                        if (ps.DataLength >= 1) {
                            displayOff = (ps.Data == 0);
                            E.SetDisplayOrSessionSuspended(displayOff || sessionLocked);
                        }
                    } catch { }
                }
                return new IntPtr(1);
            }
            if (msg == WM_WTSSESSION_CHANGE) {
                int ev = wParam.ToInt32();
                if (ev == WTS_SESSION_LOCK) { sessionLocked = true; E.SetDisplayOrSessionSuspended(true); }
                else if (ev == WTS_SESSION_UNLOCK) { sessionLocked = false; E.SetDisplayOrSessionSuspended(displayOff); }
                return IntPtr.Zero;
            }
            if (msg == WM_QUERYENDSESSION) return new IntPtr(1);
            if (msg == WM_ENDSESSION) { if (wParam != IntPtr.Zero) ExitApp(true); return IntPtr.Zero; }
            return Win32Hud.DefWindowProcW(h, msg, wParam, lParam);
        }
    }
}

// SPDX-License-Identifier: GPL-3.0-or-later
// OMI — Pure Win32 GDI+ layered HUD windows (zero WPF, zero Direct3D).
// OverlayWindow: always-on-top compact telemetry + expandable fan sliders.
// NativeOsd: click-through bottom-center toast/mode flash.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Threading;

namespace Ohman {

    internal static class Win32Hud {
        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr CreateWindowExW(int exStyle, string cls, string name, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
        [DllImport("user32.dll")] public static extern bool DestroyWindow(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hwnd, int nCmdShow);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] public static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pprSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
        [DllImport("user32.dll")] public static extern IntPtr SetTimer(IntPtr hWnd, IntPtr nIDEvent, uint uElapse, IntPtr lpTimerFunc);
        [DllImport("user32.dll")] public static extern bool KillTimer(IntPtr hWnd, IntPtr uIDEvent);
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT lpPoint);
        [DllImport("user32.dll")] public static extern IntPtr SetCapture(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool ReleaseCapture();
        [DllImport("user32.dll")] public static extern bool SystemParametersInfoW(uint uiAction, uint uiParam, ref RECT pvParam, uint fWinIni);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);
        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern ushort RegisterClassExW(ref WNDCLASSEXW lpwcx);
        [DllImport("user32.dll")] public static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] public static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmod, WinEventDelegate lpfn, uint idProcess, uint idThread, uint dwFlags);
        [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr hHook);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandleW(string mod);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr hdc, IntPtr hObj);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr hObj);
        [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr hdc);

        public delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
        public delegate void WinEventDelegate(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct WNDCLASSEXW {
            public uint cbSize, style;
            public WndProcDelegate lpfnWndProc;
            public int cbClsExtra, cbWndExtra;
            public IntPtr hInstance, hIcon, hCursor, hbrBackground;
            public string lpszMenuName, lpszClassName;
            public IntPtr hIconSm;
        }
        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int cx, cy; }
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] public struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
        [StructLayout(LayoutKind.Sequential)] public struct WINDOWPOS { public IntPtr hwnd, hwndInsertAfter; public int x, y, cx, cy; public uint flags; }

        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1), HWND_NOTOPMOST = new IntPtr(-2);
        public const int WS_POPUP = unchecked((int)0x80000000);
        public const int WS_EX_LAYERED = 0x00080000, WS_EX_TOOLWINDOW = 0x00000080, WS_EX_TOPMOST = 0x00000008, WS_EX_NOACTIVATE = 0x08000000, WS_EX_TRANSPARENT = 0x00000020;
        public const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010;
        public const int WM_MOUSEACTIVATE = 0x0021, MA_NOACTIVATE = 3, WM_WINDOWPOSCHANGING = 0x0046, WM_TIMER = 0x0113;
        public const int WM_LBUTTONDOWN = 0x0201, WM_LBUTTONUP = 0x0202, WM_MOUSEMOVE = 0x0200, WM_APP = 0x8000;
        public const uint GW_HWNDPREV = 3, EVENT_SYSTEM_FOREGROUND = 0x0003, WINEVENT_OUTOFCONTEXT = 0, SPI_GETWORKAREA = 48;

        public static GraphicsPath RoundedRect(float x, float y, float w, float h, float r) {
            var p = new GraphicsPath();
            float d = r * 2;
            p.AddArc(x, y, d, d, 180, 90);
            p.AddArc(x + w - d, y, d, d, 270, 90);
            p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            p.AddArc(x, y + h - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void BlitLayered(IntPtr hwnd, Bitmap bmp, int x, int y, byte alpha) {
            IntPtr hdc = CreateCompatibleDC(IntPtr.Zero);
            IntPtr hbm = bmp.GetHbitmap(Color.FromArgb(0));
            IntPtr old = SelectObject(hdc, hbm);
            var ptDst = new POINT { X = x, Y = y };
            var sz = new SIZE { cx = bmp.Width, cy = bmp.Height };
            var ptSrc = new POINT { X = 0, Y = 0 };
            var bf = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = alpha, AlphaFormat = 1 };
            UpdateLayeredWindow(hwnd, IntPtr.Zero, ref ptDst, ref sz, hdc, ref ptSrc, 0, ref bf, 2);
            SelectObject(hdc, old);
            DeleteObject(hbm);
            DeleteDC(hdc);
        }
    }

    internal interface IOverlayHud {
        bool IsVisible { get; }
        void Show();
        void Close();
        void UpdateFans(int[] fans);
        void ApplyPin(bool pin);
    }

    internal sealed class OverlayWindow : IOverlayHud {
        readonly Engine E;
        readonly Sensors sensors;
        readonly OverlayLayout layout;
        readonly Action<int, int> savePosition;
        readonly OverlayReadings readings;
        readonly bool showFanControls;
        readonly Font metricFont;

        IntPtr hwnd, fgHook;
        bool pinned, pinApplied;
        volatile bool isClosing, visible, fanPanelOpen;
        int repaintQueued;
        Bitmap surface;
        OverlayFrameCapture frames;
        int left = 24, top = 24, width = 186, height = 104;
        readonly object dataSync = new object();
        string actual1 = "--", actual2 = "--", statusText = "Auto (firmware curve)";
        Color statusColor = Color.FromArgb(148, 163, 184);
        int sl1Val = 18, sl2Val = 18, slMin = 18, slMax = 57;

        Rectangle rcToggle, rcSl1, rcSl2, rcApply, rcAuto, rc5700;
        int activeDragMode; // 0 none, 1 move window, 2 slider1, 3 slider2
        int dragStartX, dragStartY, winStartX, winStartY;

        static OverlayWindow activeWindow;
        static readonly Win32Hud.WndProcDelegate wndProc = Dispatch;
        static IntPtr Dispatch(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam) {
            var window = activeWindow;
            return window == null ? Win32Hud.DefWindowProcW(hwnd, msg, wParam, lParam) : window.WndProc(hwnd, msg, wParam, lParam);
        }
        Win32Hud.WinEventDelegate fgProc;
        static ushort regClass;

        const uint WM_APP_REPAINT = Win32Hud.WM_APP + 1;
        readonly Font FontUi, FontBold, FontMonoSmall;
        static readonly Color ColBg = Color.FromArgb(228, 13, 15, 20);
        static readonly Color ColBorder = Color.FromArgb(90, 255, 255, 255);
        static readonly Color ColDim = Color.FromArgb(148, 163, 184);
        static readonly Color ColAccent = Color.FromArgb(59, 130, 246);
        static readonly Color ColWarn = Color.FromArgb(245, 158, 11);
        static readonly Color ColBtn = Color.FromArgb(35, 255, 255, 255);
        static readonly Color ColSep = Color.FromArgb(50, 255, 255, 255);

        public bool IsVisible { get { return visible && hwnd != IntPtr.Zero; } }

        internal OverlayWindow(Engine engine, Sensors sensors, OverlayLayout layout, Action<int, int> savePosition) {
            E = engine;
            this.sensors = sensors;
            this.layout = layout;
            this.savePosition = savePosition;
            readings = new OverlayReadings(layout);
            showFanControls = layout.FanControls;
            metricFont = new Font("Segoe UI", layout.FontSize);
            left = layout.X; top = layout.Y;
            pinned = E.S.OverlayPin;
            if (showFanControls) {
                FontUi = new Font("Segoe UI", 8.5f);
                FontBold = new Font("Segoe UI", 8.0f, FontStyle.Bold);
                FontMonoSmall = new Font("Consolas", 8.0f);
                SeedSliders();
                UpdateStatusText();
                E.StateChanged += OnEngineState;
            }
            if (readings.UsesSensors) {
                OnSensors(this.sensors.Current);
                this.sensors.Updated += OnSensors;
            }
        }

        internal string FrameCaptureStatus { get { var capture = frames; return capture == null ? null : capture.Status; } }

        internal string ReadValue(string id) { return readings.ReadValue(id); }
        internal double[] ReadGraph(string id) { return readings.ReadGraph(id); }

        void EnsureWindow() {
            if (hwnd != IntPtr.Zero) return;
            activeWindow = this;
            IntPtr hInst = Win32Hud.GetModuleHandleW(null);
            if (regClass == 0) {
                var wc = new Win32Hud.WNDCLASSEXW {
                    cbSize = (uint)Marshal.SizeOf(typeof(Win32Hud.WNDCLASSEXW)),
                    lpfnWndProc = wndProc,
                    hInstance = hInst,
                    lpszClassName = "OmiNativeStatsOverlay"
                };
                regClass = Win32Hud.RegisterClassExW(ref wc);
            }
            int ex = Win32Hud.WS_EX_LAYERED | Win32Hud.WS_EX_TOOLWINDOW | Win32Hud.WS_EX_NOACTIVATE | (pinned ? Win32Hud.WS_EX_TOPMOST : 0);
            hwnd = Win32Hud.CreateWindowExW(ex, "OmiNativeStatsOverlay", "OMI Overlay", Win32Hud.WS_POPUP, left, top, width, height, IntPtr.Zero, IntPtr.Zero, hInst, IntPtr.Zero);

        }

        public void Show() {
            if (hwnd == IntPtr.Zero) EnsureWindow();
            if (hwnd == IntPtr.Zero) return;
            visible = true;
            ApplyPin(E.S.OverlayPin);
            Paint();
            Win32Hud.ShowWindow(hwnd, 8); // SW_SHOWNA
            if ((layout.Demand & OverlayDemand.Frames) != 0 && OverlayFrameCapture.ValidTarget(layout.CaptureProcess)) {
                if (OverlayFrameCapture.CollectorAvailable) {
                    frames = new OverlayFrameCapture(layout, readings);
                    Win32Hud.SetTimer(hwnd, new IntPtr(2), 250, IntPtr.Zero);
                }
            }
            DoTopmost();
        }

        public void Close() {
            isClosing = true;
            visible = false;
            readings.Dispose();
            if (frames != null) { frames.Dispose(); frames = null; }
            try { sensors.Updated -= OnSensors; } catch { }
            try { E.StateChanged -= OnEngineState; } catch { }
            if (fgHook != IntPtr.Zero) { try { Win32Hud.UnhookWinEvent(fgHook); } catch { } fgHook = IntPtr.Zero; fgProc = null; }
            if (hwnd != IntPtr.Zero) {
                Win32Hud.KillTimer(hwnd, new IntPtr(2));
                try { Win32Hud.KillTimer(hwnd, new IntPtr(1)); } catch { }
                try { Win32Hud.DestroyWindow(hwnd); } catch { }
                hwnd = IntPtr.Zero;
            }
            if (activeWindow == this) activeWindow = null;
            metricFont.Dispose();
            if (surface != null) { surface.Dispose(); surface = null; }
            if (showFanControls) { FontUi.Dispose(); FontBold.Dispose(); FontMonoSmall.Dispose(); }
        }

        public void UpdateFans(int[] f) {
            if (f == null || f.Length == 0 || isClosing) return;
            bool dual = E.FanCount != 1 && f.Length > 1;
            bool changed = readings.SampleFans(f[0], dual ? f[1] : -1, FanText);
            if (showFanControls && fanPanelOpen) {
                lock (dataSync) {
                    actual1 = FanText(f[0]);
                    actual2 = FanText(dual ? f[1] : -1);
                }
            }
            if (changed || fanPanelOpen) RequestRepaint();
        }

        string FanText(int level) {
            if (level < 0) return "N/A";
            return E.P.RpmPerLevel > 0 ? (level * E.P.RpmPerLevel) + " RPM" : E.Percent(level);
        }

        void OnSensors(SensorSnapshot s) {
            if (!isClosing && s != null && readings.Sample(s)) RequestRepaint();
        }

        void OnEngineState() {
            if (isClosing || !fanPanelOpen) return;
            UpdateStatusText();
            SeedSliders();
            RequestRepaint();
        }

        void RequestRepaint() {
            IntPtr target = hwnd;
            if (target == IntPtr.Zero || !visible || isClosing || Interlocked.Exchange(ref repaintQueued, 1) != 0) return;
            if (!Win32Hud.PostMessageW(target, WM_APP_REPAINT, IntPtr.Zero, IntPtr.Zero)) Interlocked.Exchange(ref repaintQueued, 0);
        }

        void SeedSliders() {
            slMin = E.P != null && E.P.Curve != null ? E.P.Curve.Floor : 18;
            int ceil = E.P != null && E.P.Curve != null ? E.P.Curve.Ceiling : 57;
            slMax = E.IsEme ? Math.Max(57, ceil) : ceil;
            if (activeDragMode == 0) {
                sl1Val = Clamp(E.S.Fan1 > 0 ? E.S.Fan1 : slMin, slMin, slMax);
                sl2Val = Clamp(E.S.Fan2 > 0 ? E.S.Fan2 : slMin, slMin, slMax);
            }
        }
        static int Clamp(int v, int lo, int hi) { return v < lo ? lo : v > hi ? hi : v; }

        void UpdateStatusText() {
            lock (dataSync) {
                if (E.Emergency71Active || E.GuardActive) { statusText = "Thermal guard \u2014 max fan"; statusColor = ColWarn; }
                else if (E.ReadOnly) { statusText = "Read-only board"; statusColor = ColWarn; }
                else if (!E.CanSetFanLevels) { statusText = "Fan writes unsupported"; statusColor = ColWarn; }
                else switch (E.S.Fan) {
                    case FanMode.Turbo6200: statusText = "Heat Wipe (6200 RPM)"; statusColor = ColAccent; break;
                    case FanMode.Manual: statusText = (E.S.Fan1 >= 57 || E.S.Fan2 >= 57) ? "5700 RPM Turbo" : "Manual \u2014 levels held"; statusColor = ColAccent; break;
                    case FanMode.Max: statusText = "Max fan"; statusColor = ColWarn; break;
                    case FanMode.Custom: statusText = "Custom curve"; statusColor = ColDim; break;
                    default: statusText = "Auto (firmware curve)"; statusColor = ColDim; break;
                }
            }
        }

        public void ApplyPin(bool pin) {
            if (hwnd == IntPtr.Zero || isClosing || (pinApplied && pinned == pin)) return;
            pinned = pin;
            pinApplied = true;
            if (pin && fgProc == null) {
                fgProc = OnForegroundChanged;
                fgHook = Win32Hud.SetWinEventHook(Win32Hud.EVENT_SYSTEM_FOREGROUND, Win32Hud.EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, fgProc, 0, 0, Win32Hud.WINEVENT_OUTOFCONTEXT);
                Win32Hud.SetTimer(hwnd, new IntPtr(1), 1000, IntPtr.Zero);
            } else if (!pin && fgProc != null) {
                if (fgHook != IntPtr.Zero) Win32Hud.UnhookWinEvent(fgHook);
                fgHook = IntPtr.Zero; fgProc = null;
                Win32Hud.KillTimer(hwnd, new IntPtr(1));
            }
            Win32Hud.SetWindowPos(hwnd, pin ? Win32Hud.HWND_TOPMOST : Win32Hud.HWND_NOTOPMOST, 0, 0, 0, 0,
                Win32Hud.SWP_NOMOVE | Win32Hud.SWP_NOSIZE | Win32Hud.SWP_NOACTIVATE);
        }

        void DoTopmost() {
            if (pinned && hwnd != IntPtr.Zero && !isClosing)
                Win32Hud.SetWindowPos(hwnd, Win32Hud.HWND_TOPMOST, 0, 0, 0, 0, Win32Hud.SWP_NOMOVE | Win32Hud.SWP_NOSIZE | Win32Hud.SWP_NOACTIVATE);
        }
        void OnForegroundChanged(IntPtr hWinEventHook, uint eventType, IntPtr fgHwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime) {
            if (pinned && visible && !isClosing && fgHwnd != hwnd) DoTopmost();
        }
        void EnsureTopmostIfNeeded() {
            if (!pinned || hwnd == IntPtr.Zero || isClosing || !visible) return;
            if ((Win32Hud.GetWindowLong(hwnd, -20) & Win32Hud.WS_EX_TOPMOST) == 0) { DoTopmost(); return; }
            IntPtr prev = Win32Hud.GetWindow(hwnd, Win32Hud.GW_HWNDPREV);
            while (prev != IntPtr.Zero) {
                if ((Win32Hud.GetWindowLong(prev, -20) & Win32Hud.WS_EX_TOPMOST) == 0) break;
                if (Win32Hud.IsWindowVisible(prev)) { DoTopmost(); break; }
                prev = Win32Hud.GetWindow(prev, Win32Hud.GW_HWNDPREV);
            }
        }

        void Paint() {
            if (hwnd == IntPtr.Zero || !visible) return;
            bool dualFan = E.FanCount != 1;
            int w = Math.Max(230, layout.FontSize * 20);
            int rowHeight = layout.FontSize * 2 + 4;
            const int graphHeight = 24;
            int headerHeight = 12 + readings.Count * rowHeight + (showFanControls ? 24 : 0);
            for (int i = 0; i < readings.Count; i++) if (readings.HasGraph(i)) headerHeight += graphHeight;
            int h = headerHeight + (fanPanelOpen ? (dualFan ? 156 : 104) + (E.S.ModeIndex == 0 ? 22 : 0) : 0);
            width = w; height = h;

            if (surface == null || surface.Width != w || surface.Height != h) {
                if (surface != null) surface.Dispose();
                surface = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            }
            using (var g = Graphics.FromImage(surface)) {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                g.Clear(Color.Transparent);

                using (var bgPath = Win32Hud.RoundedRect(0.5f, 0.5f, w - 1.5f, h - 1.5f, 6f))
                using (var bgBrush = new SolidBrush(ColBg))
                using (var borderPen = new Pen(ColBorder, 1f)) {
                    g.FillPath(bgBrush, bgPath);
                    g.DrawPath(borderPen, bgPath);
                }

                string stTxt, a1, a2;
                Color stCol;
                lock (dataSync) {
                    stTxt = statusText; stCol = statusColor; a1 = actual1; a2 = actual2;
                }
                using (var dimBrush = new SolidBrush(ColDim))
                using (var whiteBrush = new SolidBrush(Color.White))
                using (var statBrush = new SolidBrush(stCol))
                using (var btnBrush = new SolidBrush(ColBtn))
                using (var accBrush = new SolidBrush(ColAccent))
                using (var trackBrush = new SolidBrush(Color.FromArgb(80, 255, 255, 255)))
                using (var sfRight = new StringFormat { Alignment = StringAlignment.Far })
                using (var sfCenter = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center }) {
                    int rowY = 6;
                    for (int i = 0; i < readings.Count; i++) {
                        var metric = readings.MetricAt(i);
                        g.DrawString(metric.Name, metricFont, dimBrush, 10, rowY);
                        g.DrawString(readings.ValueAt(i), metricFont, whiteBrush, new RectangleF(10, rowY, w - 20, rowHeight), sfRight);
                        rowY += rowHeight;
                        if (readings.HasGraph(i)) {
                            DrawSparkline(g, readings.ReadGraph(metric.Id), rowY, w - 20, graphHeight - 4);
                            rowY += graphHeight;
                        }
                    }

                    if (showFanControls) {
                        rcToggle = new Rectangle(10, headerHeight - 24, w - 20, 18);
                        using (var tp = Win32Hud.RoundedRect(rcToggle.X, rcToggle.Y, rcToggle.Width, rcToggle.Height, 3f)) g.FillPath(btnBrush, tp);
                        g.DrawString(fanPanelOpen ? "FAN CONTROLS ▲" : "FAN CONTROLS ▼", FontBold, whiteBrush, rcToggle, sfCenter);
                    }

                    if (fanPanelOpen) {
                        int y = headerHeight;
                        using (var sp = new Pen(ColSep, 1f)) g.DrawLine(sp, 10, y, w - 10, y);
                        y += 5;
                        g.DrawString(stTxt, FontUi, statBrush, new RectangleF(10, y, w - 20, 16), sfCenter);
                        y += 20;

                        rcSl1 = DrawSliderSection(g, "CPU FAN", sl1Val, a1, y, w, whiteBrush, dimBrush, accBrush, trackBrush, sfRight);
                        y += 52;
                        if (dualFan) {
                            rcSl2 = DrawSliderSection(g, "GPU FAN", sl2Val, a2, y, w, whiteBrush, dimBrush, accBrush, trackBrush, sfRight);
                            y += 52;
                        } else {
                            rcSl2 = Rectangle.Empty;
                        }
                        if (E.S.ModeIndex == 0) {
                            using (var wb = new SolidBrush(ColWarn)) g.DrawString("Eco: fans off <50\u00b0C unless Manual", FontUi, wb, new RectangleF(8, y, w - 16, 18), sfCenter);
                            y += 20;
                        }
                        y += 4;
                        rcApply = new Rectangle(10, y, 48, 22);
                        rcAuto = new Rectangle(62, y, 46, 22);
                        rc5700 = new Rectangle(112, y, 64, 22);
                        foreach (var pair in new[] { Tuple.Create(rcApply, "Apply"), Tuple.Create(rcAuto, "Auto"), Tuple.Create(rc5700, "5700 RPM") }) {
                            using (var bp = Win32Hud.RoundedRect(pair.Item1.X, pair.Item1.Y, pair.Item1.Width, pair.Item1.Height, 3f)) g.FillPath(btnBrush, bp);
                            g.DrawString(pair.Item2, FontBold, whiteBrush, pair.Item1, sfCenter);
                        }
                    } else {
                        rcSl1 = rcSl2 = rcApply = rcAuto = rc5700 = Rectangle.Empty;
                    }
                }
                Win32Hud.BlitLayered(hwnd, surface, left, top, (byte)(255 * layout.Opacity / 100));
            }
        }

        static void DrawSparkline(Graphics graphics, double[] values, int top, int width, int height) {
            if (values == null || values.Length < 2) return;
            float step = width / (float)(values.Length - 1);
            using (var pen = new Pen(ColAccent, 1.5f)) {
                for (int i = 1; i < values.Length; i++) {
                    if (double.IsNaN(values[i - 1]) || double.IsNaN(values[i])) continue;
                    graphics.DrawLine(pen, 10 + (i - 1) * step, top + height * (float)(1 - values[i - 1]),
                        10 + i * step, top + height * (float)(1 - values[i]));
                }
            }
        }

        Rectangle DrawSliderSection(Graphics g, string label, int val, string actText, int y, int w, Brush whiteBrush, Brush dimBrush, Brush accBrush, Brush trackBrush, StringFormat sfRight) {
            g.DrawString(label, FontBold, whiteBrush, 10, y);
            g.DrawString(E.Rpm(val), FontMonoSmall, whiteBrush, new RectangleF(70, y, w - 80, 15), sfRight);
            Rectangle track = new Rectangle(10, y + 17, w - 20, 14);
            int ty = track.Y + 6;
            g.FillRectangle(trackBrush, track.X + 5, ty, track.Width - 10, 2);
            double frac = slMax > slMin ? (val - slMin) / (double)(slMax - slMin) : 0;
            frac = Math.Max(0, Math.Min(1, frac));
            int fillW = (int)Math.Round(frac * (track.Width - 10));
            g.FillRectangle(accBrush, track.X + 5, ty, fillW, 2);
            int cx = track.X + 5 + fillW;
            g.FillEllipse(accBrush, cx - 5, ty - 4, 10, 10);
            g.DrawString("Actual: " + actText, FontUi, dimBrush, 10, y + 32);
            return track;
        }

        void SetSliderFromX(Rectangle rc, int mx, ref int val) {
            double frac = (mx - (rc.X + 5)) / (double)Math.Max(1, rc.Width - 10);
            frac = Math.Max(0, Math.Min(1, frac));
            val = slMin + (int)Math.Round(frac * (slMax - slMin));
            Paint();
        }

        void OnApply() {
            if (E.ReadOnly || !E.CanSetFanLevels) return;
            int maxLvl = Math.Max(57, E.P.Curve.Ceiling);
            int f1 = sl1Val <= 0 ? 0 : Clamp(sl1Val, slMin, maxLvl);
            int f2 = (E.FanCount == 1) ? f1 : (sl2Val <= 0 ? 0 : Clamp(sl2Val, slMin, maxLvl));
            ThreadPool.QueueUserWorkItem(delegate { E.SetFan(FanMode.Manual, f1, f2, false); });
        }
        void OnAuto() { ThreadPool.QueueUserWorkItem(delegate { E.SetFan(FanMode.Auto, E.S.Fan1, E.S.Fan2, false); }); }
        void On5700Rpm() {
            if (E.ReadOnly || !E.CanSetFanLevels) return;
            if (!E.S.EmeConfirmed) {
                int r = Win32Hud.MessageBoxW(IntPtr.Zero,
                    "Unleashed Mode enables full manual fan control and maximum 5,700 RPM speeds, including on battery power.\n\nDo you wish to enable 5700 RPM (Unleashed) mode?",
                    "Enable 5700 RPM Fans (Unleashed)?", 0x00000034); // MB_YESNO | MB_ICONWARNING
                if (r != 6) return; // IDYES
                E.S.EmeConfirmed = true;
                E.S.Save();
            }
            ThreadPool.QueueUserWorkItem(delegate { if (!E.IsEme) E.SetMode(3, false); E.SetFan(FanMode.Manual, 57, 57, false); });
        }

        IntPtr WndProc(IntPtr h, uint msg, IntPtr wParam, IntPtr lParam) {
            if (msg == Win32Hud.WM_MOUSEACTIVATE) return new IntPtr(Win32Hud.MA_NOACTIVATE);
            if (msg == WM_APP_REPAINT) { Interlocked.Exchange(ref repaintQueued, 0); Paint(); return IntPtr.Zero; }
            if (msg == Win32Hud.WM_TIMER) {
                if (wParam.ToInt32() == 1) EnsureTopmostIfNeeded();
                else if (wParam.ToInt32() == 2) {
                    bool ended = frames == null || frames.IsFinished;
                    if (ended) Win32Hud.KillTimer(hwnd, new IntPtr(2));
                    if (readings.ReadFrameChanges(ended)) Paint();
                }
                return IntPtr.Zero;
            }
            if (msg == Win32Hud.WM_WINDOWPOSCHANGING && pinned && !isClosing) {
                try {
                    var wp = (Win32Hud.WINDOWPOS)Marshal.PtrToStructure(lParam, typeof(Win32Hud.WINDOWPOS));
                    if (wp.hwndInsertAfter != Win32Hud.HWND_TOPMOST) {
                        wp.hwndInsertAfter = Win32Hud.HWND_TOPMOST;
                        wp.flags &= ~Win32Hud.SWP_NOZORDER;
                        Marshal.StructureToPtr(wp, lParam, false);
                    }
                } catch { }
            }
            if (msg == Win32Hud.WM_LBUTTONDOWN) {
                int mx = (short)(lParam.ToInt64() & 0xFFFF);
                int my = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
                if (rcToggle.Contains(mx, my)) { fanPanelOpen = !fanPanelOpen; if (fanPanelOpen) { SeedSliders(); UpdateStatusText(); } Paint(); return IntPtr.Zero; }
                if (fanPanelOpen && rcApply.Contains(mx, my)) { OnApply(); return IntPtr.Zero; }
                if (fanPanelOpen && rcAuto.Contains(mx, my)) { OnAuto(); return IntPtr.Zero; }
                if (fanPanelOpen && rc5700.Contains(mx, my)) { On5700Rpm(); return IntPtr.Zero; }
                if (fanPanelOpen && rcSl1.Contains(mx, my)) { activeDragMode = 2; Win32Hud.SetCapture(h); SetSliderFromX(rcSl1, mx, ref sl1Val); return IntPtr.Zero; }
                if (fanPanelOpen && rcSl2.Contains(mx, my)) { activeDragMode = 3; Win32Hud.SetCapture(h); SetSliderFromX(rcSl2, mx, ref sl2Val); return IntPtr.Zero; }
                Win32Hud.POINT pt;
                if (Win32Hud.GetCursorPos(out pt)) {
                    activeDragMode = 1;
                    dragStartX = pt.X; dragStartY = pt.Y; winStartX = left; winStartY = top;
                    Win32Hud.SetCapture(h);
                }
                return IntPtr.Zero;
            }
            if (msg == Win32Hud.WM_MOUSEMOVE && activeDragMode != 0) {
                if (activeDragMode == 1) {
                    Win32Hud.POINT pt;
                    if (Win32Hud.GetCursorPos(out pt)) {
                        left = winStartX + (pt.X - dragStartX);
                        top = winStartY + (pt.Y - dragStartY);
                        Win32Hud.SetWindowPos(h, IntPtr.Zero, left, top, 0, 0, Win32Hud.SWP_NOSIZE | Win32Hud.SWP_NOZORDER | Win32Hud.SWP_NOACTIVATE);
                    }
                } else if (activeDragMode == 2) SetSliderFromX(rcSl1, (short)(lParam.ToInt64() & 0xFFFF), ref sl1Val);
                else if (activeDragMode == 3) SetSliderFromX(rcSl2, (short)(lParam.ToInt64() & 0xFFFF), ref sl2Val);
                return IntPtr.Zero;
            }
            if (msg == Win32Hud.WM_LBUTTONUP && activeDragMode != 0) {
                if (activeDragMode == 1) { savePosition(left, top); DoTopmost(); }
                activeDragMode = 0;
                Win32Hud.ReleaseCapture();
                return IntPtr.Zero;
            }
            return Win32Hud.DefWindowProcW(h, msg, wParam, lParam);
        }
    }

    public sealed class NativeOsd {
        IntPtr hwnd;
        Win32Hud.WndProcDelegate wndProc;
        static ushort regClass;
        DateTime hideAt = DateTime.MinValue;
        string title = "", detail = "";
        Color accent = Color.FromArgb(227, 38, 54);
        static readonly Font FontTitle = new Font("Segoe UI", 10.5f, FontStyle.Bold);
        static readonly Font FontSub = new Font("Segoe UI", 9.0f, FontStyle.Regular);

        public void Flash(string t, string d, Color c, int durationMs = 1400) {
            EnsureWindow();
            title = t ?? ""; detail = d ?? ""; accent = c;
            hideAt = DateTime.Now.AddMilliseconds(durationMs > 0 ? durationMs : 1400);
            Paint();
            Win32Hud.ShowWindow(hwnd, 8); // SW_SHOWNA
            Win32Hud.SetWindowPos(hwnd, Win32Hud.HWND_TOPMOST, 0, 0, 0, 0, Win32Hud.SWP_NOMOVE | Win32Hud.SWP_NOSIZE | Win32Hud.SWP_NOACTIVATE);
            Win32Hud.SetTimer(hwnd, new IntPtr(1), 100, IntPtr.Zero);
        }

        void EnsureWindow() {
            if (hwnd != IntPtr.Zero) return;
            wndProc = WndProc;
            IntPtr hInst = Win32Hud.GetModuleHandleW(null);
            if (regClass == 0) {
                var wc = new Win32Hud.WNDCLASSEXW {
                    cbSize = (uint)Marshal.SizeOf(typeof(Win32Hud.WNDCLASSEXW)),
                    lpfnWndProc = wndProc, hInstance = hInst, lpszClassName = "OmiNativeOsd"
                };
                regClass = Win32Hud.RegisterClassExW(ref wc);
            }
            int ex = Win32Hud.WS_EX_LAYERED | Win32Hud.WS_EX_TOOLWINDOW | Win32Hud.WS_EX_NOACTIVATE | Win32Hud.WS_EX_TRANSPARENT | Win32Hud.WS_EX_TOPMOST;
            hwnd = Win32Hud.CreateWindowExW(ex, "OmiNativeOsd", "", Win32Hud.WS_POPUP, 0, 0, 260, 56, IntPtr.Zero, IntPtr.Zero, hInst, IntPtr.Zero);
        }

        void Paint() {
            bool hasSub = !string.IsNullOrEmpty(detail);
            int w, h;
            using (var tmp = new Bitmap(1, 1))
            using (var mg = Graphics.FromImage(tmp)) {
                int tw = (int)Math.Ceiling(mg.MeasureString(title, FontTitle).Width);
                int sw = hasSub ? (int)Math.Ceiling(mg.MeasureString(detail, FontSub).Width) : 0;
                w = Math.Max(180, Math.Min(480, Math.Max(tw, sw) + 54));
                h = hasSub ? 58 : 40;
            }
            var wa = new Win32Hud.RECT();
            Win32Hud.SystemParametersInfoW(Win32Hud.SPI_GETWORKAREA, 0, ref wa, 0);
            int x = wa.Left + ((wa.Right - wa.Left) - w) / 2;
            int y = wa.Bottom - h - 72;

            using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
            using (var g = Graphics.FromImage(bmp)) {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                g.Clear(Color.Transparent);
                using (var p = Win32Hud.RoundedRect(0.5f, 0.5f, w - 1.5f, h - 1.5f, 12f))
                using (var bg = new SolidBrush(Color.FromArgb(242, 22, 19, 17)))
                using (var pen = new Pen(Color.FromArgb(40, 255, 255, 255), 1f)) {
                    g.FillPath(bg, p); g.DrawPath(pen, p);
                }
                using (var acc = new SolidBrush(accent)) g.FillEllipse(acc, 16, (h - 10) / 2f, 10, 10);
                using (var tb = new SolidBrush(Color.FromArgb(245, 246, 248)))
                using (var sb = new SolidBrush(Color.FromArgb(148, 163, 184))) {
                    g.DrawString(title, FontTitle, tb, 36, hasSub ? 10 : 11);
                    if (hasSub) g.DrawString(detail, FontSub, sb, 36, 30);
                }
                Win32Hud.BlitLayered(hwnd, bmp, x, y, 255);
            }
        }

        public void Dispose() {
            if (hwnd != IntPtr.Zero) {
                try { Win32Hud.KillTimer(hwnd, new IntPtr(1)); } catch { }
                try { Win32Hud.DestroyWindow(hwnd); } catch { }
                hwnd = IntPtr.Zero;
            }
        }

        IntPtr WndProc(IntPtr h, uint msg, IntPtr wParam, IntPtr lParam) {
            if (msg == Win32Hud.WM_MOUSEACTIVATE) return new IntPtr(Win32Hud.MA_NOACTIVATE);
            if (msg == Win32Hud.WM_TIMER && DateTime.Now >= hideAt) {
                Win32Hud.KillTimer(h, new IntPtr(1));
                Win32Hud.ShowWindow(h, 0);
            }
            return Win32Hud.DefWindowProcW(h, msg, wParam, lParam);
        }
    }
}

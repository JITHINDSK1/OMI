// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Threading;

namespace Ohman {
    internal sealed class CompactOverlayWindow : IOverlayHud {
        readonly Engine E;
        readonly Sensors sensors;
        readonly IntPtr hostThreadHwnd;

        IntPtr hwnd, fgHook;
        bool pinned, isClosing, visible, fanPanelOpen;
        int left = 24, top = 24, width = 186, height = 104;
        readonly object dataSync = new object();
        string cpuPct = "--%", cpuTemp = "--°C", gpuPct = "--%", gpuTemp = "--°C", fanCompact = "-- RPM";
        string actual1 = "--", actual2 = "--", statusText = "Auto (firmware curve)";
        Color statusColor = Color.FromArgb(148, 163, 184);
        int sl1Val = 18, sl2Val = 18, slMin = 18, slMax = 57;

        Rectangle rcToggle, rcSl1, rcSl2, rcApply, rcAuto, rc5700;
        int activeDragMode; // 0 none, 1 move window, 2 slider1, 3 slider2
        int dragStartX, dragStartY, winStartX, winStartY;

        static CompactOverlayWindow activeWindow;
        static readonly Win32Hud.WndProcDelegate wndProc = Dispatch;
        static IntPtr Dispatch(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam) {
            var window = activeWindow;
            return window == null ? Win32Hud.DefWindowProcW(hwnd, msg, wParam, lParam) : window.WndProc(hwnd, msg, wParam, lParam);
        }
        Win32Hud.WinEventDelegate fgProc;
        static ushort regClass;

        const uint WM_APP_REPAINT = Win32Hud.WM_APP + 1;
        static readonly Font FontUi = new Font("Segoe UI", 8.5f, FontStyle.Regular);
        static readonly Font FontBold = new Font("Segoe UI", 8.0f, FontStyle.Bold);
        static readonly Font FontMono = new Font("Consolas", 9.0f, FontStyle.Regular);
        static readonly Font FontMonoSmall = new Font("Consolas", 8.0f, FontStyle.Regular);
        static readonly Color ColBg = Color.FromArgb(228, 13, 15, 20);
        static readonly Color ColBorder = Color.FromArgb(90, 255, 255, 255);
        static readonly Color ColDim = Color.FromArgb(148, 163, 184);
        static readonly Color ColAccent = Color.FromArgb(59, 130, 246);
        static readonly Color ColWarn = Color.FromArgb(245, 158, 11);
        static readonly Color ColBtn = Color.FromArgb(35, 255, 255, 255);
        static readonly Color ColSep = Color.FromArgb(50, 255, 255, 255);

        public bool IsVisible { get { return visible && hwnd != IntPtr.Zero; } }

        public CompactOverlayWindow(Engine engine, Sensors sensors, IntPtr ownerLoopHwnd = default(IntPtr)) {
            E = engine;
            this.sensors = sensors;
            hostThreadHwnd = ownerLoopHwnd;
            if (E.S.OverlayX >= 0) left = E.S.OverlayX;
            if (E.S.OverlayY >= 0) top = E.S.OverlayY;
            pinned = E.S.OverlayPin;
            SeedSliders();
            UpdateStatusText();
            OnSensors(this.sensors.Current);
            EnsureWindow();
            this.sensors.Updated += OnSensors;
            E.StateChanged += OnEngineState;
        }

        void EnsureWindow() {
            if (hwnd != IntPtr.Zero) return;
            activeWindow = this;
            IntPtr hInst = Win32Hud.GetModuleHandleW(null);
            if (regClass == 0) {
                var wc = new Win32Hud.WNDCLASSEXW {
                    cbSize = (uint)Marshal.SizeOf(typeof(Win32Hud.WNDCLASSEXW)),
                    lpfnWndProc = wndProc,
                    hInstance = hInst,
                    lpszClassName = "OmiNativeOverlay"
                };
                regClass = Win32Hud.RegisterClassExW(ref wc);
            }
            int ex = Win32Hud.WS_EX_LAYERED | Win32Hud.WS_EX_TOOLWINDOW | Win32Hud.WS_EX_NOACTIVATE | (pinned ? Win32Hud.WS_EX_TOPMOST : 0);
            hwnd = Win32Hud.CreateWindowExW(ex, "OmiNativeOverlay", "OMI Overlay", Win32Hud.WS_POPUP, left, top, width, height, IntPtr.Zero, IntPtr.Zero, hInst, IntPtr.Zero);
            if (hwnd == IntPtr.Zero) return;
            fgProc = OnForegroundChanged;
            try { fgHook = Win32Hud.SetWinEventHook(Win32Hud.EVENT_SYSTEM_FOREGROUND, Win32Hud.EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, fgProc, 0, 0, Win32Hud.WINEVENT_OUTOFCONTEXT); } catch { }
            Win32Hud.SetTimer(hwnd, new IntPtr(1), 1000, IntPtr.Zero);
            ApplyPin(E.S.OverlayPin);
        }

        public void Show() {
            if (hwnd == IntPtr.Zero) EnsureWindow();
            if (hwnd == IntPtr.Zero) return;
            visible = true;
            Paint();
            Win32Hud.ShowWindow(hwnd, 8); // SW_SHOWNA
            DoTopmost();
        }

        public void Close() {
            isClosing = true;
            visible = false;
            try { sensors.Updated -= OnSensors; } catch { }
            try { E.StateChanged -= OnEngineState; } catch { }
            if (fgHook != IntPtr.Zero) { try { Win32Hud.UnhookWinEvent(fgHook); } catch { } fgHook = IntPtr.Zero; fgProc = null; }
            if (hwnd != IntPtr.Zero) {
                try { Win32Hud.KillTimer(hwnd, new IntPtr(1)); } catch { }
                try { Win32Hud.DestroyWindow(hwnd); } catch { }
                hwnd = IntPtr.Zero;
            }
            if (activeWindow == this) activeWindow = null;
        }

        public void UpdateFans(int[] f) {
            if (f == null || f.Length == 0 || isClosing) return;
            bool dual = (E.FanCount != 1) && f.Length > 1;
            string s1 = FmtActual(f[0]);
            string s2 = dual ? FmtActual(f[1]) : null;
            string unit = E.P.RpmPerLevel > 0 ? " RPM" : "% top";
            lock (dataSync) {
                fanCompact = s2 != null ? s1 + " / " + s2 + " RPM" : s1 + " RPM";
                actual1 = s1 + unit;
                actual2 = (s2 ?? "--") + unit;
            }
            RequestRepaint();
        }

        string FmtActual(int level) {
            if (level < 0) return "--";
            return E.P.RpmPerLevel > 0 ? (level * E.P.RpmPerLevel).ToString() : E.Percent(level).TrimEnd('%');
        }

        void OnSensors(SensorSnapshot s) {
            if (isClosing || s == null) return;
            lock (dataSync) {
                cpuPct = (!double.IsNaN(s.CpuLoad) && s.CpuLoad >= 0 ? ((int)Math.Round(s.CpuLoad)).ToString() : "--") + "%";
                cpuTemp = (!double.IsNaN(s.CpuTemp) ? ((int)Math.Round(s.CpuTemp)).ToString() : "--") + "\u00b0C";
                gpuPct = (!double.IsNaN(s.GpuLoad) && s.GpuLoad >= 0 ? ((int)Math.Round(s.GpuLoad)).ToString() : "--") + "%";
                gpuTemp = (!double.IsNaN(s.GpuTemp) ? ((int)Math.Round(s.GpuTemp)).ToString() : "--") + "\u00b0C";
            }
            RequestRepaint();
        }

        void OnEngineState() {
            if (isClosing) return;
            UpdateStatusText();
            if ((E.GuardActive || E.Emergency71Active) && !fanPanelOpen) fanPanelOpen = true;
            SeedSliders();
            RequestRepaint();
        }

        void RequestRepaint() {
            if (hwnd != IntPtr.Zero && visible && !isClosing) Win32Hud.PostMessageW(hwnd, WM_APP_REPAINT, IntPtr.Zero, IntPtr.Zero);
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
            pinned = pin;
            if (hwnd != IntPtr.Zero && !isClosing)
                Win32Hud.SetWindowPos(hwnd, pin ? Win32Hud.HWND_TOPMOST : Win32Hud.HWND_NOTOPMOST, 0, 0, 0, 0, Win32Hud.SWP_NOMOVE | Win32Hud.SWP_NOSIZE | Win32Hud.SWP_NOACTIVATE);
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
            int w = 186;
            int h = fanPanelOpen ? (dualFan ? 248 : 196) + (E.S.ModeIndex == 0 ? 22 : 0) : 92;
            width = w; height = h;

            using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
            using (var g = Graphics.FromImage(bmp)) {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                g.Clear(Color.Transparent);

                using (var bgPath = Win32Hud.RoundedRect(0.5f, 0.5f, w - 1.5f, h - 1.5f, 6f))
                using (var bgBrush = new SolidBrush(ColBg))
                using (var borderPen = new Pen(ColBorder, 1f)) {
                    g.FillPath(bgBrush, bgPath);
                    g.DrawPath(borderPen, bgPath);
                }

                string cPct, cTmp, gPct, gTmp, fCmp, stTxt, a1, a2;
                Color stCol;
                lock (dataSync) {
                    cPct = cpuPct; cTmp = cpuTemp; gPct = gpuPct; gTmp = gpuTemp; fCmp = fanCompact;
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
                    g.DrawString("CPU", FontUi, dimBrush, 10, 8);
                    g.DrawString(cPct, FontMono, whiteBrush, new RectangleF(44, 7, 46, 18), sfRight);
                    g.DrawString(cTmp, FontMono, whiteBrush, new RectangleF(94, 7, 80, 18), sfRight);

                    g.DrawString("GPU", FontUi, dimBrush, 10, 28);
                    g.DrawString(gPct, FontMono, whiteBrush, new RectangleF(44, 27, 46, 18), sfRight);
                    g.DrawString(gTmp, FontMono, whiteBrush, new RectangleF(94, 27, 80, 18), sfRight);

                    g.DrawString("FAN", FontUi, dimBrush, 10, 48);
                    g.DrawString(fCmp, FontMono, whiteBrush, new RectangleF(44, 47, 130, 18), sfRight);

                    rcToggle = new Rectangle(10, 68, w - 20, 18);
                    using (var tp = Win32Hud.RoundedRect(rcToggle.X, rcToggle.Y, rcToggle.Width, rcToggle.Height, 3f)) g.FillPath(btnBrush, tp);
                    g.DrawString(fanPanelOpen ? "FAN CONTROLS \u25b4" : "FAN CONTROLS \u25be", FontBold, whiteBrush, rcToggle, sfCenter);

                    if (fanPanelOpen) {
                        int y = 92;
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
                Win32Hud.BlitLayered(hwnd, bmp, left, top, 255);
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
            if (msg == WM_APP_REPAINT) { Paint(); return IntPtr.Zero; }
            if (msg == Win32Hud.WM_TIMER) { EnsureTopmostIfNeeded(); return IntPtr.Zero; }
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
                if (rcToggle.Contains(mx, my)) { fanPanelOpen = !fanPanelOpen; Paint(); return IntPtr.Zero; }
                if (rcApply.Contains(mx, my)) { OnApply(); return IntPtr.Zero; }
                if (rcAuto.Contains(mx, my)) { OnAuto(); return IntPtr.Zero; }
                if (rc5700.Contains(mx, my)) { On5700Rpm(); return IntPtr.Zero; }
                if (rcSl1.Contains(mx, my)) { activeDragMode = 2; Win32Hud.SetCapture(h); SetSliderFromX(rcSl1, mx, ref sl1Val); return IntPtr.Zero; }
                if (rcSl2.Contains(mx, my)) { activeDragMode = 3; Win32Hud.SetCapture(h); SetSliderFromX(rcSl2, mx, ref sl2Val); return IntPtr.Zero; }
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
                if (activeDragMode == 1) { E.S.OverlayX = left; E.S.OverlayY = top; E.S.Save(); DoTopmost(); }
                activeDragMode = 0;
                Win32Hud.ReleaseCapture();
                return IntPtr.Zero;
            }
            return Win32Hud.DefWindowProcW(h, msg, wParam, lParam);
        }
    }

}

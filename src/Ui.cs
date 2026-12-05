// SPDX-License-Identifier: GPL-3.0-or-later
// Ohman — WPF main window (layout in the embedded Ui.xaml): a rail on the left with Home, Fans, Keyboard and
// Settings, one page visible at a time; the window morphs to each page's size. Also the tray icon, hotkeys and the
// live readouts. Every size and colour here comes from the panel design.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using WPath = System.Windows.Shapes.Path;
using WF = System.Windows.Forms;
using SD = System.Drawing;

namespace Ohman {


    public sealed class MainWindow : Window {
        enum Page { Home = 0, Fans = 1, Keyboard = 2, Profiles = 3, Input = 4, Settings = 5 }
        const double RailW = 62, PageW = 980, KbdPageW = 980, SettingsH = 720;

        Osd osd;
        public void Flash(string title, string detail, int modeIndex, int durationMs = 1400) {
            if (osd == null) osd = new Osd();
            string[] paths = { LEAF, SCALE, BOLT, BOLT };
            string iconPath = (modeIndex >= 0 && modeIndex < paths.Length) ? paths[modeIndex] : FAN;
            Color col = modeIndex == 4 ? Ui.ModeColor(3) : modeIndex >= 0 ? Ui.ModeColor(modeIndex) : Ui.Accent.Color;
            osd.Flash(title, detail, col, iconPath, durationMs);
        }
        const string FAN = "M12 12 C9.6 8.4 8.4 5 10.3 2 C14.6 2.4 15.9 6.6 12 9 M12 12 C15.3 13.2 17.6 16.2 16.6 19.6 C12.5 20.6 9.4 17.6 12 15 M12 12 C11.1 15.4 8 17.8 4.6 16.4 C4 12.2 7.2 9.8 12 9";
        const string LEAF = "M4 20 C4 11 10 4 20 4 C20 13 14 20 4 20 Z M4 20 L13 11";
        const string SCALE = "M12 3 L12 21 M8 21 L16 21 M4 7 L20 7 M4 7 L1.5 13 A2.5 2 0 0 0 6.5 13 Z M20 7 L17.5 13 A2.5 2 0 0 0 22.5 13 Z";
        const string BOLT = "M13 2 L4 14 L11 14 L10 22 L20 9 L13 9 Z";
        const string ICO_HOME_RING = "M12 3.5 A8.5 8.5 0 1 0 12 20.5 A8.5 8.5 0 1 0 12 3.5 Z";
        const string ICO_HOME_DOT = "M12 8.6 A3.4 3.4 0 1 0 12 15.4 A3.4 3.4 0 1 0 12 8.6 Z";
        const string ICO_UPDATE = "M12 4 V14.2 M7.6 10.2 L12 14.8 L16.4 10.2 M4.6 19 H19.4";
        const string ICO_FANS = "M3 8.5 C5.5 5.5 8.5 11.5 12 8.5 C15.5 5.5 18.5 11.5 21 8.5 M3 15.5 C5.5 12.5 8.5 18.5 12 15.5 C15.5 12.5 18.5 18.5 21 15.5";
        const string ICO_KBD = "M2.5 7.5 A2 2 0 0 1 4.5 5.5 H19.5 A2 2 0 0 1 21.5 7.5 V16.5 A2 2 0 0 1 19.5 18.5 H4.5 A2 2 0 0 1 2.5 16.5 Z M6 9.5 H6.4 M9.8 9.5 H10.2 M13.6 9.5 H14 M17.4 9.5 H17.8 M6 12.5 H6.4 M9.8 12.5 H10.2 M13.6 12.5 H14 M17.4 12.5 H17.8 M7.5 15.5 H16.5";
        const string ICO_PROFILES = "M4 5 A2 2 0 0 1 6 3 H18 A2 2 0 0 1 20 5 V19 A2 2 0 0 1 18 21 H6 A2 2 0 0 1 4 19 Z M8 7 H16 M8 11 H16 M8 15 H12";
        const string ICO_KBD_LOCK = "M7 10 V7 A5 5 0 0 1 17 7 V10 M5 10 H19 A2 2 0 0 1 21 12 V19 A2 2 0 0 1 19 21 H5 A2 2 0 0 1 3 19 V12 A2 2 0 0 1 5 10 Z M12 14 V17";

        readonly Engine E;
        readonly Sensors sensors;
        readonly string screenshotPath;
        readonly bool openSettings;
        FrameworkElement root;
        Grid pageHost;
        ScrollViewer scroll;
        readonly FrameworkElement[] pages = new FrameworkElement[6];
        Page cur = Page.Home;
        bool pageShown;
        readonly NavBtn[] nav = new NavBtn[6];
        Border railPill;
        TranslateTransform railPillT;
        Canvas railCanvas;
        FrameworkElement rail, logoHost;
        Rectangle grainOverlay;
        int memTick;
        StackPanel navBottom;
        ColorSource accentSrc;
        SolidColorBrush accent;
        // keyboard remapping
        Dictionary<uint, uint> remapTable = new Dictionary<uint, uint>();
        bool capturingSrc, capturingDst;

        // Profiles & Process Picker
        StackPanel profilePillsHost, profileTriggersHost, processListHost;
        TextBox txtProfileName, txtProfileLightHex, txtProcessSearch;
        TextBlock txtProfilesStatus, txtProfileFanValue, txtProfilePowerValue, txtProfileLightLevel;
        Border colorSwatchPreview, btnAddProfilePill, btnDuplicateProfile, btnDeleteProfile, btnApplyProfile, btnOpenProcessModal;
        Border btnCloseProcessModal, btnCancelProcessModal, btnAddSelectedProcess;
        Grid processPickerModal, profileFanSliderRow;
        Slider slProfileFan, slProfilePower, slProfileLightLevel;
        Seg profileModeSeg, profileFanSeg, profileLightFxSeg, triggerFanSeg, triggerModeSeg;
        string selectedPickerProcess = null;
        int activeEditingProfileIndex = 0;
        bool altWHeld;
        uint selectedSrcVk, selectedDstVk;
        Seg kbdSubTabsSeg;
        FrameworkElement kbdLightingPanel, kbdRemapPanel;
        ToggleButton tgRemapEnabled;
        Border btnPresetCapsCtrl, btnPresetCapsEsc, btnPresetSwapAltWin, btnPresetCapsBack;
        Border btnDetectSrcKey, btnDetectDstKey, btnAddRemap;
        TextBlock txtSrcKeyName, txtDstKeyName, txtNoRemaps, btnClearAllRemaps, btnResetKeyColors;
        StackPanel remapListHost;
        // input controls (keyboard lock)
        Border badgeKeyboardStatus, btnToggleKeyboard;
        TextBlock txtKeyboardStatusBadge, txtToggleKeyboardBtn, txtInputStatus;
        bool keyboardLocked;
        // home
        TextBlock txtHomeTitle, txtHomeStatus, subCpu, subGpu, txtPower, txtFoot, txtFootRight, txtLightSub, txtErr, txtInfo, btnSupport, btnReset;
        Run bigCpu, bigGpu, bigFan1, bigFan2, bigRamUsed, bigRamTotal, bigVramUsed, bigVramTotal;
        TextBlock txtRamPct, txtVramPct;
        FrameworkElement demoBadge, errBanner, infoBanner, powerRow, lightRow;
        Border miniHost, infoClose;
        Ellipse dotHb;
        Seg modeSeg;
        LinkSeg fanLinks;
        Slider slPower;
        // fans
        Seg fanSeg, stopAfterSeg, fanPresetsSeg;
        TextBlock txtFansStatus, txtCurveTitle, txtCurveHint, txtFan1, txtFan2, txtFanApplied, txtFanRight, btnFanAction, txtFloor, txtRamp, txtGuardNote;
        TextBlock maxFan1Sub, maxFan2Sub, maxTempSub, maxMinsSub, manSub1, manSub2;
        Run maxFan1, maxFan2, maxTemp, maxMins, maxMinsUnit, manPct1, manPct2;
        TextBlock turbo6200Fan1Sub, turbo6200Fan2Sub, turbo6200CpuSub, turbo6200GpuSub;
        Run turbo6200Fan1, turbo6200Fan2, turbo6200CpuTemp, turbo6200GpuTemp;
        FrameworkElement curveBlock, maxBlock, manualBlock, optsAuto, optsCurve, optsMax, optsManual, turbo6200Block, optsTurbo6200;
        Border btnDisengage6200;
        Border curveWhichHost;
        LinkSeg curveWhich;
        CurveView curveView;
        Slider slFan1, slFan2, slFloor, slRamp;
        ToggleButton tgLink, tgEcoCool2, tgMaxCool, tgManualLink;
        bool curveGpu;
        // keyboard
        LinkSeg kbdModes;
        Seg granSeg;
        Border kbdHost, hexChip;
        TextBlock txtKbdStatus, txtKeySel, txtSpeed, txtLevel, txtLevel2, txtKbdInfo, btnWinLighting;
        FrameworkElement selectRow, colorEditor, effectEditor, kbdInfo, levelInline;
        Slider slSpeed, slLevel, slLevel2;
        TextBox txtHex;
        StripPicker hueBar, shadeBar;
        KeyboardView kbdMini, kbdBig;
        DispatcherTimer colorDebounce, levelDebounce, speedDebounce, floorDebounce;
        bool miniNeedsFrame;
        string gran = "Zone";
        Rgb curColor;
        bool hexTyping;
        // keyboard lighting presets
        Border btnSaveLightPreset, pnlSavePresetForm, btnConfirmSavePreset, btnCancelSavePreset;
        TextBox txtPresetName;
        WrapPanel pnlLightPresets;
        List<LightPreset> lightPresets = new List<LightPreset>();
        // settings
        Seg keySeg, gfxSeg, hzSeg, gpuSeg, pollSeg;
        TextBlock txtMachine, txtKeyInfo, txtGfxSub, txtGpuSub, txtDiag, txtUpdate, txtUpdateTitle, btnLearn, btnUpdate, btnDiag, btnLog, btnExit;
        Border updateRow;
        string updateTitleFor = "?";        // staged version the title was last built for ("" = none); "?" = not built yet
        StackPanel updateText;
        NavBtn navUpdate;
        FrameworkElement keyCmdRow, gfxRow, hzRow, lowHzRow, gpuRow;
        TextBox txtKeyCmd;
        Ellipse keyDot;
        ToggleButton tgSuppress, tgHotkeys, tgAutostart, tgEcoBattery, tgSyncPower, tgLowHzBattery, tgTrayTemp, tgGuard, tgUpdateAuto;
        ToggleButton tgOverlayShow, tgOverlayPin;
        TextBlock txtGuardSub, txtMaxCoolSub, txtKeyCmdHint;
        Button btnMinimize, btnMaximize, btnCloseWin;
        Border toast;
        TextBlock txtToast;
        readonly List<WF.ToolStripMenuItem> trayHz = new List<WF.ToolStripMenuItem>();
        WF.NotifyIcon tray;
        readonly WF.ToolStripMenuItem[] trayModes = new WF.ToolStripMenuItem[4];
        readonly SD.Icon[] icons = new SD.Icon[4];
        readonly BitmapSource[] appIcons = new BitmapSource[4];
        Border emeBadge, emeFanBadge, batteryFanBanner;
        TextBlock txtBatteryFanBanner, txtTableMaxNote;
        bool syncing, exiting, reading, autostart;
        int shownMode = -1, lastBiosTemp = -1;
        int[] lastFans;
        readonly List<double> tempTrail = new List<double>();
        DispatcherTimer uiTimer, fanDebounce, powerDebounce, curveDebounce, learnTimer, toastTimer;
        HwndSource src;
        IntPtr hwnd;
        bool hotkeysRegistered;
        bool onBattery;                                    // last known power source; PollRate uses it
        IntPtr llHook;
        LowLevelKeyboardProc llProc;
        bool winOHeld, fnQHeld;
        bool is5700Active;
        int modeBefore5700 = 1;
        FanMode fanBefore5700 = FanMode.Auto;
        int fan1Before5700 = 30, fan2Before5700 = 30;

        static readonly string[] ModeSubs = {
            "Windows efficiency mode · GPU base power",
            "Default thermal policy · GPU boost",
            "Performance thermal policy · GPU max",
            "Unleashed Mode · Unrestricted battery fan control & max cooling"
        };

        const int WM_HOTKEY = 0x0312, WH_KEYBOARD_LL = 13, WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101, WM_SYSKEYDOWN = 0x0104, WM_SYSKEYUP = 0x0105;
        const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_SHIFT = 4, MOD_WIN = 8, VK_F11 = 0x7A;   // not F12: Windows reserves it for the debugger
        const int VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_LWIN = 0x5B, VK_RWIN = 0x5C;
        delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vKey);
        [DllImport("user32.dll")] static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, IntPtr dwExtraInfo);
        [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string lpModuleName);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr wp, IntPtr lp);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);
        [DllImport("kernel32.dll")] static extern bool SetProcessWorkingSetSize(IntPtr proc, IntPtr min, IntPtr max);
        [DllImport("psapi.dll")] static extern int EmptyWorkingSet(IntPtr hwProc);
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();

        System.Threading.Timer bgTrimTimer;
        bool uiBuilt;
        bool profileCallbacksWired;
        readonly ManualResetEvent stopListenEvent = new ManualResetEvent(false);

        public static void TrimMemory() {
            try {
                System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect(2, GCCollectionMode.Forced, true, true);
                GC.WaitForPendingFinalizers();
                GC.Collect(2, GCCollectionMode.Forced, true, true);
                IntPtr h = GetCurrentProcess();
                SetProcessWorkingSetSize(h, (IntPtr)(-1), (IntPtr)(-1));
                EmptyWorkingSet(h);
            } catch { }
        }

        public MainWindow(Engine engine, Sensors s, string screenshot, bool settingsOpen)
            : this(engine, s, screenshot, settingsOpen, false) { }

        public MainWindow(Engine engine, Sensors s, string screenshot, bool settingsOpen, bool startHidden) {
            E = engine;
            sensors = s;
            E.BindSensors(s);
            screenshotPath = screenshot;
            openSettings = settingsOpen;
            Title = Program.DisplayName;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.CanMinimize;
            Background = Ui.Card;
            Width = RailW + PageW;
            Height = 600;
            SizeToContent = SizeToContent.Manual;
            ShowInTaskbar = true;
            SnapsToDevicePixels = true;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            // Always initialize lightweight background services (tray, hotkeys, remapping, profiles) even when started hidden
            BuildIcons();
            BuildTray();
            LoadRemaps();
            ProfileManager.Instance.Initialize(E, Flash);

            if (!startHidden) {
                EnsureUiBuilt();
            }

            E.StateChanged += delegate { Dispatcher.BeginInvoke((Action)Refresh); };
            E.Toast += delegate(string m, bool err) { Dispatcher.BeginInvoke((Action)delegate { ShowToast(m, err); }); };
            E.KeyPressed += delegate(KeyAction a) { Dispatcher.BeginInvoke((Action)delegate { OnKey(a); }); };
            E.AnyKeyEvent += delegate(uint id, uint data) { Dispatcher.BeginInvoke((Action)delegate { if (!E.Learning) UpdateKeyStatus(); }); };
            sensors.Updated += delegate(SensorSnapshot snap) { Dispatcher.BeginInvoke((Action)delegate { OnSensors(snap); }); };
            Microsoft.Win32.SystemEvents.PowerModeChanged += OnPowerMode;

            SourceInitialized += OnSourceInit;
            Loaded += OnLoaded;
            Closing += delegate(object o, System.ComponentModel.CancelEventArgs ce) { if (!exiting) { ce.Cancel = true; HideToTray(); } };
            Application.Current.SessionEnding += delegate { quietExit = true; ExitApp(); };   // logoff/shutdown: leave cleanly, and quietly
            StateChanged += delegate {
                if (WindowState == WindowState.Minimized) {
                    WindowState = WindowState.Normal;
                    HideToTray();
                }
            };
            IsVisibleChanged += delegate {
                PollRate();
                if (IsVisible) ReadHardwareAsync();
                else TrimMemory();
            };
            LocationChanged += delegate { if (IsVisible && WindowState == WindowState.Normal && Left > -30000 && !morphing) { E.S.WinX = (int)Left; E.S.WinY = (int)Top; } };
            KeyDown += delegate(object o, KeyEventArgs ke) { if (ke.Key == Key.Escape && !(Keyboard.FocusedElement is TextBox)) HideToTray(); };

            // Only drives things you can see, so it runs only while you can see them (PollRate starts and stops it).
            uiTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            uiTimer.Tick += delegate {
                ReadHardwareAsync();
                if (IsVisible) {
                    UpdateFooter();
                    if (cur == Page.Fans) {
                        if (E.S.Fan == FanMode.Max) UpdateMaxBlock();
                        if (E.S.Fan == FanMode.Turbo6200) UpdateTurbo6200Block();
                    }
                }
                memTick++;
                if (memTick % 8 == 0) TrimMemory();
            };
            PollRate();
            UpdateOverlay();
            Refresh();
            if (!E.BiosOk && !E.Hw.IsDemo) ShowToast("BIOS interface unavailable: " + E.LastError, true);
            else if (E.LastError.Length > 0) ShowToast(E.LastError, true);      // a write already failed during Init, before this handler existed
            QueryAutostartAsync();
            if (!E.Hw.IsDemo && E.S.UpdateOnLaunch) Slow(delegate { E.CheckForUpdate(false); });
            StartShowListener();
            // Build the window handle now rather than on first Show. Started from the logon task this window
            // may never be shown at all, and without a handle there is nowhere to register a hotkey or to hook
            // WM_HOTKEY: every hotkey was silently dead after a reboot.
            new WindowInteropHelper(this).EnsureHandle();
            bgTrimTimer = new System.Threading.Timer(delegate {
                if (exiting) return;
                try {
                    using (var cp = Process.GetCurrentProcess()) {
                        long limit = uiBuilt ? 26L * 1024L * 1024L : 12L * 1024L * 1024L;
                        if (cp.WorkingSet64 > limit) TrimMemory();
                    }
                } catch { }
            }, null, 3500, 30000);
        }

        void EnsureUiBuilt() {
            if (uiBuilt) return;
            uiBuilt = true;
            Ui.LoadFonts();
            root = LoadXaml();
            Content = root;
            foreach (System.Collections.DictionaryEntry entry in root.Resources) {
                Resources[entry.Key] = entry.Value;
            }
            root.Resources["UiFont"] = Ui.UiFont;
            root.Resources["MonoFont"] = Ui.MonoFont;
            accentSrc = new ColorSource { Color = Ui.ModeColor(E.ModeIndex) }; accent = accentSrc.MakeBrush();
            root.Resources["Accent"] = accent;
            Ui.Accent = accent;
            FindAll();
            Bounds();
            BuildRail();
            BuildHome();
            BuildFans();
            BuildKeyboard();
            BuildRemap();
            BuildProfiles();
            BuildProcessPickerModal();
            BuildInput();
            BuildSettings();
            Wire();
            Position();
            GuardText();
            if (!E.P.HasPowerGain) powerRow.Visibility = Visibility.Collapsed;
            SetAccent(E.ModeIndex, false);
            SetAppIcon(E.ModeIndex);
            Navigate(Page.Home, false);
            root.Measure(new Size(Width, double.PositiveInfinity));
            if (pageHost.DesiredSize.Height > 100) Height = Math.Ceiling(38 + pageHost.DesiredSize.Height);
            pageHost.SizeChanged += delegate { Morph(true); };
            Refresh();
        }

        // ---------- construction ----------
        static FrameworkElement LoadXaml() {
            var asm = Assembly.GetExecutingAssembly();
            using (var st = asm.GetManifestResourceStream("OMI.Ui.xaml") ?? asm.GetManifestResourceStream("Ohman.Ui.xaml")) {
                if (st == null) throw new InvalidOperationException("embedded Ui.xaml missing");
                return (FrameworkElement)XamlReader.Load(st);
            }
        }
        T F<T>(string name) where T : class {
            var o = root.FindName(name) as T;
            if (o == null) throw new InvalidOperationException("XAML element missing: " + name);
            return o;
        }
        static ImageBrush CreateGrainBrush() {
            try {
                int w = 120, h = 120;
                var rand = new Random(425513060); // 21st.dev exact seed
                byte[] pixels = new byte[w * h * 4];
                for (int i = 0; i < w * h; i++) {
                    byte v = (byte)rand.Next(0, 256);
                    pixels[i * 4 + 0] = v;
                    pixels[i * 4 + 1] = v;
                    pixels[i * 4 + 2] = v;
                    pixels[i * 4 + 3] = (byte)rand.Next(15, 65);
                }
                var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
                bmp.Freeze();
                var b = new ImageBrush(bmp) {
                    TileMode = TileMode.Tile,
                    Viewport = new Rect(0, 0, 120, 120),
                    ViewportUnits = BrushMappingMode.Absolute,
                    Opacity = 0.22
                };
                b.Freeze();
                return b;
            } catch {
                return null;
            }
        }
        void InitSilkBackground() {
            try {
                grainOverlay = root.FindName("GrainOverlay") as Rectangle;
                if (grainOverlay != null) {
                    grainOverlay.Fill = CreateGrainBrush();
                }
            } catch (Exception ex) {
                Log.Write("silk bg init: " + ex.Message);
            }
        }
        void FindAll() {
            InitSilkBackground();
            rail = F<FrameworkElement>("Rail");
            railCanvas = F<Canvas>("RailCanvas");
            railPill = F<Border>("RailPill");
            railPillT = (TranslateTransform)railPill.RenderTransform;
            logoHost = F<FrameworkElement>("LogoHost");
            F<Border>("Mark").Background = accentSrc.MakeGradient();
            scroll = F<ScrollViewer>("MainScroll");
            pageHost = F<Grid>("PageHost");
            pages[0] = F<FrameworkElement>("PageHome");
            pages[1] = F<FrameworkElement>("PageFans");
            pages[2] = F<FrameworkElement>("PageKbd");
            pages[3] = F<FrameworkElement>("PageProfiles");
            pages[4] = F<FrameworkElement>("PageInput");
            pages[5] = F<FrameworkElement>("PageSettings");
            txtHomeTitle = F<TextBlock>("TxtHomeTitle");
            txtHomeStatus = F<TextBlock>("TxtHomeStatus");
            demoBadge = F<FrameworkElement>("DemoBadge");
            emeBadge = F<Border>("EmeBadge");
            emeFanBadge = F<Border>("EmeFanBadge");
            batteryFanBanner = F<Border>("BatteryFanBanner");
            txtBatteryFanBanner = F<TextBlock>("TxtBatteryFanBanner");
            txtTableMaxNote = F<TextBlock>("TxtTableMaxNote");
            errBanner = F<FrameworkElement>("ErrBanner");
            txtErr = F<TextBlock>("TxtErr");
            errBanner.MouseLeftButtonUp += delegate {
                if (!E.UnverifiedBoardCanOptIn || !E.ReadOnly) return;
                if (MessageBox.Show(this,
                        "Board '" + E.Board + "' is not in OMI's verified OMEN/Victus list.\n\n"
                        + "Enable experimental fan/mode/power writes? Monitoring remains safe, but firmware writes on unlisted boards are unverified.",
                        Program.DisplayName, MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes) {
                    Bg(delegate { E.EnableUnverifiedWrites(); });
                }
            };
            infoBanner = F<FrameworkElement>("InfoBanner");
            txtInfo = F<TextBlock>("TxtInfo");
            infoClose = F<Border>("InfoClose");
            infoClose.MouseLeftButtonUp += delegate {
                E.S.InfoDismissed = true; try { E.S.Save(); } catch { }
                infoBanner.Visibility = Visibility.Collapsed;
                Remeasure(cur);   // the page just got shorter
            };
            bigCpu = F<Run>("BigCpu");
            bigGpu = F<Run>("BigGpu");
            subCpu = F<TextBlock>("SubCpu");
            subGpu = F<TextBlock>("SubGpu");
            bigFan1 = F<Run>("BigFan1");
            bigFan2 = F<Run>("BigFan2");
            bigRamUsed = F<Run>("BigRamUsed");
            bigRamTotal = F<Run>("BigRamTotal");
            txtRamPct = F<TextBlock>("TxtRamPct");
            bigVramUsed = F<Run>("BigVramUsed");
            bigVramTotal = F<Run>("BigVramTotal");
            txtVramPct = F<TextBlock>("TxtVramPct");
            powerRow = F<FrameworkElement>("PowerRow");
            slPower = F<Slider>("SlPower");
            txtPower = F<TextBlock>("TxtPower");
            lightRow = F<FrameworkElement>("LightRow");
            txtLightSub = F<TextBlock>("TxtLightSub");
            miniHost = F<Border>("MiniHost");
            dotHb = F<Ellipse>("DotHb");
            txtFoot = F<TextBlock>("TxtFoot");
            txtFootRight = F<TextBlock>("TxtFootRight");
            txtFansStatus = F<TextBlock>("TxtFansStatus");
            curveBlock = F<FrameworkElement>("CurveBlock");
            txtCurveTitle = F<TextBlock>("TxtCurveTitle");
            curveWhichHost = F<Border>("CurveWhichHost");
            txtCurveHint = F<TextBlock>("TxtCurveHint");
            maxBlock = F<FrameworkElement>("MaxBlock");
            maxFan1 = F<Run>("MaxFan1");
            maxFan1Sub = F<TextBlock>("MaxFan1Sub");
            maxFan2 = F<Run>("MaxFan2");
            maxFan2Sub = F<TextBlock>("MaxFan2Sub");
            maxTemp = F<Run>("MaxTemp");
            maxTempSub = F<TextBlock>("MaxTempSub");
            maxMins = F<Run>("MaxMins");
            maxMinsUnit = F<Run>("MaxMinsUnit");
            maxMinsSub = F<TextBlock>("MaxMinsSub");
            manualBlock = F<FrameworkElement>("ManualBlock");
            manPct1 = F<Run>("ManPct1");
            manSub1 = F<TextBlock>("ManSub1");
            manPct2 = F<Run>("ManPct2");
            manSub2 = F<TextBlock>("ManSub2");
            turbo6200Block = F<FrameworkElement>("Turbo6200Block");
            optsTurbo6200 = F<FrameworkElement>("OptsTurbo6200");
            turbo6200Fan1 = F<Run>("Turbo6200Fan1");
            turbo6200Fan2 = F<Run>("Turbo6200Fan2");
            turbo6200CpuTemp = F<Run>("Turbo6200CpuTemp");
            turbo6200GpuTemp = F<Run>("Turbo6200GpuTemp");
            turbo6200Fan1Sub = F<TextBlock>("Turbo6200Fan1Sub");
            turbo6200Fan2Sub = F<TextBlock>("Turbo6200Fan2Sub");
            turbo6200CpuSub = F<TextBlock>("Turbo6200CpuSub");
            turbo6200GpuSub = F<TextBlock>("Turbo6200GpuSub");
            btnDisengage6200 = F<Border>("BtnDisengage6200");
            optsAuto = F<FrameworkElement>("OptsAuto");
            tgEcoCool2 = F<ToggleButton>("TgEcoCool2");
            optsCurve = F<FrameworkElement>("OptsCurve");
            tgLink = F<ToggleButton>("TgLink");
            slFloor = F<Slider>("SlFloor");
            txtFloor = F<TextBlock>("TxtFloor");
            slRamp = F<Slider>("SlRamp");
            txtRamp = F<TextBlock>("TxtRamp");
            optsMax = F<FrameworkElement>("OptsMax");
            tgMaxCool = F<ToggleButton>("TgMaxCool");
            optsManual = F<FrameworkElement>("OptsManual");
            slFan1 = F<Slider>("SlFan1");
            slFan2 = F<Slider>("SlFan2");
            txtFan1 = F<TextBlock>("TxtFan1");
            txtFan2 = F<TextBlock>("TxtFan2");
            tgManualLink = F<ToggleButton>("TgManualLink");
            txtGuardNote = F<TextBlock>("TxtGuardNote");
            txtFanApplied = F<TextBlock>("TxtFanApplied");
            txtFanRight = F<TextBlock>("TxtFanRight");
            btnFanAction = F<TextBlock>("BtnFanAction");
            txtKbdStatus = F<TextBlock>("TxtKbdStatus");
            selectRow = F<FrameworkElement>("SelectRow");
            txtKeySel = F<TextBlock>("TxtKeySel");
            kbdHost = F<Border>("KbdHost");
            colorEditor = F<FrameworkElement>("ColorEditor");
            effectEditor = F<FrameworkElement>("EffectEditor");
            kbdInfo = F<FrameworkElement>("KbdInfo");
            hexChip = F<Border>("HexChip");
            txtHex = F<TextBox>("TxtHex");
            slLevel = F<Slider>("SlLevel");
            txtLevel = F<TextBlock>("TxtLevel");
            levelInline = F<FrameworkElement>("LevelInline");
            slSpeed = F<Slider>("SlSpeed");
            txtSpeed = F<TextBlock>("TxtSpeed");
            slLevel2 = F<Slider>("SlLevel2");
            txtLevel2 = F<TextBlock>("TxtLevel2");
            txtKbdInfo = F<TextBlock>("TxtKbdInfo");
            btnWinLighting = F<TextBlock>("BtnWinLighting");
            btnSaveLightPreset = F<Border>("BtnSaveLightPreset");
            pnlSavePresetForm = F<Border>("PnlSavePresetForm");
            btnConfirmSavePreset = F<Border>("BtnConfirmSavePreset");
            btnCancelSavePreset = F<Border>("BtnCancelSavePreset");
            txtPresetName = F<TextBox>("TxtPresetName");
            pnlLightPresets = F<WrapPanel>("PnlLightPresets");
            txtMachine = F<TextBlock>("TxtMachine");
            txtKeyInfo = F<TextBlock>("TxtKeyInfo");
            keyDot = F<Ellipse>("KeyDot");
            btnLearn = F<TextBlock>("BtnLearn");
            keyCmdRow = F<FrameworkElement>("KeyCmdRow");
            txtKeyCmd = F<TextBox>("TxtKeyCmd");
            gfxRow = F<FrameworkElement>("GfxRow");
            txtGfxSub = F<TextBlock>("TxtGfxSub");
            hzRow = F<FrameworkElement>("HzRow");
            lowHzRow = F<FrameworkElement>("LowHzRow");
            gpuRow = F<FrameworkElement>("GpuRow");
            txtGpuSub = F<TextBlock>("TxtGpuSub");
            tgSuppress = F<ToggleButton>("TgSuppress");
            tgHotkeys = F<ToggleButton>("TgHotkeys");
            tgEcoBattery = F<ToggleButton>("TgEcoBattery");
            tgLowHzBattery = F<ToggleButton>("TgLowHzBattery");
            tgSyncPower = F<ToggleButton>("TgSyncPower");
            tgTrayTemp = F<ToggleButton>("TgTrayTemp");
            tgAutostart = F<ToggleButton>("TgAutostart");
            tgGuard = F<ToggleButton>("TgGuard");
            tgUpdateAuto = F<ToggleButton>("TgUpdateAuto");
            tgOverlayShow = F<ToggleButton>("TgOverlayShow");
            tgOverlayPin = F<ToggleButton>("TgOverlayPin");
            txtGuardSub = F<TextBlock>("TxtGuardSub");
            txtMaxCoolSub = F<TextBlock>("TxtMaxCoolSub");
            txtKeyCmdHint = F<TextBlock>("TxtKeyCmdHint");
            txtUpdate = F<TextBlock>("TxtUpdate");
            btnUpdate = F<TextBlock>("BtnUpdate");

            txtUpdateTitle = F<TextBlock>("TxtUpdateTitle");
            updateRow = F<Border>("UpdateRow");
            updateText = F<StackPanel>("UpdateText");
            btnDiag = F<TextBlock>("BtnDiag");
            btnSupport = F<TextBlock>("BtnSupport");
            btnReset = F<TextBlock>("BtnReset");
            btnLog = F<TextBlock>("BtnLog");
            btnExit = F<TextBlock>("BtnExit");
            txtDiag = F<TextBlock>("TxtDiag");
            btnMinimize = F<Button>("BtnMinimize");
            btnMaximize = F<Button>("BtnMaximize");
            btnCloseWin = F<Button>("BtnCloseWin");
            toast = F<Border>("Toast");
            txtToast = F<TextBlock>("TxtToast");
            btnExit.Text = "Exit " + Program.DisplayName;
            foreach (string n in new[] { "SecKey", "SecPower", "SecDisplay", "SecApp" }) Track(n);
        }
        /// <summary>Swap a placeholder TextBlock for the letter-spaced section label the design uses.</summary>
        void Track(string name) {
            var tb = F<TextBlock>(name);
            var parent = tb.Parent as Panel;
            if (parent == null) return;
            int i = parent.Children.IndexOf(tb);
            var t = new Tracked { Text = tb.Text, Margin = tb.Margin, HorizontalAlignment = HorizontalAlignment.Left };
            parent.Children.RemoveAt(i);
            parent.Children.Insert(i, t);
        }

        /// <summary>Every slider's range comes from the profile, and must be set before anything is wired to it:
        /// changing Maximum coerces Value, which raises ValueChanged, which would look like the user moving it.</summary>
        void Bounds() {
            slFan1.Minimum = slFan2.Minimum = 0;
            UpdateFanSliderLimits();
            slFloor.Minimum = E.P.Curve.Floor;
            slFloor.Maximum = E.P.Curve.Floor + (E.P.Curve.Ceiling - E.P.Curve.Floor) * 2 / 3;
            slPower.Maximum = E.MaxOffset;
        }

        void UpdateFanSliderLimits() {
            bool pctModel = E.P != null && E.P.RpmPerLevel <= 0;
            int maxLevel = pctModel
                ? Math.Max(100, E.P.Curve.Ceiling)
                : ((E.S.Fan == FanMode.Turbo6200 || E.S.Fan1 > 57 || E.S.Fan2 > 57) ? Math.Max(62, E.P.Curve.Ceiling) : Math.Max(57, E.P.Curve.Ceiling));
            if (slFan1 != null) slFan1.Maximum = maxLevel;
            if (slFan2 != null) slFan2.Maximum = maxLevel;
            if (txtTableMaxNote != null) {
                if (pctModel) {
                    txtTableMaxNote.Text = "Percentage-based firmware: Fan speed adjustable 0% – " + maxLevel + "%.";
                } else if (E.S.Fan == FanMode.Turbo6200 || E.S.Fan1 > 57 || E.S.Fan2 > 57) {
                    txtTableMaxNote.Text = "⚡ Heat Wipe Overdrive: Fan ceiling unlocked to 6,200 RPM (129.2%).";
                } else {
                    txtTableMaxNote.Text = "⚡ High-Performance Control: Fan speed fully adjustable up to 5,700 RPM (118.75%).";
                }
            }
        }
        /// <summary>DragMove runs its own modal move loop; a morph started inside it would fight USER for the position,
        /// so content changes during a drag just resize at the end.</summary>
        bool dragging;
        void Drag() {
            if (WindowState == WindowState.Maximized) {
                var p = System.Windows.Forms.Cursor.Position;
                WindowState = WindowState.Normal;
                Left = Math.Max(0, p.X - Width / 2);
                Top = Math.Max(0, p.Y - 18);
            }
            dragging = true;
            try { DragMove(); } catch { } finally { dragging = false; }
        }
        void ToggleMaximize() {
            if (WindowState == WindowState.Maximized) {
                WindowState = WindowState.Normal;
                if (btnMaximize != null) btnMaximize.Content = "\uE922";
            } else {
                WindowState = WindowState.Maximized;
                if (btnMaximize != null) btnMaximize.Content = "\uE923";
            }
        }
        void BuildRail() {
            var host = F<StackPanel>("NavHost");
            var bottom = F<StackPanel>("NavBottom");
            navBottom = bottom;
            nav[0] = new NavBtn(0, "Home", new[] { ICO_HOME_RING }, new[] { ICO_HOME_DOT });
            nav[1] = new NavBtn(1, "Fans", new[] { ICO_FANS }, new string[0]);
            nav[2] = new NavBtn(2, "Keyboard", new[] { ICO_KBD }, new string[0]);
            nav[3] = new NavBtn(3, "Profiles", new[] { ICO_PROFILES }, new string[0]);
            nav[4] = new NavBtn(4, "Keyboard Lock", new[] { ICO_KBD_LOCK }, new string[0]);
            nav[5] = new NavBtn(5, "Settings", new string[0], new[] { GearPath(12, 12, 10, 7.6, 8, 3.4) });
            for (int i = 0; i < 6; i++) { nav[i].HorizontalAlignment = HorizontalAlignment.Center; nav[i].Clicked += delegate(int idx) { Navigate((Page)idx, true); }; }
            host.Children.Add(nav[0]);
            host.Children.Add(nav[1]);
            host.Children.Add(nav[2]);
            host.Children.Add(nav[3]);
            host.Children.Add(nav[4]);
            // Above Settings, and only while there is something to install. It is a signpost rather than a page:
            // it goes where the update lives instead of doing anything itself, so nothing is one stray click from
            // restarting the app. It stays out of nav[] deliberately -- the rail pill tracks the current page, and
            // this button never is one.
            navUpdate = new NavBtn(-1, "Update available", new[] { ICO_UPDATE }, new string[0]);
            navUpdate.HorizontalAlignment = HorizontalAlignment.Center;
            navUpdate.Accent = true;
            navUpdate.Visibility = Visibility.Collapsed;
            navUpdate.Clicked += delegate { ShowUpdateRow(); };
            bottom.Children.Add(navUpdate);
            bottom.Children.Add(nav[5]);
            logoHost.MouseLeftButtonDown += delegate(object o, MouseButtonEventArgs e) { e.Handled = true; Navigate(Page.Home, true); };
            rail.MouseLeftButtonDown += delegate(object o, MouseButtonEventArgs e) { if (e.LeftButton == MouseButtonState.Pressed) Drag(); };
            rail.SizeChanged += delegate { if (!morphing) PlaceRailPill(false); };   // the morph moves the rail every frame; the pill is aimed at the end position instead
        }
        /// <summary>An 8-tooth gear as path data (even-odd fill with the hole).</summary>
        static string GearPath(double cx, double cy, double rOut, double rIn, int teeth, double hole) {
            var sb = new System.Text.StringBuilder();
            double step = 2 * Math.PI / teeth;
            for (int i = 0; i < teeth; i++) {
                double a0 = i * step;
                double[] angs = { a0 + 0.06 * step, a0 + 0.44 * step, a0 + 0.56 * step, a0 + 0.94 * step }; double[] rads = { rOut, rOut, rIn, rIn };
                for (int k = 0; k < 4; k++) {
                    double x = cx + rads[k] * Math.Cos(angs[k]), y = cy + rads[k] * Math.Sin(angs[k]);
                    sb.Append(i == 0 && k == 0 ? "M" : "L").Append(F2(x)).Append(' ').Append(F2(y)).Append(' ');
                }
            }
            sb.Append("Z ");
            string h = F2(hole), cys = F2(cy);
            sb.Append("M" + F2(cx - hole) + " " + cys + " A" + h + " " + h + " 0 1 0 " + F2(cx + hole) + " " + cys + " A" + h + " " + h + " 0 1 0 " + F2(cx - hole) + " " + cys + " Z");
            return "F0 " + sb.ToString();
        }
        static string F2(double v) { return v.ToString("0.00", CultureInfo.InvariantCulture); }
        void PlaceRailPill(bool animate) {
            var b = nav[(int)cur];
            if (b.ActualWidth <= 0 || railCanvas.ActualWidth <= 0) return;
            Point p = b.TranslatePoint(new Point(0, 0), railCanvas);
            if (morphing && b.Parent == navBottom) p.Y += (mt[3] - mt[1]) - rail.ActualHeight;   // bottom group: where it will be when the morph lands
            if (railPill.Opacity == 0 || !animate) { railPillT.BeginAnimation(TranslateTransform.XProperty, null); railPillT.BeginAnimation(TranslateTransform.YProperty, null); railPillT.X = p.X; railPillT.Y = p.Y; railPill.Opacity = 1; return; }
            Ui.Glide(railPillT, TranslateTransform.XProperty, p.X, 360, true);
            Ui.Glide(railPillT, TranslateTransform.YProperty, p.Y, 360, true);
        }

        void BuildHome() {
            modeSeg = new Seg(Engine.ModeNames, ModeSubs, null, Seg.Kind.Page);
            F<Border>("ModeHost").Child = modeSeg;
            modeSeg.Picked += ApplyModeAsync;
            fanLinks = new LinkSeg(new[] { "Auto", "Max", "Manual" }, 18, 13, 3, new[] { "This model's own curve", "Both fans at full speed", "Your own levels or curve, on the Fans page" });
            F<Border>("FanLinksHost").Child = fanLinks;
            fanLinks.Picked += delegate(int i) {
                if (i == 0) Bg(delegate { E.SetFan(FanMode.Auto, E.S.Fan1, E.S.Fan2, false); });
                else if (i == 1) Bg(delegate { E.SetFan(FanMode.Max, E.S.Fan1, E.S.Fan2, false); });
                else {
                    if (E.S.Fan == FanMode.Auto || E.S.Fan == FanMode.Max) { int f1 = E.S.Fan1, f2 = E.S.Fan2; E.S.Fan = FanMode.Manual; Bg(delegate { E.SetFan(FanMode.Manual, f1, f2, false); }); }
                    Navigate(Page.Fans, true);
                }
            };
            if (E.Light == null) lightRow.Visibility = Visibility.Collapsed;
            else {
                var layout = BuildLayout();
                kbdMini = new KeyboardView { Interactive = false, Gap = 1.5, RowPitch = 9.5 }; kbdMini.SetLayout(layout); miniHost.Child = kbdMini;
                lightRow.MouseLeftButtonUp += delegate { Navigate(Page.Keyboard, true); };
                lightRow.MouseEnter += delegate { miniNeedsFrame = true; };
            }
        }

        bool ConfirmExtremeFan(string modeLabel) {
            if (E.S.ExtremeFanConfirmed) return true;
            var res = MessageBox.Show(this,
                modeLabel + " runs fans above HP's normal 4800 RPM curve ceiling.\n\n"
                + "This increases acoustic noise and mechanical wear. OMI automatically exits extreme speeds after " + Engine.ExtremeFanMaxMinutes + " minutes (or on cool-down).\n\n"
                + "Continue?",
                Program.DisplayName, MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (res == MessageBoxResult.Yes) {
                E.S.ExtremeFanConfirmed = true;
                E.S.Save();
                return true;
            }
            return false;
        }

        void BuildFans() {
            fanSeg = new Seg(Choice.Fan, new[] { "This model's own curve", "Both fans at full speed", "Your own curve, remembered per mode", "Fixed levels, held", "Heat Wipe: Direct 6,200 RPM hardware thermal overdrive" }, null, Seg.Kind.Page);
            F<Border>("FanSegHost").Child = fanSeg;
            fanSeg.Picked += delegate(int i) {
                FanMode m = Choice.FanModes[i];
                int f1 = (int)slFan1.Value, f2 = (int)slFan2.Value;
                if (m == FanMode.Turbo6200) {
                    if (!ConfirmExtremeFan("Heat Wipe (6200 RPM)")) { RefreshFans(true); return; }
                    f1 = 62; f2 = 62;
                }
                Bg(delegate { E.SetFan(m, f1, f2, false); });
                E.S.Fan = m;
                RefreshFans(true);            // the page follows at once; the engine's own Changed arrives after the write
            };
            if (btnDisengage6200 != null) {
                btnDisengage6200.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) {
                    e.Handled = true;
                    Bg(delegate { E.SetFan(FanMode.Auto, E.S.Fan1, E.S.Fan2, false); });
                    E.S.Fan = FanMode.Auto;
                    RefreshFans(true);
                };
            }
            curveWhich = new LinkSeg(new[] { "CPU", "GPU" }, 12, 13, 3, null); curveWhichHost.Child = curveWhich;
            curveWhich.Picked += delegate(int i) { curveGpu = i == 1; RefreshFans(true); };
            curveView = new CurveView { Floor = E.P.Curve.Floor, Ceiling = E.P.Curve.Ceiling, Temps = Engine.CurveTemps, Levels = (int[])E.S.Cur.CurveLevels.Clone() };
            F<Border>("CurveHost").Child = curveView;
            curveDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            curveDebounce.Tick += delegate { curveDebounce.Stop(); int[] lv = (int[])curveView.Levels.Clone(); bool gpu = curveGpu; Bg(delegate { E.SetCurve(lv, gpu); }); };
            curveView.Changed += delegate { curveDebounce.Stop(); curveDebounce.Start(); };
            btnFanAction.MouseLeftButtonUp += delegate {
                if (E.S.Fan == FanMode.Auto) { Bg(delegate { E.SeedCurveFromVendor(); }); E.S.Fan = FanMode.Custom; RefreshFans(true); return; }
                int[] v = E.VendorCurveAt(curveGpu);
                bool gpu = curveGpu;
                curveView.Levels = (int[])v.Clone();
                curveView.Repaint();
                Bg(delegate { E.SetCurve(v, gpu); });
            };
            OnSwitch(tgLink, delegate(bool on) { Bg(delegate { E.SetCurveLinked(on); }); });
            OnSwitch(tgEcoCool2, delegate(bool on) { Bg(delegate { E.SetEcoCool(on); }); });
            OnSwitch(tgMaxCool, delegate(bool on) { Bg(delegate { E.SetMaxBackWhenCool(on); }); });
            OnSwitch(tgManualLink, delegate(bool on) { Bg(delegate { E.SetManualLinked(on); }); });
            stopAfterSeg = new Seg(new[] { "15m", "30m", "60m", "Never" }, null, new object[] { 15, 30, 60, 0 }, Seg.Kind.Row); stopAfterSeg.SetMono(11.5);
            F<Border>("StopAfterHost").Child = stopAfterSeg;
            stopAfterSeg.Picked += delegate(int i) { int m = (int)stopAfterSeg.Tags[i]; Bg(delegate { E.SetMaxStopAfter(m); }); };
            floorDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            floorDebounce.Tick += delegate { floorDebounce.Stop(); int f = (int)slFloor.Value; Bg(delegate { E.SetCurveFloor(f); }); };
            slFloor.ValueChanged += delegate {
                int f = (int)slFloor.Value;
                txtFloor.Text = f <= E.P.Curve.Floor ? "off" : Pct(f);
                curveView.UserFloor = f <= E.P.Curve.Floor ? 0 : f;
                curveView.Repaint();
                if (!syncing) { floorDebounce.Stop(); floorDebounce.Start(); }
            };
            slRamp.ValueChanged += delegate { int r = (int)slRamp.Value; txtRamp.Text = r + " s"; if (!syncing) Bg(delegate { E.SetCurveRamp(r); }); };
            fanDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            fanDebounce.Tick += delegate {
                fanDebounce.Stop();
                int f1 = (int)slFan1.Value, f2 = (int)slFan2.Value;
                if ((f1 > 48 || f2 > 48) && !ConfirmExtremeFan("Manual fan >4800 RPM")) {
                    f1 = Math.Min(48, f1); f2 = Math.Min(48, f2);
                    syncing = true; slFan1.Value = f1; slFan2.Value = f2; syncing = false;
                }
                Bg(delegate { E.SetFan(FanMode.Manual, f1, f2, false); });
            };
            RoutedPropertyChangedEventHandler<double> fanSlid = delegate(object o, RoutedPropertyChangedEventArgs<double> ev) {
                bool was = syncing;
                if (!was && E.S.ManualLinked) {
                    syncing = true;
                    try { if (ReferenceEquals(o, slFan1)) slFan2.Value = slFan1.Value; else slFan1.Value = slFan2.Value; } finally { syncing = false; }
                }
                int f1 = (int)slFan1.Value, f2 = (int)slFan2.Value;
                txtFan1.Text = Pct(f1);
                txtFan2.Text = Pct(f2);
                manPct1.Text = Pct(f1).TrimEnd('%');
                manPct2.Text = Pct(f2).TrimEnd('%');
                manSub1.Text = E.Rpm(f1) + " · CPU fan";
                manSub2.Text = E.Rpm(f2) + " · GPU fan";
                if (!was && E.S.Fan == FanMode.Manual) { fanDebounce.Stop(); fanDebounce.Start(); }
            };
            slFan1.ValueChanged += fanSlid;
            slFan2.ValueChanged += fanSlid;
            var presetNames = new[] { "Fan Stop", "Low", "Medium", "High", "Maximum", "6200 RPM" };
            var presetLvls = new object[] { 0, 1, 18, 23, 48, 62 };
            fanPresetsSeg = new Seg(presetNames, null, presetLvls, Seg.Kind.Compact);
            F<Border>("FanPresetsHost").Child = fanPresetsSeg;
            fanPresetsSeg.Picked += delegate(int i) {
                if (onBattery && !E.IsEme) {
                    ShowToast("Fan presets on battery require EME mode", true);
                    return;
                }
                int lvl = (int)fanPresetsSeg.Tags[i];
                if (i == 4) lvl = 57;
                if (lvl >= 57) {
                    if (slFan1 != null) slFan1.Maximum = (lvl == 62) ? 62 : 57;
                    if (slFan2 != null) slFan2.Maximum = (lvl == 62) ? 62 : 57;
                }
                if (lvl == 0 && !double.IsNaN(E.CpuTemp) && E.CpuTemp > 65) {
                    ShowToast("CPU is " + (int)E.CpuTemp + "°C - Fan stop not recommended while warm", true);
                }
                slFan1.Value = lvl;
                slFan2.Value = lvl;
            };
        }

        void BuildSettings() {
            keySeg = new Seg(Choice.Key, new[] { "Next mode", "Open this window", "Toggle max fan", null }, null, Seg.Kind.Compact);
            F<Border>("KeySegHost").Child = keySeg;
            keySeg.Picked += delegate(int i) {
                KeyAction a = Choice.KeyActions[i];
                E.SetKey(a);
                keyCmdRow.Visibility = Visibility.Collapsed;
            };
            gpuSeg = new Seg(new[] { "Base", "Boost", "Max", "Auto" },
                new[] { "The GPU's standard power limit",
                        "Lets the GPU borrow power from the CPU when it needs it",
                        "A raised power limit as well as the borrowing",
                        "Base in Eco, Boost in Balanced, Max in Performance" }, null, Seg.Kind.Row);
            F<Border>("GpuSegHost").Child = gpuSeg;
            // Somebody watching clocks under load wants them to move; somebody on battery does not want the cost.
            // Only affects the open window: hidden, the rate is still decided by what is actually waiting on it.
            var pollMs = new[] { 500, 1000, 2000 };
            pollSeg = new Seg(new[] { "0.5s", "1s", "2s" },
                new[] { "Updates twice a second", "Updates every second", "The default" }, null, Seg.Kind.Row);
            F<Border>("PollSegHost").Child = pollSeg;
            pollSeg.Picked += delegate(int i) {
                if (i < 0 || i >= pollMs.Length) return;
                E.S.PollMs = pollMs[i];
                E.S.Save();
                PollRate();
            };
            gpuSeg.Picked += delegate(int i) {
                if (i == 3) Bg(delegate { E.SetGpu(E.S.Gpu, true, false); });
                else { GpuLevel g = (GpuLevel)i; Bg(delegate { E.SetGpu(g, false, false); }); }
            };
            if (!E.P.HasGpuPower) gpuRow.Visibility = Visibility.Collapsed;
            keyCmdRow.Visibility = Visibility.Collapsed;
            BuildRefreshRates();
            BuildGraphicsModes();
            learnTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
            learnTimer.Tick += delegate { learnTimer.Stop(); E.Learning = false; UpdateKeyStatus(); };
            btnLearn.MouseLeftButtonUp += delegate { E.Learning = true; keyDot.Fill = Ui.Brush(Ui.Warn); txtKeyInfo.Text = "press the OMEN key now… (10 s)"; learnTimer.Stop(); learnTimer.Start(); };

            OnSwitch(tgHotkeys, delegate(bool on) { Bg(delegate { E.SetHotkeys(on); }); if (on) RegisterHotkeys(); else UnregisterHotkeys(); });
            OnSwitch(tgEcoBattery, delegate(bool on) { Bg(delegate { E.SetEcoOnBattery(on); }); });
            OnSwitch(tgSyncPower, delegate(bool on) { Bg(delegate { E.SetSyncWinPower(on); }); });
            OnSwitch(tgLowHzBattery, delegate(bool on) { Bg(delegate { E.SetLowHzOnBattery(on); }); });
            OnSwitch(tgTrayTemp, delegate(bool on) {
                Bg(delegate { E.SetTrayTemp(on); });
                if (!on) { try { tray.Icon = icons[E.ModeIndex]; } catch { } }
                PollRate();
            });
            OnSwitch(tgSuppress, delegate(bool on) { Bg(delegate { E.SetOghSuppression(on); }); });
            OnSwitch(tgAutostart, delegate(bool on) { Slow(delegate { SetAutostart(on); }); });
            OnSwitch(tgGuard, delegate(bool on) {
                if (!on && !ConfirmGuardOff()) { Synced(delegate { tgGuard.IsChecked = true; }); return; }
                Bg(delegate { E.SetGuard(on); });
            });
            OnSwitch(tgUpdateAuto, delegate(bool on) { Bg(delegate { E.SetUpdateOnLaunch(on); }); });
            OnSwitch(tgOverlayShow, b => { E.S.OverlayShow = b; E.S.Save(); UpdateOverlay(); });
            OnSwitch(tgOverlayPin, b => { E.S.OverlayPin = b; E.S.Save(); UpdateOverlay(); });

            // The right-hand link is whatever is left to say: the changelog once the title is doing the
            // installing, the release page while there is only news of a build, and the check itself otherwise.
            btnUpdate.MouseLeftButtonUp += delegate {
                if (E.Staged != null || E.UpdateAvailable) { OpenReleases(); return; }
                txtUpdate.Text = "checking…"; Slow(delegate { E.CheckForUpdate(true); });
            };
            updateText.MouseLeftButtonUp += delegate { if (E.Staged != null) DoUpdate(); };
            btnDiag.MouseLeftButtonUp += delegate {
                if (txtDiag.Visibility == Visibility.Visible) { txtDiag.Visibility = Visibility.Collapsed; return; }
                txtDiag.Text = "running…";
                txtDiag.Visibility = Visibility.Visible;
                Slow(delegate { string d = E.Diagnostics(); Log.Write(d); Dispatcher.BeginInvoke((Action)delegate { txtDiag.Text = d.TrimEnd(); }); });
            };
            // One button instead of "download the zip, find tools\, run it as administrator". Ohman is already
            // elevated, so it can ask the firmware the same questions directly, and the answer goes straight to
            // the clipboard because the next thing anyone does with it is paste it into an issue.
            btnSupport.MouseLeftButtonUp += delegate {
                btnSupport.Text = "collecting…";
                Slow(delegate {
                    string r;
                    try { r = Support.Report(E); } catch (Exception ex) { r = "support report failed: " + ex.Message; }
                    string path = "";
                    try {
                        path = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Log.Path), "support-info.txt");
                        System.IO.File.WriteAllText(path, r);
                    } catch { path = ""; }
                    Dispatcher.BeginInvoke((Action)delegate {
                        btnSupport.Text = "Report Issue";
                        bool copied = false;
                        try { Clipboard.SetText(r); copied = true; } catch { }      // the clipboard is shared; it can be busy
                        txtDiag.Text = r.TrimEnd();
                        txtDiag.Visibility = Visibility.Visible;
                        Remeasure(cur);
                        ShowToast(copied ? "Copied. Paste it into the issue, or drag support-info.txt in"
                                         : "Saved as support-info.txt — drag it into the issue", !copied);
                        // Explorer first, browser second, so the issue form is the window left in front. The
                        // report is too big for a URL, so it travels as a paste or as the revealed file.
                        if (path.Length > 0)
                            try { Process.Start(new ProcessStartInfo(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "/select,\"" + path + "\"") { UseShellExecute = true }); }
                            catch (Exception ex) { Log.Write("could not reveal the report: " + ex.Message); }
                        try { Process.Start(new ProcessStartInfo(Support.IssueUrl(E, r)) { UseShellExecute = true }); }
                        catch (Exception ex) { Log.Write("could not open the issue form: " + ex.Message); }
                    });
                });
            };
            btnLog.MouseLeftButtonUp += delegate { try { Process.Start(new ProcessStartInfo(Log.Path) { UseShellExecute = true }); } catch (Exception ex) { ShowToast("Cannot open log: " + ex.Message, true); } };
            btnExit.MouseLeftButtonUp += delegate { ExitApp(); };
            // Somebody has to be able to leave. A tool that writes to firmware and switches off the vendor's own
            // software owes the owner a way back that does not depend on waiting for the author to ship a fix.
            btnReset.MouseLeftButtonUp += delegate {
                string ask = "Undo everything " + Program.DisplayName + " changed, then quit?\n\n"
                    + "It re-enables HP background services, gives the keyboard back to Windows, puts the refresh rate back, "
                    + "sets the mode to balanced, hands the fans back to the firmware, turns the backlight on, and deletes its "
                    + "own settings and log.\n\n"
                    + "The graphics mode is left as you set it, because changing that needs a restart.\n\n"
                    + "Afterwards you can delete " + Program.AppName + ".exe and nothing of it is left behind.";
                if (MessageBox.Show(IsVisible ? (Window)this : null, ask, Program.DisplayName,
                        MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
                btnReset.Text = "resetting...";
                Slow(delegate {
                    string what = "";
                    try { what = E.FactoryReset(); } catch (Exception ex) { Log.Write("factory reset: " + ex.Message); }
                    Dispatcher.BeginInvoke((Action)delegate {
                        try { SetAutostart(false); } catch (Exception ex) { Log.Write("reset autostart: " + ex.Message); }
                        resetting = true;                    // ExitApp must delete the settings, not save them
                        string folder = "";
                        try { folder = System.IO.Path.GetDirectoryName(Log.Path); } catch { }
                        // The reset takes a moment and the window can be sent to the tray inside it. An
                        // unowned dialog can then open behind whatever is in front, and this one is the last
                        // thing the app says before it exits, so make sure there is a window to own it.
                        if (!IsVisible) { try { Show(); WindowState = WindowState.Normal; Activate(); } catch { } }
                        MessageBox.Show(IsVisible ? (Window)this : null,
                            (what.Length > 0 ? "Done:\n\n" + what + "\n" : "Done.\n\n")
                                + Program.DisplayName + " closes now. Delete " + Program.AppName + ".exe when it does.",
                            Program.DisplayName, MessageBoxButton.OK, MessageBoxImage.Information);
                        if (folder.Length > 0)
                            try { Process.Start(new ProcessStartInfo(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), folder) { UseShellExecute = true }); } catch { }
                        ExitApp();
                    });
                });
            };

            // the wheel and two-finger touchpad gestures move smoothly; skip handling when the page doesn't scroll
            scroll.PreviewMouseWheel += delegate(object o, MouseWheelEventArgs e) {
                if (scroll.ScrollableHeight <= 0) return;
                e.Handled = true;
                scrollTo = Math.Max(0, Math.Min(scroll.ScrollableHeight, scrollTo - e.Delta / 120.0 * 64));
                if (!scrolling) { scrolling = true; CompositionTarget.Rendering += ScrollTick; }
            };
            scroll.ScrollChanged += delegate {
                if (!scrolling) scrollTo = scroll.VerticalOffset;
                else if (scrollTo > scroll.ScrollableHeight) scrollTo = scroll.ScrollableHeight;
            };
        }
        double scrollTo;
        bool scrolling;
        void ScrollTick(object o, EventArgs e) {
            double at = scroll.VerticalOffset, d = scrollTo - at;
            if (Math.Abs(d) < 0.6) { scroll.ScrollToVerticalOffset(scrollTo); scrolling = false; CompositionTarget.Rendering -= ScrollTick; return; }
            scroll.ScrollToVerticalOffset(at + d * 0.28);
        }

        /// <summary>Every sentence that quotes a guard temperature reads it from the profile, so a new model only
        /// has to change GuardLimits and the words follow.</summary>
        void GuardText() {
            var g = E.P.Guard;
            txtGuardSub.Text = "Forces max fan above " + g.CpuHot + "° CPU or " + g.ChassisHot + "° chassis, and when the fans read stalled";
            txtMaxCoolSub.Text = "Below " + g.MaxFanCoolBelow + "° for " + (g.MaxFanCoolSeconds / 60) + " minutes";
            txtGuardNote.Text = Program.DisplayName + " forces max fan above " + g.CpuHot + "° CPU";
        }
        /// <summary>Switching the safety net off is the one thing in here that asks twice, wherever it is switched off from.</summary>
        bool ConfirmGuardOff() {
            return MessageBox.Show(IsVisible ? (Window)this : null,
                "Turn the thermal guard off?\n\nThe guard forces both fans to maximum when the CPU passes " + E.P.Guard.CpuHot + "°, the chassis sensor passes " + E.P.Guard.ChassisHot + "°, or the fans read stalled while the machine is warm. With it off, nothing in " + Program.DisplayName + " will step in.\n\nTurn it off?",
                Program.DisplayName, MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;
        }
        void BuildIcons() {
            for (int i = 0; i < 4; i++) icons[i] = MakeIcon(Ui.ModeColor(i), 32);     // tray: 32 px, the mark fills the box
        }
        static readonly SD.FontFamily MarkFontFamily = new SD.FontFamily("Segoe UI");
        void SetAppIcon(int mode) {
            try {
                if (appIcons[mode] == null)
                    using (var big = MakeIcon(Ui.ModeColor(mode), 64))
                        appIcons[mode] = Imaging.CreateBitmapSourceFromHIcon(big.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                Icon = appIcons[mode];
            } catch { }
        }

        /// <summary>The mark as an icon: a rounded square rotated 45°, filled, exactly like the one on the rail.</summary>
        public static SD.Icon MakeIcon(Color c, int size) {
            using (var bmp = DrawMark(SD.Color.FromArgb(c.R, c.G, c.B), size)) return SD.Icon.FromHandle(bmp.GetHicon());
        }
        public static SD.Bitmap DrawMark(SD.Color c, int size) { return DrawMark(c, size, null); }
        /// <summary>label != null: the number sits inside the diamond (the tray temperature). A diamond's corners reach
        /// the edge of the box at side = 0.707, so that is as large as the mark can be drawn.</summary>
        public static SD.Bitmap DrawMark(SD.Color c, int size, string label) {
            var bmp = new SD.Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = SD.Graphics.FromImage(bmp)) {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.Clear(SD.Color.Transparent);
                float mid = size / 2f;
                float side = size * 0.74f;
                float radius = side * (label == null ? 0.15f : 0.11f);
                // Same light-to-dark ramp as the mark on the rail and on the website. The path is already rotated,
                // so the gradient is simply vertical in device space: top point light, bottom point dark. The end
                // points are pushed a little past the shape so GDI+ does not band at the extremes.
                float half = side * 0.71f;
                using (var path = RoundSquare(mid, side, radius, mid))
                using (var b = new System.Drawing.Drawing2D.LinearGradientBrush(
                        new SD.PointF(0, mid - half - 1), new SD.PointF(0, mid + half + 1),
                        Shade(c, 0.24f), Shade(c, -0.28f)))
                    g.FillPath(b, path);
                if (label == null) return bmp;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                float em = size * (label.Length >= 3 ? 0.46f : 0.68f);
                using (var path = new System.Drawing.Drawing2D.GraphicsPath()) {
                    path.AddString(label, MarkFontFamily, (int)SD.FontStyle.Bold, em, new SD.PointF(0, 0), SD.StringFormat.GenericTypographic);
                    var bounds = path.GetBounds();
                    using (var m = new System.Drawing.Drawing2D.Matrix()) { m.Translate(mid - bounds.X - bounds.Width / 2, mid - bounds.Y - bounds.Height / 2); path.Transform(m); }
                    // White, not the card colour. On paper a dark glyph has the better contrast ratio against all
                    // three mode colours, but the tray is sixteen pixels on a dark taskbar: the diamond reads as a
                    // dark object and a dark number inside it disappears. White is what is actually legible there.
                    using (var fill = new SD.SolidBrush(SD.Color.White)) g.FillPath(fill, path);
                }
            }
            return bmp;
        }
        /// <summary>Writes a multi-size .ico (PNG-compressed entries) of the mark; used by build.cmd via "--make-ico app.ico".</summary>
        public static void WriteIco(string path, Color c) {
            int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
            var blobs = new List<byte[]>();
            foreach (int s in sizes) {
                using (var bmp = DrawMark(SD.Color.FromArgb(c.R, c.G, c.B), s)) {
                    if (s >= 256) { using (var ms = new System.IO.MemoryStream()) { bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png); blobs.Add(ms.ToArray()); } }
                    else blobs.Add(Dib32(bmp));     // classic DIB frames for the small sizes: what Explorer and GDI expect
                }
            }
            using (var fs = System.IO.File.Create(path))
            using (var w = new System.IO.BinaryWriter(fs)) {
                w.Write((short)0);
                w.Write((short)1);
                w.Write((short)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++) {
                    int s = sizes[i];
                    w.Write((byte)(s >= 256 ? 0 : s));
                    w.Write((byte)(s >= 256 ? 0 : s));
                    w.Write((byte)0);
                    w.Write((byte)0);
                    w.Write((short)1);
                    w.Write((short)32);
                    w.Write(blobs[i].Length);
                    w.Write(offset);
                    offset += blobs[i].Length;
                }
                foreach (var b in blobs) w.Write(b);
            }
        }
        /// <summary>32-bpp bottom-up DIB with an empty AND mask, the classic .ico frame format.</summary>
        static byte[] Dib32(SD.Bitmap bmp) {
            int w = bmp.Width, h = bmp.Height, maskRow = ((w + 31) / 32) * 4;
            using (var ms = new System.IO.MemoryStream())
            using (var bw = new System.IO.BinaryWriter(ms)) {
                bw.Write(40);
                bw.Write(w);
                bw.Write(h * 2);
                bw.Write((short)1);
                bw.Write((short)32);
                bw.Write(0);
                bw.Write(w * h * 4 + maskRow * h);
                bw.Write(0);
                bw.Write(0);
                bw.Write(0);
                bw.Write(0);
                for (int y = h - 1; y >= 0; y--)
                    for (int x = 0; x < w; x++) { var p = bmp.GetPixel(x, y); bw.Write(p.B); bw.Write(p.G); bw.Write(p.R); bw.Write(p.A); }
                bw.Write(new byte[maskRow * h]);
                bw.Flush();
                return ms.ToArray();
            }
        }
        /// <summary>Toward white for a positive amount, toward black for a negative one.</summary>
        static SD.Color Shade(SD.Color c, float t) {
            int to = t > 0 ? 255 : 0;
            float k = Math.Abs(t);
            return SD.Color.FromArgb(c.A,
                (int)Math.Round(c.R + (to - c.R) * k),
                (int)Math.Round(c.G + (to - c.G) * k),
                (int)Math.Round(c.B + (to - c.B) * k));
        }
        static System.Drawing.Drawing2D.GraphicsPath RoundSquare(float center, float side, float radius, float rotateAbout) {
            var p = new System.Drawing.Drawing2D.GraphicsPath();
            float x = center - side / 2, y = center - side / 2, d = radius * 2;
            p.AddArc(x, y, d, d, 180, 90);
            p.AddArc(x + side - d, y, d, d, 270, 90);
            p.AddArc(x + side - d, y + side - d, d, d, 0, 90);
            p.AddArc(x, y + side - d, d, d, 90, 90);
            p.CloseFigure();
            using (var m = new System.Drawing.Drawing2D.Matrix()) { m.RotateAt(45f, new SD.PointF(rotateAbout, rotateAbout)); p.Transform(m); }
            return p;
        }

        // ---------- the tray menu: everything the panel can do, without opening it ----------
        readonly List<WF.ToolStripMenuItem> trayFan = new List<WF.ToolStripMenuItem>(), trayGfx = new List<WF.ToolStripMenuItem>();
        WF.ToolStripMenuItem trayLight;
        WF.ToolStripMenuItem Item(string text, Action click) {
            var it = new WF.ToolStripMenuItem(text);
            if (click != null) it.Click += delegate { click(); };
            return it;
        }
        void BuildTray() {
            var menu = new WF.ContextMenuStrip { ShowCheckMargin = true, ShowImageMargin = false };
            var head = new WF.ToolStripMenuItem(Program.DisplayName + "   " + Program.Version) { Enabled = false };
            menu.Items.Add(head);
            menu.Items.Add(new WF.ToolStripSeparator());
            for (int i = 0; i < 4; i++) {
                int idx = i;
                var it = Item(Engine.ModeNames[i], delegate { ApplyModeAsync(idx); });
                trayModes[i] = it;
                menu.Items.Add(it);
            }
            menu.Items.Add(new WF.ToolStripSeparator());

            // Fan
            var fanMenu = new WF.ToolStripMenuItem("Fan");
            for (int i = 0; i < Choice.Fan.Length; i++) {
                if (Choice.FanModes[i] == FanMode.Turbo6200) continue; // Keep 6200 RPM mode strictly in-app
                FanMode m = Choice.FanModes[i];
                var it = Item(Choice.Fan[i], delegate { Bg(delegate { E.SetFan(m, E.S.Fan1, E.S.Fan2, false); }); });
                trayFan.Add(it);
                fanMenu.DropDownItems.Add(it);
            }
            menu.Items.Add(fanMenu);

            // Screen: the refresh rate, and the graphics mode for anyone who switches between hybrid and the MUX
            var gfxMenu = new WF.ToolStripMenuItem("Screen");
            foreach (int hz in Display.Choices()) {
                int h = hz; var it = Item(hz + " Hz refresh rate", delegate { Bg(delegate { E.SetRefreshRate(h); }); }); it.Tag = hz;
                trayHz.Add(it);
                gfxMenu.DropDownItems.Add(it);
            }
            var gfxModes = new List<int>();
            foreach (int mode in new[] { 0, 1, 3 }) if (E.GpuModeOffered(mode)) gfxModes.Add(mode);
            if (gfxModes.Count >= 2) {
                gfxMenu.DropDownItems.Add(new WF.ToolStripSeparator());
                foreach (int mode in gfxModes) {
                    int m = mode;
                    var it = Item(Engine.GpuModeNames[m] + " graphics", delegate { SwitchGraphics(m); }); it.Tag = m;
                    trayGfx.Add(it);
                    gfxMenu.DropDownItems.Add(it);
                }
            }
            if (gfxMenu.DropDownItems.Count > 0) menu.Items.Add(gfxMenu);

            // Keyboard: on or off. Which effect and what colour is a decision you make once, looking at it.
            if (E.Light != null) {
                trayLight = Item("Keyboard lighting", delegate {
                    int fx = E.S.LightEffect;
                    int m = E.S.Light == 0 ? 1 : 0;          // back on in whatever mode it was last in
                    Bg(delegate { E.SetLight(m, fx, false); });
                });
                menu.Items.Add(trayLight);
            }

            menu.Items.Add(new WF.ToolStripSeparator());
            menu.Items.Add(Item("Restore OEM defaults", delegate { Bg(delegate { E.RestoreOemNow(); }); }));
            menu.Items.Add(Item("Show " + Program.DisplayName, delegate { ShowPanel(); }));
            menu.Items.Add(Item("Exit", delegate { ExitApp(); }));
            menu.Opening += delegate { RefreshTray(); };
            tray = new WF.NotifyIcon { Icon = icons[1], Text = Program.DisplayName, Visible = true, ContextMenuStrip = menu };
            tray.MouseClick += delegate(object o, WF.MouseEventArgs me) { if (me.Button == WF.MouseButtons.Left) TogglePanel(); };
        }
        /// <summary>Tick what is currently true. Called when the menu opens and after every state change.</summary>
        void RefreshTray() {
            if (tray == null) return;
            var S = E.S;
            for (int i = 0; i < 4; i++) trayModes[i].Checked = i == E.ModeIndex;
            for (int i = 0; i < trayFan.Count; i++) trayFan[i].Checked = S.Fan == Choice.FanModes[i];
            int hzNow = Display.CurrentHz();
            foreach (var it in trayHz) it.Checked = (int)it.Tag == hzNow;
            int gfx = E.GpuModePending >= 0 ? E.GpuModePending : E.GpuMode;
            foreach (var it in trayGfx) it.Checked = (int)it.Tag == gfx;
            if (trayLight != null) trayLight.Checked = S.Light != 0;
        }
        /// <summary>Write a graphics mode and offer the restart it needs; shared by the Settings page and the tray.</summary>
        void SwitchGraphics(int m) {
            int current = E.GpuModePending >= 0 ? E.GpuModePending : E.GpuMode;
            if (m == current) return;
            var answer = MessageBox.Show("Switch graphics to " + Engine.GpuModeNames[m] + "?\n\nThe change is written now and takes effect after a restart.\n\nRestart now?",
                Program.DisplayName, MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Cancel) { Refresh(); return; }
            if (!E.SetGpuMode(m)) { Refresh(); return; }
            if (answer == MessageBoxResult.Yes) { try { Process.Start(new ProcessStartInfo(System.IO.Path.Combine(Environment.SystemDirectory, "shutdown.exe"), "/r /t 5 /c \"" + Program.DisplayName + ": graphics mode change\"") { CreateNoWindow = true, UseShellExecute = false }); } catch (Exception ex) { ShowToast("Restart failed: " + ex.Message, true); } }
            else ShowToast(Engine.GpuModeNames[m] + " after the next restart", false);
            Refresh();
        }

        void Wire() {
            foreach (string n in new[] { "HeadHome", "HeadFans", "HeadKbd", "HeadSettings", "DragStrip", "TitleBar" })
                F<FrameworkElement>(n).MouseLeftButtonDown += delegate(object o, MouseButtonEventArgs me) {
                    if (me.ClickCount == 2) {
                        ToggleMaximize();
                        me.Handled = true;
                    } else if (me.LeftButton == MouseButtonState.Pressed) Drag();
                };
            if (btnCloseWin != null) btnCloseWin.Click += delegate { HideToTray(); };
            if (btnMinimize != null) btnMinimize.Click += delegate { WindowState = WindowState.Minimized; };
            if (btnMaximize != null) btnMaximize.Click += delegate { ToggleMaximize(); };
            powerDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            powerDebounce.Tick += delegate { powerDebounce.Stop(); int off = (int)slPower.Value; Bg(delegate { E.SetTdpOffset(off, false); }); };
            slPower.ValueChanged += delegate {
                txtPower.Text = "+" + (int)slPower.Value + " W";
                if (!syncing) { powerDebounce.Stop(); powerDebounce.Start(); }
            };
        }

        // ---------- pages ----------
        void Navigate(Page p, bool animate) {
            if (p == cur && pageShown) return;
            bool wasKbd = cur == Page.Keyboard;
            var old = pageShown ? pages[(int)cur] : null;
            cur = p;
            pageShown = true;
            var page = pages[(int)p];
            bool live = animate && screenshotPath == null && IsVisible && old != null && old != page;
            for (int i = 0; i < pages.Length; i++) if (pages[i] != page && !(live && pages[i] == old)) ShowPage(pages[i], false);
            pageHost.Width = p == Page.Keyboard ? KbdPageW : PageW;
            for (int i = 0; i < nav.Length; i++) nav[i].SetSelected(i == (int)p);
            if (p == Page.Keyboard) ApplyEditorState();
            else if (wasKbd) RefreshLighting();
            if (scrolling) { scrolling = false; CompositionTarget.Rendering -= ScrollTick; }
            scroll.ScrollToTop();
            scrollTo = 0;
            if (p == Page.Settings) {
                UpdateKeyStatus();
                UpdateUpdateRow();
                txtMachine.Text = E.Hw.IsDemo && screenshotPath == null ? "simulated hardware" : (E.BiosOk ? "board " + E.Board : "firmware unavailable");
            }
            if (p == Page.Fans) RefreshFans(false);
            if (p == Page.Input) UpdateKeyboardUi();
            // the page has to be Visible before Morph measures it: a Collapsed element reports no desired size at all
            if (!live) ShowPage(page, true);
            else { page.BeginAnimation(UIElement.OpacityProperty, null); page.Opacity = 0; page.IsHitTestVisible = true; page.RenderTransform = null; page.Visibility = Visibility.Visible; }
            double was = ActualWidth * ActualHeight;
            Morph(animate);
            if (live) CrossFade(old, page, (RailW + pageHost.Width) * Math.Ceiling(NaturalHeight()) > was);
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)delegate { PlaceRailPill(animate); });
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, (Action)TrimMemory);
            Log.Write("page " + p);
        }

        /// <summary>Something changed how tall page p wants to be. Re-aim the window once layout has caught up; see the
        /// note on pageHost.SizeChanged for why the layout pass cannot be relied on to do this by itself.</summary>
        void Remeasure(Page p) {
            if (cur != p || !IsVisible || screenshotPath != null) return;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)delegate { if (cur == p) Morph(true); });
        }

        /// <summary>Park a page in a known state, visible and opaque or collapsed; any running fade is dropped.</summary>
        static void ShowPage(FrameworkElement page, bool on) {
            page.BeginAnimation(UIElement.OpacityProperty, null);
            page.Opacity = 1;
            page.IsHitTestVisible = true;
            page.RenderTransform = null;
            page.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>The Dynamic-Island order: the old page drops out fast; the new one arrives once the frame has mostly got there
        /// when growing (it would otherwise be revealed by the moving edge), almost at once when shrinking (it fits inside the old frame).</summary>
        // the two fades overlap rather than meeting: with the frame now moving from the first frame, the incoming page
        // can start while the outgoing one is still going, and the panel is never briefly empty
        const int FadeOutMs = 110, FadeInMs = 170, GrowDelayMs = 70, ShrinkDelayMs = 25;
        void CrossFade(FrameworkElement old, FrameworkElement page, bool grow) {
            old.IsHitTestVisible = false;                                                 // it overlaps the new page in the host grid
            var outAn = new DoubleAnimation(old.Opacity, 0, TimeSpan.FromMilliseconds(FadeOutMs)) { FillBehavior = FillBehavior.HoldEnd, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            outAn.Completed += delegate { if (pages[(int)cur] != old) ShowPage(old, false); };
            old.BeginAnimation(UIElement.OpacityProperty, outAn);
            var tt = new TranslateTransform(0, 0);
            page.RenderTransform = tt;
            var delay = TimeSpan.FromMilliseconds(grow ? GrowDelayMs : ShrinkDelayMs);
            var inAn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(FadeInMs)) { BeginTime = delay, FillBehavior = FillBehavior.HoldEnd, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            inAn.Completed += delegate { if (pages[(int)cur] == page) { page.Opacity = 1; page.BeginAnimation(UIElement.OpacityProperty, null); } };
            page.BeginAnimation(UIElement.OpacityProperty, inAn);
            var slide = new DoubleAnimation(6, 0, TimeSpan.FromMilliseconds(360)) { BeginTime = delay, FillBehavior = FillBehavior.Stop, EasingFunction = new SpringEase() };
            tt.BeginAnimation(TranslateTransform.YProperty, slide);
        }

        // ---------- the morph: four edge springs, one SetWindowPos per rendered frame, no WPF animation on the window itself ----------
        // Why it is built this way (see anim-report.md):
        //  * CompositionTarget.Rendering + RenderingTime: WPF snaps that time to the next vsync, so every step is one display frame.
        //  * WM_ENTERSIZEMOVE/WM_EXITSIZEMOVE around the morph: WPF then presents each resized frame synchronously inside WM_SIZE
        //    (HwndTarget.OnResize only waits for the present during user resizes), so the DWM never composes the new frame with old content.
        //  * SWP_NOCOPYBITS: nothing of the old surface is worth copying, WPF repaints everything. No SWP_NOSENDCHANGING: WPF uses
        //    WM_WINDOWPOSCHANGING to park its render thread while USER swaps the surface.
        //  * Edges, not left+width: each edge is rounded to device pixels on its own, so a right-anchored move never wobbles the right edge.
        const int WM_ENTERSIZEMOVE = 0x0231, WM_EXITSIZEMOVE = 0x0232;
        const uint SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010, SWP_NOCOPYBITS = 0x0100, SWP_NOOWNERZORDER = 0x0200;
        // springs in Apple's (duration, bounce) form: w0 = 2π/duration, zeta = 1 - bounce. Grow: 1.5 px of overshoot on 240 px, 90 % there
        // at 208 ms. Shrink: critically damped, 90 % at 200 ms; a window that shrinks and comes back reads as a glitch.
        const double GrowDur = 0.40, GrowBounce = 0.15, ShrinkDur = 0.32, ShrinkBounce = 0.0, MorphMaxSec = 1.2;
        bool morphing, morphGrow, morphTicking, morphSizeMove;
        TimeSpan morphLast;
        long morphWall;
        double morphAge;
        readonly double[] mx = new double[4], mv = new double[4], mt = new double[4];   // edges l, t, r, b in DIPs: position, velocity, target
        readonly int[] mpx = new int[4];                                                // last device rect sent, so an unchanged frame costs nothing

        void Morph(bool animate) {
            if (pageHost == null || dragging) return;
            double w = RailW + pageHost.Width, natural = NaturalHeight();
            if (natural < 100) return;
            var wa = SystemParameters.WorkArea;
            double h = Math.Min(Math.Ceiling(natural), Math.Max(360, wa.Height - 24));
            double l = Left, t = Top;
            bool move = IsVisible && screenshotPath == null && !double.IsNaN(l) && !double.IsNaN(t) && l > -30000;
            if (move) {
                if (l + w > wa.Right - 6) l = Math.Max(wa.Left + 6, wa.Right - 6 - w);
                if (t + h > wa.Bottom - 6) t = Math.Max(wa.Top + 6, wa.Bottom - 6 - h);
            } else { l = double.IsNaN(l) ? 0 : l; t = double.IsNaN(t) ? 0 : t; }
            if (!animate || !IsVisible || screenshotPath != null || hwnd == IntPtr.Zero) {
                StopMorph();
                Width = w;
                Height = h;
                if (move) { if (Math.Abs(l - Left) > 0.5) Left = l; if (Math.Abs(t - Top) > 0.5) Top = t; }
                return;
            }
            if (!morphing) {
                if (Math.Abs(ActualWidth - w) < 0.5 && Math.Abs(ActualHeight - h) < 0.5 && Math.Abs(Left - l) < 0.5 && Math.Abs(Top - t) < 0.5) return;
                mx[0] = Left;
                mx[1] = Top;
                mx[2] = Left + ActualWidth;
                mx[3] = Top + ActualHeight;
                for (int i = 0; i < 4; i++) mv[i] = 0;
                mpx[0] = int.MinValue;
                morphAge = 0;
            } else if (Math.Abs(mt[0] - l) < 0.5 && Math.Abs(mt[1] - t) < 0.5 && Math.Abs(mt[2] - (l + w)) < 0.5 && Math.Abs(mt[3] - (t + h)) < 0.5) return;
            morphGrow = w * h > (mx[2] - mx[0]) * (mx[3] - mx[1]);                    // retargets keep their velocity; only the spring changes
            mt[0] = l;
            mt[1] = t;
            mt[2] = l + w;
            mt[3] = t + h;
            morphLast = TimeSpan.Zero;
            morphWall = Stopwatch.GetTimestamp();
            if (!morphing) {
                morphing = true;
                SendMessage(hwnd, WM_ENTERSIZEMOVE, IntPtr.Zero, IntPtr.Zero);
                morphSizeMove = true;
                CompositionTarget.Rendering += MorphTick;
            }
        }
        /// <summary>What the visible page wants to be, measured with no height limit (Settings is a fixed, scrolling page). Only the
        /// current page counts: the outgoing one is still in the host while it fades.</summary>
        double NaturalHeight() {
            if (cur == Page.Settings) return SettingsH;
            var page = pages[(int)cur];
            if (page == null || pageHost.Width <= 0) return 0;
            page.Measure(new Size(pageHost.Width, double.PositiveInfinity));
            return 38 + page.DesiredSize.Height;
        }
        void StopMorph() {
            if (!morphing) return;
            morphing = false;
            CompositionTarget.Rendering -= MorphTick;
            if (morphSizeMove) { morphSizeMove = false; SendMessage(hwnd, WM_EXITSIZEMOVE, IntPtr.Zero, IntPtr.Zero); }
        }
        void MorphTick(object o, EventArgs e) {
            var re = e as RenderingEventArgs;
            if (re == null || morphTicking || !morphing) return;
            if (re.RenderingTime == morphLast) return;          // WPF re-raises Rendering (same locked tick time) inside the synchronous render our own SetWindowPos causes
            double dt;
            if (morphLast == TimeSpan.Zero) dt = Math.Max(1.0 / 120, Math.Min(1.0 / 30, (Stopwatch.GetTimestamp() - morphWall) / (double)Stopwatch.Frequency));   // first frame moves too
            else dt = Math.Min(0.05, (re.RenderingTime - morphLast).TotalSeconds);      // a stall is not a leap
            morphLast = re.RenderingTime;
            morphAge += dt;
            double w0 = 2 * Math.PI / (morphGrow ? GrowDur : ShrinkDur), zeta = 1 - (morphGrow ? GrowBounce : ShrinkBounce);
            bool settled = morphAge >= MorphMaxSec;
            if (!settled) {
                settled = true;
                for (int i = 0; i < 4; i++) {
                    Ui.SpringStep(ref mx[i], ref mv[i], mt[i], dt, w0, zeta);
                    if (Math.Abs(mx[i] - mt[i]) > 0.25 || Math.Abs(mv[i]) > 6) settled = false;
                }
            }
            if (settled) for (int i = 0; i < 4; i++) { mx[i] = mt[i]; mv[i] = 0; }
            morphTicking = true;
            try { ApplyBounds(mx[0], mx[1], mx[2], mx[3]); } finally { morphTicking = false; }
            if (settled) {
                StopMorph();
                Width = mt[2] - mt[0];
                Height = mt[3] - mt[1];
                E.S.WinX = (int)mt[0];
                E.S.WinY = (int)mt[1];
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)delegate { PlaceRailPill(true); });   // residual is sub-pixel; Glide snaps it
            }
        }
        void ApplyBounds(double l, double t, double r, double b) {
            var ps = PresentationSource.FromVisual(this);
            if (ps == null || ps.CompositionTarget == null) return;
            var m = ps.CompositionTarget.TransformToDevice;
            int x0 = (int)Math.Round(l * m.M11), y0 = (int)Math.Round(t * m.M22), x1 = (int)Math.Round(r * m.M11), y1 = (int)Math.Round(b * m.M22);
            if (x0 == mpx[0] && y0 == mpx[1] && x1 == mpx[2] && y1 == mpx[3]) return;
            mpx[0] = x0;
            mpx[1] = y0;
            mpx[2] = x1;
            mpx[3] = y1;
            SetWindowPos(hwnd, IntPtr.Zero, x0, y0, x1 - x0, y1 - y0, SWP_NOZORDER | SWP_NOOWNERZORDER | SWP_NOACTIVATE | SWP_NOCOPYBITS);
        }

        void SetAccent(int modeIndex, bool animate) {
            if (!uiBuilt) return;
            Color c = Ui.ModeColor(modeIndex);
            if (!animate) { accentSrc.BeginAnimation(ColorSource.ColorProperty, null); accentSrc.Color = c; }
            else Ui.GlideColor(accentSrc, c, 320);
            if (curveView != null) curveView.Repaint();
        }

        // ---------- keyboard lighting ----------
        void BuildKeyboard() {
            if (E.Light == null) return;
            var layout = BuildLayout();
            kbdBig = new KeyboardView { Interactive = true, Gap = 5, RowPitch = 39 }; kbdBig.SetLayout(layout); kbdHost.Child = kbdBig;
            kbdBig.KeyClicked += delegate(KeyDef k) {
                if (k == null) return;
                if (kbdSubTabsSeg != null && kbdSubTabsSeg.Selected == 1) {
                    uint vk = VkFromKeyDef(k);
                    if (vk != 0) {
                        if (selectedSrcVk == 0 || capturingSrc) {
                            selectedSrcVk = vk;
                            capturingSrc = false;
                            txtSrcKeyName.Text = KeyName(vk);
                            txtSrcKeyName.Foreground = Ui.TextHi;
                            ShowToast("Selected " + KeyName(vk) + " as source key", false);
                        } else {
                            selectedDstVk = vk;
                            capturingDst = false;
                            txtDstKeyName.Text = KeyName(vk);
                            txtDstKeyName.Foreground = Ui.TextHi;
                            ShowToast("Selected " + KeyName(vk) + " as target key", false);
                        }
                    }
                    return;
                }
                SelectGroup(k);
            };
            kbdBig.KeyHovered += delegate(KeyDef k) {
                kbdBig.Hover.Clear();
                if (k != null) foreach (int i in Group(k)) kbdBig.Hover.Add(i);
                kbdBig.Repaint();
            };
            kbdModes = new LinkSeg(Choice.Light, 22, 13.5, 4, new[] { null, null, "The zone colours pulse", "Every zone through the spectrum together", "The spectrum travels across the zones", "Hand the keyboard to Windows Dynamic Lighting" });
            F<Border>("KbdModeHost").Child = kbdModes;
            if (E.Light.Inert)
                for (int i = 1; i <= 4; i++) kbdModes.SetEnabled(i, false, "This keyboard offers no lighting interface OMI can drive; see the note below");
            kbdModes.Picked += delegate(int i) {
                int m = Choice.LightMode(i), fx = Choice.LightEffect(i);
                E.S.Light = m;
                E.S.LightEffect = fx;
                ApplyEditorState();
                Bg(delegate { E.SetLight(m, fx, false); });
            };
            // what one click takes: Key, Row, Zone, All are all unlocked for per-key customization
            granSeg = new Seg(new[] { "Key", "Row", "Zone", "All" }, null, null, Seg.Kind.Row);
            F<Border>("GranHost").Child = granSeg;
            granSeg.SetEnabled(0, true);
            granSeg.SetEnabled(1, true);
            granSeg.SetEnabled(2, true);
            granSeg.SetEnabled(3, true);
            gran = "Key";
            granSeg.Select(0, false);
            granSeg.Picked += delegate(int i) { gran = new[] { "Key", "Row", "Zone", "All" }[i]; kbdBig.Selected.Clear(); kbdBig.Hover.Clear(); kbdBig.Repaint(); UpdateSelectionText(); };
            hueBar = new StripPicker { Cells = 36 }; F<Border>("HueHost").Child = hueBar;
            shadeBar = new StripPicker { Cells = 30, Shade = true }; F<Border>("ShadeHost").Child = shadeBar;
            hueBar.Picked += delegate(Rgb c) { Paint(c, false); };
            shadeBar.Picked += delegate(Rgb c) { Paint(c, false); };
            colorDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            colorDebounce.Tick += delegate { colorDebounce.Stop(); Rgb v = curColor; int[] z = SelectedZones(); Bg(delegate { E.SetLightColor(z, v); }); };
            txtHex.TextChanged += delegate {
                if (syncing) return;
                string t = txtHex.Text.Trim().TrimStart('#');
                Rgb c;
                if (t.Length == 6 && Rgb.TryParse(t, out c)) { hexTyping = true; Paint(c, true); hexTyping = false; }
            };
            levelDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            levelDebounce.Tick += delegate { levelDebounce.Stop(); int lv = (int)slLevel.Value; Bg(delegate { E.SetLightLevel(lv); }); };
            RoutedPropertyChangedEventHandler<double> level = delegate(object o, RoutedPropertyChangedEventArgs<double> ev) {
                bool was = syncing;
                if (!was) { syncing = true; try { if (ReferenceEquals(o, slLevel)) slLevel2.Value = slLevel.Value; else slLevel.Value = slLevel2.Value; } finally { syncing = false; } }
                int v = (int)slLevel.Value;
                txtLevel.Text = v + "%";
                txtLevel2.Text = v + "%";
                if (kbdBig != null) { kbdBig.Level = kbdMini.Level = v / 100.0; kbdBig.Repaint(); kbdMini.Repaint(); }   // the drawing dims with the slider
                if (!was) { levelDebounce.Stop(); levelDebounce.Start(); }
            };
            slLevel.ValueChanged += level;
            slLevel2.ValueChanged += level;
            speedDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            speedDebounce.Tick += delegate { speedDebounce.Stop(); int sp = (int)slSpeed.Value; Bg(delegate { E.SetLightSpeed(sp); }); };
            slSpeed.ValueChanged += delegate {
                txtSpeed.Text = ((int)slSpeed.Value).ToString(CultureInfo.InvariantCulture);
                if (!syncing) { speedDebounce.Stop(); speedDebounce.Start(); }
            };
            btnWinLighting.MouseLeftButtonUp += delegate { try { Process.Start(new ProcessStartInfo("ms-settings:personalization-lighting") { UseShellExecute = true }); } catch (Exception ex) { ShowToast("Cannot open Windows settings: " + ex.Message, true); } };
            // the drawings show the frames the keyboard actually received; the Home glyph only while the pointer is over the row
            E.FrameChanged += delegate(Rgb[] f) { Dispatcher.BeginInvoke((Action)delegate { OnFrame(f); }); };

            // Keyboard lighting presets
            lightPresets = LightPresetManager.Load();
            RenderLightPresets();

            if (btnSaveLightPreset != null) {
                btnSaveLightPreset.MouseLeftButtonUp += delegate {
                    if (pnlSavePresetForm != null) {
                        bool vis = pnlSavePresetForm.Visibility == Visibility.Visible;
                        pnlSavePresetForm.Visibility = vis ? Visibility.Collapsed : Visibility.Visible;
                        if (!vis && txtPresetName != null) {
                            txtPresetName.Text = "Preset " + (lightPresets.Count + 1);
                            txtPresetName.Focus();
                            txtPresetName.SelectAll();
                        }
                    }
                };
            }
            if (btnCancelSavePreset != null) {
                btnCancelSavePreset.MouseLeftButtonUp += delegate {
                    if (pnlSavePresetForm != null) pnlSavePresetForm.Visibility = Visibility.Collapsed;
                };
            }
            if (btnConfirmSavePreset != null) {
                btnConfirmSavePreset.MouseLeftButtonUp += delegate {
                    SaveCurrentAsPreset();
                };
            }
            if (txtPresetName != null) {
                txtPresetName.KeyDown += delegate(object sender, KeyEventArgs e) {
                    if (e.Key == System.Windows.Input.Key.Enter) {
                        e.Handled = true;
                        SaveCurrentAsPreset();
                    } else if (e.Key == System.Windows.Input.Key.Escape) {
                        e.Handled = true;
                        if (pnlSavePresetForm != null) pnlSavePresetForm.Visibility = Visibility.Collapsed;
                    }
                };
            }
        }

        void SaveCurrentAsPreset() {
            string name = (txtPresetName != null ? txtPresetName.Text : "").Trim();
            if (string.IsNullOrEmpty(name)) name = "Preset " + (lightPresets.Count + 1);
            string primaryColor = "#00E5FF";
            if (E.LightColors != null && E.LightColors.Length > 0) {
                primaryColor = "#" + E.LightColors[0].Hex;
            }
            var preset = new LightPreset {
                Id = Guid.NewGuid().ToString("N"),
                Name = name,
                Mode = E.S.Light,
                Effect = E.S.LightEffect,
                Speed = E.S.LightSpeed,
                Level = E.S.LightLevel,
                Colors = E.S.LightColors,
                PerKeyColors = E.S.PerKeyColors,
                IsBuiltIn = false,
                PreviewHex = primaryColor
            };
            lightPresets.Add(preset);
            LightPresetManager.Save(lightPresets);
            RenderLightPresets();
            if (pnlSavePresetForm != null) pnlSavePresetForm.Visibility = Visibility.Collapsed;
            if (txtPresetName != null) txtPresetName.Text = "";
            ShowToast("Saved lighting preset: " + name, false);
        }

        void DeleteLightPreset(LightPreset p) {
            if (p == null || p.IsBuiltIn) return;
            lightPresets.Remove(p);
            LightPresetManager.Save(lightPresets);
            RenderLightPresets();
            ShowToast("Deleted lighting preset: " + p.Name, false);
        }

        void ApplyLightPreset(LightPreset p) {
            if (p == null) return;
            E.S.Light = p.Mode;
            E.S.LightEffect = p.Effect;
            E.S.LightSpeed = p.Speed;
            E.S.LightLevel = p.Level;

            if (!string.IsNullOrEmpty(p.Colors)) {
                int zones = E.Light != null ? Math.Max(1, E.Light.Zones) : 4;
                var cols = Engine.ParseColors(p.Colors, zones);
                if (cols == null) {
                    var parts = p.Colors.Split(',');
                    var parsed = new List<Rgb>();
                    foreach (var s in parts) { Rgb c; if (Rgb.TryParse(s.Trim(), out c)) parsed.Add(c); }
                    if (parsed.Count > 0) {
                        cols = new Rgb[zones];
                        for (int i = 0; i < zones; i++) cols[i] = parsed[i % parsed.Count];
                    }
                }
                if (cols != null) {
                    E.LightColors = cols;
                    E.S.LightColors = Engine.JoinColors(cols);
                }
            }

            if (kbdBig != null) {
                kbdBig.KeyColors.Clear();
                if (kbdMini != null) kbdMini.KeyColors.Clear();
                if (!string.IsNullOrEmpty(p.PerKeyColors)) {
                    var parts = p.PerKeyColors.Split(',');
                    foreach (var part in parts) {
                        var kv = part.Split(':');
                        int idx;
                        Rgb col;
                        if (kv.Length == 2 && int.TryParse(kv[0], out idx) && Rgb.TryParse(kv[1], out col)) {
                            kbdBig.KeyColors[idx] = col;
                            if (kbdMini != null) kbdMini.KeyColors[idx] = col;
                        }
                    }
                }
                E.S.PerKeyColors = p.PerKeyColors;
                if (btnResetKeyColors != null) {
                    btnResetKeyColors.Visibility = kbdBig.KeyColors.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                }
            }

            if (slLevel != null) slLevel.Value = p.Level;
            if (slLevel2 != null) slLevel2.Value = p.Level;
            if (slSpeed != null) slSpeed.Value = p.Speed;
            ApplyEditorState();
            if (kbdBig != null) {
                kbdBig.SetColors(E.LightColors, false);
                kbdBig.Repaint();
            }
            if (kbdMini != null) {
                kbdMini.SetColors(E.LightColors, false);
                kbdMini.Repaint();
            }

            Bg(delegate {
                E.SetLight(p.Mode, p.Effect, false);
                E.SetLightLevel(p.Level);
                E.SetLightSpeed(p.Speed);
                if (p.Mode == 1 && E.Light != null && E.LightColors != null) {
                    for (int z = 0; z < E.LightColors.Length; z++) {
                        E.SetLightColor(new[] { z }, E.LightColors[z]);
                    }
                }
                E.S.Save();
            });

            RenderLightPresets();
            ShowToast("Applied lighting preset: " + p.Name, false);
        }

        static readonly Brush PresetActiveBg = Ui.Brush("#2A2622"), PresetIdleBg = Ui.Brush("#161412"),
            PresetIdleBorder = Ui.Brush("#332E29"), PresetHoverBorder = Ui.Brush("#554F49"),
            PresetTextFg = Ui.Brush("#DDD"), PresetTagFg = Ui.Brush("#888"), PresetDelFg = Ui.Brush("#777");

        void RenderLightPresets() {
            if (pnlLightPresets == null) return;
            pnlLightPresets.Children.Clear();

            foreach (var p in lightPresets) {
                var preset = p;

                bool isCurrent = (E.S.Light == preset.Mode && E.S.LightEffect == preset.Effect);
                if (preset.Mode == 1 && preset.Effect == 0 && !string.IsNullOrEmpty(preset.Colors) && !string.IsNullOrEmpty(E.S.LightColors)) {
                    isCurrent = isCurrent && string.Equals(preset.Colors, E.S.LightColors, StringComparison.OrdinalIgnoreCase);
                }

                var chip = new Border {
                    Background = isCurrent ? PresetActiveBg : PresetIdleBg,
                    BorderBrush = isCurrent ? Ui.Accent : PresetIdleBorder,
                    BorderThickness = new Thickness(isCurrent ? 1.5 : 1),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(10, 6, 10, 6),
                    Margin = new Thickness(0, 0, 8, 8),
                    Cursor = Cursors.Hand
                };

                var stack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

                Color dotColor;
                try {
                    dotColor = (Color)ColorConverter.ConvertFromString(preset.PreviewHex);
                } catch {
                    dotColor = Color.FromRgb(0, 229, 255);
                }
                var dotBrush = new SolidColorBrush(dotColor);
                dotBrush.Freeze();
                var dot = new Border {
                    Width = 11,
                    Height = 11,
                    CornerRadius = new CornerRadius(5.5),
                    Background = dotBrush,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 7, 0)
                };
                stack.Children.Add(dot);

                var txt = new TextBlock {
                    Text = preset.Name,
                    FontSize = 11.5,
                    FontWeight = isCurrent ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = isCurrent ? Brushes.White : PresetTextFg,
                    VerticalAlignment = VerticalAlignment.Center
                };
                stack.Children.Add(txt);

                if (preset.Effect != 0 && preset.Mode == 1) {
                    string fx = preset.Effect == 1 ? "Breathe" : preset.Effect == 2 ? "Cycle" : "Wave";
                    var fxTag = new TextBlock {
                        Text = " \u00b7 " + fx,
                        FontSize = 10,
                        Foreground = PresetTagFg,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    stack.Children.Add(fxTag);
                } else if (preset.Mode == 0) {
                    var offTag = new TextBlock {
                        Text = " \u00b7 Off",
                        FontSize = 10,
                        Foreground = PresetTagFg,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    stack.Children.Add(offTag);
                }

                if (!preset.IsBuiltIn) {
                    var btnDel = new TextBlock {
                        Text = " \u00d7",
                        FontSize = 13,
                        Foreground = PresetDelFg,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(6, -1, 0, 0),
                        Cursor = Cursors.Hand,
                        ToolTip = "Delete preset"
                    };
                    btnDel.MouseEnter += delegate { btnDel.Foreground = Brushes.Red; };
                    btnDel.MouseLeave += delegate { btnDel.Foreground = PresetDelFg; };
                    btnDel.MouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e) {
                        e.Handled = true;
                        DeleteLightPreset(preset);
                    };
                    stack.Children.Add(btnDel);
                }

                chip.Child = stack;

                chip.MouseEnter += delegate {
                    if (!isCurrent) chip.BorderBrush = PresetHoverBorder;
                };
                chip.MouseLeave += delegate {
                    if (!isCurrent) chip.BorderBrush = PresetIdleBorder;
                };

                chip.MouseLeftButtonUp += delegate {
                    ApplyLightPreset(preset);
                };

                pnlLightPresets.Children.Add(chip);
            }
        }
        /// <summary>The keys one click takes: this key, its row, its zone, or the whole board.</summary>
        List<int> Group(KeyDef k) {
            var l = new List<int>();
            foreach (var x in kbdBig.Keys)
                if (gran == "All" || (gran == "Row" && x.Row == k.Row) || (gran == "Zone" && x.Zone == k.Zone) || (gran == "Key" && x.Index == k.Index)) l.Add(x.Index);
            return l;
        }
        void SelectGroup(KeyDef k) {
            bool add = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            if (!add) kbdBig.Selected.Clear();
            foreach (int i in Group(k)) kbdBig.Selected.Add(i);
            kbdBig.Repaint();
            UpdateSelectionText();
            SyncPickerFromSelection();
        }
        int[] SelectedZones() {
            var set = new List<int>();
            foreach (var k in kbdBig.Keys) if (kbdBig.Selected.Contains(k.Index) && !set.Contains(k.Zone)) set.Add(k.Zone);
            set.Sort();
            return set.ToArray();
        }
        void UpdateSelectionText() {
            int n = kbdBig.Selected.Count;
            if (n == 0) { txtKeySel.Text = "Click the map to select"; return; }
            if (gran == "All") { txtKeySel.Text = "whole keyboard"; return; }
            if (gran == "Zone") {
                var z = SelectedZones();
                var names = new List<string>();
                foreach (int zz in KeyboardLayouts.DisplayOrder(E.Light.Zones)) if (Array.IndexOf(z, zz) >= 0) names.Add(KeyboardLayouts.ZoneName(E.Light.Zones, zz).ToLowerInvariant());
                txtKeySel.Text = z.Length == E.Light.Zones ? "every zone" : string.Join(" + ", names.ToArray());
                return;
            }
            txtKeySel.Text = n + (n == 1 ? " key selected" : " keys selected");
        }
        /// <summary>Paint the selection: the drawing and the swatch update at once, the firmware write is debounced.</summary>
        void Paint(Rgb c, bool fromHex) {
            if (kbdBig.Selected.Count == 0) { foreach (var k in kbdBig.Keys) kbdBig.Selected.Add(k.Index); UpdateSelectionText(); }
            curColor = c;
            foreach (int idx in kbdBig.Selected) {
                kbdBig.KeyColors[idx] = c;
                if (kbdMini != null) kbdMini.KeyColors[idx] = c;
            }
            SavePerKeyColors();
            if (btnResetKeyColors != null) btnResetKeyColors.Visibility = Visibility.Visible;
            foreach (int z in SelectedZones()) if (z < E.LightColors.Length) E.LightColors[z] = c;
            kbdBig.SetColors(E.LightColors, false);
            kbdMini.SetColors(E.LightColors, false);
            SyncSwatch(fromHex);
            colorDebounce.Stop();
            colorDebounce.Start();
        }
        void SyncSwatch(bool fromHex) {
            bool was = syncing;
            syncing = true;
            try {
                bool one = OneColour();
                hexChip.Background = one ? Ui.Brush(curColor) : Ui.Brush("#2C2825");
                if (!fromHex && !hexTyping) txtHex.Text = one ? curColor.Hex.ToLowerInvariant() : "";
                hueBar.Current = curColor;
                hueBar.HasCurrent = one;
                hueBar.Repaint();
                double h, s, v;
                curColor.ToHsv(out h, out s, out v);
                shadeBar.Hue = one ? h : 210;
                shadeBar.Current = curColor;
                shadeBar.HasCurrent = one;
                shadeBar.Repaint();
            } finally { syncing = was; }
        }
        /// <summary>True when the selection is one colour, so there is something to show in the field.</summary>
        bool OneColour() {
            int[] z = SelectedZones();
            if (z.Length == 0) return false;
            for (int i = 1; i < z.Length; i++) {
                if (z[i] >= E.LightColors.Length || z[0] >= E.LightColors.Length) return false;
                var a = E.LightColors[z[0]];
                var b = E.LightColors[z[i]];
                if (a.R != b.R || a.G != b.G || a.B != b.B) return false;
            }
            return true;
        }
        void SyncPickerFromSelection() {
            int[] z = SelectedZones();
            if (z.Length > 0 && E.LightColors.Length > z[0]) curColor = E.LightColors[z[0]];
            SyncSwatch(false);
        }
        void OnFrame(Rgb[] f) {
            if (kbdMini == null) return;
            if (cur == Page.Keyboard && IsVisible) kbdBig.SetColors(f, true);
            if (lightRow.IsMouseOver || miniNeedsFrame) { miniNeedsFrame = false; kbdMini.SetColors(f, true); }
        }
        /// <summary>Show only what the current mode can use: colour for the per-zone modes, speed and brightness for
        /// the effects that paint their own colours.</summary>
        /// <summary>The drawn keyboard for this machine. Four zones come from the layout itself; on a per-key board
        /// the keyboard says which of its lamps sits under each key, so the device decides and we do not carry a table.</summary>
        List<KeyDef> BuildLayout() {
            var layout = KeyboardLayouts.Build(E.Light.Numpad, E.Light.Zones);
            var perKey = E.Light as PerKeyLighting;
            if (perKey != null) KeyboardLayouts.BindLamps(layout, perKey.Device);
            return layout;
        }

        void ApplyEditorState() {
            if (kbdBig == null) return;
            var S = E.S;
            int m = S.Light, fx = S.LightEffect;
            // A per-key board answers every firmware lighting call and lights nothing by them, so none of our own
            // modes can be offered: Windows Dynamic Lighting talks to the keyboard directly and is the only one
            // that works there. Keeping the editor on screen would just discard everything the user picked.
            bool inert = E.Light.Inert;
            if (inert) m = S.Light == 2 ? 2 : 0;
            bool lit = m == 1, pick = lit && (fx == 0 || fx == 1), effect = lit && fx != 0;
            kbdModes.Select(Choice.OfLight(m, fx), IsVisible && cur == Page.Keyboard);
            selectRow.Visibility = pick ? Visibility.Visible : Visibility.Collapsed;
            colorEditor.Visibility = pick ? Visibility.Visible : Visibility.Collapsed;
            // Breathe is the one mode that is both a colour and an effect, so it gets both blocks. Its brightness
            // then comes from the effect row, and the inline one would be a second copy of the same slider.
            effectEditor.Visibility = effect ? Visibility.Visible : Visibility.Collapsed;
            effectEditor.Margin = new Thickness(0, pick ? 18 : 0, 0, 0);
            levelInline.Visibility = pick && !effect ? Visibility.Visible : Visibility.Collapsed;
            kbdInfo.Visibility = lit ? Visibility.Collapsed : Visibility.Visible;
            btnWinLighting.Visibility = m == 2 ? Visibility.Visible : Visibility.Collapsed;
            // Reaching here means both ways in failed: HP's firmware answers and lights nothing, and this keyboard
            // offers no HID lighting interface either. Say which, so it does not read as "per-key is unsupported".
            txtKbdInfo.Text = inert && m != 2
                ? "OMI cannot light this keyboard. HP's firmware interface answers for per-key boards but does nothing, and this keyboard offers no lighting interface of its own. Windows Dynamic Lighting can still light it. Run OMI.exe --lamps and open an issue with what it prints."
                : m == 0 ? "The backlight is off. Pick a mode to turn it back on, or press the keyboard backlight key."
                : (WinLighting.Present || E.Hw.IsDemo ? "Windows Dynamic Lighting has the keyboard. Its colours and effects come from Windows settings."
                                                      : "No Dynamic Lighting device for this keyboard was found; Windows cannot drive it.");
            kbdBig.Selectable = pick;
            kbdBig.Off = m == 0;
            kbdBig.WindowsOwned = m == 2;
            kbdBig.Smooth = effect;
            kbdMini.Off = m == 0;
            kbdMini.WindowsOwned = m == 2;
            kbdMini.Smooth = effect;
            kbdBig.Level = kbdMini.Level = S.LightLevel / 100.0;
            if (!pick) { kbdBig.Selected.Clear(); kbdBig.Hover.Clear(); }
            string fxName = new[] { "static", "breathe", "cycle", "wave" }[Math.Max(0, Math.Min(3, fx))];
            // breathe runs in the firmware too, but it breathes the colours you picked, so it is not "colour fixed"
            txtKbdStatus.Text = inert && m != 2 ? "per-key · no interface we can drive" : m == 2 ? "windows lighting" : m == 0 ? "backlight off" : fx >= 2 ? "firmware effect · colour fixed" : E.Light.Describe + " · " + fxName;
            UpdateSelectionText();
            miniNeedsFrame = true;
            kbdBig.Repaint();
            kbdMini.Repaint();
            Remeasure(Page.Keyboard);        // the colour editor and the effect editor are different heights
        }
        void RefreshLighting() {
            if (E.Light == null || kbdMini == null) return;
            var S = E.S;
            ApplyEditorState();
            if (!(S.Light == 1 && S.LightEffect != 0)) { kbdMini.SetColors(E.LightColors, false); kbdBig.SetColors(E.LightColors, false); }   // effects repaint from the engine's frames
            bool was = syncing;
            syncing = true;
            try {
                slLevel.Value = slLevel2.Value = Math.Max(5, S.LightLevel);
                txtLevel.Text = txtLevel2.Text = S.LightLevel + "%";
                slSpeed.Value = S.LightSpeed;
                txtSpeed.Text = S.LightSpeed.ToString(CultureInfo.InvariantCulture);
            } finally { syncing = was; }
            if (cur != Page.Keyboard) SyncPickerFromSelection();
            string fxName = new[] { "Static", "Breathe", "Cycle", "Wave" }[Math.Max(0, Math.Min(3, S.LightEffect))];
            txtLightSub.Text = S.Light == 2 ? "Windows Dynamic Lighting" : S.Light == 0 ? "Off" : fxName + " · " + E.Light.Describe;
        }

        // ---------- fans page ----------
        void RefreshFans(bool animate) {
            var S = E.S;
            FanMode f = S.Fan;
            bool linked = S.Cur.CurveLinked;
            bool was = syncing;
            syncing = true;
            try {
                fanSeg.Select(Choice.Of(f), animate && IsVisible);
                curveBlock.Visibility = f == FanMode.Auto || f == FanMode.Custom ? Visibility.Visible : Visibility.Collapsed;
                maxBlock.Visibility = f == FanMode.Max ? Visibility.Visible : Visibility.Collapsed;
                manualBlock.Visibility = f == FanMode.Manual ? Visibility.Visible : Visibility.Collapsed;
                turbo6200Block.Visibility = f == FanMode.Turbo6200 ? Visibility.Visible : Visibility.Collapsed;
                optsAuto.Visibility = f == FanMode.Auto ? Visibility.Visible : Visibility.Collapsed;
                optsCurve.Visibility = f == FanMode.Custom ? Visibility.Visible : Visibility.Collapsed;
                optsMax.Visibility = f == FanMode.Max ? Visibility.Visible : Visibility.Collapsed;
                optsManual.Visibility = f == FanMode.Manual ? Visibility.Visible : Visibility.Collapsed;
                optsTurbo6200.Visibility = f == FanMode.Turbo6200 ? Visibility.Visible : Visibility.Collapsed;
                tgEcoCool2.IsChecked = S.EcoCool;
                tgMaxCool.IsChecked = S.MaxBackWhenCool;
                tgManualLink.IsChecked = S.ManualLinked;
                tgLink.IsChecked = linked;
                for (int i = 0; i < stopAfterSeg.Count; i++) if ((int)stopAfterSeg.Tags[i] == S.MaxStopAfterMin) stopAfterSeg.Select(i, animate && IsVisible);
                if (linked || f != FanMode.Custom) curveGpu = false;
                curveWhichHost.Visibility = f == FanMode.Custom && !linked ? Visibility.Visible : Visibility.Collapsed;
                curveWhich.Select(curveGpu ? 1 : 0, animate && IsVisible);
                int floor = S.Cur.CurveFloor <= E.P.Curve.Floor ? E.P.Curve.Floor : S.Cur.CurveFloor;
                slFloor.Value = Math.Min(slFloor.Maximum, floor);
                txtFloor.Text = floor <= E.P.Curve.Floor ? "off" : Pct(floor);
                slRamp.Value = S.Cur.CurveRamp;
                txtRamp.Text = S.Cur.CurveRamp + " s";
                curveView.ReadOnly = f != FanMode.Custom;
                curveView.UserFloor = f == FanMode.Custom && floor > E.P.Curve.Floor ? floor : 0;
                if (f == FanMode.Auto) {
                    curveView.Levels = E.VendorCurveAt(false);
                    txtCurveTitle.Text = "This model's curve";
                    txtCurveHint.Text = "read-only";
                } else if (f == FanMode.Custom) {
                    if (!curveDebounce.IsEnabled) curveView.Levels = (int[])(curveGpu ? S.Cur.GpuCurveLevels : S.Cur.CurveLevels).Clone();
                    txtCurveTitle.Text = curveGpu ? "GPU curve" : "CPU curve";
                    txtCurveHint.Text = "drag a point · shift-drag moves all";
                }
                slFan1.Value = S.Fan1;
                slFan2.Value = S.Fan2;
                txtFan1.Text = Pct(S.Fan1);
                txtFan2.Text = Pct(S.Fan2);
                manPct1.Text = Pct(S.Fan1).TrimEnd('%');
                manPct2.Text = Pct(S.Fan2).TrimEnd('%');
                manSub1.Text = E.Rpm(S.Fan1) + " · CPU fan";
                manSub2.Text = E.FanCount == 1 ? "Single-fan system" : E.Rpm(S.Fan2) + " · GPU fan";
                if (emeBadge != null) emeBadge.Visibility = E.IsEme ? Visibility.Visible : Visibility.Collapsed;
                if (emeFanBadge != null) emeFanBadge.Visibility = E.IsEme ? Visibility.Visible : Visibility.Collapsed;
                if (batteryFanBanner != null && txtBatteryFanBanner != null) {
                    if (onBattery) {
                        batteryFanBanner.Visibility = Visibility.Visible;
                        if (E.IsEme) {
                            batteryFanBanner.Background = Ui.Brush(Ui.Col("#26FF1E27"));
                            txtBatteryFanBanner.Foreground = Ui.Brush(Ui.Col("#FF6B72"));
                            txtBatteryFanBanner.Text = "⚡ Unleashed Active: Battery fan control unrestricted. High fan speeds reduce battery runtime.";
                        } else {
                            batteryFanBanner.Background = Ui.Brush(Ui.Col("#26FFB547"));
                            txtBatteryFanBanner.Foreground = Ui.Brush(Ui.Col("#FFD580"));
                            txtBatteryFanBanner.Text = "🔋 Battery fan lock: Firmware DC curve active. Switch to Unleashed mode to enable manual fan control.";
                        }
                    } else {
                        batteryFanBanner.Visibility = Visibility.Collapsed;
                    }
                }
                UpdateFanSliderLimits();
                UpdateCurveLive();
                UpdateMaxBlock();
                UpdateTurbo6200Block();
                UpdateFanStatus();
                UpdateFanFooter();
            } finally { syncing = was; }
            Remeasure(Page.Fans);            // the curve, max and manual blocks are different heights
        }
        void UpdateTurbo6200Block() {
            if (E.S.Fan != FanMode.Turbo6200) return;
            int f1 = lastFans != null && lastFans[0] > 0 ? lastFans[0] : 0, f2 = lastFans != null && lastFans[1] > 0 ? lastFans[1] : 0;
            if (turbo6200Fan1 != null) turbo6200Fan1.Text = Level(f1 > 0 ? f1 : 62);
            if (turbo6200Fan2 != null) turbo6200Fan2.Text = Level(f2 > 0 ? f2 : 62);
            if (turbo6200Fan1Sub != null) turbo6200Fan1Sub.Text = "CPU fan" + (f1 > 0 ? " · " + Pct(f1) : " · 129%");
            if (turbo6200Fan2Sub != null) turbo6200Fan2Sub.Text = "GPU fan" + (f2 > 0 ? " · " + Pct(f2) : " · 129%");
            if (turbo6200CpuTemp != null) turbo6200CpuTemp.Text = double.IsNaN(E.CpuTemp) ? "--" : E.CpuTemp.ToString("0", CultureInfo.InvariantCulture);
            if (turbo6200GpuTemp != null) turbo6200GpuTemp.Text = double.IsNaN(E.GpuTemp) ? "--" : E.GpuTemp.ToString("0", CultureInfo.InvariantCulture);
            if (turbo6200CpuSub != null) turbo6200CpuSub.Text = "CPU · " + Trend();
            if (turbo6200GpuSub != null) turbo6200GpuSub.Text = "GPU Temperature";
        }
        void UpdateMaxBlock() {
            if (E.S.Fan != FanMode.Max) return;
            int f1 = lastFans != null && lastFans[0] > 0 ? lastFans[0] : 0, f2 = lastFans != null && lastFans[1] > 0 ? lastFans[1] : 0;
            maxFan1.Text = Level(f1);
            maxFan2.Text = Level(f2);
            maxFan1Sub.Text = "CPU fan" + (f1 > 0 ? " · " + Pct(f1) : "");
            maxFan2Sub.Text = "GPU fan" + (f2 > 0 ? " · " + Pct(f2) : "");
            maxTemp.Text = double.IsNaN(E.CpuTemp) ? "--" : E.CpuTemp.ToString("0", CultureInfo.InvariantCulture);
            maxTempSub.Text = "CPU · " + Trend();
            var left = E.MaxLeft;
            if (E.S.MaxStopAfterMin > 0 && left > TimeSpan.Zero) { maxMins.Text = ((int)Math.Ceiling(left.TotalMinutes)).ToString(CultureInfo.InvariantCulture); maxMinsUnit.Text = " min"; maxMinsSub.Text = "Until it stops"; }
            else { maxMins.Text = E.MaxMinutes.ToString(CultureInfo.InvariantCulture); maxMinsUnit.Text = " min"; maxMinsSub.Text = "Running at max"; }
        }
        string Trend() {
            if (tempTrail.Count < 4) return "steady";
            double a = 0, b = 0;
            int half = tempTrail.Count / 2;
            for (int i = 0; i < half; i++) a += tempTrail[i];
            for (int i = half; i < tempTrail.Count; i++) b += tempTrail[i];
            double d = b / (tempTrail.Count - half) - a / half;
            return d > 0.8 ? "rising" : d < -0.8 ? "falling" : "steady";
        }
        void UpdateFanFooter() {
            var S = E.S;
            bool link = S.Fan == FanMode.Auto || S.Fan == FanMode.Custom;
            btnFanAction.Visibility = link ? Visibility.Visible : Visibility.Collapsed;
            txtFanRight.Visibility = link ? Visibility.Collapsed : Visibility.Visible;
            btnFanAction.Text = S.Fan == FanMode.Auto ? "Edit as curve" : "Reset curve";
            if (S.Fan == FanMode.Max) {
                txtFanApplied.Text = "Loud" + (ShowChassis(lastBiosTemp) ? " · ambient " + lastBiosTemp + "°" : "");
                txtFanRight.Text = "Ctrl+Alt+M toggles";
            } else if (S.Fan == FanMode.Turbo6200) {
                txtFanApplied.Text = "Heat Wipe (6,200 RPM)" + (ShowChassis(lastBiosTemp) ? " · ambient " + lastBiosTemp + "°" : "");
                txtFanRight.Text = "In-app dedicated thermal wipe mode";
            } else {
                txtFanApplied.Text = E.GuardActive ? "Thermal guard: max fan until cool" : "Applied to " + E.ModeName;
                txtFanRight.Text = "CPU " + (double.IsNaN(E.CpuTemp) ? "--" : E.CpuTemp.ToString("0") + "°") + " · GPU " + (double.IsNaN(E.GpuTemp) ? "--" : E.GpuTemp.ToString("0") + "°");
            }
        }
        void UpdateCurveLive() {
            var S = E.S;
            double t;
            int lvl;
            if (S.Fan == FanMode.Custom && !S.Cur.CurveLinked && curveGpu) { t = E.GpuTemp; lvl = E.AutoLevel2; }
            else if (S.Fan == FanMode.Custom && S.Cur.CurveLinked) { t = double.IsNaN(E.CpuTemp) ? E.GpuTemp : double.IsNaN(E.GpuTemp) ? E.CpuTemp : Math.Max(E.CpuTemp, E.GpuTemp); lvl = E.AutoLevel1; }
            else { t = E.CpuTemp; lvl = E.AutoLevel1; }
            curveView.LiveTemp = t;
            curveView.LiveLevel = lvl;
            curveView.Repaint();
        }
        void UpdateFanStatus() {
            if (lastFans == null) { txtFansStatus.Text = ""; return; }
            string rpm = Level(lastFans[0]) + " / " + E.Rpm(Math.Max(0, lastFans[1]));
            int pct = lastFans[0] > 0 && E.P.Curve.Ceiling > 0 ? (int)Math.Round(100.0 * Math.Max(lastFans[0], lastFans[1]) / E.P.Curve.Ceiling) : -1;
            txtFansStatus.Text = rpm + (pct >= 0 ? " · " + pct + "%" : "");
        }
        string Pct(int level) { return E.Percent(level); }
        /// <summary>A fan level as a bare number for the big readouts: rpm on a model that reports rpm, else a percentage.</summary>
        string Level(int level) {
            if (level < 0) return "--";
            return E.P.RpmPerLevel > 0 ? (level * E.P.RpmPerLevel).ToString(CultureInfo.InvariantCulture) : E.Percent(level).TrimEnd('%');
        }

        // ---------- keyboard remapping & per-key lighting ----------

        void LoadPerKeyColors() {
            if (kbdBig == null) return;
            kbdBig.KeyColors.Clear();
            if (kbdMini != null) kbdMini.KeyColors.Clear();
            if (string.IsNullOrEmpty(E.S.PerKeyColors)) {
                if (btnResetKeyColors != null) btnResetKeyColors.Visibility = Visibility.Collapsed;
                return;
            }
            string[] pairs = E.S.PerKeyColors.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string p in pairs) {
                string[] parts = p.Split(':');
                if (parts.Length == 2) {
                    int idx;
                    Rgb rgb;
                    if (int.TryParse(parts[0], out idx) && Rgb.TryParse(parts[1], out rgb)) {
                        kbdBig.KeyColors[idx] = rgb;
                        if (kbdMini != null) kbdMini.KeyColors[idx] = rgb;
                    }
                }
            }
            if (btnResetKeyColors != null) btnResetKeyColors.Visibility = kbdBig.KeyColors.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        void SavePerKeyColors() {
            if (kbdBig == null) return;
            var sb = new StringBuilder();
            foreach (var kvp in kbdBig.KeyColors) {
                if (sb.Length > 0) sb.Append(",");
                sb.Append(kvp.Key).Append(":").Append(kvp.Value.Hex);
            }
            E.S.PerKeyColors = sb.ToString();
            E.S.Save();
        }

        void ResetPerKeyColors() {
            if (kbdBig != null) kbdBig.KeyColors.Clear();
            if (kbdMini != null) kbdMini.KeyColors.Clear();
            E.S.PerKeyColors = "";
            E.S.Save();
            if (btnResetKeyColors != null) btnResetKeyColors.Visibility = Visibility.Collapsed;
            if (kbdBig != null) kbdBig.Repaint();
            if (kbdMini != null) kbdMini.Repaint();
            ShowToast("Per-key custom colors reset to zone colors", false);
        }

        void BuildRemap() {
            kbdLightingPanel = F<FrameworkElement>("KbdLightingPanel");
            kbdRemapPanel = F<FrameworkElement>("KbdRemapPanel");
            btnResetKeyColors = F<TextBlock>("BtnResetKeyColors");
            btnResetKeyColors.MouseLeftButtonUp += delegate { ResetPerKeyColors(); };

            kbdSubTabsSeg = new Seg(new[] { "Lighting", "Remap Keys" }, null, null, Seg.Kind.Compact);
            F<Border>("KbdSubTabsHost").Child = kbdSubTabsSeg;
            kbdSubTabsSeg.Select(0, false);
            kbdSubTabsSeg.Picked += delegate(int i) {
                kbdLightingPanel.Visibility = i == 0 ? Visibility.Visible : Visibility.Collapsed;
                kbdRemapPanel.Visibility = i == 1 ? Visibility.Visible : Visibility.Collapsed;
                Morph(false);
            };

            tgRemapEnabled = F<ToggleButton>("TgRemapEnabled");
            tgRemapEnabled.IsChecked = E.S.KeyRemapEnabled;
            tgRemapEnabled.Click += delegate {
                E.S.KeyRemapEnabled = tgRemapEnabled.IsChecked == true;
                E.S.Save();
                ShowToast("Keyboard remapping " + (E.S.KeyRemapEnabled ? "enabled" : "disabled"), false);
            };

            btnPresetCapsCtrl = F<Border>("BtnPresetCapsCtrl");
            btnPresetCapsEsc = F<Border>("BtnPresetCapsEsc");
            btnPresetSwapAltWin = F<Border>("BtnPresetSwapAltWin");
            btnPresetCapsBack = F<Border>("BtnPresetCapsBack");

            btnPresetCapsCtrl.MouseLeftButtonUp += delegate { AddRemap(0x14, 0xA2); };
            btnPresetCapsEsc.MouseLeftButtonUp += delegate { AddRemap(0x14, 0x1B); };
            btnPresetSwapAltWin.MouseLeftButtonUp += delegate { AddRemap(0xA4, 0x5B); AddRemap(0x5B, 0xA4); };
            btnPresetCapsBack.MouseLeftButtonUp += delegate { AddRemap(0x14, 0x08); };

            btnDetectSrcKey = F<Border>("BtnDetectSrcKey");
            btnDetectDstKey = F<Border>("BtnDetectDstKey");
            btnAddRemap = F<Border>("BtnAddRemap");
            txtSrcKeyName = F<TextBlock>("TxtSrcKeyName");
            txtDstKeyName = F<TextBlock>("TxtDstKeyName");
            txtNoRemaps = F<TextBlock>("TxtNoRemaps");
            btnClearAllRemaps = F<TextBlock>("BtnClearAllRemaps");
            remapListHost = F<StackPanel>("RemapListHost");

            btnDetectSrcKey.MouseLeftButtonUp += delegate {
                capturingSrc = true;
                capturingDst = false;
                txtSrcKeyName.Text = "Press any key...";
                txtSrcKeyName.Foreground = accent;
            };

            btnDetectDstKey.MouseLeftButtonUp += delegate {
                capturingDst = true;
                capturingSrc = false;
                txtDstKeyName.Text = "Press any key...";
                txtDstKeyName.Foreground = accent;
            };

            btnAddRemap.MouseLeftButtonUp += delegate {
                if (selectedSrcVk == 0 || selectedDstVk == 0) {
                    ShowToast("Please select both a source key and a target key", true);
                    return;
                }
                if (selectedSrcVk == selectedDstVk) {
                    ShowToast("Source and target key cannot be the same", true);
                    return;
                }
                AddRemap(selectedSrcVk, selectedDstVk);
                selectedSrcVk = 0;
                selectedDstVk = 0;
                txtSrcKeyName.Text = "Click & press key...";
                txtSrcKeyName.Foreground = Ui.Desc;
                txtDstKeyName.Text = "Click & press key...";
                txtDstKeyName.Foreground = Ui.Desc;
            };

            btnClearAllRemaps.MouseLeftButtonUp += delegate {
                remapTable.Clear();
                SaveRemaps();
                RefreshRemapList();
                ShowToast("All key remaps cleared", false);
            };

            LoadRemaps();
            RefreshRemapList();
            LoadPerKeyColors();
        }

        void LoadRemaps() {
            remapTable.Clear();
            if (string.IsNullOrEmpty(E.S.KeyRemaps)) return;
            string[] pairs = E.S.KeyRemaps.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string p in pairs) {
                string[] parts = p.Split(':');
                if (parts.Length == 2) {
                    uint src, dst;
                    if (uint.TryParse(parts[0], out src) && uint.TryParse(parts[1], out dst)) {
                        remapTable[src] = dst;
                    }
                }
            }
        }

        void SaveRemaps() {
            var sb = new StringBuilder();
            foreach (var kvp in remapTable) {
                if (sb.Length > 0) sb.Append(",");
                sb.Append(kvp.Key).Append(":").Append(kvp.Value);
            }
            E.S.KeyRemaps = sb.ToString();
            E.S.Save();
        }

        void AddRemap(uint src, uint dst) {
            remapTable[src] = dst;
            SaveRemaps();
            RefreshRemapList();
            ShowToast("Remapped " + KeyName(src) + " ➜ " + KeyName(dst), false);
        }

        void RemoveRemap(uint src) {
            if (remapTable.ContainsKey(src)) {
                remapTable.Remove(src);
                SaveRemaps();
                RefreshRemapList();
                ShowToast("Removed remap rule", false);
            }
        }

        void RefreshRemapList() {
            if (remapListHost == null) return;
            remapListHost.Children.Clear();
            bool hasAny = remapTable.Count > 0;
            if (txtNoRemaps != null) txtNoRemaps.Visibility = hasAny ? Visibility.Collapsed : Visibility.Visible;
            if (btnClearAllRemaps != null) btnClearAllRemaps.Visibility = hasAny ? Visibility.Visible : Visibility.Collapsed;

            foreach (var kvp in remapTable) {
                uint src = kvp.Key;
                uint dst = kvp.Value;
                Border row = new Border {
                    Background = Ui.Sunken,
                    CornerRadius = new CornerRadius(6),
                    Margin = new Thickness(0, 3, 0, 3),
                    Padding = new Thickness(14, 9, 14, 9)
                };
                Grid g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                StackPanel sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                sp.Children.Add(new TextBlock { Text = KeyName(src), FontFamily = Ui.MonoFont, FontSize = 13, Foreground = Ui.TextHi, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
                sp.Children.Add(new TextBlock { Text = "   →   ", FontFamily = Ui.MonoFont, FontSize = 13, Foreground = Ui.Desc, VerticalAlignment = VerticalAlignment.Center });
                sp.Children.Add(new TextBlock { Text = KeyName(dst), FontFamily = Ui.MonoFont, FontSize = 13, Foreground = accent, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });

                TextBlock btnDel = new TextBlock { Text = "Remove", FontFamily = Ui.UiFont, FontSize = 12, Foreground = Ui.Brush(Ui.Danger), Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center };
                btnDel.MouseEnter += delegate { btnDel.TextDecorations = TextDecorations.Underline; };
                btnDel.MouseLeave += delegate { btnDel.TextDecorations = null; };
                uint sCopy = src;
                btnDel.MouseLeftButtonUp += delegate { RemoveRemap(sCopy); };

                Grid.SetColumn(sp, 0);
                Grid.SetColumn(btnDel, 1);
                g.Children.Add(sp);
                g.Children.Add(btnDel);
                row.Child = g;
                remapListHost.Children.Add(row);
            }
        }

        public static string KeyName(uint vk) {
            switch (vk) {
                case 0x08: return "Backspace";
                case 0x09: return "Tab";
                case 0x0D: return "Enter";
                case 0x10: return "Shift";
                case 0x11: return "Ctrl";
                case 0x12: return "Alt";
                case 0x13: return "Pause";
                case 0x14: return "Caps Lock";
                case 0x1B: return "Escape";
                case 0x20: return "Space";
                case 0x21: return "Page Up";
                case 0x22: return "Page Down";
                case 0x23: return "End";
                case 0x24: return "Home";
                case 0x25: return "Left Arrow";
                case 0x26: return "Up Arrow";
                case 0x27: return "Right Arrow";
                case 0x28: return "Down Arrow";
                case 0x2C: return "Print Screen";
                case 0x2D: return "Insert";
                case 0x2E: return "Delete";
                case 0x5B: return "Left Windows";
                case 0x5C: return "Right Windows";
                case 0x5D: return "Menu";
                case 0xA0: return "Left Shift";
                case 0xA1: return "Right Shift";
                case 0xA2: return "Left Ctrl";
                case 0xA3: return "Right Ctrl";
                case 0xA4: return "Left Alt";
                case 0xA5: return "Right Alt";
                default:
                    if (vk >= 0x30 && vk <= 0x39) return ((char)vk).ToString();
                    if (vk >= 0x41 && vk <= 0x5A) return ((char)vk).ToString();
                    if (vk >= 0x70 && vk <= 0x7B) return "F" + (vk - 0x6F);
                    if (vk >= 0x60 && vk <= 0x69) return "Num " + (vk - 0x60);
                    if (vk == 0x6A) return "Num *";
                    if (vk == 0x6B) return "Num +";
                    if (vk == 0x6D) return "Num -";
                    if (vk == 0x6E) return "Num .";
                    if (vk == 0x6F) return "Num /";
                    if (vk == 0xBA) return "; :";
                    if (vk == 0xBB) return "= +";
                    if (vk == 0xBC) return ", <";
                    if (vk == 0xBD) return "- _";
                    if (vk == 0xBE) return ". >";
                    if (vk == 0xBF) return "/ ?";
                    if (vk == 0xC0) return "` ~";
                    if (vk == 0xDB) return "[ {";
                    if (vk == 0xDC) return "\\ |";
                    if (vk == 0xDD) return "] }";
                    if (vk == 0xDE) return "' \"";
                    return "Key (0x" + vk.ToString("X2") + ")";
            }
        }

        public static uint VkFromKeyDef(KeyDef k) {
            if (k == null) return 0;
            string l = k.Label.Trim();
            if (l == "Esc") return 0x1B;
            if (l == "Caps") return 0x14;
            if (l == "Tab") return 0x09;
            if (l == "Enter" || l == "Ent") return 0x0D;
            if (l == "Ctrl") return k.X < 7 ? 0xA2u : 0xA3u;
            if (l == "Alt") return k.X < 7 ? 0xA4u : 0xA5u;
            if (l == "Shift") return k.X < 7 ? 0xA0u : 0xA1u;
            if (l == "Win") return 0x5B;
            if (l == "Del") return 0x2E;
            if (l == "\u232B") return 0x08;
            if (l == "\u25C0") return 0x25;
            if (l == "\u25B6") return 0x27;
            if (l == "\u25B2\u25BC") return 0x26;
            if (l.Length == 0) return 0x20;
            if (l.Length == 1) {
                char c = l[0];
                if (c >= 'A' && c <= 'Z') return (uint)c;
                if (c >= '0' && c <= '9') return (uint)c;
                if (c == '`') return 0xC0;
                if (c == '-') return 0xBD;
                if (c == '=') return 0xBB;
                if (c == '[') return 0xDB;
                if (c == ']') return 0xDD;
                if (c == '\\') return 0xDC;
                if (c == ';') return 0xBA;
                if (c == '\'') return 0xDE;
                if (c == ',') return 0xBC;
                if (c == '.') return 0xBE;
                if (c == '/') return 0xBF;
            }
            if (l.StartsWith("F") && l.Length <= 3) {
                int fn;
                if (int.TryParse(l.Substring(1), out fn) && fn >= 1 && fn <= 12)
                    return (uint)(0x70 + fn - 1);
            }
            return 0;
        }

        // ---------- custom profiles & process auto-boost ----------
        void BuildProfiles() {
            profilePillsHost = F<StackPanel>("ProfilePillsHost");
            profileTriggersHost = F<StackPanel>("ProfileTriggersHost");
            txtProfilesStatus = F<TextBlock>("TxtProfilesStatus");
            txtProfileName = F<TextBox>("TxtProfileName");
            txtProfileLightHex = F<TextBox>("TxtProfileLightHex");
            colorSwatchPreview = F<Border>("ColorSwatchPreview");
            txtProfileFanValue = F<TextBlock>("TxtProfileFanValue");
            txtProfilePowerValue = F<TextBlock>("TxtProfilePowerValue");
            txtProfileLightLevel = F<TextBlock>("TxtProfileLightLevel");
            btnAddProfilePill = F<Border>("BtnAddProfilePill");
            btnDuplicateProfile = F<Border>("BtnDuplicateProfile");
            btnDeleteProfile = F<Border>("BtnDeleteProfile");
            btnApplyProfile = F<Border>("BtnApplyProfile");
            btnOpenProcessModal = F<Border>("BtnOpenProcessModal");
            slProfileFan = F<Slider>("SlProfileFan");
            slProfilePower = F<Slider>("SlProfilePower");
            slProfileLightLevel = F<Slider>("SlProfileLightLevel");
            profileFanSliderRow = F<Grid>("ProfileFanSliderRow");

            profileModeSeg = new Seg(Engine.ModeNames, ModeSubs, null, Seg.Kind.Compact);
            F<Border>("ProfileModeSegHost").Child = profileModeSeg;
            profileModeSeg.Picked += delegate(int i) {
                var p = CurrentEditingProfile;
                if (p != null) { p.ModeIndex = i; ProfileManager.Instance.Save(); UpdateProfilesUi(); }
            };

            profileFanSeg = new Seg(new[] { "Auto Curve", "0 RPM (Silent)", "Fixed RPM", "5700 Turbo", "Heat Wipe (6200)" }, null, null, Seg.Kind.Compact);
            F<Border>("ProfileFanSegHost").Child = profileFanSeg;
            profileFanSeg.Picked += delegate(int i) {
                var p = CurrentEditingProfile;
                if (p != null) {
                    if (i == 0) { p.FanMode = FanMode.Auto; }
                    else if (i == 1) { p.FanMode = FanMode.Manual; p.FanRpm = 0; }
                    else if (i == 2) { p.FanMode = FanMode.Manual; if (p.FanRpm == 0 || p.FanRpm >= 57) p.FanRpm = 33; }
                    else if (i == 3) { p.FanMode = FanMode.Manual; p.FanRpm = 57; }
                    else if (i == 4) { p.FanMode = FanMode.Turbo6200; p.FanRpm = 62; }
                    ProfileManager.Instance.Save();
                    UpdateProfilesUi();
                }
            };

            profileLightFxSeg = new Seg(new[] { "Static", "Breathe", "Cycle", "Wave", "Off" }, null, null, Seg.Kind.Compact);
            F<Border>("ProfileLightFxHost").Child = profileLightFxSeg;
            profileLightFxSeg.Picked += delegate(int i) {
                var p = CurrentEditingProfile;
                if (p != null) {
                    p.LightEffect = i == 4 ? -1 : i;
                    ProfileManager.Instance.Save();
                    UpdateProfilesUi();
                }
            };

            slProfileFan.ValueChanged += delegate {
                if (syncing) return;
                var p = CurrentEditingProfile;
                if (p != null) {
                    p.FanRpm = (int)slProfileFan.Value;
                    if (p.FanRpm == 0) p.FanMode = FanMode.Manual;
                    else if (p.FanRpm >= 62) p.FanMode = FanMode.Turbo6200;
                    else p.FanMode = FanMode.Manual;
                    ProfileManager.Instance.Save();
                    txtProfileFanValue.Text = p.FanDescription;
                }
            };

            slProfilePower.ValueChanged += delegate {
                if (syncing) return;
                var p = CurrentEditingProfile;
                if (p != null) {
                    p.PowerGain = (int)slProfilePower.Value;
                    ProfileManager.Instance.Save();
                    txtProfilePowerValue.Text = "+" + p.PowerGain + " W";
                }
            };

            slProfileLightLevel.ValueChanged += delegate {
                if (syncing) return;
                var p = CurrentEditingProfile;
                if (p != null) {
                    p.LightLevel = (int)slProfileLightLevel.Value;
                    ProfileManager.Instance.Save();
                    txtProfileLightLevel.Text = p.LightLevel + "%";
                }
            };

            txtProfileName.TextChanged += delegate {
                if (syncing) return;
                var p = CurrentEditingProfile;
                if (p != null && !string.IsNullOrWhiteSpace(txtProfileName.Text)) {
                    p.Name = txtProfileName.Text.Trim();
                    ProfileManager.Instance.Save();
                    RenderProfilePills();
                }
            };

            txtProfileLightHex.TextChanged += delegate {
                if (syncing) return;
                var p = CurrentEditingProfile;
                if (p != null) {
                    string hex = txtProfileLightHex.Text.Trim();
                    if (!hex.StartsWith("#")) hex = "#" + hex;
                    Rgb rgb;
                    if (Rgb.TryParse(hex.TrimStart('#'), out rgb)) {
                        p.LightHex = hex;
                        colorSwatchPreview.Background = new SolidColorBrush(Color.FromRgb(rgb.R, rgb.G, rgb.B));
                        ProfileManager.Instance.Save();
                    }
                }
            };

            btnAddProfilePill.MouseLeftButtonUp += delegate {
                ProfileManager.Instance.AddProfile("Profile " + (ProfileManager.Instance.Profiles.Count + 1));
                activeEditingProfileIndex = ProfileManager.Instance.Profiles.Count - 1;
                UpdateProfilesUi();
            };

            btnDuplicateProfile.MouseLeftButtonUp += delegate {
                var p = CurrentEditingProfile;
                if (p != null) {
                    var copy = p.Clone();
                    ProfileManager.Instance.Profiles.Add(copy);
                    activeEditingProfileIndex = ProfileManager.Instance.Profiles.Count - 1;
                    ProfileManager.Instance.Save();
                    UpdateProfilesUi();
                    ShowToast("Profile duplicated", false);
                }
            };

            btnDeleteProfile.MouseLeftButtonUp += delegate {
                if (ProfileManager.Instance.Profiles.Count <= 1) {
                    ShowToast("Cannot delete the only profile", true);
                    return;
                }
                ProfileManager.Instance.DeleteProfile(activeEditingProfileIndex);
                if (activeEditingProfileIndex >= ProfileManager.Instance.Profiles.Count) activeEditingProfileIndex = ProfileManager.Instance.Profiles.Count - 1;
                UpdateProfilesUi();
                ShowToast("Profile deleted", false);
            };

            btnApplyProfile.MouseLeftButtonUp += delegate {
                var p = CurrentEditingProfile;
                if (p != null) {
                    ProfileManager.Instance.SelectProfile(activeEditingProfileIndex);
                    ShowToast("Applied profile: " + p.Name, false);
                }
            };

            btnOpenProcessModal.MouseLeftButtonUp += delegate {
                OpenProcessPickerModal();
            };

            if (!profileCallbacksWired) {
                profileCallbacksWired = true;
                ProfileManager.Instance.ProfilesChanged += delegate { Dispatcher.BeginInvoke((Action)UpdateProfilesUi); };
                ProfileManager.Instance.ActiveProfileChanged += delegate { Dispatcher.BeginInvoke((Action)UpdateProfilesUi); };
            }
            UpdateProfilesUi();
        }

        UserProfile CurrentEditingProfile {
            get {
                var list = ProfileManager.Instance.Profiles;
                if (list.Count == 0) return null;
                if (activeEditingProfileIndex < 0 || activeEditingProfileIndex >= list.Count) activeEditingProfileIndex = 0;
                return list[activeEditingProfileIndex];
            }
        }

        void CycleProfileWithFlash() {
            ProfileManager.Instance.CycleNextProfile();
            if (cur == Page.Profiles) UpdateProfilesUi();
        }

        void RenderProfilePills() {
            profilePillsHost.Children.Clear();
            var list = ProfileManager.Instance.Profiles;
            for (int i = 0; i < list.Count; i++) {
                int idx = i;
                var p = list[i];
                bool isEditing = idx == activeEditingProfileIndex;
                bool isActive = idx == ProfileManager.Instance.ActiveIndex;

                var pill = new Border {
                    Background = isEditing ? Ui.Brush("#3300E5FF") : Ui.Brush("#14FFFFFF"),
                    BorderBrush = isEditing ? Ui.Brush("#00E5FF") : isActive ? Ui.Brush("#36D989") : Ui.Brush("#22FFFFFF"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(12, 6, 12, 6),
                    Margin = new Thickness(0, 0, 8, 0),
                    Cursor = Cursors.Hand
                };

                var sp = new StackPanel { Orientation = Orientation.Horizontal };
                if (isActive) {
                    sp.Children.Add(new Border {
                        Width = 6, Height = 6, CornerRadius = new CornerRadius(3),
                        Background = Ui.Brush("#36D989"),
                        Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center
                    });
                }
                sp.Children.Add(new TextBlock {
                    Text = p.Name,
                    Foreground = isEditing ? Ui.Brush("#00E5FF") : Ui.TextB,
                    FontWeight = isEditing || isActive ? FontWeights.Bold : FontWeights.Normal,
                    FontSize = 12
                });
                pill.Child = sp;

                pill.MouseLeftButtonUp += delegate {
                    activeEditingProfileIndex = idx;
                    UpdateProfilesUi();
                };
                profilePillsHost.Children.Add(pill);
            }
        }

        void RenderProfileTriggers(UserProfile p) {
            profileTriggersHost.Children.Clear();
            if (p == null || p.Triggers.Count == 0) {
                profileTriggersHost.Children.Add(new TextBlock {
                    Text = "No auto-boost rules added yet. Click '+ Add from Running Apps' to boost fans automatically when launching games or tools.",
                    Foreground = Ui.Sub,
                    FontSize = 11.5,
                    Margin = new Thickness(0, 4, 0, 8)
                });
                return;
            }

            for (int i = 0; i < p.Triggers.Count; i++) {
                int tIdx = i;
                var t = p.Triggers[i];
                var card = new Border {
                    Background = Ui.Brush("#18FFFFFF"),
                    BorderBrush = Ui.Brush("#22FFFFFF"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(12, 8, 12, 8),
                    Margin = new Thickness(0, 0, 0, 6)
                };

                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                left.Children.Add(new TextBlock { Text = t.ProcessName + ".exe", Foreground = Ui.TextHi, FontWeight = FontWeights.SemiBold, FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
                left.Children.Add(new TextBlock { Text = " \u2794 Fans " + (t.TargetFanRpm * 100) + " RPM \u00B7 " + Engine.ModeNames[t.TargetModeIndex], Foreground = Ui.Brush("#00E5FF"), FontSize = 11.5, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
                g.Children.Add(left);

                var del = new Border {
                    Background = Ui.Brush("#22FF1E27"),
                    BorderBrush = Ui.Brush("#88FF1E27"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(8, 3, 8, 3),
                    Cursor = Cursors.Hand
                };
                del.Child = new TextBlock { Text = "\u2715 Remove", Foreground = Ui.Brush("#FF4D55"), FontSize = 10.5, FontWeight = FontWeights.SemiBold };
                del.MouseLeftButtonUp += delegate {
                    p.Triggers.RemoveAt(tIdx);
                    ProfileManager.Instance.Save();
                    RenderProfileTriggers(p);
                    ShowToast("Trigger removed", false);
                };
                Grid.SetColumn(del, 1);
                g.Children.Add(del);

                card.Child = g;
                profileTriggersHost.Children.Add(card);
            }
        }

        void UpdateProfilesUi() {
            if (!uiBuilt) return;
            var p = CurrentEditingProfile;
            if (p == null) return;
            syncing = true;
            try {
                RenderProfilePills();
                txtProfileName.Text = p.Name;
                profileModeSeg.Select(p.ModeIndex, false);

                if (p.FanMode == FanMode.Turbo6200 || p.FanRpm >= 62) profileFanSeg.Select(4, false);
                else if (p.FanRpm >= 57) profileFanSeg.Select(3, false);
                else if (p.FanMode == FanMode.Auto) profileFanSeg.Select(0, false);
                else if (p.FanRpm == 0) profileFanSeg.Select(1, false);
                else profileFanSeg.Select(2, false);

                slProfileFan.Value = p.FanRpm;
                txtProfileFanValue.Text = p.FanDescription;

                slProfilePower.Value = p.PowerGain;
                txtProfilePowerValue.Text = "+" + p.PowerGain + " W";

                int fxIdx = p.LightEffect == -1 ? 4 : Math.Max(0, Math.Min(3, p.LightEffect));
                profileLightFxSeg.Select(fxIdx, false);
                txtProfileLightHex.Text = p.LightHex;
                Rgb rgb;
                if (Rgb.TryParse(p.LightHex.TrimStart('#'), out rgb)) {
                    colorSwatchPreview.Background = new SolidColorBrush(Color.FromRgb(rgb.R, rgb.G, rgb.B));
                }

                slProfileLightLevel.Value = p.LightLevel;
                txtProfileLightLevel.Text = p.LightLevel + "%";

                txtProfilesStatus.Text = ProfileManager.Instance.Profiles.Count + " profiles \u00B7 Active: " + ProfileManager.Instance.ActiveProfile.Name;

                RenderProfileTriggers(p);
            } finally {
                syncing = false;
            }
        }

        void BuildProcessPickerModal() {
            processPickerModal = F<Grid>("ProcessPickerModal");
            processListHost = F<StackPanel>("ProcessListHost");
            txtProcessSearch = F<TextBox>("TxtProcessSearch");
            btnCloseProcessModal = F<Border>("BtnCloseProcessModal");
            btnCancelProcessModal = F<Border>("BtnCancelProcessModal");
            btnAddSelectedProcess = F<Border>("BtnAddSelectedProcess");

            triggerFanSeg = new Seg(new[] { "5700 Turbo", "Heat Wipe (6200)", "4800 High", "3300 Mid" }, null, new object[] { 57, 62, 48, 33 }, Seg.Kind.Compact);
            F<Border>("TriggerFanSegHost").Child = triggerFanSeg;
            triggerFanSeg.Select(0, false);

            triggerModeSeg = new Seg(Engine.ModeNames, null, null, Seg.Kind.Compact);
            F<Border>("TriggerModeSegHost").Child = triggerModeSeg;
            triggerModeSeg.Select(3, false);

            btnCloseProcessModal.MouseLeftButtonUp += delegate { processPickerModal.Visibility = Visibility.Collapsed; };
            btnCancelProcessModal.MouseLeftButtonUp += delegate { processPickerModal.Visibility = Visibility.Collapsed; };

            txtProcessSearch.TextChanged += delegate {
                FilterProcessList(txtProcessSearch.Text.Trim());
            };

            btnAddSelectedProcess.MouseLeftButtonUp += delegate {
                if (string.IsNullOrEmpty(selectedPickerProcess)) {
                    ShowToast("Please select a process from the list first", true);
                    return;
                }
                var p = CurrentEditingProfile;
                if (p != null) {
                    int fan = (int)triggerFanSeg.Tags[triggerFanSeg.Selected];
                    int mode = triggerModeSeg.Selected;
                    p.Triggers.Add(new AppTrigger {
                        ProcessName = selectedPickerProcess,
                        DisplayName = selectedPickerProcess,
                        TargetFanRpm = fan,
                        TargetModeIndex = mode,
                        Enabled = true
                    });
                    ProfileManager.Instance.Save();
                    processPickerModal.Visibility = Visibility.Collapsed;
                    RenderProfileTriggers(p);
                    ShowToast("Added auto-boost rule for " + selectedPickerProcess, false);
                }
            };
        }

        List<string> cachedProcesses = new List<string>();

        void OpenProcessPickerModal() {
            selectedPickerProcess = null;
            txtProcessSearch.Text = "";
            processListHost.Children.Clear();
            processPickerModal.Visibility = Visibility.Visible;

            Bg(delegate {
                var procs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                try {
                    foreach (var p in Process.GetProcesses()) {
                        try {
                            string n = p.ProcessName;
                            if (string.IsNullOrEmpty(n)) continue;
                            if (n.Equals("svchost", StringComparison.OrdinalIgnoreCase) ||
                                n.Equals("dwm", StringComparison.OrdinalIgnoreCase) ||
                                n.Equals("System", StringComparison.OrdinalIgnoreCase) ||
                                n.Equals("Registry", StringComparison.OrdinalIgnoreCase) ||
                                n.Equals("Idle", StringComparison.OrdinalIgnoreCase) ||
                                n.Equals("smss", StringComparison.OrdinalIgnoreCase) ||
                                n.Equals("csrss", StringComparison.OrdinalIgnoreCase) ||
                                n.Equals("services", StringComparison.OrdinalIgnoreCase) ||
                                n.Equals("lsass", StringComparison.OrdinalIgnoreCase) ||
                                n.Equals("fontdrvhost", StringComparison.OrdinalIgnoreCase)) continue;
                            procs.Add(n);
                        } catch { }
                    }
                } catch { }

                var list = new List<string>(procs);
                list.Sort(StringComparer.OrdinalIgnoreCase);
                cachedProcesses = list;

                Dispatcher.BeginInvoke((Action)delegate {
                    FilterProcessList("");
                });
            });
        }

        void FilterProcessList(string filter) {
            processListHost.Children.Clear();
            foreach (var proc in cachedProcesses) {
                if (!string.IsNullOrEmpty(filter) && proc.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                string pName = proc;
                var row = new Border {
                    Background = Ui.Brush("#14FFFFFF"),
                    BorderBrush = Ui.Brush("#22FFFFFF"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(10, 6, 10, 6),
                    Margin = new Thickness(0, 0, 0, 4),
                    Cursor = Cursors.Hand
                };
                var sp = new StackPanel { Orientation = Orientation.Horizontal };
                sp.Children.Add(new TextBlock { Text = pName, Foreground = Ui.TextHi, FontWeight = FontWeights.SemiBold, FontSize = 12 });
                sp.Children.Add(new TextBlock { Text = ".exe", Foreground = Ui.Sub, FontSize = 11, Margin = new Thickness(2, 1, 0, 0) });
                row.Child = sp;

                row.MouseLeftButtonUp += delegate {
                    selectedPickerProcess = pName;
                    foreach (Border b in processListHost.Children) {
                        b.Background = Ui.Brush("#14FFFFFF");
                        b.BorderBrush = Ui.Brush("#22FFFFFF");
                    }
                    row.Background = Ui.Brush("#3300E5FF");
                    row.BorderBrush = Ui.Brush("#00E5FF");
                };
                processListHost.Children.Add(row);
            }
        }

        // ---------- keyboard lock controls ----------
        void BuildInput() {
            badgeKeyboardStatus = F<Border>("BadgeKeyboardStatus");
            btnToggleKeyboard = F<Border>("BtnToggleKeyboard");
            txtKeyboardStatusBadge = F<TextBlock>("TxtKeyboardStatusBadge");
            txtToggleKeyboardBtn = F<TextBlock>("TxtToggleKeyboardBtn");
            txtInputStatus = F<TextBlock>("TxtInputStatus");

            if (btnToggleKeyboard != null) btnToggleKeyboard.MouseLeftButtonUp += delegate { SetKeyboardLocked(!keyboardLocked); };

            UpdateKeyboardUi();
        }

        DispatcherTimer kbdLockTimer;
        const int KeyboardLockTimeoutMinutes = 10;

        void SetKeyboardLocked(bool locked) {
            keyboardLocked = locked;
            if (locked) {
                if (kbdLockTimer == null) {
                    kbdLockTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(KeyboardLockTimeoutMinutes) };
                    kbdLockTimer.Tick += delegate {
                        kbdLockTimer.Stop();
                        if (keyboardLocked) {
                            Log.Write("keyboard lock auto-unlocked after " + KeyboardLockTimeoutMinutes + " min timeout");
                            SetKeyboardLocked(false);
                        }
                    };
                }
                kbdLockTimer.Stop();
                kbdLockTimer.Start();
            } else if (kbdLockTimer != null) {
                kbdLockTimer.Stop();
            }
            UpdateKeyboardUi();
            ShowToast(locked ? "Keyboard Locked (Ctrl+Alt+K or 10 min auto-unlock)" : "Keyboard Restored", false);
        }

        void UpdateKeyboardUi() {
            if (txtKeyboardStatusBadge == null) return;
            txtKeyboardStatusBadge.Text = keyboardLocked ? "LOCKED (FILTERED)" : "ACTIVE";
            txtKeyboardStatusBadge.Foreground = keyboardLocked ? Ui.Brush("#FF4D5A") : Ui.Brush("#36D989");
            if (badgeKeyboardStatus != null) badgeKeyboardStatus.Background = keyboardLocked ? Ui.Brush("#1AFF4D5A") : Ui.Brush("#1A36D989");
            if (txtToggleKeyboardBtn != null) txtToggleKeyboardBtn.Text = keyboardLocked ? "Re-enable Keyboard" : "Disable Keyboard";
            if (txtInputStatus != null) {
                txtInputStatus.Text = keyboardLocked ? "keyboard locked" : "keyboard active";
            }
        }

        // ---------- refresh rate, graphics, key command, tray temperature ----------
        void BuildRefreshRates() {
            int[] rates = Display.Choices();
            if (rates.Length < 2) return;
            hzRow.Visibility = Visibility.Visible;
            lowHzRow.Visibility = Visibility.Visible;
            var names = new string[rates.Length];
            var tags = new object[rates.Length];
            for (int i = 0; i < rates.Length; i++) { names[i] = i == rates.Length - 1 ? rates[i] + " Hz" : rates[i].ToString(CultureInfo.InvariantCulture); tags[i] = rates[i]; }
            hzSeg = new Seg(names, null, tags, Seg.Kind.Row);
            hzSeg.SetMono(11.5);
            F<Border>("HzSegHost").Child = hzSeg;
            hzSeg.Picked += delegate(int i) { int h = (int)hzSeg.Tags[i]; Bg(delegate { E.SetRefreshRate(h); }); };
        }
        /// <summary>Graphics modes the firmware offers, as a segment; a change is written at once and needs a restart to take effect.</summary>
        void BuildGraphicsModes() {
            if (!E.BiosOk && !E.Hw.IsDemo) return;
            int[] order = { 0, 1, 3 };                                       // Hybrid, Discrete (the MUX), iGPU only
            var names = new List<string>();
            var tags = new List<object>();
            foreach (int mode in order) if (E.GpuModeOffered(mode)) { names.Add(Engine.GpuModeNames[mode]); tags.Add(mode); }
            if (names.Count < 2) return;
            gfxSeg = new Seg(names.ToArray(), null, tags.ToArray(), Seg.Kind.Row);
            F<Border>("GfxSegHost").Child = gfxSeg;
            gfxRow.Visibility = Visibility.Visible;
            gfxSeg.Picked += delegate(int i) { SwitchGraphics((int)gfxSeg.Tags[i]); };
        }
        void RunKeyCommand() {
            ShowToast("Custom elevated key commands are disabled for security", true);
        }
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
        int trayTempShown = int.MinValue;
        SD.Icon trayTempIcon;
        void UpdateTrayTemp(double cpu) {
            if (tray == null) return;
            if (!E.S.TrayTemp || double.IsNaN(cpu)) { if (trayTempShown != int.MinValue) { trayTempShown = int.MinValue; try { tray.Icon = icons[E.ModeIndex]; } catch { } } return; }
            int t = (int)Math.Round(cpu);
            int key = t * 4 + E.ModeIndex;
            if (key == trayTempShown) return;
            trayTempShown = key;
            try {
                var old = trayTempIcon;
                trayTempIcon = TempIcon(t, Ui.ModeColor(E.ModeIndex));
                tray.Icon = trayTempIcon;
                if (old != null) { IntPtr h = old.Handle; old.Dispose(); DestroyIcon(h); }
            } catch (Exception ex) { Log.Write("tray temp icon: " + ex.Message); }
        }
        /// <summary>The CPU temperature inside the mark: the diamond in the mode colour, the number on it.</summary>
        static SD.Icon TempIcon(int temp, Color c) {
            using (var bmp = DrawMark(SD.Color.FromArgb(c.R, c.G, c.B), 32, temp.ToString(CultureInfo.InvariantCulture))) return SD.Icon.FromHandle(bmp.GetHicon());
        }

        // ---------- helpers ----------
        /// <summary>Hand work to the engine's worker thread. Ordered: two quick clicks reach the firmware in order.</summary>
        void Bg(Action a) { E.Post(a); }
        /// <summary>Work that is slow and touches no firmware (the network, schtasks, the diagnostics dump). Keeping it off
        /// the ordered queue means a 15 s update check cannot sit in front of a mode the user just clicked.</summary>
        static void Slow(Action a) { ThreadPool.QueueUserWorkItem(delegate { try { a(); } catch (Exception ex) { Log.Write("slow: " + ex); } }); }
        /// <summary>Set controls from state without the handlers reading it back as a user action. Restores the
        /// previous value, so it nests: a Refresh inside a Synced block cannot clear the flag underneath it.</summary>
        void Synced(Action a) {
            bool was = syncing;
            syncing = true;
            try { a(); } finally { syncing = was; }
        }
        /// <summary>Wire a switch once: the flag check and the "only when the user did it" rule live here, not in
        /// eleven copies that each have to remember them.</summary>
        void OnSwitch(ToggleButton t, Action<bool> set) {
            RoutedEventHandler h = delegate { if (syncing) return; set(t.IsChecked == true); };
            t.Checked += h;
            t.Unchecked += h;
        }
        /// <summary>"HP OMEN Transcend 14 (2024, 14-fb0xxx)" reads as "Transcend 14" in a footer.</summary>
        string ShortModel() {
            string n = E.P.Name ?? "";
            int p = n.IndexOf('(');
            if (p > 0) n = n.Substring(0, p);
            n = n.Replace("HP ", "").Replace("OMEN ", "").Trim();
            return n.Length == 0 ? "OMEN" : n;
        }
        /// <summary>The key line: green when the OMEN key is known, amber when it has never been seen.</summary>
        void UpdateKeyStatus() {
            if (!uiBuilt || E.Learning) return;
            bool learned = E.S.KeyId != 0, seen = E.LastEventTime != DateTime.MinValue;
            bool known = learned || seen || (E.P.Verified && E.KeyId != 0);
            keyDot.Fill = known ? Ui.OkBrush : Ui.WarnBrush;
            txtKeyInfo.Text = learned ? "OMEN key learned" : known ? "OMEN key auto-detected" : "OMEN key not detected";
            btnLearn.Text = known ? "Relearn" : "Learn";
        }
        void UpdateUpdateRow() {
            if (!uiBuilt) return;
            string staged = E.Staged;
            bool newer = E.UpdateAvailable;
            // Three states, and the difference that matters is whether the new build is already on disk. Only
            // then is restarting a promise we can keep, so only then does the row offer it.
            // The title is the button once there is a build to install. It names what restarts, which a laptop
            // utility has to, and it does it in the space a heading takes anyway - so the right of the row is
            // free for Changelog, and nothing has to wrap.
            // Accent only on the words that are the action. "to update" is what it is for, not part of the press,
            // and colouring it too made the whole heading read as one long link.
            // Only when it actually changes. This runs on the refresh tick, and tearing the inline collection down
            // and building two Runs every time is a layout invalidation a second for a heading that changes twice
            // in the life of the process.
            if (updateTitleFor != (staged ?? "")) {
                updateTitleFor = staged ?? "";
                txtUpdateTitle.Inlines.Clear();
                if (staged != null) {
                    txtUpdateTitle.Inlines.Add(new Run("Restart " + Program.DisplayName) { Foreground = accent });
                    txtUpdateTitle.Inlines.Add(new Run(" to update") { Foreground = Ui.TextB });
                } else txtUpdateTitle.Inlines.Add(new Run("Check for updates") { Foreground = Ui.TextB });
                updateText.Cursor = staged != null ? Cursors.Hand : null;
            }
            txtUpdate.Text = staged != null
                ? Program.Version + " → " + staged
                : Program.Version + " · " + Update.Ago(E.LastUpdateCheck) + (newer ? " · " + E.LatestVersion + " available" : "");
            // Only the thing that can be clicked is accent. The version line under it went blue too, which put
            // two competing blues in one row and made a plain caption look like a second link.
            txtUpdate.Foreground = (staged == null && newer) ? (Brush)accent : Ui.Desc;
            btnUpdate.Text = staged != null ? "Changelog" : newer ? "Download" : "Check now";
            if (navUpdate != null) {
                var want = staged != null ? Visibility.Visible : Visibility.Collapsed;
                if (navUpdate.Visibility != want) {
                    navUpdate.Visibility = want;
                    navUpdate.ToolTip = staged == null ? "Update available" : "Update to " + staged + " is ready";
                    // The button sits above Settings, so showing it moves the gear down by its own height. The
                    // rail pill is placed from the selected button's position and is only replaced on navigation
                    // or a rail resize, neither of which happens here, so it would sit detached until the owner
                    // clicked something else.
                    Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)delegate { PlaceRailPill(true); });
                }
            }
        }
        /// <summary>The rail button and the Settings link both end here. The row is near the bottom of a page that
        /// scrolls, so arriving at Settings without this puts the thing that was clicked for off-screen.</summary>
        void ShowUpdateRow() {
            Navigate(Page.Settings, true);
            // After the page has laid out, or the row has no position yet. BringIntoView would do the smallest
            // scroll that makes it visible, which leaves it jammed against the bottom edge; this puts it a little
            // way up the page and eases there the way every other scroll in the app does.
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)delegate {
                try {
                    var content = scroll.Content as FrameworkElement;
                    if (content == null) return;
                    double y = updateRow.TranslatePoint(new Point(0, 0), content).Y;
                    scrollTo = Math.Max(0, Math.Min(scroll.ScrollableHeight, y - 96));
                    if (!scrolling) { scrolling = true; CompositionTarget.Rendering += ScrollTick; }
                } catch { }
            });
        }
        void OpenReleases() {
            try { Process.Start(new ProcessStartInfo(Update.ReleasesUrl) { UseShellExecute = true }); }
            catch (Exception ex) { ShowToast("Cannot open the releases page: " + ex.Message, true); }
        }
        void DoUpdate() {
            string err;
            if (!E.StartUpdate(out err)) { ShowToast("Could not install the update: " + err, true); return; }
            // The replacement is already starting and is waiting on the single-instance mutex for this process to
            // end, so the fans are handed straight over: no reason to raise the parting level for a gap that is
            // about a second long.
            quietExit = true;
            ExitApp();
        }

        bool EnsureEmeConfirmed() {
            if (E.S.EmeConfirmed) return true;
            var res = MessageBox.Show(
                "Unleashed Mode enables full manual fan control and maximum speeds while running on battery power.\n\n" +
                "• High fan speeds on battery will increase power consumption and reduce battery runtime.\n" +
                "• Fan noise will increase accordingly.\n" +
                "• Hardware thermal safeguards remain active.\n\n" +
                "Do you wish to enable Unleashed Mode?",
                "Enable Unleashed Mode?",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (res != MessageBoxResult.Yes) return false;
            E.S.EmeConfirmed = true;
            E.S.Save();
            return true;
        }

        void ApplyModeAsync(int idx) {
            if (idx == 3 && !EnsureEmeConfirmed()) {
                SelectMode(E.ModeIndex, false);
                return;
            }
            is5700Active = false;
            SelectMode(idx, true);
            Bg(delegate { E.SetMode(idx, false); });
        }
        void SelectMode(int idx, bool animate) {
            if (shownMode != idx) {
                shownMode = idx;
                try { tray.Icon = icons[idx]; } catch { }
                if (uiBuilt) { SetAccent(idx, animate && IsVisible); SetAppIcon(idx); }
            }
            if (!uiBuilt) return;
            modeSeg.Select(idx, animate && IsVisible);
            txtHomeTitle.Text = Engine.ModeNames[idx];
            UpdateFanSliderLimits();
        }

        public void Refresh() {
            PollRate();                       // the fan mode decides how fast the sensors have to run; it changes here
            var S = E.S;
            int mi = E.ModeIndex;
            if (!uiBuilt) {
                if (shownMode != mi) { shownMode = mi; try { tray.Icon = icons[mi]; } catch { } }
                RefreshTray();
                string tipOnly = Program.DisplayName + " · " + E.ModeName + " · " + E.CurrentTdp + " W" + (S.Fan == FanMode.Max ? " · max fan" : "");
                if (tray != null) tray.Text = tipOnly.Length > 63 ? tipOnly.Substring(0, 63) : tipOnly;
                UpdateOverlay();
                return;
            }
            bool wasSyncing = syncing;
            syncing = true;
            try {
                SelectMode(mi, true);
                slPower.Value = S.TdpOffset;
                txtPower.Text = "+" + S.TdpOffset + " W";
                GpuLevel g = E.EffectiveGpu;
                string gpuName = g == GpuLevel.Max ? "GPU max" : g == GpuLevel.Boost ? "GPU boost" : "GPU base";
                // Two ways this number lies. 0 means the firmware does not implement 0x23 at all. And on a board
                // nobody has measured, the scale is unknown: one 8BCD sits at 50 and above around the clock while
                // the laptop is cool to the touch. We already refuse to let that sensor drive the fans there
                // (FanCurve.UseChassis), and showing it beside real temperatures is the same mistake one layer up.
                // Same rule as the chassis reading: a board whose firmware never reported a base TDP has no
                // wattage to show, and CurrentTdp there is a leftover slider offset with nothing under it.
                txtHomeStatus.Text = (E.P.HasGpuPower ? gpuName : E.P.HasPowerGain ? E.CurrentTdp + " W" : "")
                    + (ShowChassis(lastBiosTemp) ? " · ambient " + lastBiosTemp + "°" : "");
                fanLinks.SetText(2, S.Fan == FanMode.Custom ? "Curve" : "Manual");
                fanLinks.Select(S.Fan == FanMode.Auto ? 0 : S.Fan == FanMode.Max ? 1 : 2, IsVisible);
                if (pollSeg != null) pollSeg.Select(S.PollMs <= 500 ? 0 : S.PollMs <= 1000 ? 1 : 2, IsVisible && cur == Page.Settings);
                if (gpuSeg != null) { gpuSeg.Select(S.GpuAuto ? 3 : (int)g, IsVisible && cur == Page.Settings); txtGpuSub.Text = S.GpuAuto ? "Follows the mode" : g == GpuLevel.Max ? "Custom TGP + PPAB" : g == GpuLevel.Boost ? "PPAB" : "Base TGP"; }
                RefreshLighting();
                if (cur == Page.Fans) RefreshFans(true);
                keySeg.Select(Choice.Of(S.Key), IsVisible && cur == Page.Settings);
                keyCmdRow.Visibility = Visibility.Collapsed;
                tgLowHzBattery.IsChecked = S.LowHzOnBattery;
                tgTrayTemp.IsChecked = S.TrayTemp;
                tgGuard.IsChecked = S.Guard;
                tgUpdateAuto.IsChecked = S.UpdateOnLaunch;
                int hzNow = Display.CurrentHz();
                if (hzSeg != null) for (int i = 0; i < hzSeg.Count; i++) if ((int)hzSeg.Tags[i] == hzNow) hzSeg.Select(i, IsVisible && cur == Page.Settings);
                foreach (var m in trayHz) m.Checked = (int)m.Tag == hzNow;
                int gfx = E.GpuModePending >= 0 ? E.GpuModePending : E.GpuMode;
                if (gfxSeg != null) for (int i = 0; i < gfxSeg.Count; i++) if ((int)gfxSeg.Tags[i] == gfx) gfxSeg.Select(i, IsVisible && cur == Page.Settings);
                txtGfxSub.Text = E.GpuModePending >= 0 && E.GpuModePending != E.GpuMode ? Engine.GpuModeNames[E.GpuModePending] + " after the next restart" : "Takes effect after a restart";
                UpdateKeyStatus();
                UpdateUpdateRow();
                tgSuppress.IsChecked = S.SuppressOgh;
                tgHotkeys.IsChecked = S.Hotkeys;
                tgEcoBattery.IsChecked = S.EcoOnBattery;
                tgSyncPower.IsChecked = S.SyncWinPower;
                tgAutostart.IsChecked = autostart;
                tgOverlayShow.IsChecked = S.OverlayShow;
                tgOverlayPin.IsChecked = S.OverlayPin;
                UpdateOverlay();
                demoBadge.Visibility = E.Hw.IsDemo && screenshotPath == null ? Visibility.Visible : Visibility.Collapsed;
                if (emeBadge != null) emeBadge.Visibility = E.IsEme ? Visibility.Visible : Visibility.Collapsed;
                bool err = (!E.BiosOk || E.ReadOnly) && !E.Hw.IsDemo;
                errBanner.Visibility = err ? Visibility.Visible : Visibility.Collapsed;
                if (err) txtErr.Text = !E.BiosOk ? "BIOS interface unavailable: " + E.LastError
                    : E.UnverifiedBoardCanOptIn ? "Unverified board (" + E.Board + "). Read-only monitoring active. Click here to opt in to experimental writes."
                    : "Unsupported laptop (board " + E.Board + "). Read-only: nothing is written to the firmware. Run tools\\support-info.cmd and open a GitHub issue to add it.";
                bool firstHere = E.Generic && !E.Hw.IsDemo && !S.InfoDismissed && !Platforms.Reported(E.Board);
                infoBanner.Visibility = firstHere ? Visibility.Visible : Visibility.Collapsed;
                if (firstHere) txtInfo.Text = "You're the first to try this on your laptop. If it works, tell us on Discord or Reddit and we'll mark it verified.";
                RefreshTray();
                string tip = Program.DisplayName + " · " + E.ModeName + " · " + E.CurrentTdp + " W" + (S.Fan == FanMode.Max ? " · max fan" : "");
                tray.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
                UpdateFooter();
            } finally { syncing = wasSyncing; }
        }

        void UpdateFooter() {
            txtFoot.Foreground = Ui.Foot;
            if (E.Hw.IsDemo && screenshotPath == null) { dotHb.Fill = Ui.WarnBrush; txtFoot.Text = "Demo · run as administrator"; return; }
            if (!E.BiosOk) { dotHb.Fill = Ui.DangerBrush; txtFoot.Text = "Firmware unavailable"; return; }
            if (E.GuardActive) { dotHb.Fill = Ui.DangerBrush; txtFoot.Foreground = Ui.DangerBrush; txtFoot.Text = "Thermal guard · ambient " + E.GuardChassis + "°"; return; }
            double age = (DateTime.Now - E.LastHeartbeat).TotalSeconds;
            bool fresh = E.LastHeartbeat != DateTime.MinValue && age < E.S.HeartbeatSec * 2.5;
            dotHb.Fill = fresh ? Ui.OkBrush : Ui.WarnBrush;
            // A firmware without the fan table reports no count; saying "-1 fans" is worse than saying nothing.
            txtFoot.Text = ShortModel() + (E.FanCount > 0 ? " · " + E.FanCount + " fans" : "");
            txtFoot.ToolTip = "OMI is driving this laptop's firmware" + (fresh ? ", last refreshed " + E.LastHeartbeat.ToString("HH:mm:ss") : "; the refresh is overdue");
        }

        bool sensorsSeen;
        void OnSensors(SensorSnapshot s) {
            E.CpuTemp = s.CpuTemp;
            E.GpuTemp = s.GpuTemp;
            onBattery = s.OnBattery;
            UpdateTrayTemp(s.CpuTemp);
            if (!double.IsNaN(s.CpuTemp)) { tempTrail.Add(s.CpuTemp); if (tempTrail.Count > 8) tempTrail.RemoveAt(0); sensorsSeen = true; }
            if (!uiBuilt || !IsVisible) return;          // the rest of this writes text nobody is looking at
            if (cur == Page.Fans) { UpdateCurveLive(); UpdateMaxBlock(); UpdateFanFooter(); }
            bigCpu.Text = double.IsNaN(s.CpuTemp) ? "--" : s.CpuTemp.ToString("0", CultureInfo.InvariantCulture);
            bigGpu.Text = double.IsNaN(s.GpuTemp) ? "--" : s.GpuTemp.ToString("0", CultureInfo.InvariantCulture);
            bigCpu.Foreground = TempBrush(s.CpuTemp);
            bigGpu.Foreground = TempBrush(s.GpuTemp);
            subCpu.Text = "CPU" + (double.IsNaN(s.CpuLoad) ? "" : " · " + s.CpuLoad.ToString("0") + "%") + (double.IsNaN(s.CpuMhz) || s.CpuMhz <= 0 ? "" : " · " + (s.CpuMhz / 1000).ToString("0.0") + " GHz") + (double.IsNaN(s.CpuWatts) ? "" : " · " + s.CpuWatts.ToString("0") + " W");
            subGpu.Text = "GPU" + (double.IsNaN(s.GpuLoad) ? "" : " · " + s.GpuLoad.ToString("0") + "%") + (double.IsNaN(s.GpuWatts) ? "" : " · " + s.GpuWatts.ToString("0") + " W");
            if (bigRamUsed != null) {
                bigRamUsed.Text = double.IsNaN(s.RamUsedGb) ? "--" : s.RamUsedGb.ToString("0.0", CultureInfo.InvariantCulture);
                bigRamTotal.Text = double.IsNaN(s.RamTotalGb) ? " / -- GB" : " / " + s.RamTotalGb.ToString("0.0", CultureInfo.InvariantCulture) + " GB";
                txtRamPct.Text = double.IsNaN(s.RamPercent) ? "--%" : s.RamPercent.ToString("0") + "%";
            }
            if (bigVramUsed != null) {
                if (!double.IsNaN(s.VramUsedMb) && !double.IsNaN(s.VramTotalMb) && s.VramTotalMb > 0) {
                    bigVramUsed.Text = (s.VramUsedMb / 1024.0).ToString("0.0", CultureInfo.InvariantCulture);
                    bigVramTotal.Text = " / " + (s.VramTotalMb / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " GB";
                    txtVramPct.Text = (s.VramUsedMb * 100.0 / s.VramTotalMb).ToString("0") + "%";
                } else {
                    bigVramUsed.Text = "--";
                    bigVramTotal.Text = " / -- GB";
                    txtVramPct.Text = "--%";
                }
            }
            txtFootRight.Text = s.BatteryPercent >= 0 && s.BatteryPercent <= 100 ? (s.OnBattery ? "Battery " : "AC · ") + s.BatteryPercent + "%" : "";
        }
        Brush TempBrush(double t) { return double.IsNaN(t) ? Ui.TextB : t >= E.P.Guard.CpuHot ? Ui.DangerBrush : t >= E.P.Guard.WarnAt ? Ui.WarnBrush : Ui.TextB; }

        void ReadHardwareAsync() {
            if (reading || (!E.BiosOk && !E.Hw.IsDemo)) return;
            bool needTemp = uiBuilt && IsVisible;
            reading = true;
            ThreadPool.QueueUserWorkItem(delegate {
                int[] f = null;
                int t = -1;
                try { f = E.Hw.GetFanLevels(); } catch (Exception ex) { Log.Write("read fans: " + ex.Message); }
                if (needTemp) try { t = E.Hw.GetTemperature(); } catch { }
                Dispatcher.BeginInvoke((Action)delegate {
                    if (f != null) {
                        lastFans = f;
                        if (needTemp) {
                            bigFan1.Text = Level(f[0]);
                            bigFan2.Text = E.FanCount == 1 ? "--" : Level(f[1]);
                            UpdateFanStatus();
                            if (cur == Page.Fans) UpdateMaxBlock();
                        }
                        if (overlay != null) overlay.UpdateFans(f);
                    }
                    if (needTemp && t >= 0 && t != lastBiosTemp) {
                        lastBiosTemp = t;
                        GpuLevel g = E.EffectiveGpu;
                        txtHomeStatus.Text = (E.P.HasGpuPower ? (g == GpuLevel.Max ? "GPU max" : g == GpuLevel.Boost ? "GPU boost" : "GPU base") : E.P.HasPowerGain ? E.CurrentTdp + " W" : "")
                            + (ShowChassis(t) ? " · ambient " + t + "°" : "");
                    }
                    reading = false;
                });
            });
        }

        void OnKey(KeyAction a) {
            switch (a) {
                case KeyAction.Cycle: CycleWithFlash(); break;
                case KeyAction.Show: TogglePanel(); break;
                case KeyAction.MaxFan: ToggleMaxWithFlash(); break;
                case KeyAction.Off: break;
            }
        }
        string TempSummary() {
            string c = double.IsNaN(E.CpuTemp) ? "--" : ((int)Math.Round(E.CpuTemp)) + "\u00B0C";
            string g = double.IsNaN(E.GpuTemp) ? "--" : ((int)Math.Round(E.GpuTemp)) + "\u00B0C";
            return "CPU " + c + " \u00B7 GPU " + g;
        }
        void CycleWithFlash() {
            int next = (E.ModeIndex + 1) % 4;
            if (next == 3 && !EnsureEmeConfirmed()) return;
            Flash(Engine.ModeNames[next] + " mode", ModeSubs[next], next);
            is5700Active = false;
            SelectMode(next, true);
            Bg(delegate { E.SetMode(next, false); });
        }
        void CycleOverlayWithFlash() {
            // Win + O cycles strictly between the 4 operating modes (Quiet, Balanced, Performance, Unleashed)
            int next = (E.ModeIndex + 1) % 4;
            if (next == 3 && !EnsureEmeConfirmed()) return;
            is5700Active = false;
            modeBefore5700 = next;
            SelectMode(next, true);
            Flash(Engine.ModeNames[next] + " mode", TempSummary() + " \u00B7 " + ModeSubs[next], next, 5000);
            Bg(delegate {
                E.SetMode(next, false);
            });
        }
        void Toggle5700WithFlash() {
            bool currentIs5700 = is5700Active || (E.IsEme && (E.S.Fan == FanMode.Max || (E.S.Fan == FanMode.Manual && E.S.Fan1 >= 57 && (E.FanCount < 2 || E.S.Fan2 >= 57))));
            if (!currentIs5700) {
                // Turn ON 5700 RPM mode
                if (!EnsureEmeConfirmed()) return;
                modeBefore5700 = E.ModeIndex;
                fanBefore5700 = (E.S.Fan == FanMode.Max || (E.S.Fan == FanMode.Manual && E.S.Fan1 >= 57)) ? FanMode.Auto : E.S.Fan;
                fan1Before5700 = E.S.Fan1 >= 57 ? 30 : E.S.Fan1;
                fan2Before5700 = E.S.Fan2 >= 57 ? 30 : E.S.Fan2;

                is5700Active = true;
                SelectMode(3, true);
                Flash("5700 RPM Fans", TempSummary() + " \u00B7 Unleashed cooling locked to 5,700 RPM", 4, 5000);
                Bg(delegate {
                    if (!E.IsEme) E.SetMode(3, false);
                    E.SetFan(FanMode.Manual, 57, 57, false);
                });
            } else {
                // Revert back to the mode from Win + O
                is5700Active = false;
                int targetMode = Math.Max(0, Math.Min(3, modeBefore5700));
                var rFan = fanBefore5700 == FanMode.Max ? FanMode.Auto : fanBefore5700;
                int r1 = fan1Before5700;
                int r2 = fan2Before5700;

                SelectMode(targetMode, true);
                Flash(Engine.ModeNames[targetMode] + " mode", TempSummary() + " \u00B7 " + ModeSubs[targetMode], targetMode, 5000);
                Bg(delegate {
                    E.SetFan(rFan, r1, r2, false);
                    E.SetMode(targetMode, false);
                });
            }
        }
        void ToggleMaxWithFlash() {
            bool on = E.S.Fan != FanMode.Max;
            Flash(on ? "Max fan" : "Fans auto", on ? "Both fans to full speed" : "Back to the firmware curve", -1);
            Bg(delegate { E.ToggleMaxFan(); });
        }

        void OnPowerMode(object o, Microsoft.Win32.PowerModeChangedEventArgs e) {
            // The app has no WM_DEVICECHANGE hook, and these two are the only notice it gets that the machine it
            // woke up on is not the machine it went to sleep on: a dock or an undock arrives as one or the other.
            // Cheap to be wrong here (one HID enumeration on next use), expensive to be stale (see Forget).
            WinLighting.Forget();
            if (e.Mode == Microsoft.Win32.PowerModes.Resume) E.OnResume();
            else if (e.Mode == Microsoft.Win32.PowerModes.StatusChange) {
                bool bat = false;
                try { bat = WF.SystemInformation.PowerStatus.PowerLineStatus == WF.PowerLineStatus.Offline; } catch { }
                onBattery = bat;
                PollRate();
                Bg(delegate { E.OnPowerSource(bat); });
            }
        }

        /// <summary>How hard the app works right now. Reading sensors wakes performance counters and, on a hybrid
        /// laptop, sometimes the discrete GPU, so this is the app's largest recurring power cost and it is worth
        /// scaling. In front of you it has to keep up with the eye; behind you it only feeds the tray number and the
        /// fan curve, and on battery even that can wait longer. The per-frame work (the footer, the fan readouts)
        /// has no reader at all when the window is hidden, so its timer stops outright.</summary>
        /// <summary>Whether the chassis reading is worth putting on screen: it has to be a real number, and
        /// it has to come from a board where somebody has seen what that number means.</summary>
        bool ShowChassis(int c) { return c > 0 && E.P != null && E.P.Curve != null && E.P.Curve.UseChassis; }

        void PollRate() {
            // Whoever is reading these numbers sets the floor. The software fan curve steps every 5 s and steps from
            // the last reading it was given, so polling slower than that would make the fans answer a poll interval
            // late — not a saving worth having. With nothing but the tray number waiting on them, they can wait.
            bool curveDrivesFans = !E.ReadOnly && (E.S.Fan == FanMode.Auto || E.S.Fan == FanMode.Custom);
            // Reading the discrete GPU means running nvidia-smi, and on a hybrid laptop that wakes a GPU which was
            // asleep in D3. Doing it on battery with the window shut costs real runtime for a number nobody is
            // looking at, so we stop entirely: the curve reads max(CPU, GPU) and falls back to the CPU alone when
            // the GPU is unknown, and the thermal guard never used the GPU. On AC, or with the window open, or on
            // a machine where the GPU is the only thing there is, it polls as before.
            bool uiActive = IsVisible || (overlay != null && overlay.IsVisible);
            sensors.SkipGpu = E.GpuMode == 3 || (onBattery && !uiActive);
            int ms = uiActive ? E.S.PollMs
                   : curveDrivesFans ? 5000
                   : E.S.TrayTemp ? (onBattery ? 10000 : 5000)
                   : (onBattery ? 30000 : 15000);
            sensors.SetInterval(ms);
            if (uiTimer == null) return;
            if (uiActive) { if (!uiTimer.IsEnabled) uiTimer.Start(); } else uiTimer.Stop();
        }

        // ---------- window plumbing ----------
        void OnSourceInit(object o, EventArgs e) {
            hwnd = new WindowInteropHelper(this).Handle;
            src = HwndSource.FromHwnd(hwnd);
            if (src != null) src.AddHook(Hook);
            try { int pref = 2; DwmSetWindowAttribute(hwnd, 33, ref pref, 4); int dark = 1; DwmSetWindowAttribute(hwnd, 20, ref dark, 4); int border = 0x0025282C; DwmSetWindowAttribute(hwnd, 34, ref border, 4); } catch { }
            if (E.S.Hotkeys) RegisterHotkeys();
            else if (E.S.KeyRemapEnabled) InstallKeyboardHook();
        }
        void RegisterHotkeys() {
            if (hotkeysRegistered) return;
            var h = new WindowInteropHelper(this).Handle;
            if (h == IntPtr.Zero) return;
            RegisterHotKey(h, 1, MOD_CONTROL | MOD_ALT, (uint)'E');
            RegisterHotKey(h, 2, MOD_CONTROL | MOD_ALT, (uint)'B');
            RegisterHotKey(h, 3, MOD_CONTROL | MOD_ALT, (uint)'P');
            RegisterHotKey(h, 4, MOD_CONTROL | MOD_ALT, (uint)'X');
            RegisterHotKey(h, 5, MOD_CONTROL | MOD_ALT, (uint)'M');
            RegisterHotKey(h, 6, MOD_CONTROL | MOD_ALT, (uint)'O');
            if (!RegisterHotKey(h, 7, MOD_SHIFT, VK_F11)) Log.Write("hotkey Shift+F11 not available");   // next to the OMEN key: cycles modes
            if (!RegisterHotKey(h, 8, MOD_WIN, (uint)'O')) Log.Write("hotkey Win+O RegisterHotKey unavailable");
            RegisterHotKey(h, 9, MOD_ALT, (uint)'Q'); // Fn+Q / Alt+Q toggle 5700 RPM fans mode
            RegisterHotKey(h, 10, MOD_ALT, (uint)'W'); // Alt+W cycle profiles
            // Always install low-level hook to catch Fn+Q / OEM performance key and provide Win+O fallback
            InstallKeyboardHook();
            hotkeysRegistered = true;
        }
        void InstallKeyboardHook() {
            if (llHook != IntPtr.Zero) return;
            llProc = GlobalKeyHook;
            using (var curProc = Process.GetCurrentProcess())
            using (var curMod = curProc.MainModule)
                llHook = SetWindowsHookEx(WH_KEYBOARD_LL, llProc, curMod != null ? GetModuleHandle(curMod.ModuleName) : IntPtr.Zero, 0);
            if (llHook == IntPtr.Zero) Log.Write("Global low-level keyboard hook failed");
        }
        IntPtr GlobalKeyHook(int nCode, IntPtr wParam, IntPtr lParam) {
            if (nCode >= 0) {
                int msg = wParam.ToInt32();
                if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN || msg == WM_KEYUP || msg == WM_SYSKEYUP) {
                    uint vk = (uint)Marshal.ReadInt32(lParam);
                    uint flags = (uint)Marshal.ReadInt32(lParam, 8);

                    // 1. Key capture for Remapping UI
                    if (capturingSrc && (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN)) {
                        capturingSrc = false;
                        selectedSrcVk = vk;
                        Dispatcher.BeginInvoke((Action)delegate {
                            if (txtSrcKeyName != null) {
                                txtSrcKeyName.Text = KeyName(vk);
                                txtSrcKeyName.Foreground = Ui.TextHi;
                            }
                        });
                        return (IntPtr)1;
                    }
                    if (capturingDst && (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN)) {
                        capturingDst = false;
                        selectedDstVk = vk;
                        Dispatcher.BeginInvoke((Action)delegate {
                            if (txtDstKeyName != null) {
                                txtDstKeyName.Text = KeyName(vk);
                                txtDstKeyName.Foreground = Ui.TextHi;
                            }
                        });
                        return (IntPtr)1;
                    }

                    // 2. Keystroke Remapping (only for un-injected hardware keystrokes)
                    if ((flags & 0x10) == 0 && E.S.KeyRemapEnabled && remapTable.Count > 0) {
                        uint targetVk;
                        if (remapTable.TryGetValue(vk, out targetVk)) {
                            bool isExt = (flags & 1) != 0 || targetVk == 0x25 || targetVk == 0x26 || targetVk == 0x27 || targetVk == 0x28 || targetVk == 0x2D || targetVk == 0x2E || targetVk == 0xA3 || targetVk == 0xA5;
                            uint extFlag = isExt ? 1u : 0u;
                            if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN) {
                                keybd_event((byte)targetVk, 0, extFlag, IntPtr.Zero);
                            } else {
                                keybd_event((byte)targetVk, 0, extFlag | 2u, IntPtr.Zero);
                            }
                            return (IntPtr)1;
                        }
                    }

                    // 3. Hotkeys & Input Recovery
                    if (vk == (uint)'K' && (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN)) {
                        bool ctrlDown = (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0;
                        bool altDown = (GetAsyncKeyState(VK_MENU) & 0x8000) != 0;
                        if (ctrlDown && altDown) {
                            Dispatcher.BeginInvoke((Action)delegate { SetKeyboardLocked(!keyboardLocked); });
                            return (IntPtr)1;
                        }
                    }
                    if (keyboardLocked) {
                        bool winDown = (GetAsyncKeyState(VK_LWIN) & 0x8000) != 0 || (GetAsyncKeyState(VK_RWIN) & 0x8000) != 0;
                        bool altDown = (GetAsyncKeyState(VK_MENU) & 0x8000) != 0;
                        if ((vk == (uint)'O' && winDown) || (vk == (uint)'Q' && altDown)) {
                            // pass to mode hotkeys below
                        } else {
                            return (IntPtr)1; // Drop keypress while keyboard is locked
                        }
                    }

                    // 4. Hotkeys
                    if (E.S.Hotkeys) {
                        if (vk == (uint)'O') {
                            if (msg == WM_KEYUP || msg == WM_SYSKEYUP) {
                                winOHeld = false;
                            } else {
                                bool winDown = (GetAsyncKeyState(VK_LWIN) & 0x8000) != 0 || (GetAsyncKeyState(VK_RWIN) & 0x8000) != 0;
                                bool otherMods = (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0 || (GetAsyncKeyState(VK_MENU) & 0x8000) != 0 || (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0;
                                if (winDown && !otherMods) {
                                    if (!winOHeld) {
                                        winOHeld = true;
                                        Dispatcher.BeginInvoke((Action)CycleOverlayWithFlash);
                                    }
                                    return (IntPtr)1;
                                }
                            }
                        } else if (vk == (uint)'Q') {
                            if (msg == WM_KEYUP || msg == WM_SYSKEYUP) {
                                fnQHeld = false;
                            } else {
                                bool altDown = (GetAsyncKeyState(VK_MENU) & 0x8000) != 0;
                                bool ctrlDown = (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0;
                                bool shiftDown = (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0;
                                bool winDown = (GetAsyncKeyState(VK_LWIN) & 0x8000) != 0 || (GetAsyncKeyState(VK_RWIN) & 0x8000) != 0;
                                if (altDown && !ctrlDown && !winDown && !shiftDown) {
                                    if (!fnQHeld) {
                                        fnQHeld = true;
                                        Dispatcher.BeginInvoke((Action)Toggle5700WithFlash);
                                    }
                                    return (IntPtr)1;
                                }
                            }
                        } else if (vk == (uint)'W') {
                            if (msg == WM_KEYUP || msg == WM_SYSKEYUP) {
                                altWHeld = false;
                            } else {
                                bool altDown = (GetAsyncKeyState(VK_MENU) & 0x8000) != 0;
                                bool ctrlDown = (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0;
                                bool shiftDown = (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0;
                                bool winDown = (GetAsyncKeyState(VK_LWIN) & 0x8000) != 0 || (GetAsyncKeyState(VK_RWIN) & 0x8000) != 0;
                                if (altDown && !ctrlDown && !winDown && !shiftDown) {
                                    if (!altWHeld) {
                                        altWHeld = true;
                                        Dispatcher.BeginInvoke((Action)CycleProfileWithFlash);
                                    }
                                    return (IntPtr)1;
                                }
                            }
                        }
                    }
                }
            }
            return CallNextHookEx(llHook, nCode, wParam, lParam);
        }
        void UnregisterHotkeys() {
            if (llHook != IntPtr.Zero) { UnhookWindowsHookEx(llHook); llHook = IntPtr.Zero; llProc = null; winOHeld = false; fnQHeld = false; altWHeld = false; }
            if (!hotkeysRegistered) return;
            var h = new WindowInteropHelper(this).Handle;
            for (int i = 1; i <= 10; i++) UnregisterHotKey(h, i);
            hotkeysRegistered = false;
        }
        IntPtr Hook(IntPtr h, int msg, IntPtr wp, IntPtr lp, ref bool handled) {
            if (msg == WM_HOTKEY) {
                int id = wp.ToInt32();
                if (id >= 1 && id <= 4) { Flash(Engine.ModeNames[id - 1] + " mode", ModeSubs[id - 1], id - 1); ApplyModeAsync(id - 1); }
                else if (id == 5) ToggleMaxWithFlash();
                else if (id == 6) TogglePanel();
                else if (id == 7) CycleWithFlash();
                else if (id == 8) CycleOverlayWithFlash();
                else if (id == 9) Toggle5700WithFlash();
                else if (id == 10) CycleProfileWithFlash();
                handled = true;
            }
            return IntPtr.Zero;
        }

        void OnLoaded(object o, RoutedEventArgs e) {
            string page = Program.StartPage;
            if (openSettings) page = "settings";
            if (Program.KeyboardTest) page = "keyboard";
            if (page == "fans") Navigate(Page.Fans, false);
            else if (page == "keyboard") Navigate(Page.Keyboard, false);
            else if (page == "remap") {
                Navigate(Page.Keyboard, false);
                if (kbdSubTabsSeg != null) kbdSubTabsSeg.Select(1, false);
                if (kbdLightingPanel != null) kbdLightingPanel.Visibility = Visibility.Collapsed;
                if (kbdRemapPanel != null) kbdRemapPanel.Visibility = Visibility.Visible;
            }
            else if (page == "profiles") Navigate(Page.Profiles, false);
            else if (page == "input") Navigate(Page.Input, false);
            else if (page == "input") Navigate(Page.Input, false);
            else if (page == "settings") Navigate(Page.Settings, false);
            else if (page == "update") ShowUpdateRow();          // where the rail button goes: settings, at the update row
            Morph(false);
            StateChanged += delegate { if (WindowState == WindowState.Minimized) TrimMemory(); };
            var initTrimTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
            initTrimTimer.Tick += delegate { initTrimTimer.Stop(); TrimMemory(); };
            initTrimTimer.Start();
            if (Program.JustUpdated) ShowToast("Updated to " + Program.Version, false);
            if (Program.FlashTest) Flash("Performance mode", ModeSubs[2], 2);
            if (screenshotPath == null) return;
            var started = DateTime.Now;
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Program.FlashTest ? 600 : 500) };
            t.Tick += delegate {
                double age = (DateTime.Now - started).TotalMilliseconds;
                if (!Program.FlashTest && !sensorsSeen && age < 9000) return;       // wait for real temperatures unless they never come
                if (!Program.FlashTest && age < 2800) return;                        // let the first layout settle
                t.Stop();
                try {
                    Morph(false);
                    root.UpdateLayout();
                    SnapshotElement(root, screenshotPath);
                    Log.Write("screenshot saved " + screenshotPath);
                    if (osd != null && osd.IsVisible) { var f = (FrameworkElement)osd.Content; osd.Opacity = 1; SnapshotElement(f, screenshotPath + ".osd.png"); }
                    try { using (var bmp = DrawMark(SD.Color.FromArgb(Ui.BalColor.R, Ui.BalColor.G, Ui.BalColor.B), 256)) bmp.Save(screenshotPath + ".icon.png", System.Drawing.Imaging.ImageFormat.Png); } catch { }
                    try { using (var bmp = DrawMark(SD.Color.FromArgb(Ui.PerfColor.R, Ui.PerfColor.G, Ui.PerfColor.B), 32, "70")) bmp.Save(screenshotPath + ".tray.png", System.Drawing.Imaging.ImageFormat.Png); } catch { }
                } catch (Exception ex) { Log.Write("screenshot failed: " + ex); }
                ExitApp();
            };
            t.Start();
        }
        static void SnapshotElement(FrameworkElement el, string path) {
            el.UpdateLayout();
            var dpi = VisualTreeHelper.GetDpi(el);
            var rtb = new RenderTargetBitmap((int)Math.Ceiling(el.ActualWidth * dpi.DpiScaleX), (int)Math.Ceiling(el.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            rtb.Render(el);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using (var fs = System.IO.File.Create(path)) enc.Save(fs);
        }

        void Position() {
            var S = E.S;
            if (screenshotPath != null) { WindowStartupLocation = WindowStartupLocation.Manual; Left = -4000; Top = 0; ShowInTaskbar = false; return; }   // rendered off-screen, out of the way
            double vl = SystemParameters.VirtualScreenLeft, vt = SystemParameters.VirtualScreenTop;   // monitors left of/above the primary have negative coordinates
            if (S.WinX != -1 && S.WinY != -1 && S.WinX >= vl && S.WinY >= vt && S.WinX < vl + SystemParameters.VirtualScreenWidth - 100 && S.WinY < vt + SystemParameters.VirtualScreenHeight - 100) {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = S.WinX;
                Top = S.WinY;
            } else WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
        public void ShowPanel() {
            EnsureUiBuilt();
            Show();
            WindowState = WindowState.Normal;
            Activate();
            Topmost = true;
            Topmost = false;
            if (overlay != null && E.S.OverlayPin) overlay.ApplyPin(true);
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)delegate { Morph(false); PlaceRailPill(false); });
        }
        void TogglePanel() { if (IsVisible) HideToTray(); else ShowPanel(); }
        void HideToTray() {
            StopMorph();
            E.S.Save();
            Hide();
            // hidden in the tray it is a background process again: hand back the pages WPF cached while it was on
            // screen. The pages are rebuilt from the same visual tree on the next show, so nothing is lost.
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, (Action)delegate {
                if (IsVisible) return;
                TrimMemory();
            });
        }
        void StartShowListener() {
            var t = new Thread(delegate() {
                var handles = new List<WaitHandle>();
                if (Program.ShowEvent != null) handles.Add(Program.ShowEvent);
                if (Program.ExitEvent != null) handles.Add(Program.ExitEvent);
                if (handles.Count == 0) return;
                handles.Add(stopListenEvent);
                var arr = handles.ToArray();
                while (!exiting) {
                    try {
                        int i = WaitHandle.WaitAny(arr, Timeout.Infinite);
                        if (arr[i] == stopListenEvent) break;
                        if (arr[i] == Program.ExitEvent) { Log.Write("exit requested by another instance"); Dispatcher.BeginInvoke((Action)ExitApp); break; }
                        Dispatcher.BeginInvoke((Action)ShowPanel);
                    } catch { break; }
                }
            }) { IsBackground = true, Name = "show-listener" };
            t.Start();
        }
        bool resetting, quietExit;
        void ExitApp() {
            if (exiting) return;
            exiting = true;
            try { stopListenEvent.Set(); } catch { }
            if (resetting) { try { E.S.Delete(); } catch { } } else { try { E.S.Save(); } catch { } }
            try { if (bgTrimTimer != null) bgTrimTimer.Dispose(); } catch { }
            try { UnregisterHotkeys(); } catch { }
            try { uiTimer.Stop(); } catch { }
            try { Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPowerMode; } catch { }
            try { if (tray != null) { tray.Visible = false; tray.Dispose(); } } catch { }
            try { for (int i = 0; i < icons.Length; i++) if (icons[i] != null) { IntPtr h = icons[i].Handle; icons[i].Dispose(); DestroyIcon(h); icons[i] = null; } } catch { }
            try { if (osd != null) osd.Close(); } catch { }
            try { if (overlay != null) overlay.Close(); } catch { }
            try { if (trayTempIcon != null) { IntPtr h = trayTempIcon.Handle; trayTempIcon.Dispose(); DestroyIcon(h); } } catch { }
            try { E.Park(quietExit); } catch { }   // before Dispose: the timers must still be alive to write
            try { E.Dispose(); } catch { }
            try { sensors.Dispose(); } catch { }
            Log.Write("exit");
            // Last, because everything above still logs. The dialog said the log goes too, so it has to.
            if (resetting) { try { Log.Delete(); } catch { } }
            Application.Current.Shutdown();
        }

        // ---------- transient status: a small strip over the bottom of the page ----------
        void ShowToast(string msg, bool err) {
            if (!uiBuilt || (E.GuardActive && !err)) return;
            txtToast.Text = msg;
            txtToast.Foreground = err ? Ui.Brush(Ui.Danger) : Ui.TextB;
            Ui.Fade(toast, 0.92, 140);
            if (toastTimer == null) {
                toastTimer = new DispatcherTimer();
                toastTimer.Tick += delegate { toastTimer.Stop(); Ui.Fade(toast, 0, 260); };
            }
            toastTimer.Interval = TimeSpan.FromMilliseconds(err ? 4200 : 1900);
            toastTimer.Stop();
            toastTimer.Start();
        }

        // ---------- autostart (scheduled task with highest privileges = no UAC prompt at logon) ----------
        void QueryAutostartAsync() {
            Slow(delegate {
                bool on = RunSchtasks("/Query /TN " + Program.AppName) == 0;
                if (on && !E.Hw.IsDemo) {
                    // tasks made by 1.1 stop the app when the laptop goes on battery; re-register those once
                    string xml = SchtasksOut("/Query /TN " + Program.AppName + " /XML");
                    if (xml.IndexOf("<StopIfGoingOnBatteries>true", StringComparison.OrdinalIgnoreCase) >= 0 || xml.IndexOf("<DisallowStartIfOnBatteries>true", StringComparison.OrdinalIgnoreCase) >= 0) {
                        Log.Write("logon task has battery restrictions; re-registering it");
                        SetAutostart(true);
                        on = autostart;
                    }
                }
                if (!on && E.S.FirstRun && !E.Hw.IsDemo) {              // first launch: start with Windows like every vendor app does; the switch turns it off
                    SetAutostart(true);
                    on = autostart;
                    if (on) Dispatcher.BeginInvoke((Action)delegate { ShowToast("Starts with Windows from now on (Settings to change)", false); });
                }
                Dispatcher.BeginInvoke((Action)delegate { autostart = on; if (uiBuilt) { syncing = true; tgAutostart.IsChecked = on; syncing = false; } });
            });
        }
        void SetAutostart(bool on) {
            if (E.Hw.IsDemo) { Dispatcher.BeginInvoke((Action)delegate { ShowToast("Autostart needs the administrator build", true); }); return; }
            string exe = Process.GetCurrentProcess().MainModule.FileName;
            int rc;
            if (on) {
                // registered from XML: a task made with plain "schtasks /Create" stops the app when the laptop goes on battery and refuses to start it on battery
                string tmp = System.IO.Path.Combine(DataPaths.Dir, Program.FileStem + "-task.xml");
                try { System.IO.File.WriteAllText(tmp, TaskXml(exe), System.Text.Encoding.Unicode); } catch (Exception ex) { Log.Write("task xml: " + ex.Message); }
                rc = RunSchtasks("/Create /TN " + Program.AppName + " /XML \"" + tmp + "\" /F");
                try { System.IO.File.Delete(tmp); } catch { }
            } else rc = RunSchtasks("/Delete /TN " + Program.AppName + " /F");
            Log.Write("autostart " + on + " rc=" + rc);
            autostart = on && rc == 0;
            if (!E.S.FirstRun) Dispatcher.BeginInvoke((Action)delegate { ShowToast(rc == 0 ? (on ? "Starts with Windows" : "Autostart removed") : "schtasks failed (" + rc + ")", rc != 0); });
        }
        /// <summary>Logon task for this user: highest privileges (no UAC prompt), starts and keeps running on battery, no time limit.</summary>
        static string TaskXml(string exe) {
            string sid = System.Security.Principal.WindowsIdentity.GetCurrent().User.Value;
            return "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\n" +
                "<Task version=\"1.4\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\n" +
                "  <RegistrationInfo><Description>" + Program.AppName + " starts with Windows</Description></RegistrationInfo>\n" +
                "  <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>" + sid + "</UserId></LogonTrigger></Triggers>\n" +
                "  <Principals><Principal id=\"Author\"><UserId>" + sid + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>\n" +
                "  <Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>" +
                "<StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><AllowHardTerminate>false</AllowHardTerminate><StartWhenAvailable>true</StartWhenAvailable>" +
                "<RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable><IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings>" +
                "<AllowStartOnDemand>true</AllowStartOnDemand><Enabled>true</Enabled><Hidden>false</Hidden><RunOnlyIfIdle>false</RunOnlyIfIdle><WakeToRun>false</WakeToRun>" +
                "<ExecutionTimeLimit>PT0S</ExecutionTimeLimit><Priority>7</Priority></Settings>\n" +
                "  <Actions Context=\"Author\"><Exec><Command>" + System.Security.SecurityElement.Escape(exe) + "</Command><Arguments>--hidden</Arguments></Exec></Actions>\n" +
                "</Task>\n";
        }
        static string SchtasksOut(string args) {
            try {
                string schtasks = System.IO.Path.Combine(Environment.SystemDirectory, "schtasks.exe");
                var psi = new ProcessStartInfo(schtasks, args) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true };
                var outLines = new System.Text.StringBuilder();
                using (var p = new Process()) {
                    p.StartInfo = psi;
                    p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) lock (outLines) outLines.Append(e.Data).Append("\n"); };
                    p.Start();
                    p.BeginOutputReadLine();
                    if (p.WaitForExit(5000)) { p.WaitForExit(); return outLines.ToString(); }
                    try { p.Kill(); } catch { }
                    p.WaitForExit(2000);
                    if (!p.HasExited) Log.Write("could not stop schtasks: " + args);
                    Log.Write("schtasks timed out: " + args);
                    return "";
                }
            } catch (Exception ex) { Log.Write("schtasks: " + ex.Message); return ""; }
        }
        static int RunSchtasks(string args) {
            try {
                string schtasks = System.IO.Path.Combine(Environment.SystemDirectory, "schtasks.exe");
                using (var p = Process.Start(new ProcessStartInfo(schtasks, args) { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden })) {
                    if (p.WaitForExit(5000)) return p.ExitCode;
                    try { p.Kill(); } catch { }
                    p.WaitForExit(2000);
                    if (!p.HasExited) Log.Write("could not stop schtasks: " + args);
                    Log.Write("schtasks timed out: " + args);
                    return -1;
                }
            } catch (Exception ex) { Log.Write("schtasks: " + ex.Message); return -1; }
        }
        OverlayWindow overlay;
        void UpdateOverlay() {
            bool want = E.S.OverlayShow;
            if (want && overlay == null) {
                overlay = new OverlayWindow(E, sensors);
                if (lastFans != null) overlay.UpdateFans(lastFans);
                overlay.Show();
            } else if (!want && overlay != null) {
                overlay.Close();
                overlay = null;
            } else if (overlay != null) {
                overlay.ApplyPin(E.S.OverlayPin);
            }
            PollRate();
        }
    }
}

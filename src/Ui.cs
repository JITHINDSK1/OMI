// SPDX-License-Identifier: GPL-3.0-or-later
// Ohman — WPF main window (layout in the embedded Ui.xaml): a rail on the left with Home, Fans, Keyboard and
// Settings, one page visible at a time; the window morphs to each page's size. Also the tray icon, hotkeys and the
// live readouts. Every size and colour here comes from the panel design.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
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
using SD = System.Drawing;

namespace Ohman {


    public sealed class MainWindow : Window {
        enum Page { Home = 0, Fans = 1, Keyboard = 2, Profiles = 3, Input = 4, Settings = 5 }
        const double RailW = 62, PageW = 980, KbdPageW = 980, SettingsH = 720;

        public void Flash(string title, string detail, int modeIndex, int durationMs = 1400) {
            if (CoreHost.Instance != null) CoreHost.Instance.Flash(title, detail, modeIndex, durationMs);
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
        FrameworkElement kbdLightingPanel, kbdBarPanel, kbdRemapPanel;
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
        TextBlock txtEffectZones, btnFxUseSel, btnFxAddSel, btnFxExclSel, btnFxAll;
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
        // light bar (OMEN MAX / chassis HID LampArray)
        LinkSeg barModes;
        Seg barGranSeg;
        Border barViewHost, barHexChip, btnSaveBarPreset, pnlSaveBarForm, btnConfirmSaveBar, btnCancelSaveBar;
        TextBlock txtBarStatus, txtBarSel, txtBarSpeed, txtBarLevel, txtBarLevel2, txtBarInfo, btnBarWinLighting, btnSyncBarKbd, btnBarGrad;
        TextBlock txtBarEffectZones, btnBarFxUseSel, btnBarFxAddSel, btnBarFxExclSel, btnBarFxAll;
        FrameworkElement barSelectRow, barColorEditor, barEffectEditor, barInfo, barLevelInline;
        Slider slBarSpeed, slBarLevel, slBarLevel2;
        TextBox txtBarHex, txtBarPresetName;
        StripPicker barHueBar, barShadeBar;
        LightBarView lightBarView;
        WrapPanel pnlBarPresets;
        List<LightPreset> barPresets = new List<LightPreset>();
        DispatcherTimer barColorDebounce, barLevelDebounce, barSpeedDebounce;
        string barGran = "All";
        Rgb barCurColor = new Rgb(0xFF, 0x1E, 0x27);
        bool barHexTyping;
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
        ToggleButton tgSuppress, tgHotkeys, tgAutostart, tgEcoBattery, tgSyncPower, tgLowHzBattery, tgAnimations, tgDiskLogging, tgTrayTemp, tgGuard, tgUpdateAuto;
        ToggleButton tgOverlayShow, tgOverlayPin, tgOverlayAllStats;
        TextBlock txtGuardSub, txtMaxCoolSub, txtKeyCmdHint;
        Button btnMinimize, btnMaximize, btnCloseWin;
        Border toast;
        TextBlock txtToast;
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
        bool onBattery;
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

        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr wp, IntPtr lp);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

        volatile bool windowVisible;
        bool uiBuilt, frameCallbackWired, profileCallbacksWired;

        public static void TrimMemory() {
            NativeMemory.TrimOsOnly();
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

            if (!startHidden) {
                EnsureUiBuilt();
            }

            E.StateChanged += QueueRefresh;
            E.Toast += delegate(string m, bool err) { Dispatcher.BeginInvoke((Action)delegate { ShowToast(m, err); }); };
            E.AnyKeyEvent += delegate(uint id, uint data) { Dispatcher.BeginInvoke((Action)delegate { if (!E.Learning && uiBuilt) UpdateKeyStatus(); }); };
            sensors.Updated += delegate(SensorSnapshot snap) { Dispatcher.BeginInvoke((Action)delegate { OnSensors(snap); }); };

            SourceInitialized += OnSourceInit;
            Loaded += OnLoaded;
            Closing += delegate(object o, System.ComponentModel.CancelEventArgs ce) {
                if (!exiting && screenshotPath == null) { ce.Cancel = true; HideToTray(); }
            };
            StateChanged += delegate {
                if (WindowState == WindowState.Minimized) {
                    WindowState = WindowState.Normal;
                    HideToTray();
                }
            };
            IsVisibleChanged += delegate {
                windowVisible = IsVisible;
                if (CoreHost.Instance != null) CoreHost.Instance.SetUiVisible(IsVisible);
                PollRate();
                if (IsVisible) ReadHardwareAsync();
            };
            LocationChanged += delegate { if (IsVisible && WindowState == WindowState.Normal && Left > -30000 && !morphing) { E.S.WinX = (int)Left; E.S.WinY = (int)Top; } };
            KeyDown += delegate(object o, KeyEventArgs ke) { if (ke.Key == Key.Escape && !(Keyboard.FocusedElement is TextBox)) HideToTray(); };

            uiTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            uiTimer.Tick += delegate {
                ReadHardwareAsync();
                if (IsVisible && uiBuilt) {
                    UpdateFooter();
                    if (cur == Page.Fans) {
                        if (E.S.Fan == FanMode.Max) UpdateMaxBlock();
                        if (E.S.Fan == FanMode.Turbo6200) UpdateTurbo6200Block();
                    }
                }
            };
            PollRate();
            Refresh();
            if (!E.BiosOk && !E.Hw.IsDemo) ShowToast("BIOS interface unavailable: " + E.LastError, true);
            else if (E.LastError.Length > 0) ShowToast(E.LastError, true);
            QueryAutostartAsync();
            if (!E.Hw.IsDemo && E.S.UpdateOnLaunch) Slow(delegate { E.CheckForUpdate(false); });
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
            BuildLightBar();
            BuildRemap();
            BuildProfiles();
            BuildProcessPickerModal();
            BuildInput();
            BuildSettings();
            Wire();
            Position();
            GuardText();

            SetAccent(E.ModeIndex, false);
            SetAppIcon(E.ModeIndex);
            Navigate(Page.Home, false);
            root.Measure(new Size(Width, double.PositiveInfinity));
            if (pageHost.DesiredSize.Height > 100) Height = Math.Ceiling(38 + pageHost.DesiredSize.Height);
            pageHost.SizeChanged += delegate { Morph(true); };
            Refresh();
            OnSensors(sensors.Current);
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
        void InitSilkBackground() {
            // Silk Blend LinearGradientBrush runs cleanly in Ui.xaml without allocating/tiling a per-frame noise bitmap.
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
            txtEffectZones = F<TextBlock>("TxtEffectZones");
            btnFxUseSel = F<TextBlock>("BtnFxUseSel");
            btnFxAddSel = F<TextBlock>("BtnFxAddSel");
            btnFxExclSel = F<TextBlock>("BtnFxExclSel");
            btnFxAll = F<TextBlock>("BtnFxAll");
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
            tgAnimations = F<ToggleButton>("TgAnimations");
            tgDiskLogging = F<ToggleButton>("TgDiskLogging");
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
            tgOverlayAllStats = F<ToggleButton>("TgOverlayAllStats");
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
                Win32Hud.POINT p;
                Win32Hud.GetCursorPos(out p);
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
                    if ((!E.OnBattery || E.IsEme) && !E.GuardActive && !E.Emergency71Active && (E.S.Fan == FanMode.Auto || E.S.Fan == FanMode.Max)) { int f1 = E.S.Fan1, f2 = E.S.Fan2; E.S.Fan = FanMode.Manual; Bg(delegate { E.SetFan(FanMode.Manual, f1, f2, false); }); }
                    Navigate(Page.Fans, true);
                }
            };
            if (E.Light == null) lightRow.Visibility = Visibility.Collapsed;
            else {
                var layout = BuildLayout();
                kbdMini = new KeyboardView { UseKeyOverrides = E.Light.Kind == LightKind.PerKey, Interactive = false, Gap = 1.5, RowPitch = 9.5 }; kbdMini.SetLayout(layout); miniHost.Child = kbdMini;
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
                if ((E.OnBattery && !E.IsEme && m != FanMode.Auto) || E.GuardActive || E.Emergency71Active) {
                    RefreshFans(false);
                    ShowToast(E.GuardActive || E.Emergency71Active ? "Thermal protection is active" : "Fan control on battery requires Unleashed mode", false);
                    return;
                }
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
                if (E.OnBattery && !E.IsEme) { ShowToast("Fan control on battery requires Unleashed mode", false); return; }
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
                if (E.EffectiveFan != FanMode.Manual) return;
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
            fanPresetsSeg = new Seg(presetNames, null, presetLvls, Seg.Kind.Compact, 0);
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
                if (lvl == 0) {
                    // A preset click must also work when the sliders already read zero.
                    fanDebounce.Stop();
                    Bg(delegate { E.SetFan(FanMode.Manual, 0, 0, false); });
                    return;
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

            OnSwitch(tgHotkeys, delegate(bool on) {
                Bg(delegate { E.SetHotkeys(on); });
                if (CoreHost.Instance != null) { if (on) CoreHost.Instance.RegisterHotkeys(); else CoreHost.Instance.UnregisterHotkeys(); }
            });
            OnSwitch(tgEcoBattery, delegate(bool on) { Bg(delegate { E.SetEcoOnBattery(on); }); });
            OnSwitch(tgSyncPower, delegate(bool on) { Bg(delegate { E.SetSyncWinPower(on); }); });
            OnSwitch(tgAnimations, delegate(bool on) { Bg(delegate { E.SetReduceAnimations(on); }); });
            OnSwitch(tgDiskLogging, delegate(bool on) { Bg(delegate { E.SetDiskLogging(on); }); });
            OnSwitch(tgLowHzBattery, delegate(bool on) { Bg(delegate { E.SetLowHzOnBattery(on); }); });
            OnSwitch(tgTrayTemp, delegate(bool on) {
                Bg(delegate { E.SetTrayTemp(on); });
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
            OnSwitch(tgOverlayAllStats, b => {
                E.S.OverlayAllStats = b;
                E.S.Save();
                UpdateOverlay();
                if (b && string.IsNullOrEmpty(E.S.OverlayProfiles)) new OverlayDesigner(this, E.S, UpdateOverlay).ShowDialog();
            });
            F<Button>("BtnOverlayDesigner").Click += delegate { new OverlayDesigner(this, E.S, UpdateOverlay).ShowDialog(); };

            // The right-hand link is whatever is left to say: the changelog once the title is doing the
            // installing, the release page while there is only news of a build, and the check itself otherwise.
            btnUpdate.MouseLeftButtonUp += delegate {
                if (E.Staged != null) { OpenReleases(); return; }
                if (E.UpdateAvailable) {
                    txtUpdate.Text = "downloading…";
                    Slow(delegate {
                        string err;
                        bool ok = E.DownloadAndStageUpdate(out err);
                        Dispatcher.BeginInvoke((Action)delegate {
                            if (!ok) {
                                ShowToast((string.IsNullOrEmpty(err) ? "Auto-update unavailable" : err) + " — opening Releases page", true);
                                OpenReleases();
                            } else if (E.Staged != null) {
                                ShowToast("Update " + E.Staged + " ready — click Restart " + Program.DisplayName + " to install", false);
                            }
                        });
                    });
                    return;
                }
                txtUpdate.Text = "checking…"; Slow(delegate { E.CheckForUpdate(true); });
            };
            updateText.MouseLeftButtonUp += delegate { if (E.Staged != null) DoUpdate(); };
            btnDiag.MouseLeftButtonUp += delegate { ShowDiagnosis(); };
            btnSupport.MouseLeftButtonUp += delegate {
                if (MessageBox.Show(this, "This detailed report may include device identifiers and application logs. It saves a file, copies to the clipboard and opens a prefilled GitHub page. For a filtered local report, cancel and select Diagnose My Laptop. Continue?",
                    "Report Issue", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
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
            var txtAboutVer = F<TextBlock>("TxtAboutVersion");
            if (txtAboutVer != null) txtAboutVer.Text = "Version " + Program.Version;
            var btnAboutGitHub = F<TextBlock>("BtnAboutGitHub");
            if (btnAboutGitHub != null) btnAboutGitHub.MouseLeftButtonUp += delegate { try { Process.Start(new ProcessStartInfo("https://github.com/" + Update.Repo) { UseShellExecute = true }); } catch { } };
            var btnAboutIssue = F<TextBlock>("BtnAboutIssue");
            if (btnAboutIssue != null) btnAboutIssue.MouseLeftButtonUp += delegate { try { Process.Start(new ProcessStartInfo("https://github.com/" + Update.Repo + "/issues") { UseShellExecute = true }); } catch { } };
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
        void SetAppIcon(int mode) {
            try {
                if (appIcons[mode] == null) {
                    IntPtr h = IconMark.MakeHicon(IconMark.ModeColors[mode], 64);
                    try { appIcons[mode] = Imaging.CreateBitmapSourceFromHIcon(h, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); }
                    finally { DestroyIcon(h); }
                }
                Icon = appIcons[mode];
            } catch { }
        }
        public static SD.Bitmap DrawMark(SD.Color c, int size) { return IconMark.DrawMark(c, size, null); }
        public static SD.Bitmap DrawMark(SD.Color c, int size, string label) { return IconMark.DrawMark(c, size, label); }
        public static void WriteIco(string path, Color c) { IconMark.WriteIco(path, SD.Color.FromArgb(c.R, c.G, c.B)); }
        /// <summary>Write a graphics mode and offer the restart it needs; shared by the Settings page and the tray.</summary>
        void SwitchGraphics(int m) {
            if (CoreHost.Instance != null) CoreHost.Instance.SwitchGraphicsNative(m);
            else E.SetGpuMode(m);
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
            if (CoreHost.Instance != null) CoreHost.Instance.SetPanelTelemetry(p == Page.Home, p == Page.Home || p == Page.Fans);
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
            if (pageHost == null || dragging || double.IsNaN(pageHost.Width) || pageHost.Width <= 0) return;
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
            var page = pages != null ? pages[(int)cur] : null;
            if (page == null || pageHost == null || double.IsNaN(pageHost.Width) || pageHost.Width <= 0) return 0;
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
            kbdBig = new KeyboardView { UseKeyOverrides = E.Light.Kind == LightKind.PerKey, Interactive = true, Gap = 5, RowPitch = 39 }; kbdBig.SetLayout(layout); kbdHost.Child = kbdBig;
            kbdBig.KeyClicked += delegate(KeyDef k) {
                if (k == null) return;
                if (kbdSubTabsSeg != null && kbdSubTabsSeg.Selected == 2) {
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
            kbdModes = new LinkSeg(new[] { "Off", "Static", "Breathe", "Cycle", "Wave", "Screen", "Windows", "Custom" }, 16, 13.5, 4, new[] { null, null, "Chosen zones pulse their colour", "Chosen zones cycle through the spectrum together", "Spectrum travels across active zones", "Samples live screen colours in real time", "Hand the keyboard to Windows Dynamic Lighting", "Layer effects with separate palettes and zones" });
            F<Border>("KbdModeHost").Child = kbdModes;
            if (E.Light.Inert)
                for (int i = 1; i <= 5; i++) kbdModes.SetEnabled(i, false, "This keyboard offers no lighting interface OMI can drive; see the note below");
            kbdModes.Picked += delegate(int i) {
                int m = Choice.LightMode(i), fx = i == 7 ? 5 : Choice.LightEffect(i);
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
            colorDebounce.Tick += delegate {
                colorDebounce.Stop();
                Bg(delegate { E.SendKeyboardLighting(false); });
            };
            F<Button>("BtnApplyKeyboard").Click += delegate {
                colorDebounce.Stop();
                int levelNow = levelDebounce.IsEnabled ? (int)slLevel.Value : -1;
                int speedNow = speedDebounce.IsEnabled ? (int)slSpeed.Value : -1;
                levelDebounce.Stop();
                speedDebounce.Stop();
                Bg(delegate { E.SendKeyboardLighting(true, levelNow, speedNow); });
            };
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
                var lvBrush = v > 100 ? (Brush)Ui.WarnBrush : (Brush)FindResource("Hex");
                txtLevel.Foreground = lvBrush;
                txtLevel2.Foreground = lvBrush;
                if (kbdBig != null) { kbdBig.Level = kbdMini.Level = CustomLighting ? 1 : v / 100.0; kbdBig.Repaint(); kbdMini.Repaint(); }   // the drawing dims/boosts with the slider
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
            btnFxUseSel.MouseLeftButtonUp += delegate {
                int[] sel = SelectedZones();
                if (sel.Length == 0) { ShowToast("Click keys or zones on the keyboard map first", true); return; }
                ApplyKbdEffectMask(sel);
            };
            btnFxAddSel.MouseLeftButtonUp += delegate {
                int[] sel = SelectedZones();
                if (sel.Length == 0) { ShowToast("Click keys or zones on the keyboard map first", true); return; }
                int[] curMask = EditorZones();
                if (curMask == null) { ShowToast("All zones are already in this effect — use Only selected or - Exclude", false); return; }
                ApplyKbdEffectMask(UnionIndices(curMask, sel));
            };
            btnFxExclSel.MouseLeftButtonUp += delegate {
                int[] sel = SelectedZones();
                if (sel.Length == 0) { ShowToast("Click keys or zones on the keyboard map first", true); return; }
                int total = E.Light != null ? E.Light.Zones : 4;
                int[] rem = ExcludeIndices(EditorZones(), sel, total);
                if (rem.Length == 0) { ShowToast("At least one zone must stay active in the effect", true); return; }
                ApplyKbdEffectMask(rem);
            };
            btnFxAll.MouseLeftButtonUp += delegate { ApplyKbdEffectMask(null); };
            // the drawings show the frames the keyboard actually received; the Home glyph only while the pointer is over the row
            if (!frameCallbackWired) {
                frameCallbackWired = true;
                E.FrameChanged += delegate(Rgb[] f) { if (uiBuilt && IsVisible) Dispatcher.BeginInvoke((Action)delegate { if (uiBuilt) OnFrame(f); }); };
                E.BarFrameChanged += delegate(Rgb[] f) { if (uiBuilt && IsVisible) Dispatcher.BeginInvoke((Action)delegate { if (uiBuilt) OnBarFrame(f); }); };
            }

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
            if (CustomLighting) primaryColor = "#" + CurrentLayer.Colors[colorIndex].Hex;
            else if (E.LightColors != null && E.LightColors.Length > 0) {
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
                Layers = E.S.LightEffect == 5 ? E.S.LightLayers : "",
                EffectZones = E.S.LightEffectZones,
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
            if (p.Effect == 5) E.S.LightLayers = string.IsNullOrEmpty(p.Layers) ? LightLayer.Default : p.Layers;
            E.S.LightEffect = p.Effect;
            E.S.LightSpeed = p.Speed;
            E.S.LightLevel = p.Level;
            E.S.LightEffectZones = p.EffectZones ?? "";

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
                if (p.Mode == 1 && p.Effect != 5 && E.Light != null && E.LightColors != null) {
                    for (int z = 0; z < E.LightColors.Length; z++) {
                        E.SetLightColor(new[] { z }, E.LightColors[z]);
                    }
                }
                int kZones = E.Light != null ? E.Light.Zones : 4;
                E.SetLightEffectZones(Engine.ParseZoneIndices(p.EffectZones, kZones));
                E.S.Save();
            });

            RenderLightPresets();
            ShowToast("Applied lighting preset: " + p.Name, false);
        }

        static readonly Brush PresetActiveBg = Ui.Brush("#2A2622"), PresetIdleBg = Ui.Brush("#161412"),
            PresetIdleBorder = Ui.Brush("#332E29"), PresetHoverBorder = Ui.Brush("#554F49"),
            PresetTextFg = Ui.Brush("#DDD"), PresetTagFg = Ui.Brush("#888"), PresetDelFg = Ui.Brush("#777");

        Border MakePresetChip(LightPreset preset, bool isCurrent, Action onApply, Action onDelete) {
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
            try { dotColor = (Color)ColorConverter.ConvertFromString(preset.PreviewHex); } catch { dotColor = Color.FromRgb(0, 229, 255); }
            var dotBrush = new SolidColorBrush(dotColor);
            dotBrush.Freeze();
            stack.Children.Add(new Border { Width = 11, Height = 11, CornerRadius = new CornerRadius(5.5), Background = dotBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) });
            stack.Children.Add(new TextBlock { Text = preset.Name, FontSize = 11.5, FontWeight = isCurrent ? FontWeights.SemiBold : FontWeights.Normal, Foreground = isCurrent ? Brushes.White : PresetTextFg, VerticalAlignment = VerticalAlignment.Center });
            if (preset.Effect != 0 && preset.Mode == 1) {
                string fx = preset.Effect == 1 ? "Breathe" : preset.Effect == 2 ? "Cycle" : preset.Effect == 3 ? "Wave" : preset.Effect == 5 ? "Custom" : "Screen";
                stack.Children.Add(new TextBlock { Text = " \u00b7 " + fx, FontSize = 10, Foreground = PresetTagFg, VerticalAlignment = VerticalAlignment.Center });
            } else if (preset.Mode == 0) {
                stack.Children.Add(new TextBlock { Text = " \u00b7 Off", FontSize = 10, Foreground = PresetTagFg, VerticalAlignment = VerticalAlignment.Center });
            }
            if (!preset.IsBuiltIn && onDelete != null) {
                var btnDel = new TextBlock { Text = " \u00d7", FontSize = 13, Foreground = PresetDelFg, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, -1, 0, 0), Cursor = Cursors.Hand, ToolTip = "Delete preset" };
                btnDel.MouseEnter += delegate { btnDel.Foreground = Brushes.Red; };
                btnDel.MouseLeave += delegate { btnDel.Foreground = PresetDelFg; };
                btnDel.MouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e) { e.Handled = true; onDelete(); };
                stack.Children.Add(btnDel);
            }
            chip.Child = stack;
            chip.MouseEnter += delegate { if (!isCurrent) chip.BorderBrush = PresetHoverBorder; };
            chip.MouseLeave += delegate { if (!isCurrent) chip.BorderBrush = PresetIdleBorder; };
            chip.MouseLeftButtonUp += delegate { onApply(); };
            return chip;
        }

        void RenderLightPresets() {
            if (pnlLightPresets == null) return;
            pnlLightPresets.Children.Clear();
            foreach (var p in lightPresets) {
                var preset = p;
                bool isCurrent = (E.S.Light == preset.Mode && E.S.LightEffect == preset.Effect);
                if (preset.Mode == 1 && preset.Effect == 0 && !string.IsNullOrEmpty(preset.Colors) && !string.IsNullOrEmpty(E.S.LightColors)) {
                    isCurrent = isCurrent && string.Equals(preset.Colors, E.S.LightColors, StringComparison.OrdinalIgnoreCase);
                } else if (preset.Mode == 1 && preset.Effect == 5) {
                    isCurrent = isCurrent && preset.Layers == E.S.LightLayers && preset.Speed == E.S.LightSpeed && preset.Level == E.S.LightLevel;
                } else if (preset.Mode == 1 && preset.Effect != 0) {
                    isCurrent = isCurrent && string.Equals(preset.EffectZones ?? "", E.S.LightEffectZones ?? "", StringComparison.OrdinalIgnoreCase);
                }
                pnlLightPresets.Children.Add(MakePresetChip(preset, isCurrent, delegate { ApplyLightPreset(preset); }, delegate { DeleteLightPreset(preset); }));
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
        List<LightLayer> editLayers;
        int layerIndex, colorIndex;
        string drawnLayers;
        bool CustomLighting { get { return E.S.Light == 1 && E.S.LightEffect == 5 && editLayers != null; } }
        LightLayer CurrentLayer { get { return editLayers[layerIndex]; } }
        int[] EditorZones() { return CustomLighting ? CurrentLayer.Zones : E.GetLightEffectZones(); }
        Button LayerButton(Panel row, string title, Action click, bool selected = false) {
            var b = new Button { Style = (Style)FindResource("LayerButton"), Content = title,
                Background = selected ? Ui.CardSurface : Ui.Sunken, BorderBrush = selected ? Ui.Accent : Ui.Line,
                Foreground = selected ? Ui.TextHi : Ui.SegText };
            b.Click += delegate { click(); };
            row.Children.Add(b);
            return b;
        }
        void EditLayer(bool save) {
            if (save) {
                E.S.LightLayers = LightLayer.Write(editLayers, E.Light.Zones);
                colorDebounce.Stop();
                colorDebounce.Start();
                RenderLightPresets();
            }
            drawnLayers = null;
            ApplyEditorState();
        }
        void MoveLayerColor(int delta) {
            var l = CurrentLayer;
            int dest = colorIndex + delta;
            var c = l.Colors[colorIndex];
            bool on = l.Enabled[colorIndex];
            l.Colors.RemoveAt(colorIndex); l.Enabled.RemoveAt(colorIndex);
            l.Colors.Insert(dest, c); l.Enabled.Insert(dest, on);
            colorIndex = dest;
            EditLayer(true);
        }
        void DrawLayerEditor(bool show) {
            var host = F<StackPanel>("LayerEditor");
            host.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (!show) {
                if (editLayers != null) { editLayers = null; drawnLayers = null; SyncPickerFromSelection(); }
                return;
            }
            if (editLayers != null && drawnLayers == E.S.LightLayers) return;
            drawnLayers = E.S.LightLayers;
            if (editLayers == null && E.LastCustomFrame != null) {
                kbdBig.SetColors(E.LastCustomFrame, false);
                kbdMini.SetColors(E.LastCustomFrame, false);
            }
            editLayers = LightLayer.Read(drawnLayers, E.Light.Zones);
            layerIndex = Math.Min(layerIndex, editLayers.Count - 1);
            var l = CurrentLayer;
            colorIndex = Math.Min(colorIndex, l.Colors.Count - 1);
            var tabs = F<WrapPanel>("LayerTabs");
            var opts = F<WrapPanel>("LayerOptions");
            var palette = F<WrapPanel>("LayerPalette");
            var colors = F<WrapPanel>("LayerColors");
            tabs.Children.Clear(); opts.Children.Clear(); palette.Children.Clear(); colors.Children.Clear();
            string[] names = { "Solid", "Breathe", "Cycle", "Wave" };
            for (int i = 0; i < editLayers.Count; i++) {
                int index = i;
                var layer = editLayers[i];
                LayerButton(tabs, (i+1) + " · " + names[layer.Effect] + (layer.Muted ? " (off)" : ""),
                    delegate { layerIndex = index; colorIndex = 0; EditLayer(false); }, i == layerIndex)
                    .ToolTip = layer.Zones != null && layer.Zones.Length == 0 ? "No matching zones" : FormatKbdMaskSummary(layer.Zones);
            }
            if (editLayers.Count < LightLayer.MaxLayers) {
                LayerButton(tabs, "+ Layer", delegate {
                    var next = LightLayer.Read("1:3:50:0::00DFFF,AB52FF", E.Light.Zones)[0];
                    var sel = SelectedZones();
                    if (sel.Length > 0 && sel.Length < E.Light.Zones) next.Zones = sel;
                    editLayers.Add(next); layerIndex = editLayers.Count - 1; colorIndex = 0;
                    EditLayer(true);
                }).ToolTip = "Add a breathing layer on selected zones, or all zones if none are selected";
            }
            LayerButton(tabs, l.Muted ? "Enable" : "Mute", delegate { l.Muted = !l.Muted; EditLayer(true); });
            if (layerIndex > 0) LayerButton(tabs, "Earlier", delegate { editLayers.RemoveAt(layerIndex); editLayers.Insert(--layerIndex, l); EditLayer(true); });
            if (layerIndex+1 < editLayers.Count) LayerButton(tabs, "Later", delegate { editLayers.RemoveAt(layerIndex); editLayers.Insert(++layerIndex, l); EditLayer(true); });
            if (editLayers.Count > 1) LayerButton(tabs, "Remove layer", delegate { editLayers.RemoveAt(layerIndex); colorIndex = 0; EditLayer(true); });
            for (int i = 0; i < names.Length; i++) {
                int effect = i;
                LayerButton(opts, names[i], delegate { l.Effect = effect; EditLayer(true); }, i == l.Effect);
            }
            if (l.Effect != 0) {
                LayerButton(opts, l.Fade ? "Fade" : "Steps", delegate { l.Fade = !l.Fade; EditLayer(true); }, l.Fade)
                    .ToolTip = "Steps uses only enabled swatches. Fade blends between them.";
                LayerButton(opts, l.Reverse ? "Reverse" : "Forward", delegate { l.Reverse = !l.Reverse; EditLayer(true); });
                LayerButton(opts, "Rate " + l.Speed + "/5", delegate { l.Speed = l.Speed % 5 + 1; EditLayer(true); })
                    .ToolTip = "Layer rate, multiplied by the main speed slider";
            }
            LayerButton(opts, "Mix " + l.Strength + "%", delegate { l.Strength = l.Strength == 100 ? 10 : Math.Min(100, l.Strength+10); EditLayer(true); })
                .ToolTip = "Later layers blend over earlier ones. 100% replaces the underlying colour.";
            for (int i = 0; i < l.Colors.Count; i++) {
                int index = i;
                var b = LayerButton(palette, "", delegate { colorIndex = index; EditLayer(false); }, i == colorIndex);
                b.Padding = new Thickness(3);
                b.ToolTip = "#" + l.Colors[i].Hex + (l.Enabled[i] ? "" : " · excluded");
                b.Content = new Border { Background = Ui.Brush(l.Colors[i]), CornerRadius = new CornerRadius(4),
                    Width = 24, Height = 21, Opacity = l.Enabled[i] ? 1 : 0.45,
                    Child = l.Enabled[i] ? null : new TextBlock { Text = "×", Foreground = Brushes.White, Background = Ui.Sunken, TextAlignment = TextAlignment.Center } };
            }
            if (l.Colors.Count < LightLayer.MaxColors)
                LayerButton(colors, "+ Color", delegate { l.Colors.Add(curColor); l.Enabled.Add(true); colorIndex = l.Colors.Count-1; EditLayer(true); });
            LayerButton(colors, "Only this", delegate {
                for (int i=0; i<l.Enabled.Count; i++) l.Enabled[i] = i == colorIndex;
                EditLayer(true);
            }).ToolTip = "Keep just this swatch enabled, then add or include more colors";
            if (l.Enabled.Contains(false)) LayerButton(colors, "All colors", delegate {
                for (int i=0; i<l.Enabled.Count; i++) l.Enabled[i] = true;
                EditLayer(true);
            });
            LayerButton(colors, l.Enabled[colorIndex] ? "Exclude color" : "Include color", delegate {
                if (l.Enabled[colorIndex] && l.Enabled.FindAll(x => x).Count == 1) { ShowToast("Keep one color enabled or mute the layer", true); return; }
                l.Enabled[colorIndex] = !l.Enabled[colorIndex]; EditLayer(true);
            });
            if (colorIndex > 0) LayerButton(colors, "← Move", delegate { MoveLayerColor(-1); });
            if (colorIndex+1 < l.Colors.Count) LayerButton(colors, "Move →", delegate { MoveLayerColor(1); });
            if (l.Colors.Count > 1) LayerButton(colors, "Delete color", delegate {
                l.Colors.RemoveAt(colorIndex); l.Enabled.RemoveAt(colorIndex);
                if (!l.Enabled.Contains(true)) l.Enabled[0] = true;
                EditLayer(true);
            });
            LayerButton(colors, "Spectrum", delegate {
                var spectrum = LightLayer.Read(LightLayer.Default, E.Light.Zones)[0];
                l.Colors.Clear(); l.Enabled.Clear(); l.Colors.AddRange(spectrum.Colors); l.Enabled.AddRange(spectrum.Enabled);
                colorIndex = 0; EditLayer(true);
            }).ToolTip = "Replace this palette with the 12 default colors";
            F<TextBlock>("LayerHint").Text = "Edit the selected swatch above with the picker or hex field. " +
                (l.Effect == 0 ? "Solid uses the first enabled color." : "Select keys on the map, then choose Only selected below.");
            SyncPickerFromSelection();
        }
        void Paint(Rgb c, bool fromHex) {
            if (CustomLighting) {
                CurrentLayer.Colors[colorIndex] = c;
                EditLayer(true);
                return;
            }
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
            if (CustomLighting) return true;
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
            if (CustomLighting) { curColor = CurrentLayer.Colors[colorIndex]; SyncSwatch(false); return; }
            int[] z = SelectedZones();
            if (z.Length > 0 && E.LightColors.Length > z[0]) curColor = E.LightColors[z[0]];
            SyncSwatch(false);
        }
        void OnFrame(Rgb[] f) {
            if (kbdMini == null) return;
            if (CustomLighting) {
                kbdBig.SetColors(f, false);
                kbdMini.SetColors(f, false);
                return;
            }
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
            var biosL = E.Light as BiosLighting;
            bool whiteOnly = biosL != null && biosL.WhiteOnly;
            if (inert) m = S.Light == 2 ? 2 : 0;
            F<Button>("BtnApplyKeyboard").IsEnabled = !inert && m != 2;
            bool lit = m == 1, pick = lit, effect = lit && fx != 0;
            kbdModes.SetEnabled(3, !inert && !whiteOnly, whiteOnly ? "White-only backlight has no colour channels" : null);
            kbdModes.SetEnabled(4, !inert && !whiteOnly, whiteOnly ? "White-only backlight has no colour channels" : null);
            kbdModes.SetEnabled(5, !inert && !whiteOnly, whiteOnly ? "White-only backlight has no colour channels" : null);
            kbdModes.SetEnabled(7, !inert && !whiteOnly, "Custom requires controllable RGB lighting");
            DrawLayerEditor(lit && fx == 5 && !inert && !whiteOnly);
            kbdModes.Select(lit && fx == 5 ? 7 : Choice.OfLight(m, fx), IsVisible && cur == Page.Keyboard);
            selectRow.Visibility = pick && !whiteOnly ? Visibility.Visible : Visibility.Collapsed;
            colorEditor.Visibility = pick ? Visibility.Visible : Visibility.Collapsed;
            hueBar.Visibility = shadeBar.Visibility = whiteOnly ? Visibility.Collapsed : Visibility.Visible;
            txtHex.IsEnabled = !whiteOnly;
            // Breathe combines static colours and animation; Cycle/Wave allow painting static colours for any excluded zones.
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
            kbdBig.Selectable = pick && !whiteOnly;
            kbdBig.Off = m == 0;
            kbdBig.WindowsOwned = m == 2;
            kbdBig.Smooth = effect;
            kbdMini.Off = m == 0;
            kbdMini.WindowsOwned = m == 2;
            kbdMini.Smooth = effect;
            kbdBig.Level = kbdMini.Level = CustomLighting ? 1 : S.LightLevel / 100.0;
            int[] kMask = EditorZones();
            kbdBig.EffectZones.Clear();
            kbdMini.EffectZones.Clear();
            if (CustomLighting) {
                for (int z = 0; z < E.Light.Zones; z++) { kbdBig.EffectZones.Add(z); kbdMini.EffectZones.Add(z); }
            } else if (kMask != null) foreach (int z in kMask) { kbdBig.EffectZones.Add(z); kbdMini.EffectZones.Add(z); }
            string kMaskText = FormatKbdMaskSummary(kMask);
            if (txtEffectZones != null) txtEffectZones.Text = kMaskText;
            if (btnFxAll != null) btnFxAll.Visibility = kMask != null ? Visibility.Visible : Visibility.Collapsed;
            if (!pick) { kbdBig.Selected.Clear(); kbdBig.Hover.Clear(); }
            if (!CustomLighting && lit && effect && kMask != null) kbdBig.SetColors(E.LightColors, false);
            string fxName = new[] { "static", "breathe", "cycle", "wave", "screen", "custom" }[Math.Max(0, Math.Min(5, fx))];
            txtKbdStatus.Text = inert && m != 2 ? "per-key · no interface we can drive" : m == 2 ? "windows lighting" : m == 0 ? "backlight off" : E.Light.Describe + " · " + fxName + (effect && kMask != null ? " · " + kMaskText.ToLowerInvariant() : "");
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
                var lvBrush = S.LightLevel > 100 ? (Brush)Ui.WarnBrush : (Brush)FindResource("Hex");
                txtLevel.Foreground = lvBrush;
                txtLevel2.Foreground = lvBrush;
                slSpeed.Value = S.LightSpeed;
                txtSpeed.Text = S.LightSpeed.ToString(CultureInfo.InvariantCulture);
            } finally { syncing = was; }
            if (cur != Page.Keyboard) SyncPickerFromSelection();
            string fxName = new[] { "Static", "Breathe", "Cycle", "Wave", "Screen", "Custom" }[Math.Max(0, Math.Min(5, S.LightEffect))];
            txtLightSub.Text = S.Light == 2 ? "Windows Dynamic Lighting" : S.Light == 0 ? "Off" : fxName + " · " + E.Light.Describe;
        }

        // ---------- fans page ----------
        void RefreshFans(bool animate) {
            var S = E.S;
            FanMode f = E.EffectiveFan;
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
            string stopStatus = E.FanStopStatus();
            if (stopStatus.Length > 0) {
                txtFanApplied.Text = stopStatus;
                txtFanRight.Visibility = Visibility.Collapsed;
                return;
            }
            if (S.Fan == FanMode.Max) {
                txtFanApplied.Text = "Loud" + (ShowChassis(lastBiosTemp) ? " · ambient " + lastBiosTemp + "°" : "");
                txtFanRight.Text = "Ctrl+Alt+M toggles";
            } else if (S.Fan == FanMode.Turbo6200) {
                txtFanApplied.Text = "Heat Wipe (6,200 RPM)" + (ShowChassis(lastBiosTemp) ? " · ambient " + lastBiosTemp + "°" : "");
                txtFanRight.Text = "In-app dedicated thermal wipe mode";
            } else {
                txtFanApplied.Text = E.GuardActive || E.Emergency71Active ? "Thermal guard: max fan until cool" : E.EffectiveFan != S.Fan ? "Auto on battery · Manual saved for AC" : "Applied to " + E.ModeName;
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
            string rpm = Level(lastFans[0]) + " / " + (E.FanCount == 1 || lastFans[1] < 0 ? "--" : E.Rpm(lastFans[1]));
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

        // ---------- light bar (OMEN MAX / HID chassis bar) ----------
        void BuildLightBar() {
            kbdBarPanel = F<FrameworkElement>("KbdBarPanel");
            barViewHost = F<Border>("BarViewHost");
            barHexChip = F<Border>("BarHexChip");
            txtBarStatus = F<TextBlock>("TxtBarStatus");
            txtBarSel = F<TextBlock>("TxtBarSel");
            txtBarSpeed = F<TextBlock>("TxtBarSpeed");
            txtBarLevel = F<TextBlock>("TxtBarLevel");
            txtBarLevel2 = F<TextBlock>("TxtBarLevel2");
            txtBarInfo = F<TextBlock>("TxtBarInfo");
            btnBarWinLighting = F<TextBlock>("BtnBarWinLighting");
            btnSyncBarKbd = F<TextBlock>("BtnSyncBarKbd");
            btnBarGrad = F<TextBlock>("BtnBarGrad");
            txtBarEffectZones = F<TextBlock>("TxtBarEffectZones");
            btnBarFxUseSel = F<TextBlock>("BtnBarFxUseSel");
            btnBarFxAddSel = F<TextBlock>("BtnBarFxAddSel");
            btnBarFxExclSel = F<TextBlock>("BtnBarFxExclSel");
            btnBarFxAll = F<TextBlock>("BtnBarFxAll");
            barSelectRow = F<FrameworkElement>("BarSelectRow");
            barColorEditor = F<FrameworkElement>("BarColorEditor");
            barEffectEditor = F<FrameworkElement>("BarEffectEditor");
            barInfo = F<FrameworkElement>("BarInfo");
            barLevelInline = F<FrameworkElement>("BarLevelInline");
            slBarSpeed = F<Slider>("SlBarSpeed");
            slBarLevel = F<Slider>("SlBarLevel");
            slBarLevel2 = F<Slider>("SlBarLevel2");
            txtBarHex = F<TextBox>("TxtBarHex");
            btnSaveBarPreset = F<Border>("BtnSaveBarPreset");
            pnlSaveBarForm = F<Border>("PnlSaveBarForm");
            btnConfirmSaveBar = F<Border>("BtnConfirmSaveBar");
            btnCancelSaveBar = F<Border>("BtnCancelSaveBar");
            txtBarPresetName = F<TextBox>("TxtBarPresetName");
            pnlBarPresets = F<WrapPanel>("PnlBarPresets");

            int segCount = E.LightBar != null ? Math.Max(1, E.LightBar.Zones) : 12;
            lightBarView = new LightBarView { Count = segCount, Selectable = E.LightBar != null };
            barViewHost.Child = lightBarView;
            lightBarView.SegmentClicked += delegate(int idx) {
                bool add = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
                if (!add) lightBarView.Selected.Clear();
                foreach (int sIdx in BarGroup(idx, segCount)) lightBarView.Selected.Add(sIdx);
                lightBarView.Repaint();
                UpdateBarSelectionText(segCount);
                if (E.BarColors != null && idx < E.BarColors.Length) { barCurColor = E.BarColors[idx]; SyncBarSwatch(false); }
            };

            barModes = new LinkSeg(Choice.Light, 22, 13.5, 4, new[] { null, null, "Light bar pulses", "Selected or all LEDs cycle spectrum", "Spectrum wave across active LEDs", "Samples live screen colours across the bar", "Hand light bar to Windows Dynamic Lighting" });
            F<Border>("BarModeHost").Child = barModes;
            if (E.LightBar == null) {
                for (int i = 0; i <= 5; i++) barModes.SetEnabled(i, false, "No programmable HID chassis light bar detected on this laptop");
                if (!WinLighting.PresentBar && !E.Hw.IsDemo) barModes.SetEnabled(6, false, "No Dynamic Lighting light bar found");
            }
            barModes.Picked += delegate(int i) {
                int m = Choice.LightMode(i), fx = Choice.LightEffect(i);
                E.S.BarLight = m;
                E.S.BarEffect = fx;
                ApplyBarEditorState();
                Bg(delegate { E.SetBarLight(m, fx, false); });
            };

            barGranSeg = new Seg(new[] { "All", "Left", "Center", "Right", "LED" }, null, null, Seg.Kind.Row);
            F<Border>("BarGranHost").Child = barGranSeg;
            for (int i = 0; i < 5; i++) barGranSeg.SetEnabled(i, true);
            barGran = "All";
            barGranSeg.Select(0, false);
            barGranSeg.Picked += delegate(int i) {
                barGran = new[] { "All", "Left", "Center", "Right", "LED" }[i];
                lightBarView.Selected.Clear();
                if (i >= 1 && i <= 3) foreach (int sIdx in BarGroup(0, segCount)) lightBarView.Selected.Add(sIdx);
                lightBarView.Repaint();
                UpdateBarSelectionText(segCount);
            };

            btnSyncBarKbd.MouseLeftButtonUp += delegate {
                if (E.LightBar == null) { ShowToast("No programmable light bar detected", true); return; }
                Bg(delegate { E.SyncBarWithKeyboard(); });
                ShowToast("Light bar synced with keyboard colors", false);
            };
            btnBarGrad.MouseLeftButtonUp += delegate {
                if (E.LightBar == null) { ShowToast("No programmable light bar detected", true); return; }
                Rgb left = (E.BarColors != null && E.BarColors.Length > 0) ? E.BarColors[0] : barCurColor;
                Rgb right = barCurColor;
                if (left.R == right.R && left.G == right.G && left.B == right.B) right = Rgb.FromHue((left.Hue + 120) % 360);
                Bg(delegate { E.SetBarGradient(left, right); });
                ShowToast("Applied smooth left-to-right gradient", false);
            };
            btnBarFxUseSel.MouseLeftButtonUp += delegate {
                int[] sel = BarMaskSelection(segCount);
                if (sel.Length == 0) { ShowToast("Select light bar LEDs or Left / Center / Right first", true); return; }
                ApplyBarEffectMask(sel, segCount);
            };
            btnBarFxAddSel.MouseLeftButtonUp += delegate {
                int[] sel = BarMaskSelection(segCount);
                if (sel.Length == 0) { ShowToast("Select light bar LEDs or Left / Center / Right first", true); return; }
                int[] curMask = E.GetBarEffectZones();
                if (curMask == null) { ShowToast("All LEDs are already in this effect — use Only selected or - Exclude", false); return; }
                ApplyBarEffectMask(UnionIndices(curMask, sel), segCount);
            };
            btnBarFxExclSel.MouseLeftButtonUp += delegate {
                int[] sel = BarMaskSelection(segCount);
                if (sel.Length == 0) { ShowToast("Select light bar LEDs or Left / Center / Right first", true); return; }
                int[] rem = ExcludeIndices(E.GetBarEffectZones(), sel, segCount);
                if (rem.Length == 0) { ShowToast("At least one LED must stay active in the effect", true); return; }
                ApplyBarEffectMask(rem, segCount);
            };
            btnBarFxAll.MouseLeftButtonUp += delegate { ApplyBarEffectMask(null, segCount); };

            barHueBar = new StripPicker { Cells = 36 }; F<Border>("BarHueHost").Child = barHueBar;
            barShadeBar = new StripPicker { Cells = 30, Shade = true }; F<Border>("BarShadeHost").Child = barShadeBar;
            barHueBar.Picked += delegate(Rgb c) { PaintBar(c, false); };
            barShadeBar.Picked += delegate(Rgb c) { PaintBar(c, false); };

            barColorDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            barColorDebounce.Tick += delegate {
                barColorDebounce.Stop();
                Rgb v = barCurColor;
                int[] segs = SelectedBarSegments(segCount);
                Bg(delegate { E.SetBarColor(segs, v); });
            };
            txtBarHex.TextChanged += delegate {
                if (syncing) return;
                string t = txtBarHex.Text.Trim().TrimStart('#');
                Rgb c;
                if (t.Length == 6 && Rgb.TryParse(t, out c)) { barHexTyping = true; PaintBar(c, true); barHexTyping = false; }
            };

            barLevelDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            barLevelDebounce.Tick += delegate { barLevelDebounce.Stop(); int lv = (int)slBarLevel.Value; Bg(delegate { E.SetBarLevel(lv); }); };
            RoutedPropertyChangedEventHandler<double> barLv = delegate(object o, RoutedPropertyChangedEventArgs<double> ev) {
                bool was = syncing;
                if (!was) { syncing = true; try { if (ReferenceEquals(o, slBarLevel)) slBarLevel2.Value = slBarLevel.Value; else slBarLevel.Value = slBarLevel2.Value; } finally { syncing = false; } }
                int v = (int)slBarLevel.Value;
                txtBarLevel.Text = v + "%";
                txtBarLevel2.Text = v + "%";
                var blvBrush = v > 100 ? (Brush)Ui.WarnBrush : (Brush)FindResource("Hex");
                txtBarLevel.Foreground = blvBrush;
                txtBarLevel2.Foreground = blvBrush;
                if (lightBarView != null) { lightBarView.Level = v / 100.0; lightBarView.Repaint(); }
                if (!was) { barLevelDebounce.Stop(); barLevelDebounce.Start(); }
            };
            slBarLevel.ValueChanged += barLv;
            slBarLevel2.ValueChanged += barLv;

            barSpeedDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            barSpeedDebounce.Tick += delegate { barSpeedDebounce.Stop(); int sp = (int)slBarSpeed.Value; Bg(delegate { E.SetBarSpeed(sp); }); };
            slBarSpeed.ValueChanged += delegate {
                txtBarSpeed.Text = ((int)slBarSpeed.Value).ToString(CultureInfo.InvariantCulture);
                if (!syncing) { barSpeedDebounce.Stop(); barSpeedDebounce.Start(); }
            };

            btnBarWinLighting.MouseLeftButtonUp += delegate {
                try { Process.Start(new ProcessStartInfo("ms-settings:personalization-lighting") { UseShellExecute = true }); }
                catch (Exception ex) { ShowToast("Cannot open Windows settings: " + ex.Message, true); }
            };

            barPresets = LightBarPresetManager.Load();
            RenderBarPresets();
            btnSaveBarPreset.MouseLeftButtonUp += delegate {
                bool vis = pnlSaveBarForm.Visibility == Visibility.Visible;
                pnlSaveBarForm.Visibility = vis ? Visibility.Collapsed : Visibility.Visible;
                if (!vis && txtBarPresetName != null) {
                    txtBarPresetName.Text = "Bar Preset " + (barPresets.Count + 1);
                    txtBarPresetName.Focus();
                    txtBarPresetName.SelectAll();
                }
            };
            btnCancelSaveBar.MouseLeftButtonUp += delegate { pnlSaveBarForm.Visibility = Visibility.Collapsed; };
            btnConfirmSaveBar.MouseLeftButtonUp += delegate { SaveCurrentBarPreset(); };
            txtBarPresetName.KeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.Enter) { e.Handled = true; SaveCurrentBarPreset(); }
                else if (e.Key == Key.Escape) { e.Handled = true; pnlSaveBarForm.Visibility = Visibility.Collapsed; }
            };
        }

        static int[] UnionIndices(int[] a, int[] b) {
            var list = new List<int>();
            if (a != null) foreach (int x in a) if (!list.Contains(x)) list.Add(x);
            if (b != null) foreach (int x in b) if (!list.Contains(x)) list.Add(x);
            list.Sort();
            return list.ToArray();
        }
        static int[] ExcludeIndices(int[] curMask, int[] remove, int total) {
            var remSet = new HashSet<int>();
            if (remove != null) foreach (int x in remove) remSet.Add(x);
            var list = new List<int>();
            if (curMask == null) {
                for (int i = 0; i < total; i++) if (!remSet.Contains(i)) list.Add(i);
            } else {
                foreach (int x in curMask) if (!remSet.Contains(x)) list.Add(x);
            }
            list.Sort();
            return list.ToArray();
        }
        string FormatKbdMaskSummary(int[] mask) {
            if (mask == null) return "All zones";
            if (mask.Length == 0) return "No matching zones";
            int total = E.Light != null ? E.Light.Zones : 4;
            if (total == 4) {
                var names = new List<string>();
                foreach (int zz in KeyboardLayouts.DisplayOrder(4)) if (Array.IndexOf(mask, zz) >= 0) names.Add(KeyboardLayouts.ZoneName(4, zz));
                return names.Count > 0 ? string.Join(" + ", names.ToArray()) : "All zones";
            }
            return mask.Length + " / " + total + (mask.Length == 1 ? " key" : " keys");
        }
        void ApplyKbdEffectMask(int[] mask) {
            if (E.Light == null) return;
            if (CustomLighting) {
                CurrentLayer.Zones = mask != null && mask.Length == E.Light.Zones ? null : mask;
                EditLayer(true);
                return;
            }
            E.S.LightEffectZones = Engine.FormatZoneIndices(mask, E.Light.Zones);
            ApplyEditorState();
            RenderLightPresets();
            Bg(delegate { E.SetLightEffectZones(mask); });
            ShowToast("Effect zones: " + FormatKbdMaskSummary(E.GetLightEffectZones()), false);
        }
        static string FormatBarMaskSummary(int[] mask, int n) {
            if (mask == null) return "All LEDs";
            return mask.Length + " / " + Math.Max(1, n) + " LEDs";
        }
        int[] BarMaskSelection(int n) {
            if (lightBarView != null && lightBarView.Selected.Count > 0) {
                var list = new List<int>(lightBarView.Selected);
                list.Sort();
                return list.ToArray();
            }
            if (barGran == "All") {
                var all = new int[n];
                for (int i = 0; i < n; i++) all[i] = i;
                return all;
            }
            return new int[0];
        }
        void ApplyBarEffectMask(int[] mask, int n) {
            E.S.BarEffectZones = Engine.FormatZoneIndices(mask, n);
            ApplyBarEditorState();
            RenderBarPresets();
            Bg(delegate { E.SetBarEffectZones(mask); });
            ShowToast("Light bar effect LEDs: " + FormatBarMaskSummary(E.GetBarEffectZones(), n), false);
        }
        List<int> BarGroup(int clicked, int n) {
            var list = new List<int>();
            int third = Math.Max(1, n / 3);
            if (barGran == "All") { for (int i = 0; i < n; i++) list.Add(i); }
            else if (barGran == "Left") { for (int i = 0; i < third; i++) list.Add(i); }
            else if (barGran == "Center") { for (int i = third; i < Math.Min(n, n - third); i++) list.Add(i); if (list.Count == 0) list.Add(Math.Min(n - 1, third)); }
            else if (barGran == "Right") { for (int i = Math.Max(0, n - third); i < n; i++) list.Add(i); }
            else if (clicked >= 0 && clicked < n) list.Add(clicked);
            return list;
        }

        int[] SelectedBarSegments(int n) {
            if (barGran == "All" || lightBarView == null || lightBarView.Selected.Count == 0) return null;
            var arr = new int[lightBarView.Selected.Count];
            lightBarView.Selected.CopyTo(arr);
            return arr;
        }

        void UpdateBarSelectionText(int n) {
            if (txtBarSel == null || lightBarView == null) return;
            if (lightBarView.Selected.Count == 0 || barGran == "All") { txtBarSel.Text = "Whole bar (" + n + " LEDs)"; return; }
            txtBarSel.Text = lightBarView.Selected.Count + (lightBarView.Selected.Count == 1 ? " LED selected" : " LEDs selected");
        }

        void PaintBar(Rgb c, bool fromHex) {
            if (E.LightBar == null || lightBarView == null) return;
            barCurColor = c;
            int n = E.BarColors.Length;
            int[] segs = SelectedBarSegments(n);
            for (int i = 0; i < n; i++) if (segs == null || Array.IndexOf(segs, i) >= 0) E.BarColors[i] = c;
            lightBarView.SetColors(E.BarColors);
            SyncBarSwatch(fromHex);
            barColorDebounce.Stop();
            barColorDebounce.Start();
        }

        void SyncBarSwatch(bool fromHex) {
            if (barHexChip == null || barHueBar == null) return;
            bool was = syncing;
            syncing = true;
            try {
                barHexChip.Background = Ui.Brush(barCurColor);
                if (!fromHex && !barHexTyping) txtBarHex.Text = barCurColor.Hex.ToLowerInvariant();
                barHueBar.Current = barCurColor;
                barHueBar.HasCurrent = true;
                barHueBar.Repaint();
                double h, s, v;
                barCurColor.ToHsv(out h, out s, out v);
                barShadeBar.Hue = h;
                barShadeBar.Current = barCurColor;
                barShadeBar.HasCurrent = true;
                barShadeBar.Repaint();
            } finally { syncing = was; }
        }

        void RenderBarPresets() {
            if (pnlBarPresets == null) return;
            pnlBarPresets.Children.Clear();
            foreach (var p in barPresets) {
                var preset = p;
                bool isCurrent = (E.S.BarLight == preset.Mode && E.S.BarEffect == preset.Effect);
                if (preset.Mode == 1 && preset.Effect == 0 && !string.IsNullOrEmpty(preset.Colors) && E.BarColors != null && E.BarColors.Length > 0) {
                    var targetCols = E.BarColors;
                    Rgb first;
                    if (targetCols.Length > 0 && Rgb.TryParse(preset.Colors.Split(',')[0].Trim(), out first))
                        isCurrent = isCurrent && targetCols[0].R == first.R && targetCols[0].G == first.G && targetCols[0].B == first.B;
                } else if (preset.Mode == 1 && preset.Effect == 5) {
                    isCurrent = isCurrent && preset.Layers == E.S.LightLayers && preset.Speed == E.S.LightSpeed && preset.Level == E.S.LightLevel;
                } else if (preset.Mode == 1 && preset.Effect != 0) {
                    isCurrent = isCurrent && string.Equals(preset.EffectZones ?? "", E.S.BarEffectZones ?? "", StringComparison.OrdinalIgnoreCase);
                }
                pnlBarPresets.Children.Add(MakePresetChip(preset, isCurrent, delegate { ApplyBarPreset(preset); }, delegate { DeleteBarPreset(preset); }));
            }
        }

        void SaveCurrentBarPreset() {
            string name = (txtBarPresetName != null ? txtBarPresetName.Text : "").Trim();
            if (string.IsNullOrEmpty(name)) name = "Bar Preset " + (barPresets.Count + 1);
            string primary = (E.BarColors != null && E.BarColors.Length > 0) ? "#" + E.BarColors[0].Hex : "#FF1E27";
            var preset = new LightPreset {
                Id = Guid.NewGuid().ToString("N"),
                Name = name,
                Mode = Math.Max(0, E.S.BarLight),
                Effect = E.S.BarEffect,
                Speed = E.S.BarSpeed,
                Level = E.S.BarLevel,
                Colors = E.S.BarColors,
                EffectZones = E.S.BarEffectZones,
                IsBuiltIn = false,
                PreviewHex = primary
            };
            barPresets.Add(preset);
            LightBarPresetManager.Save(barPresets);
            RenderBarPresets();
            pnlSaveBarForm.Visibility = Visibility.Collapsed;
            txtBarPresetName.Text = "";
            ShowToast("Saved light bar preset: " + name, false);
        }

        void DeleteBarPreset(LightPreset p) {
            if (p == null || p.IsBuiltIn) return;
            barPresets.Remove(p);
            LightBarPresetManager.Save(barPresets);
            RenderBarPresets();
            ShowToast("Deleted light bar preset: " + p.Name, false);
        }

        void ApplyBarPreset(LightPreset p) {
            if (p == null) return;
            if (E.LightBar == null) { ShowToast("No programmable HID light bar detected on this laptop", true); return; }
            E.S.BarLight = p.Mode;
            E.S.BarEffect = p.Effect;
            E.S.BarSpeed = p.Speed;
            E.S.BarLevel = p.Level;
            E.S.BarEffectZones = p.EffectZones ?? "";
            int barSegs = E.LightBar.Zones;
            int[] barMaskIdx = Engine.ParseZoneIndices(p.EffectZones, barSegs);
            if (!string.IsNullOrEmpty(p.Colors)) {
                Bg(delegate {
                    E.SetBarColorsList(p.Colors);
                    E.SetBarLevel(p.Level);
                    E.SetBarSpeed(p.Speed);
                    E.SetBarLight(p.Mode, p.Effect, false);
                    E.SetBarEffectZones(barMaskIdx);
                });
            } else {
                Bg(delegate { E.SetBarLevel(p.Level); E.SetBarSpeed(p.Speed); E.SetBarLight(p.Mode, p.Effect, false); E.SetBarEffectZones(barMaskIdx); });
            }
            if (slBarLevel != null) slBarLevel.Value = Math.Max(5, p.Level);
            if (slBarLevel2 != null) slBarLevel2.Value = Math.Max(5, p.Level);
            if (slBarSpeed != null) slBarSpeed.Value = p.Speed;
            ApplyBarEditorState();
            RenderBarPresets();
            ShowToast("Applied light bar preset: " + p.Name, false);
        }

        void OnBarFrame(Rgb[] f) {
            if (lightBarView != null && cur == Page.Keyboard && IsVisible) lightBarView.SetColors(f);
        }

        void ApplyBarEditorState() {
            if (lightBarView == null) return;
            var S = E.S;
            bool hasHw = E.LightBar != null;
            int m = hasHw ? (S.BarLight < 0 ? 1 : S.BarLight) : (WinLighting.PresentBar ? 2 : 0);
            int fx = S.BarEffect;
            bool lit = hasHw && m == 1, pick = lit, effect = lit && fx != 0;
            barModes.Select(Choice.OfLight(m, fx), IsVisible && cur == Page.Keyboard);
            barSelectRow.Visibility = pick ? Visibility.Visible : Visibility.Collapsed;
            barColorEditor.Visibility = pick ? Visibility.Visible : Visibility.Collapsed;
            barEffectEditor.Visibility = effect ? Visibility.Visible : Visibility.Collapsed;
            barEffectEditor.Margin = new Thickness(0, pick ? 18 : 0, 0, 0);
            barLevelInline.Visibility = pick && !effect ? Visibility.Visible : Visibility.Collapsed;
            barInfo.Visibility = lit ? Visibility.Collapsed : Visibility.Visible;
            btnBarWinLighting.Visibility = m == 2 ? Visibility.Visible : Visibility.Collapsed;
            txtBarInfo.Text = !hasHw
                ? "No HID chassis light bar detected on this laptop. On OMEN MAX or chassis LampArray laptops, your front light bar segments appear here automatically."
                : m == 0 ? "Light bar is off. Select a mode or preset to light it up."
                : "Windows Dynamic Lighting controls the light bar. Its colors and effects come from Windows Settings.";
            lightBarView.Selectable = pick;
            lightBarView.Off = m == 0 || !hasHw;
            lightBarView.WindowsOwned = m == 2;
            lightBarView.EffectActive = effect;
            lightBarView.Level = S.BarLevel / 100.0;
            int barSegCount = hasHw ? E.LightBar.Zones : lightBarView.Count;
            int[] bMask = E.GetBarEffectZones();
            lightBarView.EffectSegments.Clear();
            if (bMask != null) foreach (int idx in bMask) lightBarView.EffectSegments.Add(idx);
            string bMaskText = FormatBarMaskSummary(bMask, barSegCount);
            if (txtBarEffectZones != null) txtBarEffectZones.Text = bMaskText;
            if (btnBarFxAll != null) btnBarFxAll.Visibility = bMask != null ? Visibility.Visible : Visibility.Collapsed;
            if (hasHw && E.BarColors != null && (!effect || bMask != null)) lightBarView.SetColors(E.BarColors);
            string fxName = new[] { "static", "breathe", "cycle", "wave", "screen" }[Math.Max(0, Math.Min(4, fx))];
            txtBarStatus.Text = !hasHw ? "no hardware bar detected" : m == 2 ? "windows lighting" : m == 0 ? "bar off" : E.LightBar.Describe + " · " + fxName + (effect && bMask != null ? " · " + bMaskText.ToLowerInvariant() : "");
            lightBarView.Repaint();
            if (E.BarColors != null && E.BarColors.Length > 0 && cur != Page.Keyboard) { barCurColor = E.BarColors[0]; SyncBarSwatch(false); }
            Remeasure(Page.Keyboard);
        }

        void RefreshLightBar() {
            if (lightBarView == null) return;
            ApplyBarEditorState();
            bool was = syncing;
            syncing = true;
            try {
                slBarLevel.Value = slBarLevel2.Value = Math.Max(5, E.S.BarLevel);
                txtBarLevel.Text = txtBarLevel2.Text = E.S.BarLevel + "%";
                var blvBrush = E.S.BarLevel > 100 ? (Brush)Ui.WarnBrush : (Brush)FindResource("Hex");
                txtBarLevel.Foreground = blvBrush;
                txtBarLevel2.Foreground = blvBrush;
                slBarSpeed.Value = E.S.BarSpeed;
                txtBarSpeed.Text = E.S.BarSpeed.ToString(CultureInfo.InvariantCulture);
            } finally { syncing = was; }
            RenderBarPresets();
        }

        void BuildRemap() {
            kbdLightingPanel = F<FrameworkElement>("KbdLightingPanel");
            kbdBarPanel = F<FrameworkElement>("KbdBarPanel");
            kbdRemapPanel = F<FrameworkElement>("KbdRemapPanel");
            btnResetKeyColors = F<TextBlock>("BtnResetKeyColors");
            btnResetKeyColors.MouseLeftButtonUp += delegate { ResetPerKeyColors(); };

            kbdSubTabsSeg = new Seg(new[] { "Keyboard", "Light Bar", "Remap Keys" }, null, null, Seg.Kind.Compact);
            F<Border>("KbdSubTabsHost").Child = kbdSubTabsSeg;
            kbdSubTabsSeg.Select(0, false);
            kbdSubTabsSeg.Picked += delegate(int i) {
                kbdLightingPanel.Visibility = i == 0 ? Visibility.Visible : Visibility.Collapsed;
                kbdBarPanel.Visibility = i == 1 ? Visibility.Visible : Visibility.Collapsed;
                kbdRemapPanel.Visibility = i == 2 ? Visibility.Visible : Visibility.Collapsed;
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
                txtSrcKeyName.Text = "Press any key...";
                txtSrcKeyName.Foreground = accent;
                if (CoreHost.Instance != null) CoreHost.Instance.SetKeyCapture(delegate(uint vk) {
                    Dispatcher.BeginInvoke((Action)delegate {
                        selectedSrcVk = vk;
                        if (txtSrcKeyName != null) { txtSrcKeyName.Text = KeyName(vk); txtSrcKeyName.Foreground = Ui.TextHi; }
                    });
                });
            };

            btnDetectDstKey.MouseLeftButtonUp += delegate {
                txtDstKeyName.Text = "Press any key...";
                txtDstKeyName.Foreground = accent;
                if (CoreHost.Instance != null) CoreHost.Instance.SetKeyCapture(delegate(uint vk) {
                    Dispatcher.BeginInvoke((Action)delegate {
                        selectedDstVk = vk;
                        if (txtDstKeyName != null) { txtDstKeyName.Text = KeyName(vk); txtDstKeyName.Foreground = Ui.TextHi; }
                    });
                });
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
            if (CoreHost.Instance != null) CoreHost.Instance.ReloadRemaps();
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

            profileLightFxSeg = new Seg(new[] { "Static", "Breathe", "Cycle", "Wave", "Screen", "Off" }, null, null, Seg.Kind.Compact);
            F<Border>("ProfileLightFxHost").Child = profileLightFxSeg;
            profileLightFxSeg.Picked += delegate(int i) {
                var p = CurrentEditingProfile;
                if (p != null) {
                    p.LightEffect = i == 5 ? -1 : i;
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

                int fxIdx = p.LightEffect == -1 ? 5 : Math.Max(0, Math.Min(4, p.LightEffect));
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
                NativeProc.ReadProcessNames(procs);
                procs.ExceptWith(new[] { "svchost", "dwm", "System", "Registry", "Idle", "smss",
                    "csrss", "services", "lsass", "fontdrvhost", "[System Process]" });

                var list = new List<string>(procs);
                list.Sort(StringComparer.OrdinalIgnoreCase);
                Dispatcher.BeginInvoke((Action)delegate {
                    cachedProcesses = list;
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

            if (btnToggleKeyboard != null) btnToggleKeyboard.MouseLeftButtonUp += delegate {
                bool next = CoreHost.Instance != null ? !CoreHost.Instance.IsKeyboardLocked : !keyboardLocked;
                SetKeyboardLocked(next);
            };

            UpdateKeyboardUi();
        }

        public void UpdateKeyboardFromHost() {
            if (!uiBuilt) return;
            Dispatcher.BeginInvoke((Action)UpdateKeyboardUi);
        }

        void SetKeyboardLocked(bool locked) {
            keyboardLocked = locked;
            if (CoreHost.Instance != null) CoreHost.Instance.SetKeyboardLocked(locked);
            UpdateKeyboardUi();
            ShowToast(locked ? "Keyboard Locked (Ctrl+Alt+K or 10 min auto-unlock)" : "Keyboard Restored", false);
        }

        void UpdateKeyboardUi() {
            bool locked = CoreHost.Instance != null ? CoreHost.Instance.IsKeyboardLocked : keyboardLocked;
            keyboardLocked = locked;
            if (txtKeyboardStatusBadge == null) return;
            txtKeyboardStatusBadge.Text = locked ? "LOCKED (FILTERED)" : "ACTIVE";
            txtKeyboardStatusBadge.Foreground = locked ? Ui.Brush("#FF4D5A") : Ui.Brush("#36D989");
            if (badgeKeyboardStatus != null) badgeKeyboardStatus.Background = locked ? Ui.Brush("#1AFF4D5A") : Ui.Brush("#1A36D989");
            if (txtToggleKeyboardBtn != null) txtToggleKeyboardBtn.Text = locked ? "Re-enable Keyboard" : "Disable Keyboard";
            if (txtInputStatus != null) {
                txtInputStatus.Text = locked ? "keyboard locked" : "keyboard active";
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
        /// <summary>Graphics / MUX modes the firmware offers (0x28 byte 7 mask), including Advanced Optimus (bit 8) automatically when supported.</summary>
        void BuildGraphicsModes() {
            if (!E.BiosOk && !E.Hw.IsDemo) return;
            int[] order = { 0, 1, 2, 3 };                                    // Hybrid, Discrete (MUX), Advanced Optimus, iGPU only
            string[] modeTips = {
                "Routes dGPU frames through iGPU for battery life; discrete GPU wakes automatically on load (restart required)",
                "Hardware MUX connects the display straight to the discrete GPU for lowest latency and highest FPS (restart required)",
                "Enables hardware Advanced Optimus dynamic MUX switching without rebooting between apps (restart required)",
                "Disables the discrete GPU to maximize battery runtime; pauses dGPU polling (restart required)"
            };
            var names = new List<string>();
            var tips = new List<string>();
            var tags = new List<object>();
            foreach (int mode in order) if (E.GpuModeOffered(mode)) {
                names.Add(Engine.GpuModeNames[mode]);
                tips.Add(modeTips[mode]);
                tags.Add(mode);
            }
            if (names.Count < 2) return;
            gfxSeg = new Seg(names.ToArray(), tips.ToArray(), tags.ToArray(), Seg.Kind.Row);
            F<Border>("GfxSegHost").Child = gfxSeg;
            gfxRow.Visibility = Visibility.Visible;
            gfxSeg.Picked += delegate(int i) { SwitchGraphics((int)gfxSeg.Tags[i]); };
        }
        void RunKeyCommand() {
            ShowToast("Custom elevated key commands are disabled for security", true);
        }

        // ---------- helpers ----------
        /// <summary>Hand work to the engine's worker thread. Ordered: two quick clicks reach the firmware in order.</summary>
        void Bg(Action a) { E.Post(a); }
        /// <summary>Work that is slow and touches no firmware (the network, schtasks, the diagnostics dump). Keeping it off
        /// the ordered queue means a 15 s update check cannot sit in front of a mode the user just clicked.</summary>
        void ShowDiagnosis() {
            var dialog = new Window {
                Owner = this, Title = "Diagnose My Laptop", Width = 700, Height = Math.Min(660, SystemParameters.WorkArea.Height),
                WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = (Brush)FindResource("Card"),
                Foreground = (Brush)FindResource("Text")
            };
            var root = new DockPanel { Margin = new Thickness(18) };
            var toolbar = new WrapPanel();
            DockPanel.SetDock(toolbar, Dock.Bottom);
            root.Children.Add(toolbar);
            var hint = new TextBlock { Text = "Local snapshot · Review before sharing. Refresh to see current readings.",
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,0,0,12) };
            DockPanel.SetDock(hint, Dock.Top);
            root.Children.Add(hint);
            var report = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Background = Brushes.Transparent,
                Foreground = dialog.Foreground, BorderThickness = new Thickness(0), FontSize = 14 };
            root.Children.Add(report);
            dialog.Content = root;
            Func<string, Button> button = delegate(string title) {
                var btn = new Button { Content = title, Padding = new Thickness(11,6,11,6), Margin = new Thickness(0,12,8,0) };
                toolbar.Children.Add(btn);
                return btn;
            };
            var refresh = button("Refresh");
            var fan = button("Check fan feedback");
            var save = button("Save Markdown");
            var raw = button("Technical details");
            button("Close").Click += delegate { dialog.Close(); };
            Action<bool> capture = delegate(bool sample) {
                refresh.IsEnabled = fan.IsEnabled = save.IsEnabled = raw.IsEnabled = false;
                report.Text = sample ? "Reading two fan samples…" : "Reading local status…";
                Slow(delegate {
                    string text;
                    bool ok = false;
                    try {
                        string bios = E.Hw.IsDemo ? "" : Diagnosis.ReadBios();
                        string battery = E.Hw.IsDemo ? "demo" : Diagnosis.ReadBattery();
                        string result = "not requested";
                        if (sample) {
                            result = Diagnosis.Sample(E);
                            Thread.Sleep(1500);
                            result += " → " + Diagnosis.Sample(E);
                        }
                        text = Diagnosis.Render(E, sensors.Current, sensors.SkipGpu, bios, battery, result, DateTime.UtcNow);
                        ok = true;
                    } catch (Exception) { text = "Snapshot unavailable. Retry when Windows hardware services are ready."; }
                    Dispatcher.BeginInvoke((Action)delegate {
                        if (!dialog.IsVisible) return;
                        report.Text = text;
                        report.ScrollToHome();
                        refresh.IsEnabled = raw.IsEnabled = true;
                        fan.IsEnabled = E.CanReadFans;
                        save.IsEnabled = ok;
                    });
                });
            };
            refresh.Click += delegate { capture(false); };
            fan.Click += delegate {
                if (MessageBox.Show(dialog, "Keep the vents clear. Listen for airflow while OMI reads two firmware levels 1.5 seconds apart. No fan mode will change. Equal or zero readings can be normal at idle. Stop the workload if heat rises without cooling. Read now?",
                    "Read-only fan check", MessageBoxButton.YesNo, MessageBoxImage.Information, MessageBoxResult.No) == MessageBoxResult.Yes)
                    capture(true);
            };
            save.Click += delegate {
                var file = new Microsoft.Win32.SaveFileDialog { FileName = "OMI-diagnostics.md", Filter = "Markdown (*.md)|*.md", DefaultExt = ".md" };
                if (file.ShowDialog(dialog) == true) {
                    try { System.IO.File.WriteAllText(file.FileName, report.Text, Encoding.UTF8); }
                    catch (Exception) { MessageBox.Show(dialog, "Could not save the report. Choose a writable folder."); }
                }
            };
            raw.Click += delegate {
                dialog.Close();
                txtDiag.Text = "running…";
                txtDiag.Visibility = Visibility.Visible;
                Slow(delegate { string d = E.Diagnostics(); Dispatcher.BeginInvoke((Action)delegate { txtDiag.Text = d.TrimEnd(); }); });
            };
            dialog.Loaded += delegate { capture(false); };
            dialog.ShowDialog();
        }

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
            btnUpdate.Text = staged != null ? "Changelog" : newer ? "Update now" : "Check now";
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
                if (uiBuilt) { SetAccent(idx, animate && IsVisible); SetAppIcon(idx); }
            }
            if (!uiBuilt) return;
            modeSeg.Select(idx, animate && IsVisible);
            txtHomeTitle.Text = Engine.ModeNames[idx];
            UpdateFanSliderLimits();
        }

        int refreshPending;

        void QueueRefresh() {
            if (Interlocked.Exchange(ref refreshPending, 1) != 0) return;
            Dispatcher.BeginInvoke((Action)delegate {
                Interlocked.Exchange(ref refreshPending, 0);
                if (!exiting && uiBuilt) Refresh();
            });
        }

        public void Refresh() {
            PollRate();
            var S = E.S;
            int mi = E.ModeIndex;
            if (!uiBuilt) return;
            bool wasSyncing = syncing;
            syncing = true;
            try {
                SelectMode(mi, true);
                powerRow.Visibility = E.PowerGainAvailable ? Visibility.Visible : Visibility.Collapsed;
                slPower.IsEnabled = E.PowerGainAllowed;
                slPower.Value = E.PowerGainAvailable ? S.TdpOffset : 0;
                txtPower.Text = "+" + (E.PowerGainAvailable ? S.TdpOffset : 0) + " W";
                powerRow.ToolTip = E.PowerGainAllowed ? "Requested increase to the shared CPU and GPU power budget."
                    : "Power Gain requires sufficient AC adapter power.";
                GpuLevel g = E.EffectiveGpu;
                string gpuName = g == GpuLevel.Max ? "GPU max" : g == GpuLevel.Boost ? "GPU boost" : "GPU base";
                txtHomeStatus.Text = (E.P.HasGpuPower ? gpuName : E.P.HasPowerGain ? E.CurrentTdp + " W" : "")
                    + (ShowChassis(lastBiosTemp) ? " · ambient " + lastBiosTemp + "°" : "");
                fanLinks.SetText(2, S.Fan == FanMode.Custom ? "Curve" : "Manual");
                fanLinks.Select(S.Fan == FanMode.Auto ? 0 : S.Fan == FanMode.Max ? 1 : 2, IsVisible);
                if (pollSeg != null) pollSeg.Select(S.PollMs <= 500 ? 0 : S.PollMs <= 1000 ? 1 : 2, IsVisible && cur == Page.Settings);
                if (gpuSeg != null) { gpuSeg.Select(S.GpuAuto ? 3 : (int)g, IsVisible && cur == Page.Settings); txtGpuSub.Text = S.GpuAuto ? "Follows the mode" : g == GpuLevel.Max ? "Custom TGP + PPAB" : g == GpuLevel.Boost ? "PPAB" : "Base TGP"; }
                RefreshLighting();
                RefreshLightBar();
                if (cur == Page.Fans) RefreshFans(true);
                keySeg.Select(Choice.Of(S.Key), IsVisible && cur == Page.Settings);
                keyCmdRow.Visibility = Visibility.Collapsed;
                tgAnimations.IsChecked = S.ReduceAnimationsAt60;
                tgDiskLogging.IsChecked = S.DiskLogging;
                btnLog.Visibility = S.DiskLogging ? Visibility.Visible : Visibility.Collapsed;
                tgLowHzBattery.IsChecked = S.LowHzOnBattery;
                tgTrayTemp.IsChecked = S.TrayTemp;
                tgGuard.IsChecked = S.Guard;
                tgUpdateAuto.IsChecked = S.UpdateOnLaunch;
                int hzNow = Display.CurrentHz();
                if (hzSeg != null) for (int i = 0; i < hzSeg.Count; i++) if ((int)hzSeg.Tags[i] == hzNow) hzSeg.Select(i, IsVisible && cur == Page.Settings);
                int gfx = E.GpuModePending >= 0 ? E.GpuModePending : E.GpuMode;
                if (gfxSeg != null) for (int i = 0; i < gfxSeg.Count; i++) if ((int)gfxSeg.Tags[i] == gfx) gfxSeg.Select(i, IsVisible && cur == Page.Settings);
                txtGfxSub.Text = E.GpuModePending >= 0 && E.GpuModePending != E.GpuMode
                    ? Engine.GpuModeNames[E.GpuModePending] + " queued · restart required to apply MUX change"
                    : (E.GpuModeOffered(2) ? "Advanced Optimus detected in BIOS · takes effect after a restart" : "Takes effect after a restart");
                UpdateKeyStatus();
                UpdateUpdateRow();
                tgSuppress.IsChecked = S.SuppressOgh;
                tgHotkeys.IsChecked = S.Hotkeys;
                tgEcoBattery.IsChecked = S.EcoOnBattery;
                tgSyncPower.IsChecked = S.SyncWinPower;
                tgAutostart.IsChecked = autostart;
                tgOverlayShow.IsChecked = S.OverlayShow;
                tgOverlayPin.IsChecked = S.OverlayPin;
                tgOverlayAllStats.IsChecked = S.OverlayAllStats;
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
            onBattery = s.OnBattery;
            if (!double.IsNaN(s.CpuTemp)) { tempTrail.Add(s.CpuTemp); if (tempTrail.Count > 8) tempTrail.RemoveAt(0); sensorsSeen = true; }
            if (!uiBuilt || !IsVisible) return;          // the rest of this writes text nobody is looking at
            if (cur == Page.Fans) { UpdateCurveLive(); UpdateMaxBlock(); UpdateFanFooter(); }
            bigCpu.Text = double.IsNaN(s.CpuTemp) ? "--" : s.CpuTemp.ToString("0", CultureInfo.InvariantCulture);
            bigGpu.Text = double.IsNaN(s.GpuTemp) ? "--" : s.GpuTemp.ToString("0", CultureInfo.InvariantCulture);
            bigCpu.Foreground = TempBrush(s.CpuTemp);
            bigGpu.Foreground = TempBrush(s.GpuTemp);
            bool staticAcpi = s.CpuTempSource == "ACPI (static)";
            subCpu.Text = "CPU" + (double.IsNaN(s.CpuLoad) ? "" : " · " + s.CpuLoad.ToString("0") + "%")
                + (double.IsNaN(s.CpuMhz) || s.CpuMhz <= 0 ? "" : " · " + (s.CpuMhz / 1000).ToString("0.0") + " GHz")
                + (double.IsNaN(s.CpuWatts) ? "" : " · " + s.CpuWatts.ToString("0") + " W")
                + (staticAcpi ? " · static ACPI" : "");
            string cpuTip = staticAcpi
                ? "Windows reported an unreliable thermal zone. Run HWiNFO (Shared Memory enabled), Core Temp, or LibreHardwareMonitor for live CPU die temperatures."
                : (string.IsNullOrEmpty(s.CpuTempSource) ? null : "Source: " + s.CpuTempSource);
            if (!string.Equals(bigCpu.ToolTip as string, cpuTip, StringComparison.Ordinal)) {
                bigCpu.ToolTip = cpuTip;
                subCpu.ToolTip = cpuTip;
            }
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

        public void UpdateFansFromHost(int[] f) {
            if (!uiBuilt || !IsVisible || f == null || f.Length == 0) return;
            Dispatcher.BeginInvoke((Action)delegate {
                if (!uiBuilt || !IsVisible) return;
                lastFans = f;
                bigFan1.Text = Level(f[0]);
                bigFan2.Text = E.FanCount == 1 ? "--" : Level(f[1]);
                UpdateFanStatus();
                if (cur == Page.Fans) UpdateMaxBlock();
            });
        }

        void ReadHardwareAsync() {
            if (reading || !uiBuilt || !IsVisible || (!E.BiosOk && !E.Hw.IsDemo)) return;
            reading = true;
            ThreadPool.QueueUserWorkItem(delegate {
                int[] f = null;
                int t = -1;
                try { f = E.Hw.GetFanLevels(); } catch (Exception ex) { f = new[] { -1, -1 }; Log.Write("read fans: " + ex.Message); }
                try { t = E.Hw.GetTemperature(); } catch { }
                Dispatcher.BeginInvoke((Action)delegate {
                    if (uiBuilt && IsVisible) {
                        if (f != null) {
                            lastFans = f;
                            bigFan1.Text = Level(f[0]);
                            bigFan2.Text = E.FanCount == 1 ? "--" : Level(f[1]);
                            UpdateFanStatus();
                            if (cur == Page.Fans) UpdateMaxBlock();
                        }
                        if (t >= 0 && t != lastBiosTemp) {
                            lastBiosTemp = t;
                            GpuLevel g = E.EffectiveGpu;
                            txtHomeStatus.Text = (E.P.HasGpuPower ? (g == GpuLevel.Max ? "GPU max" : g == GpuLevel.Boost ? "GPU boost" : "GPU base") : E.P.HasPowerGain ? E.CurrentTdp + " W" : "")
                                + (ShowChassis(t) ? " · ambient " + t + "°" : "");
                        }
                    }
                    reading = false;
                });
            });
        }

        void CycleWithFlash() {
            int next = (E.ModeIndex + 1) % 4;
            if (next == 3 && !EnsureEmeConfirmed()) return;
            Flash(Engine.ModeNames[next] + " mode", ModeSubs[next], next);
            is5700Active = false;
            SelectMode(next, true);
            Bg(delegate { E.SetMode(next, false); });
        }

        /// <summary>Whether the chassis reading is worth putting on screen: it has to be a real number, and
        /// it has to come from a board where somebody has seen what that number means.</summary>
        bool ShowChassis(int c) { return c > 0 && E.P != null && E.P.Curve != null && E.P.Curve.UseChassis; }

        void PollRate() {
            if (CoreHost.Instance != null) CoreHost.Instance.PollRate();
            if (uiTimer == null) return;
            if (IsVisible && uiBuilt) { if (!uiTimer.IsEnabled) uiTimer.Start(); } else uiTimer.Stop();
        }

        // ---------- window plumbing ----------
        void OnSourceInit(object o, EventArgs e) {
            hwnd = new WindowInteropHelper(this).Handle;
            try { int pref = 2; DwmSetWindowAttribute(hwnd, 33, ref pref, 4); int dark = 1; DwmSetWindowAttribute(hwnd, 20, ref dark, 4); int border = 0x0025282C; DwmSetWindowAttribute(hwnd, 34, ref border, 4); } catch { }
        }

        void OnLoaded(object o, RoutedEventArgs e) {
            string page = Program.StartPage;
            if (openSettings) page = "settings";
            if (Program.KeyboardTest) page = "keyboard";
            if (page == "fans") Navigate(Page.Fans, false);
            else if (page == "keyboard") Navigate(Page.Keyboard, false);
            else if (page == "lightbar") {
                Navigate(Page.Keyboard, false);
                if (kbdSubTabsSeg != null) kbdSubTabsSeg.Select(1, false);
                if (kbdLightingPanel != null) kbdLightingPanel.Visibility = Visibility.Collapsed;
                if (kbdBarPanel != null) kbdBarPanel.Visibility = Visibility.Visible;
                if (kbdRemapPanel != null) kbdRemapPanel.Visibility = Visibility.Collapsed;
            }
            else if (page == "remap") {
                Navigate(Page.Keyboard, false);
                if (kbdSubTabsSeg != null) kbdSubTabsSeg.Select(2, false);
                if (kbdLightingPanel != null) kbdLightingPanel.Visibility = Visibility.Collapsed;
                if (kbdBarPanel != null) kbdBarPanel.Visibility = Visibility.Collapsed;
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
            initTrimTimer.Tick += delegate { initTrimTimer.Stop(); if (!IsVisible) TrimMemory(); };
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
            if (screenshotPath != null) { WindowStartupLocation = WindowStartupLocation.Manual; Left = -4000; Top = 0; ShowInTaskbar = false; return; }
            double vl = SystemParameters.VirtualScreenLeft, vt = SystemParameters.VirtualScreenTop;
            if (S.WinX != -1 && S.WinY != -1 && S.WinX >= vl && S.WinY >= vt && S.WinX < vl + SystemParameters.VirtualScreenWidth - 100 && S.WinY < vt + SystemParameters.VirtualScreenHeight - 100) {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = S.WinX;
                Top = S.WinY;
            } else WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
        public void ShowPanelFromHost() {
            ShowPanel();
        }
        public void ShowPanel() {
            EnsureUiBuilt();
            Show();
            WindowState = WindowState.Normal;
            Activate();
            Topmost = true;
            Topmost = false;
            windowVisible = true;
            if (CoreHost.Instance != null) CoreHost.Instance.SetUiVisible(true);
            PollRate();
            OnSensors(sensors.Current);
            ReadHardwareAsync();
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)delegate { Morph(false); PlaceRailPill(false); });
        }
        void TogglePanel() { if (IsVisible) HideToTray(); else ShowPanel(); }
        public void HideToTray() {
            StopMorph();
            E.S.Save();
            windowVisible = false;
            Hide();
            UnloadUi();
            if (CoreHost.Instance != null) CoreHost.Instance.SetUiVisible(false);
        }
        void UnloadUi() {
            StopMorph();
            if (scrolling) { scrolling = false; CompositionTarget.Rendering -= ScrollTick; }
            dragging = false;
            morphTicking = false;
            try { if (uiTimer != null) uiTimer.Stop(); } catch { }
            try { if (toastTimer != null) { toastTimer.Stop(); toastTimer = null; } } catch { }
            try { if (learnTimer != null) { learnTimer.Stop(); learnTimer = null; } } catch { }
            try { if (fanDebounce != null) { fanDebounce.Stop(); fanDebounce = null; } } catch { }
            try { if (powerDebounce != null) { powerDebounce.Stop(); powerDebounce = null; } } catch { }
            try { if (curveDebounce != null) { curveDebounce.Stop(); curveDebounce = null; } } catch { }
            try { if (floorDebounce != null) { floorDebounce.Stop(); floorDebounce = null; } } catch { }
            try { if (speedDebounce != null) { speedDebounce.Stop(); speedDebounce = null; } } catch { }
            try { if (levelDebounce != null) { levelDebounce.Stop(); levelDebounce = null; } } catch { }
            try { if (colorDebounce != null) { colorDebounce.Stop(); colorDebounce = null; } } catch { }
            try { if (barColorDebounce != null) { barColorDebounce.Stop(); barColorDebounce = null; } } catch { }
            try { if (barLevelDebounce != null) { barLevelDebounce.Stop(); barLevelDebounce = null; } } catch { }
            try { if (barSpeedDebounce != null) { barSpeedDebounce.Stop(); barSpeedDebounce = null; } } catch { }
            if (pages != null) Array.Clear(pages, 0, pages.Length);
            if (nav != null) Array.Clear(nav, 0, nav.Length);
            pageHost = null;
            scroll = null;
            Content = null;
            root = null;
            kbdBig = null;
            kbdMini = null;
            lightBarView = null;
            kbdLightingPanel = null;
            kbdBarPanel = null;
            kbdRemapPanel = null;
            curveView = null;
            pageShown = false;
            uiBuilt = false;
        }
        bool resetting, quietExit;
        void ExitApp() {
            if (exiting) return;
            exiting = true;
            UnloadUi();
            if (CoreHost.Instance != null) {
                CoreHost.Instance.RequestExit(quietExit, resetting);
                return;
            }
            if (resetting) { try { E.S.Delete(); } catch { } } else { try { E.S.Save(); } catch { } }
            try { E.Park(quietExit); } catch { }
            try { E.Dispose(); } catch { }
            try { sensors.Dispose(); } catch { }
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
                Dispatcher.BeginInvoke((Action)delegate { autostart = on; if (uiBuilt) { syncing = true; tgAutostart.IsChecked = on; syncing = false; } });
            });
        }
        void SetAutostart(bool on) {
            if (E.Hw.IsDemo) { Dispatcher.BeginInvoke((Action)delegate { ShowToast("Autostart needs the administrator build", true); }); return; }
            string exe = Process.GetCurrentProcess().MainModule.FileName;
            int rc;
            if (on) {
                // registered from XML: a task made with plain "schtasks /Create" stops the app when the laptop goes on battery and refuses to start it on battery
                string tmp = System.IO.Path.Combine(DataPaths.Dir, Guid.NewGuid().ToString("N") + "-task.xml");
                rc = -1;
                try {
                    using (var file = new System.IO.FileStream(tmp, System.IO.FileMode.CreateNew, System.IO.FileAccess.Write, System.IO.FileShare.None))
                    using (var writer = new System.IO.StreamWriter(file, Encoding.Unicode)) writer.Write(TaskXml(exe));
                    rc = RunSchtasks("/Create /TN " + Program.AppName + " /XML \"" + tmp + "\" /F");
                } catch (Exception ex) { Log.Write("task xml: " + ex.Message); }
                finally { try { System.IO.File.Delete(tmp); } catch { } }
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
        void UpdateOverlay() {
            if (CoreHost.Instance != null) CoreHost.Instance.UpdateOverlay();
            PollRate();
        }
    }

    sealed class WpfUiHostBridge : IUiHost {
        readonly Application app;
        readonly MainWindow win;
        public WpfUiHostBridge(Application app, MainWindow win) { this.app = app; this.win = win; }
        public void ShowPanel() { try { app.Dispatcher.BeginInvoke((Action)delegate { win.ShowPanelFromHost(); }); } catch { } }
        public void HideToTray() { try { app.Dispatcher.BeginInvoke((Action)delegate { win.HideToTray(); }); } catch { } }
        public void UpdateFans(int[] levels) { win.UpdateFansFromHost(levels); }
        public void UpdateKeyboard() { win.UpdateKeyboardFromHost(); }
        public void Shutdown() { try { app.Dispatcher.BeginInvoke((Action)delegate { app.Shutdown(); }); } catch { } }
    }

    public static class WpfLauncher {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int RunScreenshot(Engine engine, Sensors sensors, string shot, bool settings) {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.DispatcherUnhandledException += delegate(object o, DispatcherUnhandledExceptionEventArgs e) { Log.Write("UI EXCEPTION: " + e.Exception); e.Handled = true; };
            MainWindow win;
            try { win = new MainWindow(engine, sensors, shot, settings, false); }
            catch (Exception ex) {
                Log.Write("window init failed: " + ex);
                MessageBox.Show(Program.AppName + " could not build its window:\n\n" + ex.Message + "\n\nSee " + Program.FileStem + ".log.", Program.AppName, MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }
            win.Show();
            app.Run();
            return 0;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void RunUiLoop(Engine engine, Sensors sensors, bool openSettings, Action<IUiHost> onReady, Func<bool> takePendingOpen) {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.DispatcherUnhandledException += delegate(object o, DispatcherUnhandledExceptionEventArgs e) { Log.Write("UI EXCEPTION: " + e.Exception); e.Handled = true; };
            var win = new MainWindow(engine, sensors, null, openSettings, false);
            if (onReady != null) onReady(new WpfUiHostBridge(app, win));
            if (takePendingOpen != null && takePendingOpen()) win.ShowPanelFromHost();
            app.Run();
        }
    }
}

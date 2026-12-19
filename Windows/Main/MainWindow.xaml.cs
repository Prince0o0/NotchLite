using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;

namespace NotchLite;

public partial class MainWindow : Window
{
    // ขนาดตอนย่อ / ตอนขยาย (หน่วย DIP)
    private double CollapsedH => S.NotchHeight;                // ความสูงตอนย่อ (ตั้งได้ที่หน้ารูปลักษณ์)
    private const double PlayW = 270;   // ย่อตอนมีแถบเวลาเพลง (ไม่มีเนื้อเพลง); ตอนมีเนื้อเพลงใช้ LyricW (MainWindow.Layout.cs)
    // ย่อตอนว่าง (นาฬิกา): แบบเล็ก < ปกติ < มีวันที่
    private double WidthPct => S.NotchWidthPct / 100.0;

    // ----- ความกว้างตอนย่อแบบนาฬิกา: วัดจากเนื้อหาจริง แล้วคูณด้วยสไลเดอร์ความกว้าง -----
    // แคบจนไม่พอ = ซ่อนอุณหภูมิก่อน แล้วค่อยซ่อนวันที่ (เหลือแต่เวลา)
    private double _idleW = 190;
    private bool _idleHideWx, _idleHideDate;
    private TextBlock? _clockProbe;

    private double IdleWidth { get { UpdateIdleStage(); return _idleW; } }

    /// <summary>ความกว้างข้อความนาฬิกา (วัดแบบเลขกว้างสุด เพื่อไม่ให้ notch ขยับทุกนาที)</summary>
    private double MeasureClock(bool date)
    {
        var tb = _clockProbe ??= new TextBlock();
        tb.FontFamily = ClockText.FontFamily;
        tb.FontWeight = ClockText.FontWeight;
        tb.FontSize = date ? 13 : 16;
        string time = S.Clock24h ? "88:88" : "88:88 PM";
        tb.Text = date ? DateTime.Now.ToString("ddd d MMM yyyy", DateCulture) + "   " + time : time;
        tb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return tb.DesiredSize.Width;
    }

    /// <summary>ความกว้างพอดีเนื้อหา = ช่องซ้าย (วงแหวน/แมว) + ข้อความ + ช่องขวา (อุณหภูมิ/ตัวจับเวลา) + ช่องไฟ</summary>
    private double IdleFit(bool date, bool right)
    {
        double left = MiniArt.Visibility == Visibility.Visible ? 44
            : RingHost.Visibility == Visibility.Visible || CatHost.Visibility == Visibility.Visible ? 36 : 14;
        double rightW = right ? 68 : 16;
        return Math.Ceiling(MeasureClock(date) + left + rightW + 28);
    }

    private void UpdateIdleStage()
    {
        bool hideWx = false, hideDate = false;
        if (S.MinimalNotch)
        {
            _idleW = Math.Max(90, 120 * WidthPct);
        }
        else
        {
            bool wx = WeatherMiniRaw, timer = TimerMiniWanted;
            bool date = S.ShowDate, right = wx || timer;
            double w = Math.Max(110, IdleFit(date, right) * WidthPct);
            if (IdleFit(date, right) > w + 0.5)
            {
                if (wx && !timer) { right = false; hideWx = true; }                       // 1) ซ่อนอุณหภูมิ
                if (date && IdleFit(date, right) > w + 0.5) { date = false; hideDate = true; }   // 2) ซ่อนวันที่
            }
            _idleW = w;
        }
        bool wxChanged = hideWx != _idleHideWx;
        _idleHideWx = hideWx;
        if (hideDate != _idleHideDate)
        {
            _idleHideDate = hideDate;
            _clockStr = "";
            UpdateClock();
        }
        if (wxChanged) UpdateWeatherMini(resize: false);   // อุณหภูมิโผล่/ถูกซ่อนตามความกว้างที่ตั้งไว้
    }
    private double _collapsedW = 190;
    private double TopGap => S.FloatingStyle ? 8 : 0;      // ช่องว่างใต้ขอบบนตอนเป็นแบบ Floating
    private double Spd => S.FastAnimation ? 0.6 : 1.0;     // ตัวคูณเวลาแอนิเมชัน
    private const int ExpandMs = 500, CollapseMs = 400, PageMs = 300;   // เวลามาตรฐานของแอนิเมชัน (มิลลิวินาที)
    // ขนาดตอนขยายขึ้นกับหน้าที่เปิด (ExpW / ExpH ใน MainWindow.Layout.cs)

    // ขนาดหน้าต่างพื้นฐาน (ก่อนคูณสเกลจากหน้าตั้งค่า) ต้องใหญ่พอสำหรับ notch กว้างสุด (โหมดเนื้อเพลง) + แถบแท็บ
    private const double BaseWinW = 640, BaseWinH = 310;

    private static AppSettings S => AppSettings.Current;
    private double Sc => S.EffectiveScale;
    private SettingsWindow? _settingsWin;

    // Overlay ระบบ (HUD / ป๊อปอัป / วงแหวนแบตเตอรี่)
    private SystemOverlays? _overlays;
    private ClipboardService? _clip;
    private ScreenOcr? _ocr;
    private DispatcherTimer? _hudTimer;
    private bool _hudActive;
    private const double HudW = 310;

    // แจ้งเตือนจาก Windows (ป้ายที่ notch)
    private NotificationService? _notify;
    private DispatcherTimer? _notifTimer;
    private bool _notifActive;
    private int _notifCount;
    private const double NotifW = 350, NotifH = 58;

    private readonly DispatcherTimer _hoverTimer;
    private readonly DispatcherTimer _slowTimer;
    private readonly DispatcherTimer _progressTimer;
    private readonly MediaService _media;
    private System.Windows.Forms.NotifyIcon? _tray;
    private int _slowCount;

    // เนื้อเพลง
    private enum LyricsState { None, Loading, Found, NotFound }
    private readonly LyricsService _lyricsSvc = new();
    private IReadOnlyList<LyricLine>? _lyrics;
    private LyricsState _lyricsState = LyricsState.None;
    private CancellationTokenSource? _lyricsCts;
    private string _trackKey = "";
    private int _lyricIndex = -2;
    private double _offset;

    private bool _expanded;
    private DateTime _enterSince = DateTime.MinValue;
    private DateTime _leaveSince = DateTime.MinValue;

    public MainWindow()
    {
        InitializeComponent();
        AppIcon.Apply(this);
        InitMascot();
        Pill.SizeChanged += (_, e) =>
        {
            EarsHost.Width = e.NewSize.Width + 2 * EarRadius;   // ปีกโค้งตามความกว้างของ notch ทุกเฟรมที่ขยาย/หด
            ApplyPillRadius(e.NewSize.Height);                  // มุมล่างเล็กตอนย่อ โค้งขึ้นตอนขยาย
        };

        ApplyWindowScale();
        SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.Invoke(PositionAtTopCenter);

        _hoverTimer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(16) };
        _hoverTimer.Tick += (_, _) => HoverTick();
        _hoverTimer.Start();

        _slowTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _slowTimer.Tick += (_, _) => SlowTick();
        _slowTimer.Start();

        _progressTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _progressTimer.Tick += (_, _) => UpdateProgress();
        _progressTimer.Start();

        _media = new MediaService(Dispatcher);
        _media.Changed += RefreshMediaUi;
        _ = _media.StartAsync();

        SetupTray();
        if (S.StartWithEmptyShelf) _shelf.Clear(keepPinned: true);
        SlowTick();
        UpdateTabVisuals();
        InitSearchBoxes();
        UpdateShelfHeader();

        AppSettings.Changed += OnSettingsChanged;
        ApplySettings(initial: true);

        try
        {
            _overlays = new SystemOverlays(Dispatcher);
            _overlays.Hud += ShowHud;
            _overlays.BatteryChanged += UpdateRing;
        }
        catch { /* ระบบ overlay เสียก็ไม่ควรทำให้ notch ล่ม */ }
        UpdateRing();

        try
        {
            _clip = new ClipboardService(Dispatcher);
            _clip.Changed += OnClipChanged;
        }
        catch { /* คลิปบอร์ดเสียก็ไม่ควรทำให้ notch ล่ม */ }
        try { _ocr = new ScreenOcr(Dispatcher, ShowHud); }
        catch { }
        InitCalc();
        InitCalendar();
        try
        {
            _notify = new NotificationService(Dispatcher);
            _notify.Notify += ShowNotify;
        }
        catch { /* ระบบแจ้งเตือนเสียก็ไม่ควรทำให้ notch ล่ม */ }
        UpdateClipHeader();
        StartWeather();
        StartAsk();
        StartNote();
        StartSys();
        StartWarnWatch();
        StartDevices();
        StartTools();
        StartPrivacy();
        ScheduleTrim(20);   // หลังเปิดโปรแกรมใหม่ ๆ คืนแรมที่ใช้ตอนเริ่มต้นครั้งหนึ่ง
    }

    // ---------- คืนแรมตอนว่าง ----------
    private DispatcherTimer? _trimTimer;

    private void ScheduleTrim(int seconds)
    {
        if (!S.TrimMemory) { _trimTimer?.Stop(); return; }
        if (_trimTimer == null)
        {
            _trimTimer = new DispatcherTimer(DispatcherPriority.Background);
            _trimTimer.Tick += (_, _) =>
            {
                _trimTimer!.Stop();
                if (_expanded || _previewExpanded || _typing || !S.TrimMemory) return;
                _ = System.Threading.Tasks.Task.Run(MemoryTrimmer.Trim);
                ScheduleTrim(600);   // ว่างต่อเนื่อง: ทำซ้ำทุก 10 นาที (ขยายเมื่อไรก็หยุดเอง)
            };
        }
        _trimTimer.Stop();
        _trimTimer.Interval = TimeSpan.FromSeconds(seconds);
        _trimTimer.Start();
    }

    // ---------- ตั้งค่า ----------
    private double _appliedScale = -1;
    private string _appliedScreen = "";
    private bool _appliedShowLyrics = true;

    private void OnSettingsChanged() => Dispatcher.BeginInvoke(new Action(() => ApplySettings(initial: false)));

    private void ApplySettings(bool initial)
    {
        LocalizeStatic(initial);
        AppFonts.Apply();
        if (Math.Abs(_appliedScale - S.EffectiveScale) > 0.001 || _appliedScreen != S.NotchScreen) ApplyWindowScale();
        UpdateRing();

        if (!initial) { if (S.TrimMemory) { if (!_expanded && _trimTimer?.IsEnabled != true) ScheduleTrim(30); } else _trimTimer?.Stop(); }
        _clip?.ApplySettings();
        _ocr?.Apply();
        _screenTools?.Apply();
        ApplyPages();
        ApplyWeatherSettings();
        ApplyAppearance();
        RenderAsk();
        UpdatePrivacyUi();
        UpdateSysPolling();
        ApplyDevices();
        ApplyToolsSettings();

        // รูปแบบ Classic (ติดขอบบน) / Floating (ลอยใต้ขอบบน)
        Pill.Margin = new Thickness(0, TopGap, 0, 0);
        ApplyPillRadius(Pill.ActualHeight > 0 ? Pill.ActualHeight : CollapsedH);
        EarsHost.Margin = new Thickness(0, TopGap, 0, 0);
        EarsHost.Visibility = S.FloatingStyle ? Visibility.Collapsed : Visibility.Visible;   // Floating = ลอยใต้ขอบ ไม่มีปีก
        UpdateNotchEdge();

        // นาฬิกา/วันที่: เปลี่ยนรูปแบบ
        _clockStr = "";
        UpdateClock();

        // เนื้อเพลง: เปิด/ปิด (ปิด = ไม่ไปค้นเนื้อเพลงเลย) เปิดแล้วหน้าเพลงกว้างขึ้นมีคอลัมน์เนื้อเพลง
        UpdateCcButton();
        if (initial || _appliedShowLyrics != S.ShowLyrics)
        {
            _appliedShowLyrics = S.ShowLyrics;
            _trackKey = "\0"; // บังคับให้ประเมินเพลงใหม่
            CheckTrackChanged(_media.HasSession && !string.IsNullOrWhiteSpace(_media.Title));
        }
        _lyricIndex = -2;
        RelayoutExpanded(animate: !initial);

        if (initial)
        {
            ExpandedContent.IsHitTestVisible = false;
            _centerMode = S.CollapsedClock ? CenterMode.Clock : CenterMode.None;
        }

        // ความสูงตอนย่อ (ตั้งได้): ตอนย่ออยู่ให้ปรับตามทันที
        PrivacyHost.Height = CollapsedH;
        if (!_expanded && !_notifActive)
        {
            if (initial) { Pill.BeginAnimation(HeightProperty, null); Pill.Height = CollapsedH; }
            else Pill.BeginAnimation(HeightProperty, new DoubleAnimation(CollapsedH, TimeSpan.FromMilliseconds(160))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            });
        }

        // ความกว้างตอนย่อ + ส่วนกลาง: ประเมินใหม่ทันที (ตอนเปิดโปรแกรมไม่ต้องเล่นแอนิเมชัน)
        ForceCenterMode(_centerMode, animate: !initial);
        UpdateCollapsedCenter();
        UpdateLyric();
    }

    private void ApplyWindowScale()
    {
        double sc = S.EffectiveScale;
        _appliedScale = sc;
        _appliedScreen = S.NotchScreen;
        Width = BaseWinW * sc;
        Height = BaseWinH * sc;
        RootScale.ScaleX = RootScale.ScaleY = sc;
        PositionAtTopCenter();
    }

    // ----- ปุ่มเนื้อเพลง (ฟองคำพูด): เปิด/ปิดเนื้อเพลงทุกที่ (ปิด = ตอนย่อเป็นแถบเวลาเพลง ตอนขยายไม่มีคอลัมน์เนื้อเพลง) -----
    private static readonly Brush CcOnBg = Frozen(new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)));

    private void UpdateCcButton()
    {
        bool on = S.ShowLyrics;
        CcBtn.Background = on ? CcOnBg : Brushes.Transparent;
        CcIcon.Opacity = on ? 1 : 0.45;
        CcBtn.ToolTip = on ? Loc.T("เนื้อเพลง: เปิดอยู่ (กดเพื่อปิด)", "Lyrics: on (click to turn off)") : Loc.T("เนื้อเพลง: ปิดอยู่ (กดเพื่อเปิด)", "Lyrics: off (click to turn on)");
    }

    private void CcBtn_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        S.ShowLyrics = !S.ShowLyrics;
        AppSettings.Save();   // ApplySettings จะอัปเดตปุ่ม แถบเนื้อเพลง และส่วนกลางตอนย่อให้เอง
    }

    // ----- ดูตัวอย่างสดตอนเปิดหน้าตั้งค่า -----
    // ปกติ notch อยู่แบบย่อ; ถ้าค่าที่กำลังแตะเป็นของตอนขยาย หน้าตั้งค่าจะสั่งให้ notch ขยายค้างไว้ให้ดู
    private bool _previewExpanded;

    internal void SetPreview(bool expanded, string? tabKey = null)
    {
        // ขยายค้างให้ดูแท็บที่เกี่ยวกับหน้าตั้งค่านั้น (เช่น หน้าเพลง -> แท็บเพลง)
        if (expanded && tabKey != null)
        {
            var t = FromKey(tabKey);
            if (ActiveTabs().Contains(t)) SetTab(t, animate: _expanded);
        }
        if (_previewExpanded == expanded) return;
        _previewExpanded = expanded;
        _enterSince = DateTime.MinValue;
        _leaveSince = DateTime.MinValue;
        if (expanded && !_expanded && Visibility == Visibility.Visible) SetExpanded(true, keepTab: true);
        UpdateSysPolling();
        UpdateToolsPolling();
        // ย่อกลับ: ปล่อยให้ตรรกะ hover ปกติหุบเองตอนเมาส์ไม่ได้อยู่บน notch
    }

    private void OpenSettings()
    {
        if (_settingsWin != null)
        {
            if (_settingsWin.WindowState == WindowState.Minimized) _settingsWin.WindowState = WindowState.Normal;
            _settingsWin.Activate();
            return;
        }

        _settingsWin = new SettingsWindow(this);
        _settingsWin.Closed += (_, _) => { _settingsWin = null; SetPreview(false); AppSettings.Flush(); };
        _settingsWin.Show();
        _settingsWin.Activate();
    }

    /// <summary>เรียกจากตัวที่เปิดซ้ำ ให้เด้งหน้าตั้งค่า</summary>
    public void ShowSettingsFromOutside() => OpenSettings();

    /// <summary>ออกจากโปรแกรม (ปุ่มในหน้าตั้งค่า)</summary>
    public void QuitApp() => Application.Current.Shutdown();

    // ----- ส่วนที่หน้าตั้งค่าเรียกใช้ -----
    /// <summary>ขอบล่างของ notch ตอนขยาย (DIP) ไว้เลี่ยงไม่ให้หน้าตั้งค่าไปอยู่ใต้ notch</summary>
    internal double NotchBottomDip => (TopGap + ExpPageH + TabExtraH) * Sc + 12;
    internal bool NotchOnPrimary => string.IsNullOrEmpty(S.NotchScreen) || ChosenScreen().Primary;

    internal long LyricsCacheBytes => _lyricsSvc.CacheBytes();
    internal void ClearLyricsCache() => _lyricsSvc.ClearCache();

    internal void ResetLyricOffsets()
    {
        _lyricsSvc.ResetOffsets();
        _offset = 0;
        UpdateOffsetText();
        _lyricIndex = -2;
        UpdateLyric();
    }

    internal int ShelfCount => _shelf.Items.Count;
    internal int ShelfMissingCount => _shelf.Items.Count(ShelfService.IsMissing);

    internal void RemoveMissingFromShelf()
    {
        _shelf.RemoveWhere(ShelfService.IsMissing);
        _iconCache.Clear();
        _thumbPaths.Clear();
        RebuildShelf();
    }

    internal void ClearShelf()
    {
        _shelf.Clear(keepPinned: false);
        _iconCache.Clear();
        _thumbPaths.Clear();
        RebuildShelf();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        // ไม่แย่งโฟกัสจากแอปอื่น และไม่โผล่ใน Alt+Tab
        var hwnd = new WindowInteropHelper(this).Handle;
        int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, ex | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
    }

    protected override void OnClosed(EventArgs e)
    {
        AppSettings.Flush();
        _trimTimer?.Stop();
        _overlays?.Dispose();
        _notify?.Dispose();
        _clip?.Dispose();
        _ocr?.Dispose();
        _screenTools?.Dispose();
        _wx?.Dispose();
        DisposeAsk();
        DisposePrivacy();
        DisposeSys();
        DisposeDevices();
        DisposeCalendar();
        DisposeNote();
        DisposeTools();
        _tray?.Dispose();
        base.OnClosed(e);
    }

    private static System.Windows.Forms.Screen ChosenScreen()
    {
        var all = System.Windows.Forms.Screen.AllScreens;
        if (!string.IsNullOrEmpty(S.NotchScreen))
            foreach (var sc in all)
                if (sc.DeviceName == S.NotchScreen) return sc;
        return System.Windows.Forms.Screen.PrimaryScreen ?? all[0];
    }

    private void PositionAtTopCenter()
    {
        var scr = ChosenScreen();
        if (scr.Primary)
        {
            Left = (SystemParameters.PrimaryScreenWidth - Width) / 2;
            Top = 0;
            return;
        }

        // จอรอง: พิกัด Screen เป็นพิกเซล แปลงเป็นหน่วงของ WPF ด้วย DPI
        double sx = 1, sy = 1;
        try { var d = VisualTreeHelper.GetDpi(this); sx = d.DpiScaleX; sy = d.DpiScaleY; } catch { }
        Left = (scr.Bounds.Left + scr.Bounds.Width / 2.0) / sx - Width / 2;
        Top = scr.Bounds.Top / sy;
    }

    // ---------- HUD / ป๊อปอัป ----------
    private void ShowHud(HudMessage m)
    {
        // ตอนขยายอยู่ (กำลังใช้งาน) หรือถูกซ่อนเพราะเต็มจอ ไม่ต้องโผล่ทับ
        if (_expanded || Visibility != Visibility.Visible) return;
        if (_notifActive) EndNotif(animate: false);   // HUD (เสียง/ความสว่าง ฯลฯ) มาจากการกระทำของผู้ใช้ ให้แทรกป้ายแจ้งเตือนได้

        HudIcon.Text = m.Glyph;
        HudTitle.Text = m.Title;
        HudValue.Text = m.Value;
        HudValue.Foreground = BrushFromHex(m.ValueColor ?? "#FFFFFF");
        if (m.Swatch != null && ColorMath.TryParseHex(m.Swatch, out _, out _, out _))
        {
            HudSwatch.Background = BrushFromHex(m.Swatch);
            HudSwatch.Visibility = Visibility.Visible;
        }
        else HudSwatch.Visibility = Visibility.Collapsed;

        bool bar = m.Level.HasValue;
        HudBarHost.Visibility = bar ? Visibility.Visible : Visibility.Collapsed;
        if (bar) HudBarFill.Width = HudBarHost.Width * Math.Clamp(m.Level!.Value, 0, 1);

        if (!_hudActive)
        {
            SetCollapsedWidth(HudW, animate: true);   // ก่อนตั้ง _hudActive (ไม่งั้นถูกกันไว้)
            _hudActive = true;
            UpdateMascotActivity();
            HudLayer.Visibility = Visibility.Visible;
            HudLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(150 * Spd)));
            CollapsedContent.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(120 * Spd)));
        }

        _hudTimer ??= CreateHudTimer();
        _hudTimer.Stop();
        _hudTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(600, m.DurationMs));
        _hudTimer.Start();
    }

    private DispatcherTimer CreateHudTimer()
    {
        var t = new DispatcherTimer();
        t.Tick += (_, _) => EndHud(animate: true);
        return t;
    }

    private double CollapsedTargetWidth =>
        _centerMode == CenterMode.Lyric ? Math.Max(150, (LyricW + (TimerMiniWanted ? 30 : 0)) * WidthPct)
        : _centerMode == CenterMode.Bar ? Math.Max(150, (PlayW + (TimerMiniWanted ? 30 : 0)) * WidthPct)
        : IdleWidth;

    private void EndHud(bool animate)
    {
        _hudTimer?.Stop();
        if (!_hudActive) return;
        _hudActive = false;
        UpdateMascotActivity();

        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(150 * Spd));
        fade.Completed += (_, _) => { if (!_hudActive) HudLayer.Visibility = Visibility.Collapsed; };
        HudLayer.BeginAnimation(OpacityProperty, fade);

        if (!_expanded)
            CollapsedContent.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(180 * Spd)));
        SetCollapsedWidth(CollapsedTargetWidth, animate);
    }

    // ---------- แจ้งเตือนจาก Windows ----------
    internal string NotifyDiagnostics(bool detail = false) => _notify?.Diagnostics(detail) ?? Loc.T("ระบบแจ้งเตือนยังไม่ทำงาน", "Notification service is not running");
    internal void TestNotify() => _notify?.SendTest();

    private void ShowNotify(NotifyMessage m) => ShowNotifyCore(m, force: false);

    /// <summary>force = ป้ายจากตัวจับเวลา/เตือนความจำ ที่ยอมโผล่แม้ notch ถูกซ่อนเพราะเต็มจอ (ผู้เรียกทำให้ notch โผล่แล้ว)</summary>
    private void ShowNotifyCore(NotifyMessage m, bool force)
    {
        // ตอนขยายอยู่ / กำลังดูตัวอย่างตั้งค่า / ถูกซ่อนเพราะเต็มจอ: เงียบ (Windows ยังเด้งแจ้งเตือนของมันเองอยู่แล้ว)
        if (_expanded || _previewExpanded || (Visibility != Visibility.Visible && !force)) return;

        bool hide = S.NotifyHideText && !m.AlwaysShowText;
        string title = hide || m.Title.Length == 0 ? m.AppName : m.Title;
        string body = hide ? Loc.T("มีการแจ้งเตือนใหม่", "New notification") : (m.Body.Length > 0 ? m.Body : (m.Title.Length > 0 ? m.AppName : ""));
        NotifTitle.Text = title;
        NotifBody.Text = body;
        NotifBody.Visibility = body.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        SetNotifyIcon(m, hide);

        _notifCount = _notifActive ? _notifCount + 1 : 1;
        NotifCount.Text = "+" + (_notifCount - 1);
        NotifCountBadge.Visibility = _notifCount > 1 ? Visibility.Visible : Visibility.Collapsed;

        if (!_notifActive)
        {
            if (_hudActive) EndHud(animate: false);
            _notifActive = true;
            UpdateMascotActivity();

            var dur = TimeSpan.FromMilliseconds(380 * Spd);
            var ease = new QuarticEase { EasingMode = EasingMode.EaseOut };
            Pill.BeginAnimation(WidthProperty, new DoubleAnimation(NotifW, dur) { EasingFunction = ease });
            Pill.BeginAnimation(HeightProperty, new DoubleAnimation(NotifH, dur) { EasingFunction = ease });
            NotifLayer.Visibility = Visibility.Visible;
            NotifLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(220 * Spd))
            {
                BeginTime = TimeSpan.FromMilliseconds(110 * Spd),
            });
            CollapsedContent.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(120 * Spd)));
        }
        else
        {
            // มาใหม่ระหว่างที่ป้ายยังค้างอยู่: เปลี่ยนข้อความแล้วกะพริบเบา ๆ ให้รู้ว่าเป็นอันใหม่
            NotifLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(0.35, 1, TimeSpan.FromMilliseconds(220 * Spd)));
        }

        _notifTimer ??= CreateNotifTimer();
        _notifTimer.Stop();
        _notifTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(S.NotifySeconds, 3, 10));
        _notifTimer.Start();
    }

    private DispatcherTimer CreateNotifTimer()
    {
        var t = new DispatcherTimer();
        t.Tick += (_, _) => EndNotif(animate: true);
        return t;
    }

    private void EndNotif(bool animate)
    {
        _notifTimer?.Stop();
        if (!_notifActive) return;
        _notifActive = false;
        _notifCount = 0;
        UpdateMascotActivity();

        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(150 * Spd));
        fade.Completed += (_, _) => { if (!_notifActive) NotifLayer.Visibility = Visibility.Collapsed; };
        NotifLayer.BeginAnimation(OpacityProperty, fade);

        if (_expanded) return;   // กำลังขยายอยู่ (ตัวขยายจัดการขนาดเอง)

        CollapsedContent.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(200 * Spd))
        {
            BeginTime = TimeSpan.FromMilliseconds((animate ? 150 : 0) * Spd),
        });
        if (animate)
        {
            Pill.BeginAnimation(HeightProperty, new DoubleAnimation(CollapsedH, TimeSpan.FromMilliseconds(380 * Spd))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            });
        }
        else
        {
            Pill.BeginAnimation(HeightProperty, null);
            Pill.Height = CollapsedH;
        }
        SetCollapsedWidth(CollapsedTargetWidth, animate);
    }

    private void SetNotifyIcon(NotifyMessage m, bool hide)
    {
        NotifImage.Source = null;
        NotifImage.Visibility = Visibility.Collapsed;
        NotifIcon.Background = new SolidColorBrush(NotifyColor(m.AppKey));
        string name = m.AppName.Trim();
        // กล้อง/ไมค์: วาดไอคอนเองแทนตัวอักษร (เส้นไอคอนของเราเอง ไม่ใช้ฟอนต์ไอคอนของระบบ)
        if (m.AppKey is "cam" or "mic" or "timer" or "remind")
        {
            NotifInitial.Text = "";
            NotifGlyph.Data = Geometry.Parse(m.AppKey switch
            {
                "cam" => "M3.5,7.5 H14.5 V16.5 H3.5 Z M14.5,11 L20.5,7.5 V16.5 L14.5,13 Z",
                "timer" => "M12,6 A8,8 0 1 1 12,22 A8,8 0 1 1 12,6 Z M12,10 V14.5 L15,16.5 M9.5,2.5 H14.5",
                "remind" => "M6,16 V11 A6,6 0 0 1 18,11 V16 L20,18 H4 Z M10,20.5 A2,2 0 0 0 14,20.5",
                _ => "M12,3 A3,3 0 0 1 15,6 V11.5 A3,3 0 0 1 9,11.5 V6 A3,3 0 0 1 12,3 Z M6,11 A6,6 0 0 0 18,11 M12,17 V20.5 M9,20.5 H15",
            });
            NotifGlyphBox.Visibility = Visibility.Visible;
            return;
        }
        NotifGlyphBox.Visibility = Visibility.Collapsed;
        NotifInitial.Text = name.Length > 0 ? char.ToUpperInvariant(name[0]).ToString() : "?";

        // ซ่อนข้อความอยู่ = ไม่โชว์รูปจากแจ้งเตือนด้วย (อาจเป็นรูปโปรไฟล์ผู้ส่ง)
        if (hide || m.ImageSrc == null) return;
        try
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.DecodePixelWidth = 64;
            bi.UriSource = new Uri(m.ImageSrc);
            bi.EndInit();
            bi.Freeze();
            NotifImage.Source = bi;
            NotifImage.Visibility = Visibility.Visible;
        }
        catch { /* รูปเสีย/ถูกลบไปแล้ว: ใช้ตัวอักษรแทน */ }
    }

    // สีไอคอนตามแอป (แอปที่รู้จักมีสีประจำ ที่เหลือหมุนจากชื่อ ไม่ใช้โลโก้ของใคร)
    private static readonly string[] NotifyPalette =
        { "#FF9F0A", "#30B0C7", "#BF5AF2", "#FF375F", "#64D2FF", "#32D74B", "#AC8E68", "#5E5CE6" };

    private static Color NotifyColor(string key)
    {
        string hex = key switch
        {
            NotifyApps.Line => "#06C755",
            NotifyApps.Discord => "#5865F2",
            NotifyApps.Gmail => "#EA4335",
            "test" => "#0A84FF",
            "ai" => "#D97757",
            "cam" => "#30D158",
            "mic" => "#FF9F0A",
            "timer" => "#FF6B3D",
            "remind" => "#FFB000",
            _ => NotifyPalette[(int)((uint)key.Aggregate(17, (h, c) => unchecked(h * 31 + c)) % (uint)NotifyPalette.Length)],
        };
        return (Color)ColorConverter.ConvertFromString(hex);
    }

    private static Brush BrushFromHex(string hex)
    {
        var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        b.Freeze();
        return b;
    }

    // ---------- วงแหวนสถานะ (แบตเตอรี่) ----------
    private void UpdateRing()
    {
        UpdateCat();
        var b = _overlays?.Battery ?? default;
        bool bat = S.StatusRing == "auto" && b.HasBattery;
        RingHost.Visibility = bat && MiniArt.Visibility != Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;   // ตอนย่อ: ปกเพลงมาก่อน
        HdrRingHost.Visibility = bat ? Visibility.Visible : Visibility.Collapsed;                                           // ส่วนหัวตอนขยาย: โชว์เสมอ
        if (!bat) return;

        double pct = Math.Clamp(b.Percent, 0, 100);
        string color = b.PluggedIn ? "#34C759" : pct <= 10 ? "#FF453A" : pct <= 20 ? "#FF9F0A" : "#34C759";
        var brush = BrushFromHex(color);
        var bolt = b.PluggedIn ? Visibility.Visible : Visibility.Collapsed;
        var arc = RingGeometry(pct);

        RingArc.Stroke = brush; RingBolt.Foreground = brush; RingBolt.Visibility = bolt; RingArc.Data = arc;
        HdrRingArc.Stroke = brush; HdrRingBolt.Foreground = brush; HdrRingBolt.Visibility = bolt; HdrRingArc.Data = arc;
    }

    /// <summary>เส้นโค้งของวงแหวน 22 px (เส้นหนา 2.4) ตามเปอร์เซ็นต์ เริ่มจากบนสุดวนตามเข็ม</summary>
    private static Geometry RingGeometry(double pct)
    {
        const double c = 11, r = c - 1.2;
        if (pct >= 99.5) return new EllipseGeometry(new Point(c, c), r, r);
        if (pct < 0.5) return Geometry.Empty;
        double a = pct / 100 * 2 * Math.PI;
        var fig = new PathFigure { StartPoint = new Point(c, c - r), IsClosed = false };
        fig.Segments.Add(new ArcSegment(new Point(c + r * Math.Sin(a), c - r * Math.Cos(a)),
            new Size(r, r), 0, a > Math.PI, SweepDirection.Clockwise, true));
        return new PathGeometry(new[] { fig });
    }

    // ---------- hover ----------
    private void HoverTick()
    {
        if (Visibility != Visibility.Visible) { SetHoverMs(250); return; }   // ซ่อนอยู่ (เต็มจอ): เช็กห่าง ๆ พอ
        if (ScreenOcr.Selecting) return; // กำลังลากเลือกพื้นที่ OCR: ไม่ต้องตอบสนองเมาส์

        // ลากไฟล์เสร็จ/ยกเลิกแล้ว (ปล่อยเมาส์ซ้าย) -> เลิกไฮไลต์ช่องวาง
        if (_dropHighlight && (GetAsyncKeyState(VK_LBUTTON) & 0x8000) == 0) SetDropHighlight(false);

        if (_previewExpanded)
        {
            // หน้าตั้งค่าสั่งให้ค้างขยายไว้ดูตัวอย่าง: ไม่ต้องคำนวณเมาส์
            SetHoverMs(100);
            if (!_expanded) SetExpanded(true, keepTab: true);
            SetTabsShown(true);   // ดูตัวอย่าง: โชว์แถบแท็บค้างไว้ด้วย
            _leaveSince = DateTime.MinValue;
            return;
        }

        if (!GetCursorPos(out POINT p)) return;
        Point local = PointFromScreen(new Point(p.X, p.Y));

        double sc = Sc;
        double centerX = Width / 2;
        bool inCollapsedZone =
            local.Y >= -2 && local.Y <= (TopGap + (_notifActive ? NotifH : CollapsedH)) * sc + 2 &&
            Math.Abs(local.X - centerX) <= (_notifActive ? NotifW : _collapsedW) * sc / 2 + 8;
        bool inExpandedZone =
            local.Y >= -2 && local.Y <= (TopGap + ExpH) * sc + 8 &&
            Math.Abs(local.X - centerX) <= ExpW * sc / 2 + 8;

        var now = DateTime.UtcNow;

        // ความถี่การเช็กเมาส์ตามสถานการณ์: เมาส์ไกลจาก notch (>200 px) เช็กทุก 40 ms พอ
        // ใกล้หรือกำลังขยายอยู่ 16 ms / 33 ms ลดจำนวนครั้งที่ปลุกเครื่องตอนว่าง โดยการชี้แล้วเปิดยังไวเท่าเดิม
        bool far = !_expanded && !_notifActive && !_hudActive && !_dropHighlight &&
            (local.Y > (TopGap + CollapsedH) * sc + 200 || Math.Abs(local.X - centerX) > _collapsedW * sc / 2 + 200);
        SetHoverMs(_expanded ? 33 : far ? 40 : 16);

        if (!_expanded)
        {
            if (inCollapsedZone && !S.OpenOnClick)
            {
                if (_enterSince == DateTime.MinValue) _enterSince = now;
                if ((now - _enterSince).TotalMilliseconds >= S.HoverDelayMs) SetExpanded(true);
            }
            else
            {
                _enterSince = DateTime.MinValue;
            }
        }
        else
        {
            UpdateTabReveal(local, sc, inExpandedZone);
            if (inExpandedZone || _seeking || _typing)
            {
                _leaveSince = DateTime.MinValue;
                if (inExpandedZone) _hotkeyMouseSeen = true;
            }
            else if (_hotkeyOpen && !_hotkeyMouseSeen && (now - _hotkeyOpenedAt).TotalSeconds < 15)
            {
                _leaveSince = DateTime.MinValue;   // เปิดด้วยคีย์ลัด: ให้เวลา 15 วินาทีก่อนหุบ ถ้าเมาส์ยังไม่เคยเข้ามา
            }
            else
            {
                if (_leaveSince == DateTime.MinValue) _leaveSince = now;
                if ((now - _leaveSince).TotalMilliseconds >= S.CloseDelayMs) SetExpanded(false);
            }
        }
    }

    private void SetHoverMs(int ms)
    {
        var t = TimeSpan.FromMilliseconds(ms);
        if (_hoverTimer.Interval != t) _hoverTimer.Interval = t;
    }

    // โหมด "คลิกเปิด": คลิกที่ notch ตอนย่ออยู่เพื่อขยาย
    private void Pill_Click(object sender, MouseButtonEventArgs e)
    {
        if (_expanded || !S.OpenOnClick) return;
        SetExpanded(true);
    }

    private void SetExpanded(bool expand, bool keepTab = false)
    {
        _expanded = expand;
        TuneProgressTimer();
        if (expand) _trimTimer?.Stop(); else ScheduleTrim(30);
        if (expand && _hudActive) EndHud(animate: false);
        if (expand && _notifActive) EndNotif(animate: false);
        _enterSince = DateTime.MinValue;
        _leaveSince = DateTime.MinValue;

        // เปิดขึ้นมาใหม่ทีไรให้เริ่มที่แท็บเพลงเสมอ (ยกเว้นเปิดเพราะลากไฟล์มาวาง)
        if (expand && !keepTab && !S.RememberLastTab) { _suppressResize = true; SetTab(FirstTab, animate: false); _suppressResize = false; }
        if (!expand) CloseVolPanel(immediate: true);
        if (!expand) { DisarmClear(); DisarmClipClear(); DisarmNoteClear(); EndTyping(restoreFocus: true); NoteFlush(); _hotkeyOpen = false; }
        if (!expand) SetTabsShown(false, immediate: true);   // หุบ: แถบแท็บเก็บทันที (ขนาดหุบเอง)
        if (expand) { SetTabsShown(false, immediate: true); ApplyExpandedLayout(); UpdateHeader(); }

        ExpandedContent.IsHitTestVisible = expand;
        // ขยาย 0.5 วินาที / หุบ 0.4 วินาที: เริ่มเร็วแล้วหน่วงท้ายนุ่ม ๆ ไม่เด้งเกินเป้า
        var dur = TimeSpan.FromMilliseconds((expand ? ExpandMs : CollapseMs) * Spd);
        IEasingFunction ease = expand
            ? new QuarticEase { EasingMode = EasingMode.EaseOut }
            : new CubicEase { EasingMode = EasingMode.EaseOut };

        Pill.BeginAnimation(WidthProperty,
            new DoubleAnimation(expand ? ExpW : _collapsedW, dur) { EasingFunction = ease });
        Pill.BeginAnimation(HeightProperty,
            new DoubleAnimation(expand ? ExpH : CollapsedH, dur) { EasingFunction = ease });

        // เนื้อหาค่อย ๆ ขึ้นหลังกล่องเริ่มขยาย และหายก่อนกล่องหด
        ExpandedContent.BeginAnimation(OpacityProperty, new DoubleAnimation
        {
            To = expand ? 1 : 0,
            Duration = TimeSpan.FromMilliseconds((expand ? 300 : 140) * Spd),
            BeginTime = TimeSpan.FromMilliseconds((expand ? 150 : 0) * Spd),
        });
        // ตอนหุบ: เนื้อหาตอนย่อรอให้กล่องเล็กลงก่อนค่อยโผล่ ไม่งั้นซ้อนกับเนื้อหาตอนขยาย
        CollapsedContent.BeginAnimation(OpacityProperty, new DoubleAnimation
        {
            To = expand ? 0 : 1,
            Duration = TimeSpan.FromMilliseconds((expand ? 140 : 200) * Spd),
            BeginTime = TimeSpan.FromMilliseconds((expand ? 0 : 140) * Spd),
        });
        if (expand)
        {
            BlurIn(ExpandedContent, 9, 380, delayMs: 150);
            BlurOut(CollapsedContent, 5, 140);
            UpdateProgress();
        }
        else
        {
            BlurOut(ExpandedContent, 7, 140);
            BlurIn(CollapsedContent, 6, 220, delayMs: 140);
        }
        UpdateMascotActivity();
        UpdatePrivacyUi(showDelayMs: expand ? 0 : 280);   // จุดไมค์/กล้อง: หายตอนขยาย กลับมาหลังหุบเสร็จ
        UpdateSysPolling();
        UpdateToolsPolling();
    }

    // ---------- งานช้า: นาฬิกา + ซ่อนตอนเต็มจอ ----------
    private void SlowTick()
    {
        UpdateClock();
        MascotIdleTick();
        if (++_slowCount % 4 == 0) _ = _media.RefreshSessionAsync();

        // ระหว่างลากเลือกพื้นที่/จิ้มสี หน้าต่างเลือกพื้นที่ของเราเองเต็มจอ ห้ามถือว่าเป็นแอปเต็มจอ (ไม่งั้น notch หุบ+ซ่อนตัวเอง)
        if (ScreenOcr.Selecting) return;

        bool fsNow = IsFullscreenAppRunning() || IsGameForeground();   // เกมที่เลือกไว้นับเหมือนเต็มจอ (ปุ่มลัดพักด้วย)
        if (fsNow != _fullscreenNow) { _fullscreenNow = fsNow; ApplyHotkeys(); }
        bool fullscreen = (S.HideInFullscreen && fsNow) || (S.HideForGames && IsGameForeground());
        if (fullscreen && Visibility == Visibility.Visible)
        {
            if (DateTime.UtcNow < _alertForceUntil) return;   // ตัวจับเวลา/เตือนถึงเวลา: ยอมโผล่ทับตอนเต็มจอชั่วครู่
            if (_expanded) SetExpanded(false);
            Visibility = Visibility.Collapsed;
        }
        else if (!fullscreen && Visibility != Visibility.Visible)
        {
            Visibility = Visibility.Visible;
        }
    }

    private static bool IsFullscreenAppRunning()
    {
        // 2 = BUSY (เต็มจอ), 3 = D3D เต็มจอ (เกม), 4 = Presentation mode
        // Windows บางทีตอบค้างว่าเต็มจอทั้งที่ปิดไปแล้ว: 2/3 ต้องมีหน้าต่างหน้าสุดครอบทั้งจอจริงด้วยถึงจะซ่อน (4 = โหมดนำเสนอ ที่ผู้ใช้ตั้งเอง)
        if (SHQueryUserNotificationState(out int state) != 0) return false;
        return state == 4 || ((state == 2 || state == 3) && ForegroundCoversMonitor());
    }

    // ---------- เพลง ----------
    private bool _barsRunning;

    private void RefreshMediaUi()
    {
        bool has = _media.HasSession && !string.IsNullOrWhiteSpace(_media.Title);

        TitleText.Text = has ? _media.Title : Loc.T("ยังไม่มีเพลงที่เล่นอยู่", "Nothing is playing");
        ArtistText.Text = has ? CleanArtist(_media.Artist) : "";
        ProgressRow.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        Controls.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        MusicLeft.VerticalAlignment = has ? VerticalAlignment.Top : VerticalAlignment.Center;

        PlayBtn.Content = _media.IsPlaying ? "\uE769" : "\uE768";

        Brush art = _media.Thumbnail != null
            ? new ImageBrush(_media.Thumbnail) { Stretch = Stretch.UniformToFill }
            : new SolidColorBrush(Color.FromRgb(0x22, 0x22, 0x22));
        ArtBorder.Background = art;
        MiniArt.Background = art;

        MiniArt.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        UpdateRing();
        UpdateMusicCat();
        UpdateGlowColor();
        UpdateWeatherMini();   // ตัดสินช่องขวา: อุณหภูมิ หรือ แท่งอีควอไลเซอร์

        SetBarsRunning(has && _media.IsPlaying);
        CheckTrackChanged(has);
        if (LyricWide != _layoutWide) RelayoutExpanded(animate: true);   // เริ่ม/หยุดมีเพลง = เข้า/ออกโหมดเนื้อเพลง
        UpdateGlow();
        UpdateProgress();
    }

    // ชื่อศิลปินบน YouTube Music มักลงท้ายด้วย " - Topic"
    private static string CleanArtist(string artist)
    {
        const string suffix = " - Topic";
        return artist.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
            ? artist[..^suffix.Length]
            : artist;
    }

    /// <summary>ตัวอัปเดตแถบเวลา/เนื้อเพลง: ถี่ (250 ms) เฉพาะตอนมีอะไรเคลื่อนไหว ตอนว่างเปล่าห่างเป็น 1 วินาที</summary>
    private void TuneProgressTimer()
    {
        bool busy = _expanded || _previewExpanded || (_media != null && _media.IsPlaying) ||
                    _centerMode == CenterMode.Lyric || _centerMode == CenterMode.Bar ||
                    (_notPlayingSince != DateTime.MinValue && (DateTime.UtcNow - _notPlayingSince).TotalMilliseconds < 3000);
        var want = TimeSpan.FromMilliseconds(busy ? 250 : 1000);
        if (_progressTimer.Interval != want) _progressTimer.Interval = want;
    }

    private void UpdateProgress()
    {
        UpdateLyric();
        UpdateCollapsedCenter();
        TuneProgressTimer();
        if (!_media.HasSession || _media.Duration <= TimeSpan.Zero) return;

        var pos = _media.Position;
        var dur = _media.Duration;
        double ratio = Math.Clamp(pos.TotalSeconds / dur.TotalSeconds, 0, 1);

        if (_expanded)
        {
            if (!_seeking) // ระหว่างลากแถบ ให้แถบตามเมาส์ ไม่ใช่ตามเพลง
            {
                PosText.Text = FmtElapsed(pos);
                DurText.Text = FmtRemain(dur - pos);
                SetSeekVisual(ratio);
            }
        }
        if (_centerMode == CenterMode.Bar)
            MiniFill.Width = Math.Max(0, MiniTrack.ActualWidth * ratio);
    }

    // ---------- กรอเพลงด้วยแถบเวลา ----------
    private bool _seeking;
    private double _seekRatio;

    private void SetSeekVisual(double ratio)
    {
        double w = Math.Max(0, Track.ActualWidth * ratio);
        Fill.Width = w;
        SeekKnob.Margin = new Thickness(w - 5, 0, 0, 0);
    }

    private double RatioFromMouse(MouseEventArgs e) =>
        Math.Clamp(e.GetPosition(Track).X / Math.Max(1, Track.ActualWidth), 0, 1);

    private void SeekHover(bool on)
    {
        Track.BeginAnimation(HeightProperty, new DoubleAnimation(on ? 6 : 4, TimeSpan.FromMilliseconds(120)));
        SeekKnob.BeginAnimation(OpacityProperty, new DoubleAnimation(on ? 1 : 0, TimeSpan.FromMilliseconds(120)));
    }

    private void Seek_Enter(object sender, MouseEventArgs e) => SeekHover(true);
    private void Seek_Leave(object sender, MouseEventArgs e) { if (!_seeking) SeekHover(false); }

    private void Seek_Down(object sender, MouseButtonEventArgs e)
    {
        if (!_media.HasSession || _media.Duration <= TimeSpan.Zero) return;

        _seeking = true;
        SeekHit.CaptureMouse();
        PreviewSeek(RatioFromMouse(e));
        e.Handled = true;
    }

    private void Seek_Move(object sender, MouseEventArgs e)
    {
        if (_seeking) PreviewSeek(RatioFromMouse(e));
    }

    private async void Seek_Up(object sender, MouseButtonEventArgs e)
    {
        if (!_seeking) return;

        double ratio = RatioFromMouse(e);
        _seeking = false;
        SeekHit.ReleaseMouseCapture();
        if (!SeekHit.IsMouseOver) SeekHover(false);
        e.Handled = true;

        PreviewSeek(ratio);
        await _media.SeekAsync(TimeSpan.FromSeconds(_media.Duration.TotalSeconds * ratio));
        UpdateProgress();
    }

    private void Seek_Lost(object sender, MouseEventArgs e)
    {
        // เมาส์ถูกแย่งไประหว่างลาก (เช่นเปลี่ยนหน้าต่าง) ให้ยกเลิกโดยไม่กรอ
        if (!_seeking) return;
        _seeking = false;
        if (!SeekHit.IsMouseOver) SeekHover(false);
    }

    private void PreviewSeek(double ratio)
    {
        _seekRatio = ratio;
        var at = TimeSpan.FromSeconds(_media.Duration.TotalSeconds * ratio);
        PosText.Text = FmtElapsed(at);
        DurText.Text = FmtRemain(_media.Duration - at);
        SetSeekVisual(ratio);
    }

    // ---------- ส่วนกลางของ notch ตอนย่อ ----------
    // กำลังเล่น + มีเนื้อเพลง = บรรทัดปัจจุบัน | กำลังเล่น + ไม่มีเนื้อเพลง = แถบเวลา | ไม่ได้เล่น = นาฬิกา
    private enum CenterMode { Clock, Lyric, Bar, None }
    private CenterMode _centerMode = CenterMode.Clock;
    private DateTime _notPlayingSince = DateTime.MinValue;
    private string _lyricNow = "";
    private string _clockStr = "";

    private void UpdateCollapsedCenter()
    {
        bool playing = _media.HasSession && !string.IsNullOrWhiteSpace(_media.Title) && _media.IsPlaying;
        var now = DateTime.UtcNow;

        // ช่วงเปลี่ยนเพลงสถานะอาจเด้งเป็นหยุดชั่วครู่ เลยรอให้หยุดนิ่ง ๆ ถึง 1.5 วินาทีก่อนค่อยสลับไปนาฬิกา
        if (playing) _notPlayingSince = DateTime.MinValue;
        else if (_notPlayingSince == DateTime.MinValue) _notPlayingSince = now;

        CenterMode idle = S.CollapsedClock ? CenterMode.Clock : CenterMode.None;

        CenterMode mode;
        if (playing)
        {
            if (_lyricsState == LyricsState.Found) mode = CenterMode.Lyric;
            else if (S.CollapsedProgress) mode = CenterMode.Bar;
            else mode = idle;
        }
        else mode = (now - _notPlayingSince).TotalMilliseconds >= 1500 ? idle : _centerMode;

        if (mode != _centerMode) ForceCenterMode(mode, animate: true);

        if (mode == CenterMode.Lyric) SetMiniLyric(_lyricNow.Length > 0 ? _lyricNow : "♪");
    }

    private void ForceCenterMode(CenterMode mode, bool animate)
    {
        _centerMode = mode;
        ClockText.Visibility = mode == CenterMode.Clock ? Visibility.Visible : Visibility.Collapsed;
        MiniLyric.Visibility = mode == CenterMode.Lyric ? Visibility.Visible : Visibility.Collapsed;
        MiniTrack.Visibility = mode == CenterMode.Bar ? Visibility.Visible : Visibility.Collapsed;
        UpdateWeatherMini(resize: false);
        SetCollapsedWidth(CollapsedTargetWidth, animate);
        UpdateGlow();
    }

    private void SetCollapsedWidth(double w, bool animate)
    {
        if (_hudActive && w != HudW) return;   // ระหว่างโชว์ HUD ให้คงความกว้างของ HUD ไว้ก่อน (ตอนจบจะคำนวณใหม่)
        if (_notifActive) { _collapsedW = w; return; }   // ระหว่างโชว์ป้ายแจ้งเตือน: จำค่าไว้ ตอนจบค่อยใช้
        _collapsedW = w;
        if (_expanded) return; // ตอนขยายอยู่ไม่ต้องขยับ ตอนหดกลับค่อยใช้ความกว้างใหม่

        if (!animate)
        {
            Pill.BeginAnimation(WidthProperty, null);
            Pill.Width = w;
            return;
        }

        Pill.BeginAnimation(WidthProperty, new DoubleAnimation(w, TimeSpan.FromMilliseconds(320 * Spd))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });
    }

    private void SetMiniLyric(string text)
    {
        if (MiniLyric.Text == text) return;
        MiniLyric.Text = text;
        MiniLyric.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
    }

    // วันที่แสดงเป็นปี ค.ศ. (เช่น "ส. 19 ธ.ค. 2026") แม้ Windows ตั้งปฏิทินพุทธ
    private static readonly System.Globalization.CultureInfo DateCulture = MakeDateCulture();

    private static System.Globalization.CultureInfo MakeDateCulture()
    {
        try
        {
            var ci = (System.Globalization.CultureInfo)System.Globalization.CultureInfo.CurrentCulture.Clone();
            if (ci.DateTimeFormat.Calendar is System.Globalization.ThaiBuddhistCalendar)
            {
                foreach (var cal in ci.OptionalCalendars)
                    if (cal is System.Globalization.GregorianCalendar) { ci.DateTimeFormat.Calendar = cal; break; }
            }
            return ci;
        }
        catch { return System.Globalization.CultureInfo.InvariantCulture; }
    }

    private void UpdateClock()
    {
        var now = DateTime.Now;
        string time = now.ToString(S.Clock24h ? "H:mm" : "h:mm tt", System.Globalization.CultureInfo.InvariantCulture);
        string t = S.ShowDate && !S.MinimalNotch && !_idleHideDate
            ? now.ToString("ddd d MMM yyyy", DateCulture) + "   " + time
            : time;
        if (S.MinimalNotch && S.ToolsEnabled && S.TimerInCollapsed && TimerChipState() is { } chip) t = chip.Text;
        if (_expanded) UpdateHeader();
        if (t == _clockStr) return;
        _clockStr = t;
        bool withDate = S.ShowDate && !S.MinimalNotch && !_idleHideDate;
        ClockText.FontSize = withDate ? 13 : 16;   // เวลาอย่างเดียว = ตัวใหญ่หนา / มีวันที่ด้วย = เล็กลงให้พอดีความกว้าง
        ClockText.Text = t;
    }

    private void SetBarsRunning(bool run)
    {
        if (run == _barsRunning) return;
        _barsRunning = run;

        HdrBars.Visibility = run ? Visibility.Visible : Visibility.Collapsed;
        var bars = new[] { Bar1, Bar2, Bar3, HBar1, HBar2, HBar3 };
        int[] ms = { 420, 560, 480, 420, 560, 480 };
        for (int i = 0; i < bars.Length; i++)
        {
            var st = (ScaleTransform)bars[i].RenderTransform;
            if (run)
            {
                st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation
                {
                    From = 0.3, To = 1.0,
                    Duration = TimeSpan.FromMilliseconds(ms[i]),
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
                });
            }
            else
            {
                st.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                st.ScaleY = 0.4;
            }
        }
    }

    private async void PrevBtn_Click(object sender, RoutedEventArgs e) => await _media.PreviousAsync();
    private async void PlayBtn_Click(object sender, RoutedEventArgs e) => await _media.TogglePlayPauseAsync();
    private async void NextBtn_Click(object sender, RoutedEventArgs e) => await _media.NextAsync();

    // ---------- เนื้อเพลง ----------
    private void CheckTrackChanged(bool has)
    {
        string key = has && S.ShowLyrics ? _lyricsSvc.TrackKey(CleanArtist(_media.Artist), _media.Title) : "";
        if (key == _trackKey) return;
        _trackKey = key;

        _lyricsCts?.Cancel();
        _lyrics = null;
        _lyricIndex = -2;

        if (key.Length == 0)
        {
            _lyricsState = LyricsState.None;
            _offset = 0;
            UpdateOffsetText();
            UpdateLyric();
            return;
        }

        _lyricsState = LyricsState.Loading;
        _offset = _lyricsSvc.GetOffset(key);
        UpdateOffsetText();
        UpdateLyric();

        var cts = new CancellationTokenSource();
        _lyricsCts = cts;
        _ = LoadLyricsAsync(CleanArtist(_media.Artist), _media.Title, _media.Album, cts);
    }

    private async System.Threading.Tasks.Task LoadLyricsAsync(
        string artist, string title, string album, CancellationTokenSource cts)
    {
        try
        {
            // รอสักครู่ให้ข้อมูลความยาวเพลงมาครบก่อนค้น
            await System.Threading.Tasks.Task.Delay(500, cts.Token);
            var lines = await _lyricsSvc.GetAsync(artist, title, album, _media.Duration.TotalSeconds, cts.Token);
            if (cts.IsCancellationRequested) return;

            _lyrics = lines;
            _lyricsState = lines == null ? LyricsState.NotFound : LyricsState.Found;
            _lyricIndex = -2;
            UpdateLyric();
        }
        catch (OperationCanceledException) { }
        catch
        {
            if (cts.IsCancellationRequested) return;
            _lyricsState = LyricsState.NotFound;
            _lyricIndex = -2;
            UpdateLyric();
        }
    }

    private void UpdateLyric()
    {
        switch (_lyricsState)
        {
            case LyricsState.None: _lyricNow = ""; SetLyric("", "", false); return;
            case LyricsState.Loading: _lyricNow = ""; SetLyric(Loc.T("กำลังหาเนื้อเพลง…", "Looking for lyrics…"), "", false); return;
            case LyricsState.NotFound: _lyricNow = ""; SetLyric(Loc.T("ไม่พบเนื้อเพลงซิงก์", "No synced lyrics found"), "", false); return;
        }

        var lines = _lyrics;
        if (lines == null || lines.Count == 0) return;

        double t = _media.Position.TotalSeconds + _offset + S.LyricsEarlierSec;
        int idx = FindLineIndex(lines, t);
        if (idx == _lyricIndex) return;
        _lyricIndex = idx;

        string cur = idx < 0 || string.IsNullOrWhiteSpace(lines[idx].Text) ? "♪" : lines[idx].Text;
        _lyricNow = cur;
        string next = idx + 1 < lines.Count ? lines[idx + 1].Text : "";
        SetLyric(cur, next, true);
    }

    // หาบรรทัดสุดท้ายที่เวลา <= t (ไม่เจอ = -1)
    private static int FindLineIndex(IReadOnlyList<LyricLine> lines, double t)
    {
        int lo = 0, hi = lines.Count - 1, ans = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (lines[mid].Seconds <= t) { ans = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        return ans;
    }

    private void SetLyric(string current, string next, bool bright)
    {
        if (LyricCurrent.Text == current && LyricNext.Text == next) return;

        LyricCurrent.Text = current;
        LyricNext.Text = next;
        LyricCurrent.Foreground = bright
            ? Brushes.White
            : new SolidColorBrush(Color.FromArgb(0x88, 0xFF, 0xFF, 0xFF));

        // บรรทัดใหม่ค่อย ๆ จางเข้าและเลื่อนขึ้นเล็กน้อย
        LyricCurrent.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
        LyricShift.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(6, 0, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            });
    }

    // Ctrl + ลูกกลิ้งบนส่วนเนื้อเพลง: เลื่อนขึ้น = เนื้อเพลงขึ้นเร็วขึ้น, เลื่อนลง = ช้าลง (ครั้งละ 0.25 วินาที)
    private void AdjustLyricOffset(int delta)
    {
        if (_lyricsState != LyricsState.Found || _trackKey.Length == 0) return;

        _offset = Math.Round((_offset + (delta > 0 ? 0.25 : -0.25)) * 4) / 4;
        _lyricsSvc.SetOffset(_trackKey, _offset);
        UpdateOffsetText();
        _lyricIndex = -2;
        UpdateLyric();
    }

    private void UpdateOffsetText()
    {
        OffsetText.Text = Math.Abs(_offset) < 0.001 ? "" : Loc.T($"ซิงก์ {_offset:+0.00;-0.00}s", $"Sync {_offset:+0.00;-0.00}s");
    }

    // ---------- ที่พักไฟล์ ----------
    private enum Tab { Music, Files, Clip, Today, Ask, Note, Sys, Tools, Calc, Cal }
    private Tab _tab = Tab.Music;

    private readonly ShelfService _shelf = new();
    private readonly Dictionary<string, ImageSource?> _iconCache = new(StringComparer.OrdinalIgnoreCase);
    private bool _draggingOut;      // กำลังลากไฟล์ออกจากที่พักของเราเอง
    private bool _dropHighlight;    // กำลังมีไฟล์ลากมาอยู่เหนือ notch
    private bool _clearArmed;       // กด Loc.T("ล้างทั้งหมด", "Clear all") ครั้งแรกแล้ว รอกดยืนยัน
    private DispatcherTimer? _clearTimer;
    private Point _dragStart;
    private string? _dragPath;

    private static readonly Brush TabOnBrush = Frozen(new SolidColorBrush(Color.FromArgb(0x44, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush DropStrokeOn = Frozen(new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush DropStrokeOff = Frozen(new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush DropFillOn = Frozen(new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush TileHoverBrush = Frozen(new SolidColorBrush(Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush RemoveBtnBrush = Frozen(new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF)));

    private static Brush Frozen(SolidColorBrush b) { b.Freeze(); return b; }

    // ----- ลูกกลิ้งเมาส์ -----
    // เลื่อนลง = หน้าถัดไป (เพลง -> ไฟล์ -> คลิปบอร์ด -> วันนี้), เลื่อนขึ้น = หน้าก่อนหน้า
    // หน้าไฟล์/คลิปบอร์ดที่รายการเกินจอ: เลื่อนรายการก่อน พอสุดขอบแล้วค่อยสลับหน้า
    // Ctrl + ลูกกลิ้งบนเนื้อเพลง = ปรับเวลาเนื้อเพลง
    private double _wheelAcc;
    private DateTime _lastWheel = DateTime.MinValue;
    private DateTime _lastPageSwitch = DateTime.MinValue;

    private void Pill_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!_expanded) return;
        e.Handled = true;

        if (_volOpen && VolPanel.IsMouseOver) { VolWheel(e.Delta); return; }   // ลูกกลิ้งบนแถบเสียง = ปรับเสียง ไม่ใช่สลับหน้า

        if ((GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0)
        {
            if (_tab == Tab.Music && LyricStrip.IsMouseOver) AdjustLyricOffset(e.Delta);
            return;
        }

        bool up = e.Delta > 0;

        if (_tab == Tab.Note && NoteWheel(e.Delta)) { _wheelAcc = 0; return; }

        ScrollViewer? listScroll = _tab == Tab.Files ? ShelfScroll : _tab == Tab.Clip ? ClipScroll : _tab == Tab.Ask ? AskScroll : _tab == Tab.Tools ? _toolsScroll : _tab == Tab.Calc ? _calcScroll : _tab == Tab.Cal ? _calScroll : null;
        if (listScroll != null)
        {
            double max = listScroll.ScrollableHeight;
            double off = listScroll.VerticalOffset;
            if (max > 0 && ((up && off > 0) || (!up && off < max)))
            {
                listScroll.ScrollToVerticalOffset(Math.Clamp(off - e.Delta / 2.5, 0, max));
                _wheelAcc = 0;
                return;
            }
        }

        // ทัชแพดส่งค่าทีละนิด เลยสะสมไว้ให้ครบหนึ่งก้าวก่อนค่อยสลับ
        var now = DateTime.UtcNow;
        if ((now - _lastWheel).TotalMilliseconds > 400 || Math.Sign(_wheelAcc) != Math.Sign(e.Delta)) _wheelAcc = 0;
        _lastWheel = now;
        _wheelAcc += e.Delta;

        if (Math.Abs(_wheelAcc) < 120) return;
        bool forward = _wheelAcc < 0;
        if (S.InvertWheel) forward = !forward;
        _wheelAcc = 0;

        if ((now - _lastPageSwitch).TotalMilliseconds < 300) return;
        _lastPageSwitch = now;

        var tabs = ActiveTabs();
        int i = tabs.IndexOf(_tab);
        int j = Math.Clamp(i + (forward ? 1 : -1), 0, tabs.Count - 1);
        if (j != i) SetTab(tabs[j]);
    }

    private List<Tab> ActiveTabs()
    {
        return PageConfig.Shown().Select(FromKey).ToList();
    }

    private void TabMusic_Click(object sender, MouseButtonEventArgs e) => SetTab(Tab.Music);
    private void TabFiles_Click(object sender, MouseButtonEventArgs e) => SetTab(Tab.Files);
    private void TabClip_Click(object sender, MouseButtonEventArgs e) => SetTab(Tab.Clip);
    private void TabAsk_Click(object sender, MouseButtonEventArgs e) => SetTab(Tab.Ask);
    private void TabNote_Click(object sender, MouseButtonEventArgs e) => SetTab(Tab.Note);
    private void TabSys_Click(object sender, MouseButtonEventArgs e) => SetTab(Tab.Sys);
    private void TabTools_Click(object sender, MouseButtonEventArgs e) => SetTab(Tab.Tools);
    private void TabCalc_Click(object sender, MouseButtonEventArgs e) => SetTab(Tab.Calc);
    private void TabCal_Click(object sender, MouseButtonEventArgs e) => SetTab(Tab.Cal);

    private void SetTab(Tab tab, bool animate = true)
    {
        if (tab == _tab) return;
        var order = ActiveTabs();
        int ia = order.IndexOf(tab), ib = order.IndexOf(_tab);
        int dir = ia >= 0 && ib >= 0 ? (ia > ib ? 1 : -1) : ((int)tab > (int)_tab ? 1 : -1);
        if (_typing) EndTyping(restoreFocus: true);
        _tab = tab;
        if (_tabsShown) _tabsPinUntil = DateTime.UtcNow.AddMilliseconds(2500);
        UpdateMascotActivity();

        MusicPage.Visibility = tab == Tab.Music ? Visibility.Visible : Visibility.Collapsed;
        ShelfPage.Visibility = tab == Tab.Files ? Visibility.Visible : Visibility.Collapsed;
        ClipPage.Visibility = tab == Tab.Clip ? Visibility.Visible : Visibility.Collapsed;
        TodayPage.Visibility = tab == Tab.Today ? Visibility.Visible : Visibility.Collapsed;
        AskPage.Visibility = tab == Tab.Ask ? Visibility.Visible : Visibility.Collapsed;
        NotePage.Visibility = tab == Tab.Note ? Visibility.Visible : Visibility.Collapsed;
        SysPage.Visibility = tab == Tab.Sys ? Visibility.Visible : Visibility.Collapsed;
        ToolsPage.Visibility = tab == Tab.Tools ? Visibility.Visible : Visibility.Collapsed;
        CalcPage.Visibility = tab == Tab.Calc ? Visibility.Visible : Visibility.Collapsed;
        CalPage.Visibility = tab == Tab.Cal ? Visibility.Visible : Visibility.Collapsed;
        RelayoutExpanded(animate);   // ขนาด/ระยะขอบตามหน้าใหม่ (หน้าเพลงเตี้ยกว่าหน้าอื่น; โหมดเนื้อเพลงกว้างกว่า)
        UpdateSysPolling();
        UpdateTabVisuals();
        if (tab == Tab.Files) RebuildShelf();
        if (tab == Tab.Clip) RebuildClip();
        if (tab == Tab.Today) RebuildToday();
        if (tab == Tab.Ask) RenderAsk();
        if (tab == Tab.Note) UpdateNoteUi();
        if (tab == Tab.Tools) OnToolsTabShown();
        if (tab == Tab.Calc) OnCalcTabShown();
        if (tab == Tab.Cal) OnCalTabShown();
        UpdateToolsPolling();

        if (animate)
        {
            FrameworkElement page = tab == Tab.Music ? MusicPage : tab == Tab.Files ? ShelfPage : tab == Tab.Clip ? ClipPage : tab == Tab.Ask ? AskPage : tab == Tab.Note ? NotePage : tab == Tab.Sys ? SysPage : tab == Tab.Tools ? ToolsPage : tab == Tab.Calc ? CalcPage : tab == Tab.Cal ? CalPage : TodayPage;
            page.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(PageMs * Spd))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            });
            BlurIn(page, 5, PageMs);

            // หน้าใหม่สไลด์เข้ามาจากทิศที่เลื่อนไป (ไปหน้าถัดไป = เข้ามาจากขวา)
            if (page.RenderTransform is not TranslateTransform tt || tt.IsFrozen)
                page.RenderTransform = tt = new TranslateTransform();
            tt.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(dir * 34, 0, TimeSpan.FromMilliseconds(PageMs * Spd))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                });
        }
    }

    private static readonly Brush TabHoverBrush = Frozen(new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)));

    /// <summary>ไอคอนแท็บ: หน้าที่เปิดอยู่ = ไอคอนสีประจำหน้า (ไม่มีพื้น), หน้าอื่น = ขาวจาง, ชี้เมาส์ = สว่างขึ้น + พื้นจาง ๆ</summary>
    private void PaintTab(Border b, System.Windows.Shapes.Path icon, bool active, Brush? color = null)
    {
        b.Background = !active && b.IsMouseOver ? TabHoverBrush : Brushes.Transparent;
        icon.Stroke = active && color != null ? color : Brushes.White;
        icon.Opacity = active ? 1 : b.IsMouseOver ? 0.9 : 0.5;
    }

    private void UpdateTabVisuals()
    {
        PaintTab(TabMusic, TabMusicIcon, _tab == Tab.Music, TabColor(Tab.Music));
        PaintTab(TabFiles, TabFilesIcon, _tab == Tab.Files, TabColor(Tab.Files));
        PaintTab(TabClip, TabClipIcon, _tab == Tab.Clip, TabColor(Tab.Clip));
        PaintTab(TabToday, TabTodayIcon, _tab == Tab.Today, TabColor(Tab.Today));
        PaintTab(TabAsk, TabAskIcon, _tab == Tab.Ask, TabColor(Tab.Ask));
        PaintTab(TabNote, TabNoteIcon, _tab == Tab.Note, TabColor(Tab.Note));
        PaintTab(TabSys, TabSysIcon, _tab == Tab.Sys, TabColor(Tab.Sys));
        PaintTab(TabTools, TabToolsIcon, _tab == Tab.Tools, TabColor(Tab.Tools));
        PaintTab(TabCalc, TabCalcIcon, _tab == Tab.Calc, TabColor(Tab.Calc));
        PaintTab(TabCal, TabCalIcon, _tab == Tab.Cal, TabColor(Tab.Cal));
        PaintTab(TabGear, TabGearIcon, false);
    }

    private void Tab_HoverChanged(object sender, MouseEventArgs e) => UpdateTabVisuals();

    private void TabGear_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        OpenSettings();
    }

    private void ApplyClipTabState() => ApplyPages();

    private string _shelfFilter = "";
    private int _shelfShown = -1;           // จำนวนที่โชว์หลังกรองด้วยช่องค้นหา (-1 = ยังไม่เคยสร้าง)
    private TextBox? _shelfSearchBox;

    private void UpdateShelfHeader()
    {
        int n = _shelf.Items.Count;
        bool noMatch = n > 0 && _shelfShown == 0;
        TabFilesBadge.Text = n > 99 ? "99+" : n.ToString();
        TabFilesBadge.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
        TabFiles.ToolTip = n > 0 ? Loc.T($"ไฟล์ ({n})", $"Files ({n})") : Loc.T("ไฟล์", "Files");
        ShelfCountText.Text = n == 0 ? Loc.T("ที่พักไฟล์", "File shelf") : Loc.T($"ที่พักไฟล์ · {n} รายการ", $"File shelf · {n} items");
        ShelfClearText.Visibility = n == 0 ? Visibility.Collapsed : Visibility.Visible;
        ShelfEmptyText.Text = _dropHighlight ? Loc.T("ปล่อยเพื่อพักไว้ที่นี่", "Drop to keep it here")
            : noMatch ? Loc.T("ไม่พบรายการที่ค้นหา", "No matches")
            : Loc.T("ลากไฟล์ ข้อความ หรือลิงก์มาวางที่นี่", "Drop files, text or links here");
        ShelfEmptyText.Opacity = _dropHighlight ? 0.9 : 0.45;
        ShelfEmptyText.Visibility = n == 0 || _dropHighlight || noMatch ? Visibility.Visible : Visibility.Collapsed;
        DropFrame.Visibility = n == 0 || _dropHighlight ? Visibility.Visible : Visibility.Collapsed;
        if (_shelfSearchBox?.Parent is Grid g && g.Parent is Border sb)
            sb.Visibility = n == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void SetDropHighlight(bool on)
    {
        if (_dropHighlight == on) return;
        _dropHighlight = on;

        DropFrame.Stroke = on ? DropStrokeOn : DropStrokeOff;
        DropFrame.Fill = on ? DropFillOn : Brushes.Transparent;
        UpdateShelfHeader();
    }

    private void RebuildShelf()
    {
        ShelfPanel.Children.Clear();
        int shown = 0;
        foreach (var it in _shelf.Items)
        {
            if (!ShelfLogic.Matches(_shelfFilter, ShelfLogic.SearchText(it))) continue;
            ShelfPanel.Children.Add(BuildTile(it));
            shown++;
        }
        _shelfShown = shown;
        UpdateShelfHeader();
    }

    private static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    private Button MiniIconButton(string glyph, string tip, double size)
    {
        return new Button
        {
            Style = (Style)FindResource("IconButton"),
            Content = glyph, FontSize = size > 18 ? 9 : 8, Width = size, Height = size,
            Background = RemoveBtnBrush, ToolTip = tip,
        };
    }

    private FrameworkElement BuildTile(ShelfItem it)
    {
        bool isFile = it.Kind == ShelfKind.File;
        string path = it.Value;
        bool missing = ShelfService.IsMissing(it);
        string name = ShelfLogic.Label(it);

        FrameworkElement icon;
        if (isFile)
        {
            if (!_iconCache.TryGetValue(path, out var img))
            {
                img = !missing ? FileIcons.Thumbnail(path) : null;
                bool isThumb = img != null;
                img ??= FileIcons.Icon(path, !missing);
                _iconCache[path] = img;
                _thumbPaths[path] = isThumb;
            }
            bool thumb = _thumbPaths.TryGetValue(path, out var t) && t;
            icon = new Border
            {
                Width = 36, Height = 36, CornerRadius = new CornerRadius(thumb ? 7 : 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                Background = img != null
                    ? new ImageBrush(img) { Stretch = thumb ? Stretch.UniformToFill : Stretch.Uniform }
                    : new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)),
            };
            RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
        }
        else
        {
            var glyph = it.Kind == ShelfKind.Link
                ? new TextBlock { Text = "\uE71B", FontFamily = IconFont, FontSize = 18 }
                : new TextBlock { Text = "Aa", FontSize = 14, FontWeight = FontWeights.SemiBold };
            glyph.Foreground = Brushes.White;
            glyph.Opacity = 0.85;
            glyph.HorizontalAlignment = HorizontalAlignment.Center;
            glyph.VerticalAlignment = VerticalAlignment.Center;
            icon = new Border
            {
                Width = 36, Height = 36, CornerRadius = new CornerRadius(9), Background = ClipLeadBg,
                HorizontalAlignment = HorizontalAlignment.Center, Child = glyph,
            };
        }

        var label = new TextBlock
        {
            Text = name, FontSize = 10.5, Foreground = Brushes.White, Opacity = 0.85,
            TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 28, Margin = new Thickness(0, 3, 0, 0),
        };

        var stack = new StackPanel();
        stack.Children.Add(icon);
        stack.Children.Add(label);

        var remove = MiniIconButton("\uE711", isFile ? Loc.T("เอาออกจากที่พัก (ไม่ลบไฟล์จริง)", "Remove from shelf (the file is not deleted)") : Loc.T("เอาออกจากที่พัก", "Remove from shelf"), 18);
        remove.HorizontalAlignment = HorizontalAlignment.Right;
        remove.VerticalAlignment = VerticalAlignment.Top;
        remove.Margin = new Thickness(0, -2, -2, 0);
        remove.Click += (_, _) =>
        {
            _shelf.Remove(it);
            if (isFile) { _iconCache.Remove(path); _thumbPaths.Remove(path); }
            RebuildShelf();
        };

        var pin = MiniIconButton(it.Pinned ? "\uE840" : "\uE718", it.Pinned ? Loc.T("เลิกปักหมุด", "Unpin") : Loc.T("ปักหมุดไว้บนสุด", "Pin to top"), 18);
        pin.HorizontalAlignment = HorizontalAlignment.Left;
        pin.VerticalAlignment = VerticalAlignment.Top;
        pin.Margin = new Thickness(-2, -2, 0, 0);
        pin.Click += (_, _) => { _shelf.TogglePin(it); RebuildShelf(); };

        var share = MiniIconButton("\uE72D", Loc.T("แชร์ผ่าน Windows", "Share with Windows"), 18);
        share.HorizontalAlignment = HorizontalAlignment.Left;
        share.VerticalAlignment = VerticalAlignment.Top;
        share.Margin = new Thickness(17, -2, 0, 0);
        share.Click += (_, _) => ShareShelfItem(it);

        var host = new Grid();
        host.Children.Add(stack);
        host.Children.Add(pin);
        host.Children.Add(share);
        host.Children.Add(remove);

        string tip = it.Kind switch
        {
            ShelfKind.File => missing ? Loc.T("ไม่พบไฟล์ต้นทางแล้ว\n", "Original file not found\n") + path : path,
            ShelfKind.Link => it.Value + Loc.T("\n(คลิก = เปิดในเบราว์เซอร์)", "\n(click = open in browser)"),
            _ => (it.Value.Length > 300 ? it.Value[..300] + "…" : it.Value) + Loc.T("\n(คลิก = คัดลอก)", "\n(click = copy)"),
        };
        var tile = new Border
        {
            Width = 72, Height = 76, Margin = new Thickness(2), Padding = new Thickness(4, 5, 4, 3),
            CornerRadius = new CornerRadius(10), Background = Brushes.Transparent, AllowDrop = true,
            Opacity = missing ? 0.4 : 1, Child = host, ToolTip = tip,
        };

        void Rest()
        {
            remove.Visibility = missing ? Visibility.Visible : Visibility.Collapsed; // ไฟล์หายแล้วให้ปุ่มลบโชว์ตลอด
            pin.Visibility = it.Pinned ? Visibility.Visible : Visibility.Collapsed;
            share.Visibility = Visibility.Collapsed;
        }
        Rest();
        tile.MouseEnter += (_, _) =>
        {
            tile.Background = TileHoverBrush;
            remove.Visibility = Visibility.Visible;
            pin.Visibility = Visibility.Visible;
            share.Visibility = missing ? Visibility.Collapsed : Visibility.Visible;
        };
        tile.MouseLeave += (_, _) =>
        {
            tile.Background = Brushes.Transparent;
            Rest();
        };

        // กดค้างแล้วลาก = ลากออกไปวางที่อื่น (ไฟล์/ข้อความ/ลิงก์) กดเฉย ๆ = ลิงก์เปิดเบราว์เซอร์ ข้อความคัดลอก
        tile.PreviewMouseLeftButtonDown += (_, e) => { _dragStart = e.GetPosition(this); _dragPath = it.Id; };
        tile.MouseLeftButtonUp += (_, _) =>
        {
            bool click = _dragPath == it.Id;
            _dragPath = null;
            if (click) ShelfTileClick(it, label, name);
        };
        tile.MouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed || _dragPath != it.Id) return;
            var pos = e.GetPosition(this);
            if (Math.Abs(pos.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(pos.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            _dragPath = null;
            StartDragOut(it);
        };

        return tile;
    }

    private void ShelfTileClick(ShelfItem it, TextBlock label, string name)
    {
        if (it.Kind == ShelfKind.Link)
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(it.Value) { UseShellExecute = true }); }
            catch { }
            return;
        }
        if (it.Kind != ShelfKind.Text) return;

        bool ok = false;
        for (int i = 0; i < 3 && !ok; i++)
        {
            try { Clipboard.SetDataObject(it.Value, true); ok = true; }
            catch { System.Threading.Thread.Sleep(60); }
        }
        label.Text = ok ? Loc.T("คัดลอกแล้ว", "Copied") : Loc.T("คัดลอกไม่ได้", "Couldn't copy");
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1100) };
        timer.Tick += (_, _) => { timer.Stop(); label.Text = name; };
        timer.Start();
    }

    private readonly Dictionary<string, bool> _thumbPaths = new(StringComparer.OrdinalIgnoreCase);

    private void StartDragOut(ShelfItem it)
    {
        bool isFile = it.Kind == ShelfKind.File;
        if (isFile && !ShelfService.Exists(it.Value)) return;

        _draggingOut = true;
        try
        {
            var data = isFile
                ? new DataObject(DataFormats.FileDrop, new[] { it.Value })
                : new DataObject(DataFormats.UnicodeText, it.Value);
            // ค่าเริ่มต้นอนุญาตเฉพาะ "คัดลอก" ไฟล์ต้นฉบับจึงไม่ถูกย้าย/ลบ (เปิด "ย้าย" ได้ในหน้าตั้งค่า)
            bool move = isFile && S.ShelfMoveOnDrag;
            var result = DragDrop.DoDragDrop(ShelfPanel, data,
                move ? DragDropEffects.Copy | DragDropEffects.Move : DragDropEffects.Copy);

            if (move && result == DragDropEffects.Move)
            {
                _shelf.Remove(it);
                _iconCache.Remove(it.Value);
                _thumbPaths.Remove(it.Value);
                RebuildShelf();
            }
        }
        catch { }
        finally { _draggingOut = false; }
    }

    // ---------- แชร์ผ่าน Windows ----------

    private void ShareShelfItem(ShelfItem it)
    {
        var c = new ShareContent { Title = ShelfLogic.Label(it) };
        switch (it.Kind)
        {
            case ShelfKind.File:
                if (!ShelfService.Exists(it.Value)) return;
                c.Files.Add(it.Value);
                break;
            case ShelfKind.Link:
                if (!Uri.TryCreate(it.Value, UriKind.Absolute, out var u)) return;
                c.Link = u;
                break;
            default:
                c.Text = it.Value;
                break;
        }
        DoShare(c);
    }

    private void ShareClip(ClipItem it)
    {
        var c = new ShareContent { Title = "NotchLite" };
        switch (it.Kind)
        {
            case ClipKind.Text:
            {
                var cls = ShelfLogic.Classify(it.Text);
                if (cls?.Kind == ShelfKind.Link && Uri.TryCreate(cls.Value.Value, UriKind.Absolute, out var u)) c.Link = u;
                else c.Text = it.Text;
                c.Title = FirstLine(it.Text ?? "", 60);
                break;
            }
            case ClipKind.Image:
                if (!File.Exists(ClipboardService.ImagePath(it))) return;
                c.Files.Add(ClipboardService.ImagePath(it));
                c.Title = Loc.T("รูปภาพ", "Image");
                break;
            default:
                foreach (var p in it.Paths ?? Array.Empty<string>())
                    if (ShelfService.Exists(p)) c.Files.Add(p);
                if (c.Files.Count == 0) return;
                c.Title = Path.GetFileName(c.Files[0].TrimEnd('\\', '/'));
                break;
        }
        DoShare(c);
    }

    private void DoShare(ShareContent c)
    {
        if (WinShare.Show(c, out var err)) return;
        ShowHud(new HudMessage("\uE783", err ?? Loc.T("แชร์ไม่ได้", "Couldn't share"), "", "#FF453A", null, 2200));
    }

    // ---------- ช่องค้นหา (หัวหน้าที่พักไฟล์ / ประวัติคลิปบอร์ด) ----------

    private void InitSearchBoxes()
    {
        try
        {
            var shelfBox = BuildToolsInput(Loc.T("ค้นหา", "Search"), _ => false, q => { _shelfFilter = q.Trim(); RebuildShelf(); }, out _shelfSearchBox, 60, escClearsFirst: true);
            var clipBox = BuildToolsInput(Loc.T("ค้นหา", "Search"), _ => false, q => { _clipFilter = q.Trim(); RebuildClip(); }, out _clipSearchBox, 60, escClearsFirst: true);
            foreach (var (b, host) in new[] { (shelfBox, ShelfCountText.Parent as Grid), (clipBox, ClipCountText.Parent as Grid) })
            {
                b.Height = 22;
                b.Width = 120;
                b.Margin = new Thickness(0, 0, 78, 0);   // เว้นที่ให้ปุ่ม Loc.T("ล้างทั้งหมด", "Clear all") ทางขวา
                b.HorizontalAlignment = HorizontalAlignment.Right;
                b.VerticalAlignment = VerticalAlignment.Center;
                host?.Children.Add(b);
            }
            UpdateShelfHeader();
            UpdateClipHeader();
        }
        catch { /* ช่องค้นหาพังก็ไม่ควรทำให้ notch ล่ม */ }
    }

    // ---------- ประวัติคลิปบอร์ด ----------
    private bool _clipClearArmed;
    private DispatcherTimer? _clipClearTimer;
    private readonly Dictionary<string, ImageSource?> _clipThumbs = new();
    private readonly Dictionary<string, ImageSource?> _clipIcons = new(StringComparer.OrdinalIgnoreCase);

    private static readonly Brush ClipLeadBg = Frozen(new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush ClipOkBrush = Frozen(new SolidColorBrush(Color.FromRgb(0x34, 0xC7, 0x59)));

    internal int ClipCount => _clip?.Items.Count ?? 0;
    internal bool OcrHotkeyBlocked => _ocr?.HotkeyBlocked ?? false;
    internal void ClearClipboardHistory() => _clip?.Clear(keepPinned: false);

    private void OnClipChanged()
    {
        UpdateClipHeader();
        if (_tab == Tab.Clip) RebuildClip();
    }

    private string _clipFilter = "";
    private int _clipShown = -1;            // จำนวนที่โชว์หลังกรองด้วยช่องค้นหา (-1 = ยังไม่เคยสร้าง)
    private TextBox? _clipSearchBox;

    private void UpdateClipHeader()
    {
        int n = _clip?.Items.Count ?? 0;
        bool noMatch = n > 0 && _clipShown == 0;
        ClipCountText.Text = n == 0 ? Loc.T("ประวัติคลิปบอร์ด", "Clipboard history") : Loc.T($"ประวัติคลิปบอร์ด · {n} รายการ", $"Clipboard history · {n} items");
        ClipClearText.Visibility = n == 0 ? Visibility.Collapsed : Visibility.Visible;
        ClipEmptyText.Text = noMatch ? Loc.T("ไม่พบรายการที่ค้นหา", "No matches") : Loc.T("ยังไม่มีอะไรในประวัติ ลองคัดลอกข้อความ รูป หรือไฟล์ดู", "Nothing here yet. Try copying some text, an image or a file.");
        ClipEmptyText.Visibility = n == 0 || noMatch ? Visibility.Visible : Visibility.Collapsed;
        if (_clipSearchBox?.Parent is Grid g && g.Parent is Border sb)
            sb.Visibility = n == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void RebuildClip()
    {
        ClipPanel.Children.Clear();
        var items = _clip?.Items;
        if (items != null)
        {
            var live = new HashSet<string>(items.Select(i => i.Id));
            foreach (var k in _clipThumbs.Keys.Where(k => !live.Contains(k)).ToList()) _clipThumbs.Remove(k);
            int shown = 0;
            foreach (var it in items)
            {
                if (!ShelfLogic.Matches(_clipFilter, ClipboardService.SearchText(it))) continue;
                ClipPanel.Children.Add(BuildClipRow(it));
                shown++;
            }
            _clipShown = shown;
        }
        UpdateClipHeader();
    }

    private static string RelTime(DateTime t)
    {
        var d = DateTime.Now - t;
        if (d.TotalSeconds < 45) return Loc.T("เมื่อครู่", "just now");
        if (d.TotalMinutes < 60) return Loc.T($"{Math.Max(1, (int)d.TotalMinutes)} นาที", $"{Math.Max(1, (int)d.TotalMinutes)} min");
        if (d.TotalHours < 24) return Loc.T($"{(int)d.TotalHours} ชม.", $"{(int)d.TotalHours} h");
        if (d.TotalDays < 2) return Loc.T("เมื่อวาน", "yesterday");
        return Loc.T($"{(int)d.TotalDays} วัน", $"{(int)d.TotalDays} d");
    }

    private static string FirstLine(string s, int max = 140)
    {
        if (s.Length > 600) s = s[..600];
        foreach (var raw in s.Split('\n'))
        {
            var t = System.Text.RegularExpressions.Regex.Replace(raw, @"\s+", " ").Trim();
            if (t.Length == 0) continue;
            return t.Length > max ? t[..max] : t;
        }
        return "";
    }

    private ImageSource? ClipThumb(ClipItem it)
    {
        if (_clipThumbs.TryGetValue(it.Id, out var cached)) return cached;
        ImageSource? img = null;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri(ClipboardService.ImagePath(it));
            bmp.DecodePixelWidth = 80;
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();
            img = bmp;
        }
        catch { }
        _clipThumbs[it.Id] = img;
        return img;
    }

    private FrameworkElement BuildClipRow(ClipItem it)
    {
        FrameworkElement lead;
        string title;
        string? tip = null;

        switch (it.Kind)
        {
            case ClipKind.Image:
            {
                var img = ClipThumb(it);
                lead = new Border
                {
                    Width = 30, Height = 30, CornerRadius = new CornerRadius(7),
                    Background = img != null ? new ImageBrush(img) { Stretch = Stretch.UniformToFill } : ClipLeadBg,
                };
                RenderOptions.SetBitmapScalingMode(lead, BitmapScalingMode.HighQuality);
                title = Loc.T($"รูปภาพ  {it.Width} × {it.Height}", $"Image  {it.Width} × {it.Height}");
                break;
            }
            case ClipKind.Files:
            {
                string first = it.Paths?.FirstOrDefault() ?? "";
                if (!_clipIcons.TryGetValue(first, out var icon))
                    _clipIcons[first] = icon = FileIcons.Icon(first, ShelfService.Exists(first));
                lead = new Border
                {
                    Width = 30, Height = 30, CornerRadius = new CornerRadius(7), Background = ClipLeadBg,
                    Child = new Image { Source = icon, Width = 20, Height = 20 },
                };
                string name = Path.GetFileName(first.TrimEnd('\\', '/'));
                if (string.IsNullOrEmpty(name)) name = first;
                int n = it.Paths?.Length ?? 0;
                title = n > 1 ? Loc.T($"{name} และอีก {n - 1} ไฟล์", $"{name} and {n - 1} more") : name;
                tip = string.Join("\n", (it.Paths ?? Array.Empty<string>()).Take(12));
                break;
            }
            default:
            {
                lead = new Border
                {
                    Width = 30, Height = 30, CornerRadius = new CornerRadius(7), Background = ClipLeadBg,
                    Child = new TextBlock
                    {
                        Text = "Aa", FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White,
                        Opacity = 0.8, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    },
                };
                title = FirstLine(it.Text ?? "");
                if (title.Length == 0) title = Loc.T("(ว่าง)", "(empty)");
                string t = it.Text ?? "";
                tip = t.Length > 300 ? t[..300] + "…" : t;
                break;
            }
        }

        lead.VerticalAlignment = VerticalAlignment.Center;
        lead.Margin = new Thickness(5, 0, 9, 0);

        var titleBlock = new TextBlock
        {
            Text = title, Foreground = Brushes.White, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var meta = new TextBlock
        {
            Text = RelTime(it.Time), Foreground = Brushes.White, Opacity = 0.42, FontSize = 10.5,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 10, 0),
        };
        var remove = new Button
        {
            Style = (Style)FindResource("IconButton"),
            Content = "\uE711", FontSize = 8, Width = 20, Height = 20,
            Background = RemoveBtnBrush, Margin = new Thickness(0, 0, 7, 0),
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right,
            ToolTip = Loc.T("เอาออกจากประวัติ", "Remove from history"),
        };
        remove.Click += (_, _) => _clip?.Remove(it);

        var pin = MiniIconButton(it.Pinned ? "\uE840" : "\uE718", it.Pinned ? Loc.T("เลิกปักหมุด", "Unpin") : Loc.T("ปักหมุดไว้บนสุด", "Pin to top"), 20);
        pin.Margin = new Thickness(0, 0, 3, 0);
        pin.VerticalAlignment = VerticalAlignment.Center;
        pin.Click += (_, _) => _clip?.TogglePin(it);
        var share = MiniIconButton("\uE72D", Loc.T("แชร์ผ่าน Windows", "Share with Windows"), 20);
        share.Margin = new Thickness(0, 0, 3, 0);
        share.VerticalAlignment = VerticalAlignment.Center;
        share.Click += (_, _) => ShareClip(it);
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed,
        };
        actions.Children.Add(pin);
        actions.Children.Add(share);
        actions.Children.Add(remove);

        // มุมขวาตอนไม่ชี้: ไอคอนหมุด (ถ้าปักไว้) + เวลา
        var metaHost = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        if (it.Pinned)
            metaHost.Children.Add(new TextBlock
            {
                Text = "\uE840", FontFamily = IconFont, FontSize = 10, Foreground = Brushes.White, Opacity = 0.7,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 2, 0),
            });
        metaHost.Children.Add(meta);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(lead, 0); Grid.SetColumn(titleBlock, 1); Grid.SetColumn(metaHost, 2); Grid.SetColumn(actions, 2);
        grid.Children.Add(lead);
        grid.Children.Add(titleBlock);
        grid.Children.Add(metaHost);
        grid.Children.Add(actions);

        var row = new Border
        {
            Height = 38, Margin = new Thickness(0, 0, 0, 2), CornerRadius = new CornerRadius(10),
            Background = Brushes.Transparent, Cursor = Cursors.Hand, Child = grid,
        };
        if (!string.IsNullOrEmpty(tip)) row.ToolTip = tip;

        row.MouseEnter += (_, _) =>
        {
            row.Background = TileHoverBrush;
            metaHost.Visibility = Visibility.Hidden;
            actions.Visibility = Visibility.Visible;
        };
        row.MouseLeave += (_, _) =>
        {
            row.Background = Brushes.Transparent;
            metaHost.Visibility = Visibility.Visible;
            actions.Visibility = Visibility.Collapsed;
        };

        // กดรายการ = คัดลอกกลับเข้าคลิปบอร์ด (แล้วกด Ctrl+V เองที่ปลายทาง)
        row.MouseLeftButtonUp += (_, _) =>
        {
            bool ok = _clip?.CopyBack(it) ?? false;
            meta.Text = ok ? Loc.T("คัดลอกแล้ว", "Copied") : Loc.T("คัดลอกไม่ได้", "Couldn't copy");
            meta.Foreground = ok ? ClipOkBrush : Brushes.OrangeRed;
            meta.Opacity = 1;
            metaHost.Visibility = Visibility.Visible;
            actions.Visibility = Visibility.Collapsed;

            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1100) };
            t.Tick += (_, _) =>
            {
                t.Stop();
                meta.Text = RelTime(it.Time);
                meta.Foreground = Brushes.White;
                meta.Opacity = 0.42;
            };
            t.Start();
        };

        return row;
    }

    private void ClipClear_Click(object sender, MouseButtonEventArgs e)
    {
        if (!_clipClearArmed)
        {
            _clipClearArmed = true;
            ClipClearText.Text = Loc.T("กดซ้ำเพื่อล้าง", "Click again to clear");
            ClipClearText.Opacity = 1;
            if (_clipClearTimer == null)
            {
                _clipClearTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2500) };
                _clipClearTimer.Tick += (_, _) => DisarmClipClear();
            }
            _clipClearTimer.Stop();
            _clipClearTimer.Start();
            return;
        }

        DisarmClipClear();
        _clip?.Clear(keepPinned: true);
    }

    private void DisarmClipClear()
    {
        _clipClearTimer?.Stop();
        if (!_clipClearArmed) return;
        _clipClearArmed = false;
        ClipClearText.Text = Loc.T("ล้างทั้งหมด", "Clear all");
        ClipClearText.Opacity = 0.55;
    }

    // ----- รับไฟล์ที่ลากมาวาง -----
    private void Window_DragEnter(object sender, DragEventArgs e) => HandleDragOver(e);
    private void Window_DragOver(object sender, DragEventArgs e) => HandleDragOver(e);

    private void HandleDragOver(DragEventArgs e)
    {
        e.Handled = true;
        if (LauncherDropAccepts(e.Data)) { e.Effects = DragDropEffects.Copy; return; }
        if (CalDropAccepts(e.Data))
        {
            if (!_expanded) SetExpanded(true, keepTab: true);
            if (_tab != Tab.Cal) SetTab(Tab.Cal);
            e.Effects = DragDropEffects.Copy;
            SetDropHighlight(true);
            return;
        }
        if (_draggingOut || !ShelfDropAccepts(e.Data) || !ActiveTabs().Contains(Tab.Files))
        {
            e.Effects = DragDropEffects.None;
            return;
        }

        if (!_expanded) SetExpanded(true, keepTab: S.ShelfAutoSwitch);
        if (S.ShelfAutoSwitch) SetTab(Tab.Files);

        // ปิดสลับอัตโนมัติ: วางได้เฉพาะตอนเปิดแท็บไฟล์อยู่แล้ว
        if (_tab != Tab.Files)
        {
            e.Effects = DragDropEffects.None;
            return;
        }

        e.Effects = DragDropEffects.Copy;
        SetDropHighlight(true);
    }

    private void Window_DragLeave(object sender, DragEventArgs e)
    {
        // DragLeave ยิงตอนเมาส์ข้ามระหว่างชิ้นส่วนภายใน notch ด้วย เลยเช็คว่าเมาส์ออกนอกจริงไหม
        if (!IsCursorInExpandedZone()) SetDropHighlight(false);
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        SetDropHighlight(false);
        if (LauncherDropAccepts(e.Data)) { e.Effects = DragDropEffects.Copy; HandleLauncherDrop(e.Data); return; }
        if (CalDropAccepts(e.Data)) { e.Effects = DragDropEffects.Copy; HandleCalDrop(e.Data); return; }
        if (_draggingOut || !ShelfDropAccepts(e.Data)) return;

        e.Effects = DragDropEffects.Copy;
        if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files)
            _shelf.Add(files);
        else
            _shelf.AddText(ReadDroppedText(e.Data));
        RebuildShelf();
    }

    /// <summary>ที่พักรับไฟล์ หรือข้อความ/ลิงก์ที่ลากมาจากเบราว์เซอร์หรือเอกสาร</summary>
    private static bool ShelfDropAccepts(IDataObject d) =>
        d.GetDataPresent(DataFormats.FileDrop) || d.GetDataPresent(DataFormats.UnicodeText) || d.GetDataPresent(DataFormats.Text);

    private static string? ReadDroppedText(IDataObject d)
    {
        try
        {
            if (d.GetDataPresent(DataFormats.UnicodeText) && d.GetData(DataFormats.UnicodeText) is string u) return u;
            if (d.GetDataPresent(DataFormats.Text) && d.GetData(DataFormats.Text) is string t) return t;
        }
        catch { }
        return null;
    }

    private bool IsCursorInExpandedZone()
    {
        if (!GetCursorPos(out POINT p)) return false;
        Point local = PointFromScreen(new Point(p.X, p.Y));
        return local.Y >= -2 && local.Y <= (TopGap + ExpH) * Sc + 8 &&
               Math.Abs(local.X - Width / 2) <= ExpW * Sc / 2 + 8;
    }

    // ----- ล้างทั้งหมด (กดสองครั้ง กันเผลอ) -----
    private void ShelfClear_Click(object sender, MouseButtonEventArgs e)
    {
        if (!_clearArmed)
        {
            _clearArmed = true;
            ShelfClearText.Text = Loc.T("กดซ้ำเพื่อล้าง", "Click again to clear");
            ShelfClearText.Opacity = 1;
            _clearTimer ??= CreateClearTimer();
            _clearTimer.Stop();
            _clearTimer.Start();
            return;
        }

        DisarmClear();
        _shelf.Clear(keepPinned: true);
        _iconCache.Clear();
        _thumbPaths.Clear();
        RebuildShelf();
    }

    private DispatcherTimer CreateClearTimer()
    {
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2500) };
        t.Tick += (_, _) => DisarmClear();
        return t;
    }

    private void DisarmClear()
    {
        _clearTimer?.Stop();
        if (!_clearArmed) return;
        _clearArmed = false;
        ShelfClearText.Text = Loc.T("ล้างทั้งหมด", "Clear all");
        ShelfClearText.Opacity = 0.55;
    }

    // ---------- tray (ไว้ออกจากโปรแกรม) ----------
    /// <summary>ไอคอน tray ของโปรแกรม (โหลดหลายทางสำรองกันใน AppIcon ถ้าพลาดหมดถึงใช้ไอคอนทั่วไป)</summary>
    private static System.Drawing.Icon LoadTrayIcon() => AppIcon.Tray();

    private void SetupTray()
    {
        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add(Loc.T("ตั้งค่า…", "Settings…"), null, (_, _) => Dispatcher.BeginInvoke(new Action(OpenSettings)));
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add(Loc.T("ออกจาก NotchLite", "Quit NotchLite"), null, (_, _) => Application.Current.Shutdown());

        _tray = new System.Windows.Forms.NotifyIcon
        {
            Icon = LoadTrayIcon(),
            Text = Loc.T("NotchLite v0.21.12 (ดับเบิลคลิก = ตั้งค่า)", "NotchLite v0.21.12 (double-click = settings)"),
            Visible = true,
            ContextMenuStrip = menu,
        };
        // ดับเบิลคลิกไอคอน = เปิดตั้งค่า
        _tray.DoubleClick += (_, _) => Dispatcher.BeginInvoke(new Action(OpenSettings));
    }

    // ---------- Win32 ----------
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    private const int VK_LBUTTON = 0x01;
    private const int VK_CONTROL = 0x11;

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT lpPoint);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int pquns);
}

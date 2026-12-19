using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace NotchLite;

// โครงหน้าตาตอนขยาย (v0.19): ขนาดตามหน้า, ส่วนหัว (วงแหวน/วันที่/เวลา), จุดบอกหน้า, ลูกศรเปลี่ยนหน้า,
// แถบแท็บที่โผล่ตอนชี้ขอบล่าง, แสงสีจากปกเพลง
public partial class MainWindow
{
    // ขนาด (หน่วย DIP ก่อนคูณสเกล)
    private const double ExpBaseW = 456, ExpLyricW = 596;   // กว้างปกติ / โหมดเนื้อเพลง
    private const double ExpMusicH = 197, ExpPageH = 258;   // สูงหน้าเพลง / หน้าอื่น ๆ (ไม่รวมแถบแท็บ)
    private const double TabExtraH = 36;                    // ความสูงที่เพิ่มตอนแถบแท็บโผล่
    private const double LyricW = 345;                      // กว้างตอนย่อแล้วมีเนื้อเพลง
    private const double PillR = 26;                        // มุมโค้งด้านล่างตอนขยายเต็ม
    private double CollapsedR => S.NotchRadius;                 // มุมโค้งด้านล่างตอนย่อ (ตั้งได้ที่หน้ารูปลักษณ์ ค่าเริ่มต้นเล็กกว่าตอนขยาย ไม่ให้ดูเป็นแคปซูลครึ่งวง)
    private const double EarRadius = 12;                         // รัศมีปีกโค้งเว้าข้างบน (ต้องตรงกับ Data ของ EarL/EarR ใน XAML)

    /// <summary>รัศมีมุมล่างตามความสูงของ notch ตอนนั้น: ย่ออยู่ = CollapsedR แล้วค่อย ๆ โค้งขึ้นระหว่างขยายจนถึง PillR</summary>
    private double PillRadiusFor(double h) =>
        S.FloatingStyle ? PillR : Math.Min(PillR, CollapsedR + Math.Max(0, h - CollapsedH) * 0.2);   // Floating = แคปซูลลอย (WPF บีบเหลือครึ่งความสูงเอง)

    /// <summary>เรียกทุกเฟรมจาก Pill.SizeChanged: ตั้งมุมล่าง + เส้นขอบตามขนาดปัจจุบัน</summary>
    private void ApplyPillRadius(double h)
    {
        double r = PillRadiusFor(h);
        var cr = S.FloatingStyle ? new CornerRadius(r) : new CornerRadius(0, 0, r, r);
        Pill.CornerRadius = cr;
        GlowLayer.CornerRadius = cr;
        UpdateNotchEdge();
    }

    /// <summary>เส้นขอบบาง ๆ รอบ notch รวมส่วนโค้งของปีก (ขอบของ Border เองไม่ผ่านปีก เลยวาดเป็นเส้นเดียวต่อเนื่องแทน) ใช้เฉพาะแบบ Classic + เปิดกระจก</summary>
    private void UpdateNotchEdge()
    {
        if (S.FloatingStyle || !S.GlassEnabled) { NotchEdge.Visibility = Visibility.Collapsed; return; }
        double w = Pill.ActualWidth, h = Pill.ActualHeight;
        if (w < 2 * EarRadius || h < 2 * EarRadius) { NotchEdge.Visibility = Visibility.Collapsed; return; }

        double e = EarRadius, r = Math.Min(PillRadiusFor(h), h - e - 1), W = w + 2 * e;
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(new Point(0, 0.5), false, false);
            c.ArcTo(new Point(e + 0.5, e + 0.5), new Size(e + 0.5, e), 0, false, SweepDirection.Clockwise, true, false);           // ปีกซ้าย (เว้า)
            c.LineTo(new Point(e + 0.5, h - r), true, false);                                                                    // ขอบซ้าย
            c.ArcTo(new Point(e + r, h - 0.5), new Size(r - 0.5, r - 0.5), 0, false, SweepDirection.Counterclockwise, true, false); // มุมล่างซ้าย
            c.LineTo(new Point(e + w - r, h - 0.5), true, false);                                                                // ขอบล่าง
            c.ArcTo(new Point(e + w - 0.5, h - r), new Size(r - 0.5, r - 0.5), 0, false, SweepDirection.Counterclockwise, true, false); // มุมล่างขวา
            c.LineTo(new Point(e + w - 0.5, e + 0.5), true, false);                                                              // ขอบขวา
            c.ArcTo(new Point(W, 0.5), new Size(e + 0.5, e), 0, false, SweepDirection.Clockwise, true, false);                     // ปีกขวา (เว้า)
        }
        g.Freeze();
        NotchEdge.Data = g;
        NotchEdge.Width = W;
        NotchEdge.Height = h;
        NotchEdge.Margin = new Thickness(0, TopGap, 0, 0);
        NotchEdge.Stroke = Pill.BorderBrush;
        NotchEdge.Visibility = Visibility.Visible;
    }

    private bool _tabsShown;      // แถบแท็บโผล่อยู่
    private DateTime _tabsPinUntil = DateTime.MinValue;   // หลังกดสลับหน้าจากแถบแท็บ: คงแถบไว้ชั่วครู่ (ความสูงหน้าใหม่ต่างจากเดิม เมาส์เลยหลุดจากโซนขอบล่าง)
    private bool _suppressResize; // ระหว่างเปิด notch: ให้ SetExpanded ทำแอนิเมชันขนาดเอง ไม่ให้ SetTab ตั้งขนาดทับก่อน
    private bool _layoutWide = false;

    /// <summary>โหมดเนื้อเพลง: หน้าเพลง + เปิดเนื้อเพลง + มีเพลงเล่นอยู่ -> notch กว้างขึ้นมีคอลัมน์เนื้อเพลงทางขวา</summary>
    private bool LyricWide => _tab == Tab.Music && S.ShowLyrics && HasTrack;
    private double ExpW => LyricWide ? ExpLyricW : ExpBaseW;
    private double ExpBodyH => _tab == Tab.Music ? ExpMusicH : ExpPageH;
    private double ExpH => ExpBodyH + (_tabsShown ? TabExtraH : 0);

    // ---------- จัดโครงตามหน้าที่เปิดอยู่ ----------
    private void ApplyExpandedLayout()
    {
        bool music = _tab == Tab.Music;
        bool wide = LyricWide;
        _layoutWide = wide;

        PagesHost.Margin = music
            ? new Thickness(38, 27, wide ? 28 : 38, 23)
            : new Thickness(30, 46, 30, 24);

        MusicColL.Width = wide ? new GridLength(245) : new GridLength(1, GridUnitType.Star);
        MusicColDiv.Width = wide ? new GridLength(20) : new GridLength(0);
        MusicColR.Width = wide ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        LyricDivider.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
        LyricStrip.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
        Transport.HorizontalAlignment = wide ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        Transport.Margin = wide ? new Thickness(38, 0, 0, 0) : new Thickness(0);
        VolBtn.Visibility = Visibility.Visible;
        CloseVolPanel(immediate: true);

        HdrTitle.Text = music ? "" : PageTitle(_tab);
        HdrTitle.Visibility = music ? Visibility.Collapsed : Visibility.Visible;

        double body = ExpBodyH;
        DotsHost.Margin = new Thickness(0, body - 20, 0, 0);
        TabBar.Margin = new Thickness(0, body - 2, 0, 0);
        ChevL.Margin = new Thickness(0, body / 2 - 32, 0, 0);
        ChevR.Margin = new Thickness(0, body / 2 - 32, 0, 0);

        UpdatePageDots();
        UpdateChevrons();
        UpdateGlow();
    }

    /// <summary>จัดโครงใหม่ แล้ว (ถ้าขยายอยู่) ให้ notch ปรับขนาดตามแบบนุ่ม ๆ</summary>
    private void RelayoutExpanded(bool animate)
    {
        ApplyExpandedLayout();
        if (_expanded) AnimateExpandedSize(animate ? 340 : 0);
    }

    private void AnimateExpandedSize(int ms)
    {
        if (!_expanded || _suppressResize || _notifActive || _hudActive) return;
        if (ms <= 0)
        {
            Pill.BeginAnimation(WidthProperty, null);
            Pill.BeginAnimation(HeightProperty, null);
            Pill.Width = ExpW;
            Pill.Height = ExpH;
            return;
        }
        var dur = TimeSpan.FromMilliseconds(ms * Spd);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        Pill.BeginAnimation(WidthProperty, new DoubleAnimation(ExpW, dur) { EasingFunction = ease });
        Pill.BeginAnimation(HeightProperty, new DoubleAnimation(ExpH, dur) { EasingFunction = ease });
    }

    private static string PageTitle(Tab t) => t switch
    {
        Tab.Files => Loc.T("ไฟล์", "Files"),
        Tab.Clip => Loc.T("คลิปบอร์ด", "Clipboard"),
        Tab.Today => Loc.T("วันนี้", "Today"),
        Tab.Ask => Loc.T("ถาม AI", "Ask AI"),
        Tab.Note => Loc.T("โน้ต", "Notes"),
        Tab.Sys => Loc.T("ระบบ", "System"),
        Tab.Tools => Loc.T("เครื่องมือ", "Tools"),
        Tab.Calc => Loc.T("คำนวณ", "Calc"),
        Tab.Cal => Loc.T("ปฏิทิน", "Calendar"),
        _ => "",
    };

    // สีไอคอนของหน้าที่เปิดอยู่ในแถบแท็บ
    private static readonly Brush[] TabColors =
    {
        Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x9D))),   // เพลง
        Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0xB3, 0x40))),   // ไฟล์
        Frozen(new SolidColorBrush(Color.FromRgb(0x40, 0xC8, 0xE0))),   // คลิปบอร์ด
        Frozen(new SolidColorBrush(Color.FromRgb(0x34, 0xC7, 0x59))),   // วันนี้
        Frozen(new SolidColorBrush(Color.FromRgb(0xBF, 0x5A, 0xF2))),   // ถาม AI
        Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0xD6, 0x0A))),   // โน้ต
        Frozen(new SolidColorBrush(Color.FromRgb(0x0A, 0x84, 0xFF))),   // ระบบ
        Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x3D))),   // เครื่องมือ
        Frozen(new SolidColorBrush(Color.FromRgb(0x2E, 0xD3, 0xB7))),   // คำนวณ
        Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0x45, 0x3A))),   // ปฏิทิน
    };

    private Brush TabColor(Tab t) => S.AccentOnNotch ? ThemeManager.Accent : TabColors[(int)t];

    // ---------- จุดบอกหน้า + ลูกศร ----------
    private void UpdatePageDots()
    {
        var tabs = ActiveTabs();
        DotsHost.Children.Clear();
        if (tabs.Count < 2) { DotsHost.Visibility = Visibility.Collapsed; return; }
        DotsHost.Visibility = Visibility.Visible;

        foreach (var t in tabs)
        {
            bool on = t == _tab;
            var dot = new Border
            {
                Width = on ? 14 : 5,
                Height = 5,
                CornerRadius = new CornerRadius(2.5),
                Background = on ? Brushes.White : DotOffBrush,
            };
            var hit = new Border
            {
                Background = Brushes.Transparent,
                Padding = new Thickness(2.5, 8, 2.5, 8),
                Cursor = Cursors.Hand,
                Child = dot,
            };
            var target = t;
            hit.MouseLeftButtonUp += (_, e) => { e.Handled = true; SetTab(target); };
            DotsHost.Children.Add(hit);
        }
    }

    private static readonly Brush DotOffBrush = Frozen(new SolidColorBrush(Color.FromArgb(0x59, 0xFF, 0xFF, 0xFF)));

    private void UpdateChevrons()
    {
        var tabs = ActiveTabs();
        int i = tabs.IndexOf(_tab);
        ChevL.Visibility = tabs.Count > 1 && i > 0 ? Visibility.Visible : Visibility.Collapsed;
        ChevR.Visibility = tabs.Count > 1 && i >= 0 && i < tabs.Count - 1 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void StepTab(int dir)
    {
        var tabs = ActiveTabs();
        int i = tabs.IndexOf(_tab);
        int j = Math.Clamp(i + dir, 0, tabs.Count - 1);
        if (i >= 0 && j != i) SetTab(tabs[j]);
    }

    private void ChevL_Click(object sender, MouseButtonEventArgs e) { e.Handled = true; StepTab(-1); }
    private void ChevR_Click(object sender, MouseButtonEventArgs e) { e.Handled = true; StepTab(1); }

    private void Chev_Enter(object sender, MouseEventArgs e) =>
        ((UIElement)sender).BeginAnimation(OpacityProperty, new DoubleAnimation(0.9, TimeSpan.FromMilliseconds(120)));

    private void Chev_Leave(object sender, MouseEventArgs e) =>
        ((UIElement)sender).BeginAnimation(OpacityProperty, new DoubleAnimation(0.3, TimeSpan.FromMilliseconds(160)));

    // ---------- แถบแท็บ: โผล่ตอนชี้ขอบล่าง ----------
    /// <summary>เรียกจาก HoverTick ตอนขยายอยู่: เมาส์อยู่ในแถบขอบล่าง 22 px (หรือใต้ notch เล็กน้อย) = โชว์แถบแท็บ</summary>
    private void UpdateTabReveal(Point local, double sc, bool inZone)
    {
        if (!inZone || _seeking || _typing) return;   // นอก notch / กำลังลากแถบเวลา / กำลังพิมพ์: คงสถานะเดิม
        if (_tabsShown && DateTime.UtcNow < _tabsPinUntil) return;
        double baseBottom = (TopGap + ExpBodyH) * sc;
        bool want = _tabsShown
            ? local.Y >= baseBottom - 38 * sc     // โผล่แล้ว: ต้องชี้ขึ้นไปสูงอีกหน่อยถึงจะซ่อน (กันกะพริบ)
            : local.Y >= baseBottom - 22 * sc;
        SetTabsShown(want);
    }

    private void SetTabsShown(bool on, bool immediate = false)
    {
        if (_tabsShown == on && !immediate) return;
        _tabsShown = on;
        TabBar.IsHitTestVisible = on;
        DotsHost.IsHitTestVisible = !on;

        if (immediate)
        {
            TabBar.BeginAnimation(OpacityProperty, null);
            TabBarShift.BeginAnimation(TranslateTransform.YProperty, null);
            DotsHost.BeginAnimation(OpacityProperty, null);
            TabBar.Opacity = on ? 1 : 0;
            TabBarShift.Y = on ? 0 : 8;
            DotsHost.Opacity = on ? 0 : 1;
            return;
        }

        var dur = TimeSpan.FromMilliseconds(220 * Spd);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        TabBar.BeginAnimation(OpacityProperty, new DoubleAnimation(on ? 1 : 0, dur));
        TabBarShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(on ? 0 : 8, dur) { EasingFunction = ease });
        DotsHost.BeginAnimation(OpacityProperty, new DoubleAnimation(on ? 0 : 1, dur));
        if (_expanded) AnimateExpandedSize(240);
    }

    // ---------- ส่วนหัว: วันที่ + เวลา ----------
    private string _hdrKey = "";

    private void UpdateHeader()
    {
        var now = DateTime.Now;
        string time = now.ToString(S.Clock24h ? "H:mm" : "h:mm tt", System.Globalization.CultureInfo.InvariantCulture);
        string date = now.ToString("ddd d MMM yyyy", DateCulture);
        string key = date + "|" + time;
        if (key == _hdrKey) return;
        _hdrKey = key;
        HdrDate.Text = date;
        HdrTime.Text = time;
    }

    // ---------- เวลาเพลง: 00:06 ... -03:29 ----------
    private static string FmtElapsed(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{(int)t.TotalMinutes:00}:{t.Seconds:00}";
    }

    private static string FmtRemain(TimeSpan t) => "-" + FmtElapsed(t);

    // ---------- ปุ่มลำโพง: ปิด/เปิดเสียงทั้งเครื่อง ----------
    [DllImport("user32.dll")] private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);
    private const byte VK_VOLUME_MUTE = 0xAD;
    private const uint KEYEVENTF_KEYUP = 0x0002;

    private void VolBtn_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        keybd_event(VK_VOLUME_MUTE, 0, 0, UIntPtr.Zero);
        keybd_event(VK_VOLUME_MUTE, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
    }

    // ---------- แสงสีจากปกเพลง ----------
    private bool _glowOn;
    private BitmapSource? _glowSrc;
    private static readonly Color DefaultGlow = Color.FromRgb(0xB5, 0x73, 0x9D);

    /// <summary>โชว์แสงเมื่อ: ย่ออยู่แล้วกำลังโชว์เนื้อเพลง หรือ ขยายอยู่ในโหมดเนื้อเพลง (ไม่โชว์ตอนมี HUD/ป้ายแจ้งเตือน)</summary>
    private void UpdateGlow()
    {
        if (_media is null) return;
        bool on = HasTrack && !_hudActive && !_notifActive &&
                  (_expanded ? LyricWide : _centerMode == CenterMode.Lyric);
        if (on == _glowOn) return;
        _glowOn = on;
        GlowLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(on ? 1 : 0, TimeSpan.FromMilliseconds(320 * Spd)));
    }

    /// <summary>คำนวณสีแสงใหม่เมื่อปกเพลงเปลี่ยน</summary>
    private void UpdateGlowColor()
    {
        BitmapSource? src = _media.Thumbnail;
        if (ReferenceEquals(src, _glowSrc) && GlowLayer.Background != null) return;
        _glowSrc = src;
        Color c = src != null ? AlbumGlow(src) : DefaultGlow;
        GlowLayer.Background = MakeGlowBrush(c);
    }

    private static Brush MakeGlowBrush(Color c)
    {
        var br = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        br.GradientStops.Add(new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 0.0));
        br.GradientStops.Add(new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 0.35));
        br.GradientStops.Add(new GradientStop(Color.FromArgb(0x8C, c.R, c.G, c.B), 1.0));
        br.Freeze();
        return br;
    }

    /// <summary>สีเด่นของปก: เฉลี่ยพิกเซลที่สีสด/สว่างเป็นหลัก แล้วปรับให้สดพอเรืองแสงบนพื้นดำ (ปกขาวดำ = แสงเทา)</summary>
    private static Color AlbumGlow(BitmapSource src)
    {
        try
        {
            const int n = 24;
            var small = new TransformedBitmap(src, new ScaleTransform(n / (double)src.PixelWidth, n / (double)src.PixelHeight));
            var conv = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
            int w = conv.PixelWidth, h = conv.PixelHeight, stride = w * 4;
            var buf = new byte[stride * h];
            conv.CopyPixels(buf, stride, 0);

            double sr = 0, sg = 0, sb = 0, sw = 0;
            for (int i = 0; i + 3 < buf.Length; i += 4)
            {
                if (buf[i + 3] < 128) continue;
                double b = buf[i], g = buf[i + 1], r = buf[i + 2];
                double mx = Math.Max(r, Math.Max(g, b)), mn = Math.Min(r, Math.Min(g, b));
                double sat = mx <= 0 ? 0 : (mx - mn) / mx;
                double wgt = 0.05 + sat * sat * (mx / 255.0);
                sr += r * wgt; sg += g * wgt; sb += b * wgt; sw += wgt;
            }
            if (sw <= 0) return DefaultGlow;

            var (hh, ss, vv) = ColorMath.ToHsv((byte)(sr / sw), (byte)(sg / sw), (byte)(sb / sw));
            if (ss >= 12) ss = Math.Clamp(ss * 1.15, 45, 85);   // ปกมีสี: ทำให้สดขึ้น / ปกเกือบเทา: คงความเทา
            vv = Math.Clamp(vv, 60, 95);
            var (cr, cg, cb) = ColorMath.FromHsv(hh, ss, vv);
            return Color.FromRgb(cr, cg, cb);
        }
        catch { return DefaultGlow; }
    }
}

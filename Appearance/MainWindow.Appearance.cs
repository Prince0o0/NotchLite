using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace NotchLite;

// รูปลักษณ์เพิ่มเติม: โหมดกระจก, Motion blur, ลำดับ/ซ่อนหน้า, มาสคอตแมว
public partial class MainWindow
{
    private void ApplyAppearance()
    {
        ApplyGlass();
        UpdateNotchEdge();
        ApplyMascotSettings();
        ApplyNotchAccent();
    }

    // ---------- สีเน้นบน notch ----------
    // เปิดแล้วแถบเวลาเพลงกับแท็บที่เลือกใช้สีเน้น (พื้น notch ยังดำ) ปิด = ขาวเหมือนเดิม
    private string _notchAccentKey = "";
    private Brush _tabOnAccent = Brushes.Transparent;

    private void ApplyNotchAccent()
    {
        var ac = ThemeManager.Accent.Color;
        string key = S.AccentOnNotch ? "on" + ac : "off";
        if (key == _notchAccentKey) return;
        _notchAccentKey = key;

        if (S.AccentOnNotch)
        {
            var fill = new SolidColorBrush(ac);
            fill.Freeze();
            var tab = new SolidColorBrush(Color.FromArgb(0x70, ac.R, ac.G, ac.B));
            tab.Freeze();
            MiniFill.Background = fill;
            Fill.Background = fill;
            _tabOnAccent = tab;
        }
        else
        {
            MiniFill.Background = Brushes.White;
            Fill.Background = Brushes.White;
        }
        UpdateTabVisuals();
    }

    // ---------- โหมดกระจก ----------
    // โปร่งแสงด้วยพื้นหลังกึ่งใส + สีกระจก (ไม่ได้เบลอภาพหลังหน้าต่าง ซึ่งหน้าต่างโปร่งใสของ WPF ทำไม่ได้)
    private string _glassKey = "";

    private void ApplyGlass()
    {
        string key = (S.GlassEnabled ? $"{S.GlassOpacity}|{S.GlassTint}" : "off") + (S.FloatingStyle ? "|float" : "|classic");
        if (key == _glassKey) return;
        _glassKey = key;

        if (!S.GlassEnabled)
        {
            Pill.Background = Brushes.Black;
            Pill.BorderThickness = new Thickness(0);
            EarL.Fill = EarR.Fill = Brushes.Black;
            return;
        }

        Color tint = Colors.Black;
        if (S.GlassTint != "none")
        {
            try
            {
                var c = (Color)ColorConverter.ConvertFromString(S.GlassTint);
                // ผสมสีกระจก ~30% กับดำ ให้ยังเป็นโทนมืดอ่านตัวหนังสือสีขาวออก
                tint = Color.FromRgb((byte)(c.R * 0.30), (byte)(c.G * 0.30), (byte)(c.B * 0.30));
            }
            catch { }
        }

        byte a = (byte)Math.Round(S.GlassOpacity / 100.0 * 255);
        byte aTop = (byte)Math.Min(255, a + 14);
        Color top = Color.FromArgb(aTop, (byte)Math.Min(255, tint.R + 22), (byte)Math.Min(255, tint.G + 22), (byte)Math.Min(255, tint.B + 22));
        var br = new LinearGradientBrush(top, Color.FromArgb(a, tint.R, tint.G, tint.B), 90);
        br.Freeze();
        Pill.Background = br;
        var earFill = new SolidColorBrush(Color.FromArgb(a, tint.R, tint.G, tint.B));   // ปีกใช้สีพื้นกระจกแบบเรียบให้กลมกลืนกับ notch
        earFill.Freeze();
        EarL.Fill = EarR.Fill = earFill;
        Pill.BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));
        // Classic: ขอบ notch + ปีกวาดเป็นเส้นเดียวด้วย NotchEdge (ขอบของ Border เองจะตัดผ่านกลางปีก) / Floating: ใช้ขอบของ Border ตามเดิม
        Pill.BorderThickness = S.FloatingStyle ? new Thickness(1) : new Thickness(0);
    }

    // ---------- Motion blur ----------
    /// <summary>เริ่มเบลอ (radius) แล้วค่อย ๆ คมขึ้นจนเป็น 0 เสร็จแล้วถอด Effect ออก (ไม่กินแรงตอนนิ่ง)</summary>
    private void BlurIn(FrameworkElement el, double from, int ms, int delayMs = 0)
    {
        if (!S.MotionBlur) return;
        var fx = new BlurEffect { Radius = from, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Performance };
        el.Effect = fx;
        var a = new DoubleAnimation(from, 0, TimeSpan.FromMilliseconds(ms * Spd))
        {
            BeginTime = TimeSpan.FromMilliseconds(delayMs * Spd),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        a.Completed += (_, _) => { if (ReferenceEquals(el.Effect, fx)) el.Effect = null; };
        fx.BeginAnimation(BlurEffect.RadiusProperty, a);
    }

    /// <summary>ค่อย ๆ เบลอขึ้นไปที่ radius ระหว่างที่เนื้อหาจางหาย แล้วถอด Effect</summary>
    private void BlurOut(FrameworkElement el, double to, int ms)
    {
        if (!S.MotionBlur) return;
        var fx = new BlurEffect { Radius = 0, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Performance };
        el.Effect = fx;
        var a = new DoubleAnimation(0, to, TimeSpan.FromMilliseconds(ms * Spd));
        a.Completed += (_, _) => { if (ReferenceEquals(el.Effect, fx)) el.Effect = null; };
        fx.BeginAnimation(BlurEffect.RadiusProperty, a);
    }

    // ---------- หน้า (Pages) ----------
    private static Tab FromKey(string key) => key switch
    {
        "files" => Tab.Files,
        "clip" => Tab.Clip,
        "today" => Tab.Today,
        "ask" => Tab.Ask,
        "note" => Tab.Note,
        "sys" => Tab.Sys,
        "tools" => Tab.Tools,
        "calc" => Tab.Calc,
        "cal" => Tab.Cal,
        _ => Tab.Music,
    };

    private Border TabButton(Tab t) => t switch
    {
        Tab.Files => TabFiles,
        Tab.Clip => TabClip,
        Tab.Today => TabToday,
        Tab.Ask => TabAsk,
        Tab.Note => TabNote,
        Tab.Sys => TabSys,
        Tab.Tools => TabTools,
        Tab.Calc => TabCalc,
        Tab.Cal => TabCal,
        _ => TabMusic,
    };

    private string _pagesKey = "";

    /// <summary>จัดแท็บใหม่ตามที่ตั้งค่า: ลำดับ, ซ่อน, ปิดฟีเจอร์ (ถ้าเหลือหน้าเดียวก็ซ่อนแถบแท็บ)</summary>
    private void ApplyPages()
    {
        var shown = ActiveTabs();
        var order = PageConfig.Order();
        string key = string.Join(",", order);

        if (key != _pagesKey)
        {
            _pagesKey = key;
            TabStrip.Children.Clear();
            foreach (var k in order) TabStrip.Children.Add(TabButton(FromKey(k)));
        }

        foreach (var k in PageConfig.AllKeys)
        {
            var t = FromKey(k);
            TabButton(t).Visibility = shown.Contains(t) ? Visibility.Visible : Visibility.Collapsed;
        }
        // เหลือหน้าเดียว = ซ่อนไอคอนหน้ากับเส้นคั่น แต่เฟืองตั้งค่ายังอยู่เสมอ
        var multi = shown.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        TabStrip.Visibility = multi;
        TabDivider.Visibility = multi;
        TabBar.Visibility = Visibility.Visible;

        if (!shown.Contains(_tab)) SetTab(shown[0], animate: false);
        UpdateTabVisuals();
        ApplyExpandedLayout();   // จุดบอกหน้า/ลูกศร ตามหน้าที่เหลือ
    }

    private Tab FirstTab => ActiveTabs()[0];

    // ---------- มาสคอตแมว ----------
    private MascotView? _catSmall, _catBig, _catHdr;
    private bool _catSleeping;

    private void InitMascot()
    {
        _catSmall = new MascotView(22, compact: true);
        CatHost.Child = _catSmall;
        _catBig = new MascotView(84, compact: false);
        _catHdr = new MascotView(22, compact: true);
        HdrCatHost.Child = _catHdr;
    }

    private bool HasTrack => _media.HasSession && !string.IsNullOrWhiteSpace(_media.Title);

    /// <summary>แมวข้างนาฬิกา: โชว์เมื่อเลือก "แมว" ที่หน้าจอแสดงผล และไม่มีปกเพลงอยู่ตรงนั้น</summary>
    private void UpdateCat()
    {
        if (_catSmall == null) return;
        bool show = S.StatusRing == "cat" && MiniArt.Visibility != Visibility.Visible;
        CatHost.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        HdrCatHost.Visibility = S.StatusRing == "cat" ? Visibility.Visible : Visibility.Collapsed;
        UpdateMascotActivity();
    }

    /// <summary>แมวในหน้าเพลง: แทนกล่องปกว่าง ๆ ตอนไม่มีเพลงเล่น</summary>
    private void UpdateMusicCat()
    {
        if (_catBig == null) return;
        bool show = S.MascotInMusic && !HasTrack;
        if (show && !ReferenceEquals(ArtBorder.Child, _catBig))
        {
            _catBig.HorizontalAlignment = HorizontalAlignment.Center;
            _catBig.VerticalAlignment = VerticalAlignment.Center;
            ArtBorder.Child = _catBig;
        }
        else if (!show && ReferenceEquals(ArtBorder.Child, _catBig))
        {
            ArtBorder.Child = null;
        }
        UpdateMascotActivity();
    }

    /// <summary>ให้แมวขยับเฉพาะตอนที่เห็นอยู่จริง (ย่ออยู่ = ตัวเล็ก, ขยายหน้าเพลง = ตัวใหญ่)</summary>
    private void UpdateMascotActivity()
    {
        if (_catSmall != null) _catSmall.Active = !_expanded && CatHost.Visibility == Visibility.Visible && !_hudActive && !_notifActive;
        if (_catBig != null) _catBig.Active = _expanded && _tab == Tab.Music && ReferenceEquals(ArtBorder.Child, _catBig);
        if (_catHdr != null) _catHdr.Active = _expanded && HdrCatHost.Visibility == Visibility.Visible;
        UpdateGlow();   // เรียกจุดเดียวกับที่สถานะ HUD/แจ้งเตือน/ขยาย-ย่อ เปลี่ยน
    }

    private void ApplyMascotSettings()
    {
        if (_catSmall != null) _catSmall.Animate = S.MascotAnimate;
        if (_catBig != null) _catBig.Animate = S.MascotAnimate;
        if (_catHdr != null) _catHdr.Animate = S.MascotAnimate;
        UpdateCat();
        UpdateMusicCat();
        MascotIdleTick();
    }

    /// <summary>แมวหลับเมื่อไม่ได้แตะเมาส์/คีย์บอร์ดนานเกินที่ตั้งไว้ ตื่นทันทีที่ขยับ</summary>
    private void MascotIdleTick()
    {
        int min = S.MascotSleepMin;
        bool sleep = min > 0 && IdleSeconds() >= min * 60.0;
        if (sleep == _catSleeping) return;
        _catSleeping = sleep;
        if (_catSmall != null) _catSmall.Sleeping = sleep;
        if (_catBig != null) _catBig.Sleeping = sleep;
        if (_catHdr != null) _catHdr.Sleeping = sleep;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO
    {
        public uint cbSize;
        public uint dwTime;
    }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

    private static double IdleSeconds()
    {
        var li = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref li)) return 0;
        uint idleMs = unchecked((uint)Environment.TickCount - li.dwTime);
        return idleMs / 1000.0;
    }
}

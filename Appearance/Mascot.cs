using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace NotchLite;

/// <summary>
/// มาสคอตแมวกลม ๆ วาดเองด้วยเส้นและรูปทรง (ไม่มีไฟล์ภาพ)
/// compact = เห็นแค่หัว (ใช้ข้างนาฬิกา), เต็มตัว = หน้าเพลงตอนไม่มีเพลง
/// ขยับเฉพาะตอน Active + มองเห็นอยู่จริง: กระพริบตาเป็นช่วง ๆ, หายใจ, กระดิกหาง, หลับมี z ลอย
/// </summary>
internal sealed class MascotView : Viewbox
{
    private const string Body = "#F6EDE0", Shade = "#E4D3BF", Pink = "#FFB3C1", Ink = "#2B2420", Stripe = "#D7B48C";

    private static readonly Random Rng = new();
    private static readonly System.Collections.Generic.Dictionary<string, Brush> BrushCache = new();

    private static Brush B(string hex)
    {
        if (BrushCache.TryGetValue(hex, out var b)) return b;
        var sb = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        sb.Freeze();
        BrushCache[hex] = sb;
        return sb;
    }

    private readonly bool _compact;
    private readonly Canvas _art = new() { Width = 64, Height = 64 };
    private readonly Canvas _eyesOpen = new();
    private readonly Canvas _eyesClosed = new();
    private readonly ScaleTransform _blink = new(1, 1, 0, 31);
    private readonly ScaleTransform _breath = new(1, 1, 32, 60);
    private readonly RotateTransform _tailRot = new(0, 48, 53);
    private readonly TranslateTransform _bounce = new();
    private readonly Canvas _zzz = new();
    private readonly TranslateTransform _zShift = new();
    private readonly DispatcherTimer _blinkTimer;

    private bool _sleeping, _active, _animate = true, _running;

    public MascotView(double size, bool compact)
    {
        _compact = compact;
        Width = Height = size;
        IsHitTestVisible = false;

        // วาดทั้งหมดบนผืน 64x64 แล้วถ้า compact ก็เลื่อนให้เห็นแค่หัว
        var frame = new Canvas
        {
            Width = compact ? 48 : 64, Height = compact ? 48 : 64, ClipToBounds = true,
        };
        _art.RenderTransform = compact ? new TranslateTransform(-8, -4) : null;
        frame.Children.Add(_art);
        Child = frame;
        frame.RenderTransform = _bounce;

        var main = new Canvas { Width = 64, Height = 64, RenderTransform = _breath };

        if (!compact)
        {
            _art.Children.Add(P("M48 53C57 54 60.5 48 57.5 43", null, Body, 6, round: true, rot: _tailRot));
            main.Children.Add(P("M13.5 46C13.5 38 22 35 32 35S50.5 38 50.5 46C50.5 55.5 43 59.5 32 59.5S13.5 55.5 13.5 46Z", Body));
            main.Children.Add(P("M23 52C26 56 38 56 41 52", null, Shade, 1.6, round: true));
            main.Children.Add(Oval(25, 57, 5.2, 3.4, Body, Shade, 1.2));
            main.Children.Add(Oval(39, 57, 5.2, 3.4, Body, Shade, 1.2));
        }

        // หู
        main.Children.Add(P("M12.6 25C10.2 17 10.4 9.6 13 7C14.2 5.9 15.8 6.2 17.4 7.3L26.5 13.6Z", Body));
        main.Children.Add(P("M51.4 25C53.8 17 53.6 9.6 51 7C49.8 5.9 48.2 6.2 46.6 7.3L37.5 13.6Z", Body));
        main.Children.Add(P("M15.4 20.5C14.4 15.5 14.6 11.6 15.8 10.2L21.8 14.4Z", Pink));
        main.Children.Add(P("M48.6 20.5C49.6 15.5 49.4 11.6 48.2 10.2L42.2 14.4Z", Pink));
        // หัว + ลายหน้าผาก + แก้ม
        main.Children.Add(Oval(32, 30.5, 21.5, 18, Body, null, 0));
        main.Children.Add(P("M32 13.8V19.2M26.8 14.8L28 19.6M37.2 14.8L36 19.6", null, Stripe, 1.7, round: true));
        var cheekL = Oval(18.5, 37, 3.6, 2.2, Pink, null, 0); cheekL.Opacity = 0.6;
        var cheekR = Oval(45.5, 37, 3.6, 2.2, Pink, null, 0); cheekR.Opacity = 0.6;
        main.Children.Add(cheekL);
        main.Children.Add(cheekR);

        // ตา (เปิด) ย่อแนว Y เพื่อกระพริบ
        _eyesOpen.RenderTransform = _blink;
        _eyesOpen.Children.Add(Oval(24.5, 31, 3, 3.8, Ink, null, 0));
        _eyesOpen.Children.Add(Oval(39.5, 31, 3, 3.8, Ink, null, 0));
        _eyesOpen.Children.Add(Oval(25.5, 29.6, 1.1, 1.1, "#FFFFFF", null, 0));
        _eyesOpen.Children.Add(Oval(40.5, 29.6, 1.1, 1.1, "#FFFFFF", null, 0));
        main.Children.Add(_eyesOpen);

        // ตา (หลับ)
        _eyesClosed.Visibility = Visibility.Collapsed;
        _eyesClosed.Children.Add(P("M20.8 31.4Q24.5 35 28.2 31.4", null, Ink, 2, round: true));
        _eyesClosed.Children.Add(P("M35.8 31.4Q39.5 35 43.2 31.4", null, Ink, 2, round: true));
        main.Children.Add(_eyesClosed);

        // จมูก ปาก
        main.Children.Add(P("M30.3 36.2H33.7L32 38Z", "#F08FA3"));
        main.Children.Add(P("M32 38V39.4M32 39.4Q30.2 41.4 28.3 40M32 39.4Q33.8 41.4 35.7 40", null, "#6B5A55", 1.2, round: true));

        if (!compact)
        {
            var wh = P("M12.5 33.5L5.5 31.8M12.2 37L5.2 38M51.5 33.5L58.5 31.8M51.8 37L58.8 38", null, "#FFFFFF", 1.1, round: true);
            wh.Opacity = 0.55;
            main.Children.Add(wh);

            // z ลอยตอนหลับ
            _zzz.Visibility = Visibility.Collapsed;
            _zzz.RenderTransform = _zShift;
            _zzz.Children.Add(ZText("z", 47, 12, 9));
            _zzz.Children.Add(ZText("Z", 52, 3, 12));
            _art.Children.Add(_zzz);
        }

        _art.Children.Insert(compact ? 0 : 1, main);

        _blinkTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(3) };
        _blinkTimer.Tick += (_, _) => Blink();
        IsVisibleChanged += (_, _) => Refresh();
        Unloaded += (_, _) => Stop();
    }

    // ---------- สถานะ ----------
    /// <summary>true = ให้ขยับ (เจ้าของเป็นคนบอกว่าตอนนี้โชว์อยู่จริงหรือไม่)</summary>
    public bool Active
    {
        get => _active;
        set { if (_active == value) return; _active = value; Refresh(); }
    }

    /// <summary>false = นิ่ง ๆ ไม่มีแอนิเมชันเลย (ยังหลับ/ตื่นเปลี่ยนท่าได้)</summary>
    public bool Animate
    {
        get => _animate;
        set { if (_animate == value) return; _animate = value; Refresh(); }
    }

    public bool Sleeping
    {
        get => _sleeping;
        set
        {
            if (_sleeping == value) return;
            _sleeping = value;
            Refresh();
            if (!value && _running) Hop();   // สะดุ้งตื่นเล็กน้อย
        }
    }

    private void Refresh()
    {
        _eyesOpen.Visibility = _sleeping ? Visibility.Collapsed : Visibility.Visible;
        _eyesClosed.Visibility = _sleeping ? Visibility.Visible : Visibility.Collapsed;
        _zzz.Visibility = _sleeping && !_compact ? Visibility.Visible : Visibility.Collapsed;
        Opacity = _sleeping && _compact ? 0.8 : 1;

        bool run = _active && _animate && IsVisible;
        if (run == _running) { if (run) RestartBlinkTimer(); return; }
        _running = run;
        if (run) Start(); else Stop();
    }

    private void Start()
    {
        _running = true;
        if (!_compact)
        {
            var br = new DoubleAnimation(1, 1.03, TimeSpan.FromSeconds(1.9))
            {
                AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            };
            Timeline.SetDesiredFrameRate(br, 15);
            _breath.BeginAnimation(ScaleTransform.ScaleYProperty, br);

            var tail = new DoubleAnimation(-7, 11, TimeSpan.FromSeconds(1.3))
            {
                AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            };
            Timeline.SetDesiredFrameRate(tail, 15);
            _tailRot.BeginAnimation(RotateTransform.AngleProperty, tail);

            if (_sleeping)
            {
                var up = new DoubleAnimation(4, -8, TimeSpan.FromSeconds(2.6)) { RepeatBehavior = RepeatBehavior.Forever };
                Timeline.SetDesiredFrameRate(up, 15);
                _zShift.BeginAnimation(TranslateTransform.YProperty, up);
                var fade = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(2.6), RepeatBehavior = RepeatBehavior.Forever };
                fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(0)));
                fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromPercent(0.25)));
                fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromPercent(0.65)));
                fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(1)));
                Timeline.SetDesiredFrameRate(fade, 15);
                _zzz.BeginAnimation(OpacityProperty, fade);
            }
        }
        RestartBlinkTimer();
    }

    private void Stop()
    {
        _running = false;
        _blinkTimer.Stop();
        _breath.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        _breath.ScaleY = 1;
        _tailRot.BeginAnimation(RotateTransform.AngleProperty, null);
        _tailRot.Angle = 0;
        _blink.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        _blink.ScaleY = 1;
        _zShift.BeginAnimation(TranslateTransform.YProperty, null);
        _zzz.BeginAnimation(OpacityProperty, null);
        _zzz.Opacity = 1;
    }

    // ---------- กระพริบตา / สะดุ้ง ----------
    private void RestartBlinkTimer()
    {
        _blinkTimer.Stop();
        if (_sleeping || !_running) return;
        _blinkTimer.Interval = TimeSpan.FromMilliseconds(2200 + Rng.Next(3600));
        _blinkTimer.Start();
    }

    private void Blink()
    {
        if (!_running || _sleeping) { _blinkTimer.Stop(); return; }
        bool twice = Rng.Next(4) == 0;
        var a = new DoubleAnimationUsingKeyFrames();
        a.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        a.KeyFrames.Add(new LinearDoubleKeyFrame(0.08, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(70))));
        a.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(150))));
        if (twice)
        {
            a.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(230))));
            a.KeyFrames.Add(new LinearDoubleKeyFrame(0.08, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(290))));
            a.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(370))));
        }
        _blink.BeginAnimation(ScaleTransform.ScaleYProperty, a);
        RestartBlinkTimer();
    }

    private void Hop()
    {
        var a = new DoubleAnimationUsingKeyFrames();
        a.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        a.KeyFrames.Add(new EasingDoubleKeyFrame(_compact ? -2 : -5, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(110)),
            new CubicEase { EasingMode = EasingMode.EaseOut }));
        a.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(250)),
            new CubicEase { EasingMode = EasingMode.EaseIn }));
        _bounce.BeginAnimation(TranslateTransform.YProperty, a);
    }

    // ---------- วาด ----------
    private static Path P(string d, string? fill, string? stroke = null, double w = 0, bool round = false, Transform? rot = null)
    {
        var p = new Path { Data = Geometry.Parse(d) };
        if (fill != null) p.Fill = B(fill);
        if (stroke != null)
        {
            p.Stroke = B(stroke);
            p.StrokeThickness = w;
            if (round)
            {
                p.StrokeStartLineCap = PenLineCap.Round;
                p.StrokeEndLineCap = PenLineCap.Round;
                p.StrokeLineJoin = PenLineJoin.Round;
            }
        }
        if (rot != null) p.RenderTransform = rot;
        return p;
    }

    private static Ellipse Oval(double cx, double cy, double rx, double ry, string fill, string? stroke, double sw)
    {
        var e = new Ellipse { Width = rx * 2, Height = ry * 2, Fill = B(fill) };
        if (stroke != null) { e.Stroke = B(stroke); e.StrokeThickness = sw; }
        Canvas.SetLeft(e, cx - rx);
        Canvas.SetTop(e, cy - ry);
        return e;
    }

    private static TextBlock ZText(string t, double x, double y, double size)
    {
        var tb = new TextBlock { Text = t, FontSize = size, FontWeight = FontWeights.Bold, Foreground = B("#9EC5FF") };
        Canvas.SetLeft(tb, x);
        Canvas.SetTop(tb, y);
        return tb;
    }
}

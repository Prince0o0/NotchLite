using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace NotchLite;

internal enum ToolsSub { Focus, Timer, Remind, Todo, World, Launch }

// หน้าเครื่องมือ (สร้างในโค้ดทั้งหมด): โครงหน้า + ตัวช่วยสร้างปุ่ม/ช่องพิมพ์ + หน้าโฟกัส (Pomodoro) + หน้าจับเวลา
// หน้าเตือน/งาน/โลก/ลัด อยู่ใน MainWindow.ToolsLists.cs
// ทุกหน้าสร้างเฉพาะตอนเปิดดู และตัวเลขที่ขยับ (เวลา/วงแหวน) อัปเดตผ่าน _toolsLive เฉพาะตอนหน้านี้เปิดให้เห็นอยู่จริง
public partial class MainWindow
{
    private ToolsSub _toolsSub = ToolsSub.Focus;
    private ScrollViewer? _toolsScroll;
    private DispatcherTimer? _toolsUiTimer;
    private Action? _toolsLive;
    private bool _toolsBuilt;
    private StackPanel? _toolsNav;
    private Grid? _toolsBody;

    private static readonly CultureInfo InvC = CultureInfo.InvariantCulture;
    private static readonly Brush ToolsBtnBg = Frozen(new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush ToolsBtnHover = Frozen(new SolidColorBrush(Color.FromArgb(0x3C, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush ToolsFieldBg = Frozen(new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush ToolsTrack = Frozen(new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)));

    // ---------------------------------------------------------------- โครงหน้า

    private void BuildToolsFrame()
    {
        if (_toolsBuilt) return;
        _toolsBuilt = true;
        ToolsHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        ToolsHost.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _toolsNav = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 5) };
        Grid.SetRow(_toolsNav, 0);
        ToolsHost.Children.Add(_toolsNav);
        _toolsBody = new Grid { ClipToBounds = true };
        Grid.SetRow(_toolsBody, 1);
        ToolsHost.Children.Add(_toolsBody);
    }

    private void RenderTools()
    {
        try
        {
            BuildToolsFrame();
            RenderToolsNav();
            _toolsBody!.Children.Clear();
            _toolsScroll = null;
            _toolsLive = null;
            _remindBanner = null;
            _remindList = null;
            _launchGridHost = null;

            switch (_toolsSub)
            {
                case ToolsSub.Focus: BuildFocusPage(_toolsBody); break;
                case ToolsSub.Timer: BuildTimerPage(_toolsBody); break;
                case ToolsSub.Remind: BuildRemindPage(_toolsBody); break;
                case ToolsSub.Todo: BuildTodoPage(_toolsBody); break;
                case ToolsSub.World: BuildWorldPage(_toolsBody); break;
                default: BuildLaunchPage(_toolsBody); break;
            }
            UpdateToolsLive();
            UpdateToolsPolling();
        }
        catch (Exception ex)
        {
            // หน้าเครื่องมือพังก็ไม่ควรทำให้ notch ล่ม: บอกสั้น ๆ ในหน้านั้นเลย
            try
            {
                _toolsBody?.Children.Clear();
                _toolsBody?.Children.Add(new TextBlock
                {
                    Text = Loc.T("หน้านี้เปิดไม่ได้: ", "This page failed: ") + ex.GetType().Name,
                    Foreground = Brushes.White, Opacity = 0.6, FontSize = 12,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                });
            }
            catch { }
        }
    }

    private string ToolsSubLabel(ToolsSub s) => s switch
    {
        ToolsSub.Focus => Loc.T("โฟกัส", "Focus"),
        ToolsSub.Timer => Loc.T("จับเวลา", "Timer"),
        ToolsSub.Remind => Loc.T("เตือน", "Remind"),
        ToolsSub.Todo => Loc.T("งาน", "To-do"),
        ToolsSub.World => Loc.T("โลก", "World"),
        _ => Loc.T("ลัด", "Quick"),
    };

    private int ToolsSubCount(ToolsSub s) => s switch
    {
        ToolsSub.Remind => _hub?.Reminders?.Items.Count ?? 0,
        ToolsSub.Todo => _hub?.Todos?.OpenCount ?? 0,
        _ => 0,
    };

    private void RenderToolsNav()
    {
        if (_toolsNav == null) return;
        _toolsNav.Children.Clear();
        foreach (ToolsSub s in Enum.GetValues(typeof(ToolsSub)))
        {
            bool on = s == _toolsSub;
            var tb = new TextBlock
            {
                FontSize = 11, Foreground = Brushes.White, Opacity = on ? 1 : 0.6,
                FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal,
            };
            tb.Inlines.Add(ToolsSubLabel(s));
            int n = ToolsSubCount(s);
            if (n > 0) tb.Inlines.Add(new System.Windows.Documents.Run(" " + n.ToString(InvC)) { FontSize = 10, Foreground = Brushes.White });
            var chip = new Border
            {
                Child = tb, CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 2, 0),
                Cursor = Cursors.Hand,
                Background = on ? (S.AccentOnNotch ? _tabOnAccent : TabOnBrush) : Brushes.Transparent,
            };
            if (!on)
            {
                chip.MouseEnter += (_, _) => chip.Background = TabHoverBrush;
                chip.MouseLeave += (_, _) => chip.Background = Brushes.Transparent;
            }
            var sub = s;
            chip.MouseLeftButtonUp += (_, e) => { e.Handled = true; SwitchToolsSub(sub); };
            _toolsNav.Children.Add(chip);
        }
    }

    private void SwitchToolsSub(ToolsSub s)
    {
        if (s == _toolsSub) return;
        if (_typing) EndTyping(restoreFocus: true);
        _toolsSub = s;
        RenderTools();
        _toolsBody?.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150 * Spd)));
    }

    private void UpdateToolsLive()
    {
        try { _toolsLive?.Invoke(); } catch { }
    }

    /// <summary>ตัวจับเวลาของหน้าจอ: เดินเฉพาะตอนหน้าเครื่องมือเปิดให้เห็นอยู่จริง (0.1 วินาทีถ้ากำลังดูนาฬิกาจับเวลาที่เดินอยู่ ไม่งั้น 1 วินาที)</summary>
    private void UpdateToolsPolling()
    {
        bool on = S.ToolsEnabled && _tab == Tab.Tools && (_expanded || _previewExpanded) && Visibility == Visibility.Visible;
        if (!on)
        {
            _toolsUiTimer?.Stop();
            return;
        }
        bool fast = _toolsSub == ToolsSub.Timer && _hub?.Stopwatch.Running == true;
        var iv = TimeSpan.FromMilliseconds(fast ? 100 : 1000);
        if (_toolsUiTimer == null)
        {
            _toolsUiTimer = new DispatcherTimer(DispatcherPriority.Background);
            _toolsUiTimer.Tick += (_, _) => UpdateToolsLive();
        }
        if (_toolsUiTimer.Interval != iv) _toolsUiTimer.Interval = iv;
        if (!_toolsUiTimer.IsEnabled) _toolsUiTimer.Start();
    }

    // ---------------------------------------------------------------- ตัวช่วยสร้างองค์ประกอบ

    private static TextBlock TT(string text, double size = 12, double opacity = 1, bool semi = false) => new()
    {
        Text = text, FontSize = size, Foreground = Brushes.White, Opacity = opacity,
        FontWeight = semi ? FontWeights.SemiBold : FontWeights.Normal,
    };

    private (Brush Bg, Brush Hover, Brush Fg) ToolsPrimary()
    {
        if (S.AccentOnNotch)
        {
            var c = ThemeManager.Accent.Color;
            double lum = 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;
            var hover = Color.FromRgb((byte)Math.Min(255, c.R + 28), (byte)Math.Min(255, c.G + 28), (byte)Math.Min(255, c.B + 28));
            return (new SolidColorBrush(c), new SolidColorBrush(hover), lum > 170 ? BrushFromHex("#111111") : Brushes.White);
        }
        return (BrushFromHex("#F2FFFFFF"), Brushes.White, BrushFromHex("#111111"));
    }

    /// <summary>ปุ่มข้อความบนหน้าเครื่องมือ (primary = ปุ่มหลักสีสว่าง)</summary>
    private Border TBtn(string label, Action click, bool primary = false, double minWidth = 0)
    {
        var (pBg, pHover, pFg) = ToolsPrimary();
        var tb = new TextBlock
        {
            Text = label, FontSize = 11.5, FontWeight = FontWeights.SemiBold,
            Foreground = primary ? pFg : Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        var b = new Border
        {
            Child = tb, CornerRadius = new CornerRadius(9), Padding = new Thickness(10, 4, 10, 4), MinWidth = minWidth,
            Background = primary ? pBg : ToolsBtnBg, Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 6, 0),
        };
        b.MouseEnter += (_, _) => b.Background = primary ? pHover : ToolsBtnHover;
        b.MouseLeave += (_, _) => b.Background = primary ? pBg : ToolsBtnBg;
        b.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            try { click(); } catch { }
        };
        return b;
    }

    private static void SetBtnLabel(Border b, string label)
    {
        if (b.Child is TextBlock tb && tb.Text != label) tb.Text = label;
    }

    private TextBox NewToolsBox(int maxLen)
    {
        var tb = new TextBox
        {
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Brushes.White,
            CaretBrush = Brushes.White, SelectionBrush = new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)),
            FontSize = 12.5, Padding = new Thickness(0), MaxLength = maxLen, AcceptsReturn = false,
            VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
        };
        tb.SetResourceReference(FontFamilyProperty, "AppFont");
        return tb;
    }

    /// <summary>ช่องพิมพ์หนึ่งบรรทัด: Enter ส่ง (onEnter คืน true = ล้างช่อง) Esc เลิกพิมพ์ ใช้การรับโฟกัสชั่วคราวแบบเดียวกับช่องโน้ต/ถาม AI</summary>
    private Border BuildToolsInput(string hint, Func<string, bool> onEnter, Action<string>? onChange, out TextBox box, int maxLen = 160, bool escClearsFirst = false)
    {
        var tb = NewToolsBox(maxLen);
        var hintTb = new TextBlock
        {
            Text = hint, FontSize = 12, Foreground = Brushes.White, Opacity = 0.4, IsHitTestVisible = false,
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var g = new Grid { Margin = new Thickness(10, 0, 8, 0) };
        g.Children.Add(hintTb);
        g.Children.Add(tb);
        var border = new Border { Background = ToolsFieldBg, CornerRadius = new CornerRadius(9), Height = 26, Cursor = Cursors.IBeam, Child = g };

        tb.PreviewMouseDown += (_, _) => BeginTyping(tb);
        tb.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                if (escClearsFirst && tb.Text.Length > 0) tb.Clear();   // Esc ครั้งแรกล้างคำค้น ครั้งที่สองเลิกพิมพ์
                else EndTyping(restoreFocus: true);
            }
            else if (e.Key == Key.Enter)
            {
                e.Handled = true;
                bool ok = false;
                try { ok = onEnter(tb.Text); } catch { }
                if (ok) tb.Clear();
            }
        };
        tb.TextChanged += (_, _) =>
        {
            hintTb.Visibility = tb.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            try { onChange?.Invoke(tb.Text); } catch { }
        };
        border.MouseLeftButtonDown += (_, e) =>
        {
            BeginTyping(tb);
            tb.CaretIndex = tb.Text.Length;
            e.Handled = true;
        };
        box = tb;
        return border;
    }

    private static Geometry ArcGeo(double c, double r, double frac)
    {
        frac = Math.Clamp(frac, 0, 1);
        if (frac >= 0.9995) return new EllipseGeometry(new Point(c, c), r, r);
        if (frac <= 0.0005) return Geometry.Empty;
        double a = frac * 2 * Math.PI;
        var fig = new PathFigure { StartPoint = new Point(c, c - r), IsClosed = false };
        fig.Segments.Add(new ArcSegment(new Point(c + r * Math.Sin(a), c - r * Math.Cos(a)),
            new Size(r, r), 0, a > Math.PI, SweepDirection.Clockwise, true));
        return new PathGeometry(new[] { fig });
    }

    private static Brush PhaseBrush(FocusPhase p) => new SolidColorBrush(p == FocusPhase.Focus ? FocusRed : BreakGreen);

    // ---------------------------------------------------------------- หน้าโฟกัส (Pomodoro)

    private void BuildFocusPage(Grid host)
    {
        var hub = _hub;
        if (hub == null) { host.Children.Add(ToolsUnavailable()); return; }
        var p = hub.Pomo;

        var root = new Grid { Margin = new Thickness(2, 0, 2, 0) };
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // วงแหวนความคืบหน้า
        const double size = 100, r = 44, c = size / 2;
        var ring = new Grid { Width = size, Height = size, Margin = new Thickness(2, 2, 14, 2), VerticalAlignment = VerticalAlignment.Center };
        ring.Children.Add(new Ellipse { Stroke = ToolsTrack, StrokeThickness = 5, Width = r * 2, Height = r * 2 });
        var arc = new Path { StrokeThickness = 5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        ring.Children.Add(arc);
        var center = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        var time = TT("25:00", 22, 1, true);
        time.HorizontalAlignment = HorizontalAlignment.Center;
        var phaseSmall = TT("", 10.5, 0.6);
        phaseSmall.HorizontalAlignment = HorizontalAlignment.Center;
        center.Children.Add(time);
        center.Children.Add(phaseSmall);
        ring.Children.Add(center);
        root.Children.Add(ring);

        // ด้านขวา: ชื่อช่วง, จุดแสดงรอบ, ปุ่ม
        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(right, 1);
        var title = TT("", 14, 1, true);
        var sub = TT("", 11, 0.55);
        sub.Margin = new Thickness(0, 1, 0, 0);
        var dots = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 9) };
        right.Children.Add(title);
        right.Children.Add(sub);
        right.Children.Add(dots);

        var btnRow = new StackPanel { Orientation = Orientation.Horizontal };
        Border startBtn = null!;
        startBtn = TBtn(Loc.T("เริ่ม", "Start"), () => { p.Toggle(DateTime.UtcNow); hub.Touch(); }, primary: true, minWidth: 54);
        btnRow.Children.Add(startBtn);
        btnRow.Children.Add(TBtn(Loc.T("ข้าม", "Skip"), () => { p.Skip(DateTime.UtcNow); hub.Touch(); }));
        btnRow.Children.Add(TBtn(Loc.T("รีเซ็ต", "Reset"), () => { p.Reset(); hub.Touch(); }));
        right.Children.Add(btnRow);

        var foot = TT(Loc.F("{0}/{1}/{2} นาที · ปรับได้ที่ตั้งค่า", "{0}/{1}/{2} min · change in Settings", p.FocusMin, p.ShortMin, p.LongMin), 10, 0.35);
        foot.Margin = new Thickness(0, 8, 0, 0);
        right.Children.Add(foot);
        root.Children.Add(right);
        host.Children.Add(root);

        string dotsKey = "";
        _toolsLive = () =>
        {
            var now = DateTime.UtcNow;
            var brush = PhaseBrush(p.Phase);
            time.Text = TimeFmt.Countdown(p.Left(now));
            arc.Stroke = brush;
            arc.Data = ArcGeo(c, r, p.Progress(now));
            string phaseName = p.Phase switch
            {
                FocusPhase.Focus => Loc.T("โฟกัส", "Focus"),
                FocusPhase.ShortBreak => Loc.T("พักสั้น", "Short break"),
                _ => Loc.T("พักยาว", "Long break"),
            };
            phaseSmall.Text = p.Running ? "" : (p.InProgress ? Loc.T("หยุดไว้", "paused") : "");
            title.Text = phaseName;
            sub.Text = Loc.F("รอบ {0}/{1}", "Round {0}/{1}", p.Round, p.Rounds);
            SetBtnLabel(startBtn, p.Running ? Loc.T("หยุด", "Pause") : (p.InProgress ? Loc.T("ต่อ", "Resume") : Loc.T("เริ่ม", "Start")));

            string key = p.Round + "|" + p.Rounds + "|" + p.Phase;
            if (key != dotsKey)
            {
                dotsKey = key;
                dots.Children.Clear();
                for (int i = 1; i <= p.Rounds; i++)
                {
                    bool done = i < p.Round || (i == p.Round && p.Phase != FocusPhase.Focus);
                    bool cur = i == p.Round && p.Phase == FocusPhase.Focus;
                    dots.Children.Add(new Ellipse
                    {
                        Width = 8, Height = 8, Margin = new Thickness(0, 0, 5, 0),
                        Fill = done ? new SolidColorBrush(FocusRed) : Brushes.Transparent,
                        Stroke = done ? new SolidColorBrush(FocusRed) : (cur ? Brushes.White : ToolsTrack),
                        StrokeThickness = 1.4,
                    });
                }
            }
        };
    }

    private UIElement ToolsUnavailable() => new TextBlock
    {
        Text = Loc.T("เครื่องมือยังไม่พร้อมใช้งาน", "Tools are unavailable"),
        Foreground = Brushes.White, Opacity = 0.5, FontSize = 12,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
    };

    // ---------------------------------------------------------------- หน้าจับเวลา (นับถอยหลัง + นาฬิกาจับเวลา)

    private void BuildTimerPage(Grid host)
    {
        var hub = _hub;
        if (hub == null) { host.Children.Add(ToolsUnavailable()); return; }
        var cd = hub.Countdown;
        var sw = hub.Stopwatch;

        var root = new Grid { Margin = new Thickness(2, 0, 2, 0) };
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // ----- ซ้าย: นับถอยหลัง -----
        var left = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
        left.Children.Add(TT(Loc.T("นับถอยหลัง", "Countdown"), 10.5, 0.55));
        var cdTime = TT("05:00", 28, 1, true);
        cdTime.Margin = new Thickness(0, 1, 0, 3);
        left.Children.Add(cdTime);

        var presets = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        foreach (int m in new[] { 1, 5, 10, 15, 30 })
        {
            int mins = m;
            var chip = new Border
            {
                Child = TT(mins.ToString(InvC) + "m", 10.5, 0.85), CornerRadius = new CornerRadius(7),
                Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(0, 0, 3, 0), Background = ToolsBtnBg, Cursor = Cursors.Hand,
            };
            chip.MouseEnter += (_, _) => chip.Background = ToolsBtnHover;
            chip.MouseLeave += (_, _) => chip.Background = ToolsBtnBg;
            chip.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                if (cd.Running) return;
                cd.Set(TimeSpan.FromMinutes(mins));
                hub.Touch();
            };
            presets.Children.Add(chip);
        }
        left.Children.Add(presets);

        var cdBtns = new StackPanel { Orientation = Orientation.Horizontal };
        Border cdStart = null!;
        cdStart = TBtn(Loc.T("เริ่ม", "Start"), () => { cd.Toggle(DateTime.UtcNow); hub.Touch(); }, primary: true, minWidth: 48);
        cdBtns.Children.Add(cdStart);
        cdBtns.Children.Add(TBtn("+1m", () => { cd.Add(TimeSpan.FromMinutes(1), DateTime.UtcNow); hub.Touch(); }));
        cdBtns.Children.Add(TBtn(Loc.T("รีเซ็ต", "Reset"), () => { cd.Reset(); hub.Touch(); }));
        left.Children.Add(cdBtns);
        root.Children.Add(left);

        var div = new Border { Width = 1, Background = ToolsTrack, Margin = new Thickness(0, 4, 0, 4) };
        Grid.SetColumn(div, 1);
        root.Children.Add(div);

        // ----- ขวา: นาฬิกาจับเวลา -----
        var right = new StackPanel { Margin = new Thickness(10, 0, 0, 0) };
        Grid.SetColumn(right, 2);
        right.Children.Add(TT(Loc.T("นาฬิกาจับเวลา", "Stopwatch"), 10.5, 0.55));
        var swRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 0, 6) };
        var swTime = TT("00:00", 28, 1, true);
        var swTenth = TT(".0", 14, 0.55, true);
        swTenth.VerticalAlignment = VerticalAlignment.Bottom;
        swTenth.Margin = new Thickness(1, 0, 0, 5);
        swRow.Children.Add(swTime);
        swRow.Children.Add(swTenth);
        right.Children.Add(swRow);

        var swBtns = new StackPanel { Orientation = Orientation.Horizontal };
        Border swStart = null!;
        swStart = TBtn(Loc.T("เริ่ม", "Start"), () => { sw.Toggle(DateTime.UtcNow); hub.Touch(); UpdateToolsPolling(); }, primary: true, minWidth: 48);
        swBtns.Children.Add(swStart);
        swBtns.Children.Add(TBtn(Loc.T("รอบ", "Lap"), () => { sw.AddLap(DateTime.UtcNow); hub.Touch(); }));
        swBtns.Children.Add(TBtn(Loc.T("รีเซ็ต", "Reset"), () => { sw.Reset(); hub.Touch(); UpdateToolsPolling(); }));
        right.Children.Add(swBtns);

        var lapsHost = new StackPanel { Margin = new Thickness(0, 5, 0, 0) };
        right.Children.Add(lapsHost);
        root.Children.Add(right);
        host.Children.Add(root);

        int lapCount = -1;
        _toolsLive = () =>
        {
            var now = DateTime.UtcNow;
            cdTime.Text = TimeFmt.Countdown(cd.Left(now));
            cdTime.Foreground = cd.Done ? BrushFromHex("#FF9F0A") : Brushes.White;
            SetBtnLabel(cdStart, cd.Running ? Loc.T("หยุด", "Pause") : (cd.InProgress ? Loc.T("ต่อ", "Resume") : Loc.T("เริ่ม", "Start")));

            var el = sw.Elapsed(now);
            swTime.Text = TimeFmt.Elapsed(el);
            swTenth.Text = TimeFmt.Tenth(el);
            SetBtnLabel(swStart, sw.Running ? Loc.T("หยุด", "Stop") : (sw.InProgress ? Loc.T("ต่อ", "Resume") : Loc.T("เริ่ม", "Start")));

            if (lapCount != sw.Laps.Count)
            {
                lapCount = sw.Laps.Count;
                lapsHost.Children.Clear();
                foreach (var lap in sw.Laps.AsEnumerable().Reverse().Take(3))
                {
                    var line = TT("#" + lap.Index.ToString(InvC) + "   " + TimeFmt.Elapsed(lap.LapTime) + TimeFmt.Tenth(lap.LapTime)
                        + "   (" + TimeFmt.Elapsed(lap.Total) + ")", 10.5, 0.7);
                    line.TextTrimming = TextTrimming.CharacterEllipsis;
                    lapsHost.Children.Add(line);
                }
            }
        };
    }
}

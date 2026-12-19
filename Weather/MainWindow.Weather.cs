using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace NotchLite;

// สภาพอากาศ: แท็บ "วันนี้" + อุณหภูมิข้างนาฬิกาตอนย่อ
public partial class MainWindow
{
    private WeatherService? _wx;
    private string _wxMiniKey = "";

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private void StartWeather()
    {
        try
        {
            _wx = new WeatherService(Dispatcher);
            _wx.Changed += OnWeatherChanged;
        }
        catch { /* อากาศเสียก็ไม่ควรทำให้ notch ล่ม */ }
        ApplyWeatherTabState();
        UpdateWeatherMini();
    }

    private void OnWeatherChanged()
    {
        UpdateWeatherMini();
        if (_tab == Tab.Today) RebuildToday();
    }

    /// <summary>เรียกจาก ApplySettings</summary>
    private void ApplyWeatherSettings()
    {
        _wx?.ApplySettings();
        ApplyWeatherTabState();
        UpdateWeatherMini();
        if (_tab == Tab.Today) RebuildToday();
    }

    private bool WeatherOn => _wx != null && S.WeatherEnabled;

    private void ApplyWeatherTabState() => ApplyPages();

    // ---------- หน่วยอุณหภูมิ ----------
    private static string Deg(double c)
    {
        double v = S.WeatherFahrenheit ? c * 9.0 / 5.0 + 32 : c;
        int r = (int)Math.Round(v, MidpointRounding.AwayFromZero);
        return (r == 0 ? 0 : r).ToString(Inv) + "°";
    }

    // ---------- อุณหภูมิข้างนาฬิกา ----------
    /// <summary>โชว์เมื่อ: เปิดใช้ + มีข้อมูล + ไม่ได้เล่นเพลง + ไม่ใช่ Notch แบบเล็ก (ช่องขวาตอนเล่นเพลงเป็นของแท่งอีควอไลเซอร์)</summary>
    private bool WeatherMiniRaw =>
        WeatherOn && S.WeatherShowInNotch && !S.MinimalNotch && _wx!.Data != null
        && _centerMode != CenterMode.Lyric && _centerMode != CenterMode.Bar && !TimerMiniWanted;

    /// <summary>ตอนบาร์แคบเกินไปจะซ่อนอุณหภูมิก่อน (ดู UpdateIdleStage)</summary>
    private bool WeatherMiniWanted => WeatherMiniRaw && !_idleHideWx;

    /// <summary>ช่องขวาของแคปซูลตอนย่อ: อุณหภูมิ หรือ แท่งอีควอไลเซอร์ (มีเพลงค้างอยู่) อย่างใดอย่างหนึ่ง</summary>
    private void UpdateWeatherMini(bool resize = true)
    {
        UpdateIdleStage();   // ตัดสินก่อนว่าบาร์กว้างพอโชว์อะไรบ้าง
        bool timer = TimerMiniWanted;
        bool want = WeatherMiniWanted;
        bool was = WeatherMini.Visibility == Visibility.Visible;
        bool wasTimer = TimerMini.Visibility == Visibility.Visible;
        bool hasTrack = _media.HasSession && !string.IsNullOrWhiteSpace(_media.Title);
        MiniBars.Visibility = hasTrack && !want && !timer ? Visibility.Visible : Visibility.Collapsed;
        TimerMini.Visibility = timer ? Visibility.Visible : Visibility.Collapsed;
        if (timer) FillTimerMini();

        if (want)
        {
            var d = _wx!.Data!;
            var kind = WeatherParser.KindOf(d.Code, d.IsDay);
            string key = kind + "|" + Deg(d.Temp);
            if (key != _wxMiniKey)
            {
                _wxMiniKey = key;
                WeatherMiniIcon.Child = WeatherIcons.Create(kind, 16);
                WeatherMiniTemp.Text = Deg(d.Temp);
            }
        }

        WeatherMini.Visibility = want ? Visibility.Visible : Visibility.Collapsed;
        if (resize && (want != was || timer != wasTimer)) SetCollapsedWidth(CollapsedTargetWidth, animate: true);
    }

    // ---------- แท็บ "วันนี้" ----------
    private void TabToday_Click(object sender, MouseButtonEventArgs e) => SetTab(Tab.Today);

    private void TodayPage_Click(object sender, MouseButtonEventArgs e)
    {
        // เกิดข้อผิดพลาดอยู่ = แตะเพื่อลองใหม่
        if (_wx != null && _wx.Data == null && _wx.Status != WxStatus.Loading) _wx.RefreshNow();
    }

    internal string WeatherStatusText
    {
        get
        {
            if (_wx == null || !S.WeatherEnabled) return Loc.T("ปิดอยู่", "Off");
            return _wx.Status switch
            {
                WxStatus.Loading => Loc.T("กำลังอัปเดต…", "Updating…"),
                WxStatus.NoLocation => Loc.T("หาตำแหน่งไม่ได้", "Couldn't find your location") + (S.WeatherLocationMode == "manual" ? Loc.T(" (ยังไม่ได้เลือกเมือง)", " (no city chosen yet)") : ""),
                WxStatus.Error => Loc.T("ดึงข้อมูลไม่ได้ (", "Couldn't load data (") + _wx.ErrorText + Loc.T(") จะลองใหม่เอง", ") - will retry"),
                WxStatus.Ok when _wx.Data != null =>
                    (string.IsNullOrEmpty(_wx.Place) ? Loc.T("ตำแหน่งปัจจุบัน", "Current location") : _wx.Place) +
                    Loc.T(" · อัปเดต ", " · updated ") + _wx.Data.Updated.ToString("HH:mm", Inv),
                _ => "-",
            };
        }
    }

    internal void RefreshWeather() => _wx?.RefreshNow();

    // ไอคอนเล็ก (วิวบ็อกซ์ 16×16) EvenOdd เพื่อให้รูตรงกลางของหมุดโปร่ง
    private const string PinPath = "F0 M8 1.5A4.5 4.5 0 0 0 3.5 6c0 3.2 4.5 8.5 4.5 8.5S12.5 9.2 12.5 6A4.5 4.5 0 0 0 8 1.5ZM8 7.7a1.7 1.7 0 1 1 0-3.4 1.7 1.7 0 0 1 0 3.4Z";
    private const string DropPath = "M8 1.2C8 1.2 3 7 3 10.2a5 5 0 0 0 10 0C13 7 8 1.2 8 1.2Z";

    private static FrameworkElement TinyShape(string data, Brush fill, double size)
    {
        var canvas = new Canvas { Width = 16, Height = 16 };
        canvas.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse(data), Fill = fill });
        return new Viewbox { Width = size, Height = size, Child = canvas, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
    }

    private static TextBlock Txt(string text, double size, double opacity = 1, bool bold = false, Brush? fg = null) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = fg ?? Brushes.White,
        Opacity = opacity,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    private void RebuildToday()
    {
        TodayHost.Children.Clear();
        TodayHost.RowDefinitions.Clear();
        if (_wx == null) return;

        var d = _wx.Data;
        if (d == null)
        {
            string line1, line2 = "";
            switch (_wx.Status)
            {
                case WxStatus.NoLocation:
                    line1 = Loc.T("หาตำแหน่งไม่ได้", "Couldn't find your location");
                    line2 = S.WeatherLocationMode == "manual"
                        ? Loc.T("ไปเลือกเมืองที่ ตั้งค่า > สภาพอากาศ", "Pick a city in Settings > Weather")
                        : Loc.T("เปิดตำแหน่งของ Windows หรือเลือกเมืองเองที่ ตั้งค่า > สภาพอากาศ  (แตะเพื่อลองใหม่)", "Turn on Windows location or pick a city in Settings > Weather  (click to retry)");
                    break;
                case WxStatus.Error:
                    line1 = Loc.T("ดึงสภาพอากาศไม่ได้", "Couldn't load the weather");
                    line2 = (_wx.ErrorText.Length > 0 ? _wx.ErrorText + "  " : "") + Loc.T("แตะเพื่อลองใหม่", "Click to retry");
                    break;
                default:
                    line1 = Loc.T("กำลังโหลดสภาพอากาศ…", "Loading weather…");
                    break;
            }
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            sp.Children.Add(new TextBlock
            {
                Text = line1, FontSize = 13, Foreground = Brushes.White, Opacity = 0.6, TextAlignment = TextAlignment.Center,
            });
            if (line2.Length > 0)
                sp.Children.Add(new TextBlock
                {
                    Text = line2, FontSize = 11, Foreground = Brushes.White, Opacity = 0.4, TextAlignment = TextAlignment.Center,
                    TextWrapping = TextWrapping.Wrap, MaxWidth = 330, Margin = new Thickness(0, 4, 0, 0),
                });
            TodayHost.Children.Add(sp);
            return;
        }

        bool hourly = S.WeatherShowHourly && d.Hours.Count > 0;
        TodayHost.RowDefinitions.Add(new RowDefinition { Height = hourly ? GridLength.Auto : new GridLength(1, GridUnitType.Star) });
        if (hourly) TodayHost.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // ----- ส่วนบน: ปัจจุบัน -----
        var top = new Grid { VerticalAlignment = hourly ? VerticalAlignment.Top : VerticalAlignment.Center, Margin = new Thickness(2, 2, 2, 0) };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var kind = WeatherParser.KindOf(d.Code, d.IsDay);
        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var icon = WeatherIcons.Create(kind, 54);
        icon.Margin = new Thickness(0, 0, 12, 0);
        icon.VerticalAlignment = VerticalAlignment.Center;
        left.Children.Add(icon);

        var cur = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        cur.Children.Add(Txt(Deg(d.Temp), 36, 1, true));
        cur.Children.Add(Txt(WeatherParser.Describe(d.Code), 12, 0.7));
        cur.Children.Add(Txt(Loc.T("รู้สึกเหมือน ", "Feels like ") + Deg(d.Feels) + Loc.T(" · ชื้น ", " · humidity ") + d.Humidity + "%", 10.5, 0.45));
        left.Children.Add(cur);
        top.Children.Add(left);

        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        string place = string.IsNullOrEmpty(_wx.Place) ? Loc.T("ตำแหน่งปัจจุบัน", "Current location") : _wx.Place;
        var placeRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var pin = TinyShape(PinPath, Brushes.White, 11);
        pin.Opacity = 0.55;
        pin.Margin = new Thickness(0, 1, 5, 0);
        placeRow.Children.Add(pin);
        var placeText = Txt(place, 13, 1, true);
        placeText.MaxWidth = 150;
        placeRow.Children.Add(placeText);
        right.Children.Add(placeRow);

        var hl = Txt(Loc.T("สูง ", "High ") + Deg(d.TodayMax) + Loc.T("  ต่ำ ", "  Low ") + Deg(d.TodayMin), 11.5, 0.7);
        hl.HorizontalAlignment = HorizontalAlignment.Right;
        hl.Margin = new Thickness(0, 3, 0, 0);
        right.Children.Add(hl);

        if (S.WeatherShowRain)
        {
            var rain = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 2, 0, 0) };
            var drop = TinyShape(DropPath, BrushFromHex("#64B5FF"), 10);
            drop.Margin = new Thickness(1, 1, 5, 0);
            rain.Children.Add(drop);
            rain.Children.Add(Txt(Loc.T("โอกาสฝน ", "Rain chance ") + d.RainMax + Loc.T("% วันนี้", "% today"), 11.5, 0.7));
            right.Children.Add(rain);
        }

        if (S.WeatherShowAir && d.Pm25 is double pm)
        {
            var (label, color) = WeatherParser.Pm25Level(pm);
            var chip = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)),
                CornerRadius = new CornerRadius(8), Padding = new Thickness(7, 2, 8, 2),
                HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 5, 0, 0),
            };
            var chipRow = new StackPanel { Orientation = Orientation.Horizontal };
            chipRow.Children.Add(new System.Windows.Shapes.Ellipse
            {
                Width = 7, Height = 7, Fill = BrushFromHex(color), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0),
            });
            chipRow.Children.Add(Txt("PM2.5 " + Math.Round(pm).ToString(Inv) + " · " + label, 11, 0.9));
            chip.Child = chipRow;
            right.Children.Add(chip);
        }

        Grid.SetColumn(right, 1);
        top.Children.Add(right);
        Grid.SetRow(top, 0);
        TodayHost.Children.Add(top);

        if (!hourly) return;

        // ----- ส่วนล่าง: รายชั่วโมง (ตอนนี้ + 5 ชั่วโมงถัดไป) -----
        var strip = new Grid { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 0) };
        strip.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        strip.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var line = new Border { Height = 1, Background = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)), Margin = new Thickness(0, 0, 0, 8) };
        strip.Children.Add(line);

        var cols = new System.Windows.Controls.Primitives.UniformGrid { Columns = 6 };
        var items = new List<(string time, WxKind kind, double temp, int rain)>
        {
            (Loc.T("ตอนนี้", "Now"), kind, d.Temp, d.RainNow),
        };
        foreach (var h in d.Hours.Take(5))
            items.Add((h.Time.ToString(S.Clock24h ? "HH:mm" : "h tt", Inv), WeatherParser.KindOf(h.Code, h.IsDay), h.Temp, h.Rain));

        foreach (var it in items)
        {
            var col = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            var t = Txt(it.time, 10.5, it.time == Loc.T("ตอนนี้", "Now") ? 0.9 : 0.5);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            col.Children.Add(t);
            var ic = WeatherIcons.Create(it.kind, 24);
            ic.Margin = new Thickness(0, 4, 0, 3);
            ic.HorizontalAlignment = HorizontalAlignment.Center;
            col.Children.Add(ic);
            var tp = Txt(Deg(it.temp), 12.5, 1, true);
            tp.HorizontalAlignment = HorizontalAlignment.Center;
            col.Children.Add(tp);
            if (S.WeatherShowRain)
            {
                var r = Txt(it.rain + "%", 10, it.rain >= 20 ? 0.95 : 0.3, false, BrushFromHex("#64B5FF"));
                r.HorizontalAlignment = HorizontalAlignment.Center;
                r.Margin = new Thickness(0, 1, 0, 0);
                col.Children.Add(r);
            }
            cols.Children.Add(col);
        }
        Grid.SetRow(cols, 1);
        strip.Children.Add(cols);

        Grid.SetRow(strip, 1);
        TodayHost.Children.Add(strip);
    }
}

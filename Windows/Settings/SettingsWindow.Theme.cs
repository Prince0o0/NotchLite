using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace NotchLite;

// ธีม สีเน้น ช่องค้นหา และปุ่มคืนค่าเริ่มต้นรายหน้าของหน้าตั้งค่า
public partial class SettingsWindow
{
    private readonly Dictionary<string, RadioButton> _navs = new();
    private readonly Dictionary<string, FrameworkElement> _rowElems = new();
    private readonly List<(string Page, string Title, string Desc)> _index = new();
    private StackPanel? _indexHost;
    private bool _indexBuilt, _indexing, _searching, _suppressSearch, _customOpen;
    private string? _pendingFocus;

    /// <summary>ที่ที่หน้ากำลังถูกสร้างลงไป (ปกติคือพื้นที่เนื้อหา ตอนทำดัชนีค้นหาเป็นกล่องชั่วคราว)</summary>
    private StackPanel Host => _indexHost ?? PageHost;

    private static readonly Dictionary<string, string> PageSubtitlesEn = new()
    {
        ["general"] = "Startup, size and display of the notch",
        ["display"] = "Which screen shows the notch, and what sits next to the clock",
        ["appearance"] = "Theme, accent colour, fonts and motion",
        ["pages"] = "Choose and order the notch pages",
        ["music"] = "Synced lyrics and the music player",
        ["shelf"] = "File shelf, clipboard history and OCR",
        ["weather"] = "Location and weather data",
        ["notify"] = "Show Windows notifications on the notch",
        ["ai"] = "Ask questions from the notch",
        ["tools"] = "Notes, system page and the mic/camera indicator",
        ["timer"] = "Pomodoro, timers, reminders, world clocks and global shortcuts",
        ["hud"] = "Pop-ups for volume, brightness, battery and more",
        ["advanced"] = "Performance, data and reset",
    };

    private static readonly Dictionary<string, string> PageSubtitles = new()
    {
        ["general"] = "การเริ่มต้น ขนาด และการแสดงผลของ notch",
        ["display"] = "จอที่แสดง notch และของที่อยู่ข้างนาฬิกา",
        ["appearance"] = "ธีม สีเน้น ฟอนต์ และการเคลื่อนไหว",
        ["pages"] = "เลือกและเรียงหน้าบน notch",
        ["music"] = "เนื้อเพลงซิงก์และตัวเล่นเพลง",
        ["shelf"] = "ที่พักไฟล์ ประวัติคลิปบอร์ด และ OCR",
        ["weather"] = "ตำแหน่งและข้อมูลอากาศ",
        ["notify"] = "แสดงแจ้งเตือนของ Windows บน notch",
        ["ai"] = "ถามคำถามจาก notch",
        ["tools"] = "โน้ต หน้าระบบ และตัวบอกไมค์/กล้อง",
        ["timer"] = "Pomodoro จับเวลา เตือนความจำ นาฬิกาโลก และคีย์ลัดทั่วระบบ",
        ["hud"] = "ป๊อปอัปเสียง ความสว่าง แบตเตอรี่ และอื่น ๆ",
        ["advanced"] = "ประสิทธิภาพ ข้อมูล และการรีเซ็ต",
    };

    /// <summary>ค่าตั้งค่าที่แต่ละหน้าแตะ (ไว้ให้ปุ่ม Loc.T("คืนค่าเริ่มต้นของหน้านี้", "Restore this page's defaults"))</summary>
    private static readonly Dictionary<string, string[]> PageProps = new()
    {
        ["general"] = new[] { "Clock24h", "HideInFullscreen", "HideForGames", "GameExes", "MinimalNotch", "ShowDate", "SizePercent" },
        ["display"] = new[] { "NotchScreen", "StatusRing" },
        ["appearance"] = new[]
        {
            "Theme", "AccentColor", "AccentOnNotch", "FastAnimation", "FloatingStyle", "GlassEnabled", "GlassOpacity", "GlassTint",
            "MascotAnimate", "MascotInMusic", "MascotSleepMin", "MotionBlur", "OpenOnClick", "FontKey", "StatusRing",
        },
        ["pages"] = new[] { "PageOrder", "PagesHidden" },
        ["music"] = new[] { "LyricsEarlierSec", "ShowLyrics" },
        ["shelf"] = new[]
        {
            "ClipboardEnabled", "ClipboardMax", "ClipboardRemember", "ClipboardSkipSensitive", "OcrEnabled", "ColorPickEnabled",
            "ShelfAutoSwitch", "ShelfMoveOnDrag", "StartWithEmptyShelf",
        },
        ["weather"] = new[]
        {
            "WeatherEnabled", "WeatherFahrenheit", "WeatherLocationMode", "WeatherShowAir", "WeatherShowHourly",
            "WeatherShowInNotch", "WeatherShowRain", "WeatherCity", "WeatherLat", "WeatherLon",
        },
        ["notify"] = new[] { "NotifyAppNames", "NotifyAppOn", "NotifyDebug", "NotifyEnabled", "NotifyHideText", "NotifySeconds" },
        ["ai"] = new[] { "AskEffort", "AskEnabled", "AskModel", "AiActive" },
        ["tools"] = new[] { "NoteEnabled", "PrivacyBanner", "PrivacyCameraGuess", "PrivacyEnabled", "SysEnabled", "WarnRam", "WarnHeat", "WarnInFullscreen" },
        ["timer"] = new[]
        {
            "ToolsEnabled", "PomoFocusMin", "PomoShortMin", "PomoLongMin", "PomoRounds", "PomoAutoNext", "TimerSound",
            "TimerAlertInFullscreen", "TimerInCollapsed", "WorldClocks", "HotkeysEnabled", "HotkeysPauseInFullscreen",
            "HkToggle", "HkPomodoro", "HkTabMods",
        },
        ["hud"] = new[] { "HudBrightness", "HudCapsLock", "HudInputLang", "HudVolume", "PopupBattery", "PopupBluetooth", "PopupDownload", "PopupUsb", "PopupWifi" },
    };

    // ---------- เก็บแถว (ไว้ทำดัชนีค้นหา และเลื่อนไปที่แถวที่ค้นเจอ) ----------
    private void Register(string title, string? desc, FrameworkElement el)
    {
        if (_indexing) _index.Add((_current, title, desc ?? ""));
        else _rowElems.TryAdd(title, el);
    }

    // ---------- ปุ่มคืนค่าเริ่มต้นของหน้านี้ ----------
    private void AddResetFooter(string key)
    {
        if (_indexing || !PageProps.TryGetValue(key, out var props)) return;
        var btn = Button(Loc.T("คืนค่าเริ่มต้นของหน้านี้", "Restore this page's defaults"), () =>
        {
            if (!Confirm(Loc.T("คืนค่าเริ่มต้นของหน้านี้?", "Restore this page's defaults?"))) return;
            var def = new AppSettings();
            foreach (string n in props)
            {
                var pi = typeof(AppSettings).GetProperty(n);
                if (pi is { CanWrite: true }) pi.SetValue(S, pi.GetValue(def));
            }
            AppSettings.Save();
            Refresh();
        });
        btn.HorizontalAlignment = HorizontalAlignment.Left;
        btn.Margin = new Thickness(0, 22, 0, 0);
        Host.Children.Add(btn);
    }

    // ---------- ค้นหา ----------
    private void Search_Changed(object sender, TextChangedEventArgs e)
    {
        bool empty = SearchBox.Text.Length == 0;
        SearchHint.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        SearchClear.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        if (_suppressSearch) return;

        string q = SearchBox.Text.Trim();
        if (q.Length == 0)
        {
            if (_searching) { _searching = false; ShowPage(_current, keepScroll: false); }
            return;
        }
        _searching = true;
        ShowSearchResults(q);
    }

    private void Search_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && SearchBox.Text.Length > 0) { SearchBox.Text = ""; e.Handled = true; }
    }

    private void SearchClear_Click(object sender, MouseButtonEventArgs e)
    {
        SearchBox.Text = "";
        SearchBox.Focus();
    }

    /// <summary>ล้างช่องค้นหาโดยไม่วาดหน้าใหม่ (ผู้เรียกจะวาดเอง)</summary>
    private void ClearSearch()
    {
        if (SearchBox.Text.Length == 0 && !_searching) return;
        _suppressSearch = true;
        SearchBox.Text = "";
        _suppressSearch = false;
        _searching = false;
        SearchHint.Visibility = Visibility.Visible;
        SearchClear.Visibility = Visibility.Collapsed;
    }

    /// <summary>สร้างทุกหน้าลงกล่องชั่วคราวหนึ่งรอบ เพื่อจดชื่อ/คำอธิบายของทุกแถวไว้ค้นหา</summary>
    private void EnsureIndex()
    {
        if (_indexBuilt) return;
        _indexBuilt = true;

        string keep = _current;
        _indexing = true;
        _indexHost = new StackPanel();
        try
        {
            foreach (var p in Pages)
            {
                _current = p.Key;
                _card = null;
                _indexHost.Children.Clear();
                try { BuildPage(p.Key); }
                catch { /* หน้าไหนสร้างไม่ได้ก็ข้ามไป ไม่ให้การค้นหาล้ม */ }
            }
        }
        finally
        {
            _indexing = false;
            _indexHost = null;
            _current = keep;
            _card = null;
        }
    }

    private static bool Has(string? text, string q) => text != null && text.Contains(q, StringComparison.OrdinalIgnoreCase);

    private void ShowSearchResults(string q)
    {
        EnsureIndex();
        PageHost.Children.Clear();
        _card = null;
        PageHost.Children.Add(new TextBlock
        {
            Text = Loc.T("ผลการค้นหา", "Search results"), FontSize = 24, FontWeight = FontWeights.SemiBold, Margin = new Thickness(2, 0, 0, 8),
        });

        var hits = new List<(string Page, string Title, string Desc)>();
        foreach (var p in Pages)
            if (Has(p.Title, q) || Has(p.Name, q)) hits.Add((p.Key, "", ""));
        foreach (var x in _index)
            if (Has(x.Title, q) || Has(x.Desc, q)) hits.Add(x);

        if (hits.Count == 0)
        {
            PageHost.Children.Add(new TextBlock
            {
                Text = Loc.T("ไม่พบการตั้งค่าที่ตรงกับ \"", "No setting matches \"") + q + Loc.T("\"  ลองใช้คำอื่นที่สั้นกว่านี้", "\"  Try a shorter word"), Foreground = SubtleText,
                Margin = new Thickness(3, 6, 0, 0), TextWrapping = TextWrapping.Wrap,
            });
            return;
        }

        foreach (var h in hits.Take(40))
            PageHost.Children.Add(ResultCard(h.Page, h.Title, h.Desc));
        if (hits.Count > 40)
            PageHost.Children.Add(new TextBlock
            {
                Text = Loc.T($"แสดง 40 จาก {hits.Count} รายการ พิมพ์เพิ่มให้เฉพาะเจาะจงขึ้น", $"Showing 40 of {hits.Count} results; type more to narrow down"), FontSize = 11.5, Foreground = SubtleText,
                Margin = new Thickness(4, 2, 0, 0),
            });
    }

    private FrameworkElement ResultCard(string page, string title, string desc)
    {
        var pd = Pages.FirstOrDefault(p => p.Key == page) ?? AboutPage;

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        text.Children.Add(new TextBlock { Text = title.Length > 0 ? title : pd.Name, FontSize = 13.5 });
        string sub = title.Length > 0 ? Loc.T("ในหน้า ", "In ") + pd.Name : Loc.T("ไปที่หน้านี้", "Go to this page");
        if (desc.Length > 0)
        {
            string d = desc.Replace("\n", " ");
            sub += "  ·  " + (d.Length > 70 ? d[..70] + "…" : d);
        }
        text.Children.Add(new TextBlock
        {
            Text = sub, FontSize = 11.5, Foreground = SubtleText, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0),
        });

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(IconTile(pd.Glyph, pd.Color, 30));
        row.Children.Add(text);

        var card = new Border
        {
            Background = CardBg, CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 0, 0, 8),
            BorderBrush = ThemeManager.CardBorder, BorderThickness = new Thickness(1), Cursor = Cursors.Hand, Child = row,
        };
        card.MouseEnter += (_, _) => card.BorderBrush = AccentBlue;
        card.MouseLeave += (_, _) => card.BorderBrush = ThemeManager.CardBorder;
        card.MouseLeftButtonUp += (_, _) => OpenResult(page, title.Length > 0 ? title : null);
        return card;
    }

    private void OpenResult(string page, string? rowTitle)
    {
        _pendingFocus = rowTitle;
        ClearSearch();
        if (_navs.TryGetValue(page, out var rb))
        {
            if (rb.IsChecked == true) ShowPage(page, keepScroll: false);
            else rb.IsChecked = true;   // Checked ของเมนูจะเรียก ShowPage เอง
        }
    }

    /// <summary>เลื่อนมาที่แถวนี้แล้วกะพริบสีเน้นให้เห็น</summary>
    private void FocusRow(string title)
    {
        if (!_rowElems.TryGetValue(title, out var el)) return;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            el.BringIntoView();
            if (el is not Panel panel) return;
            var c = ThemeManager.Accent.Color;
            var brush = new SolidColorBrush(Color.FromArgb(0x4D, c.R, c.G, c.B));
            panel.Background = brush;
            var anim = new ColorAnimation(brush.Color, Color.FromArgb(0, c.R, c.G, c.B), TimeSpan.FromMilliseconds(1500))
            {
                BeginTime = TimeSpan.FromMilliseconds(500),
            };
            anim.Completed += (_, _) => panel.Background = null;
            brush.BeginAnimation(SolidColorBrush.ColorProperty, anim);
        }), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    // ---------- ธีมและสีเน้น ----------
    private static bool IsPresetAccent(string hex) =>
        ThemeManager.Accents.Any(a => string.Equals(a, hex, StringComparison.OrdinalIgnoreCase));

    private void BuildThemeSection()
    {
        Group(Loc.T("ธีมและสีเน้น", "Theme and accent colour"));
        RowFull(Loc.T("ธีม", "Theme"), Loc.T("ช่องแรก = ตามธีมของ Windows", "The first tile = follow the Windows theme"), ThemeTiles());
        RowFull(Loc.T("สีเน้น", "Accent colour"), Loc.T("ใช้กับสวิตช์ แถบเลื่อน และเมนูที่เลือก", "Used for switches, sliders and the selected menu item"), AccentPicker());
        if (_customOpen || !IsPresetAccent(S.AccentColor))
            RowFull(Loc.T("ผสมสีเอง", "Custom colour"), null, CustomAccentPanel());
        Row(Loc.T("ใช้สีเน้นกับ notch", "Use the accent colour on the notch"), Loc.T("แถบเวลาเพลงและแท็บที่เลือกบน notch", "The track bar and selected tab on the notch"),
            Toggle(() => S.AccentOnNotch, v => S.AccentOnNotch = v), expanded: true);
    }

    private FrameworkElement ThemeTiles()
    {
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = ThemeManager.ThemeKeys.Length };
        for (int i = 0; i < ThemeManager.ThemeKeys.Length; i++)
            grid.Children.Add(ThemeTile(ThemeManager.ThemeKeys[i], last: i == ThemeManager.ThemeKeys.Length - 1));
        return grid;
    }

    private FrameworkElement ThemeTile(string key, bool last)
    {
        bool sel = S.Theme == key;
        var inner = new Grid();
        if (key == "auto")
        {
            inner.ColumnDefinitions.Add(new ColumnDefinition());
            inner.ColumnDefinitions.Add(new ColumnDefinition());
            var l = MiniTheme(ThemeManager.Dark, new CornerRadius(6, 0, 0, 6), sidebar: true);
            var r = MiniTheme(ThemeManager.Light, new CornerRadius(0, 6, 6, 0), sidebar: false);
            Grid.SetColumn(r, 1);
            inner.Children.Add(l);
            inner.Children.Add(r);
        }
        else inner.Children.Add(MiniTheme(ThemeManager.Get(key), new CornerRadius(6), sidebar: true));

        var tile = new Border
        {
            Height = 58, CornerRadius = new CornerRadius(9), Margin = new Thickness(0, 0, last ? 0 : 8, 0), Padding = new Thickness(2),
            BorderThickness = new Thickness(2), BorderBrush = sel ? AccentBlue : DividerBrush, Cursor = Cursors.Hand, Child = inner,
        };
        string k = key;
        tile.MouseLeftButtonUp += (_, _) =>
        {
            if (S.Theme == k) return;
            S.Theme = k;
            AppSettings.Save();
            Refresh();
        };
        return tile;
    }

    /// <summary>ตัวอย่างหน้าตั้งค่าขนาดจิ๋วในสีของธีมนั้น</summary>
    private static Border MiniTheme(ThemeManager.Palette p, CornerRadius radius, bool sidebar)
    {
        var content = new StackPanel { Margin = new Thickness(sidebar ? 22 : 6, 8, 6, 6) };
        content.Children.Add(new Border
        {
            Height = 4, Width = 26, CornerRadius = new CornerRadius(2), Background = Frozen(p.Text), Opacity = 0.7,
            HorizontalAlignment = HorizontalAlignment.Left,
        });
        for (int i = 0; i < 2; i++)
        {
            var card = new Border
            {
                Height = 12, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, i == 0 ? 6 : 4, 0, 0),
                Background = Frozen(p.Card), BorderBrush = Frozen(p.CardBorder), BorderThickness = new Thickness(1),
            };
            if (i == 0)
                card.Child = new Border
                {
                    Width = 12, Height = 5, CornerRadius = new CornerRadius(2.5), Background = AccentBlue,
                    HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 3, 0),
                };
            content.Children.Add(card);
        }

        var g = new Grid();
        if (sidebar)
            g.Children.Add(new Border
            {
                Width = 16, HorizontalAlignment = HorizontalAlignment.Left, Background = Frozen(p.Sidebar),
                CornerRadius = new CornerRadius(radius.TopLeft, 0, 0, radius.BottomLeft),
            });
        g.Children.Add(content);
        return new Border { Background = Frozen(p.Frame), CornerRadius = radius, Child = g };
    }

    private FrameworkElement AccentPicker()
    {
        var wrap = new WrapPanel();
        foreach (string hex in ThemeManager.Accents)
        {
            string h = hex;
            wrap.Children.Add(Swatch(Frozen(h), string.Equals(S.AccentColor, h, StringComparison.OrdinalIgnoreCase),
                () => { S.AccentColor = h; _customOpen = false; }, save: true, glyph: null));
        }

        var rainbow = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        string[] stops = { "#FF3B30", "#FFCC00", "#34C759", "#32ADE6", "#5E5CE6", "#FF2D55" };
        for (int i = 0; i < stops.Length; i++)
            rainbow.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(stops[i]), i / (double)(stops.Length - 1)));
        rainbow.Freeze();
        wrap.Children.Add(Swatch(rainbow, _customOpen || !IsPresetAccent(S.AccentColor),
            () => _customOpen = !_customOpen, save: false, glyph: "\uE710"));
        return wrap;
    }

    private FrameworkElement Swatch(Brush fill, bool selected, Action pick, bool save, string? glyph)
    {
        var inner = new Border { CornerRadius = new CornerRadius(11), Background = fill };
        if (glyph != null)
            inner.Child = new TextBlock
            {
                Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 10, Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };
        var dot = new Border
        {
            Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Margin = new Thickness(0, 0, 8, 6), Padding = new Thickness(2),
            BorderThickness = new Thickness(2), BorderBrush = selected ? ThemeManager.Text : Brushes.Transparent,
            Background = Brushes.Transparent, Cursor = Cursors.Hand, Child = inner,
        };
        dot.MouseLeftButtonUp += (_, _) =>
        {
            pick();
            if (save) AppSettings.Save();
            Refresh();
        };
        return dot;
    }

    /// <summary>ผสมสีเอง: ช่องรหัสสี + แถบเลื่อน เฉดสี/ความเข้ม/ความสว่าง</summary>
    private FrameworkElement CustomAccentPanel()
    {
        var c = ThemeManager.Accent.Color;
        var (h, sat, val) = ColorMath.ToHsv(c.R, c.G, c.B);

        var hex = new TextBox
        {
            Width = 96, Text = S.AccentColor, FontSize = 13, MaxLength = 7, Padding = new Thickness(8, 5, 8, 5),
            Foreground = ThemeManager.Text, CaretBrush = ThemeManager.Text, Background = SegBg,
            BorderBrush = DividerBrush, BorderThickness = new Thickness(1), VerticalContentAlignment = VerticalAlignment.Center,
        };
        void Commit()
        {
            if (ColorMath.TryParseHex(hex.Text, out byte r, out byte g, out byte b))
            {
                string v = ColorMath.ToHex(r, g, b);
                if (string.Equals(v, S.AccentColor, StringComparison.OrdinalIgnoreCase)) return;
                S.AccentColor = v;
                AppSettings.Save();
                Refresh();
            }
            else hex.Text = S.AccentColor;
        }
        hex.LostFocus += (_, _) => Commit();
        hex.KeyDown += (_, e) => { if (e.Key == Key.Enter) Commit(); };

        void FromSliders()
        {
            var (r, g, b) = ColorMath.FromHsv(h, sat, val);
            S.AccentColor = ColorMath.ToHex(r, g, b);
            hex.Text = S.AccentColor;
        }

        var top = new StackPanel { Orientation = Orientation.Horizontal };
        var dot = new Border
        {
            Width = 22, Height = 22, CornerRadius = new CornerRadius(11),
            Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
        };
        dot.SetResourceReference(Border.BackgroundProperty, "ThAccent");   // ตามสีเน้นสด ๆ ตอนเลื่อนแถบ
        top.Children.Add(dot);
        top.Children.Add(hex);

        var root = new StackPanel();
        root.Children.Add(top);
        root.Children.Add(HsvRow(Loc.T("เฉดสี", "Hue"), Slider(0, 360, 1, () => h, v => { h = v; FromSliders(); }, v => $"{v:0}°")));
        root.Children.Add(HsvRow(Loc.T("ความเข้ม", "Saturation"), Slider(0, 100, 1, () => sat, v => { sat = v; FromSliders(); }, v => $"{v:0}%")));
        root.Children.Add(HsvRow(Loc.T("ความสว่าง", "Brightness"), Slider(10, 100, 1, () => val, v => { val = v; FromSliders(); }, v => $"{v:0}%")));
        return root;
    }

    private static FrameworkElement HsvRow(string name, FrameworkElement slider)
    {
        var g = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(84) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(new TextBlock { Text = name, Foreground = SubtleText, VerticalAlignment = VerticalAlignment.Center, FontSize = 12.5 });
        slider.HorizontalAlignment = HorizontalAlignment.Left;
        Grid.SetColumn(slider, 1);
        g.Children.Add(slider);
        return g;
    }
}

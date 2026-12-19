using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace NotchLite;

/// <summary>หน้าต่างตั้งค่า (เปิดจากไอคอนที่ system tray) จัดเป็นหมวด ๆ ปรับแล้วมีผลทันที</summary>
public partial class SettingsWindow : Window
{
    private readonly MainWindow _main;
    private string _current = "";
    private StackPanel? _card;   // การ์ดกลุ่มที่กำลังเติมแถวอยู่

    private AppSettings S => AppSettings.Current;

    private sealed record PageDef(string Key, string Title, string Glyph, string Color)
    {
        /// <summary>ชื่อหน้าตามภาษาที่เลือก (Title คือชื่อภาษาไทยที่ใช้ตั้งต้น)</summary>
        public string Name => Loc.IsThai || !PageEn.TryGetValue(Key, out var en) ? Title : en;
    }

    private static readonly Dictionary<string, string> PageEn = new()
    {
        ["general"] = "General", ["display"] = "Display", ["appearance"] = "Appearance", ["pages"] = "Pages",
        ["music"] = "Music and lyrics", ["shelf"] = "Shelf and clipboard", ["weather"] = "Weather",
        ["notify"] = "Notifications", ["ai"] = "Ask AI", ["tools"] = "Tools", ["timer"] = "Time and shortcuts",
        ["hud"] = "HUD and pop-ups", ["advanced"] = "Advanced", ["about"] = "About",
    };

    private static readonly PageDef[] Pages =
    {
        new("general",    "ทั่วไป",            "\uE713", "#8E8E93"),
        new("display",    "จอแสดงผล",          "\uE7F4", "#5E5CE6"),
        new("appearance", "รูปลักษณ์",         "\uE790", "#636366"),
        new("pages",      "หน้า",              "\uE8FD", "#BF5AF2"),
        new("music",      "เพลงและเนื้อเพลง",  "\uE8D6", "#FF2D55"),
        new("shelf",      "ที่พักและคลิปบอร์ด",  "\uED25", "#FF9F0A"),
        new("weather",    Loc.T("สภาพอากาศ", "Weather"),         "\uE753", "#30B0C7"),
        new("notify",     "แจ้งเตือน",         "\uE7E7", "#FF453A"),
        new("ai",         "ถาม AI",            "\uE8BD", "#D97757"),
        new("tools",      "เครื่องมือ",         "\uE70F", "#34C759"),
        new("timer",      "เวลาและทางลัด",      "\uE916", "#FF6B3D"),
        new("hud",        "HUD และป๊อปอัป",    "\uEA8F", "#32ADE6"),
        new("advanced",   "ขั้นสูง",            "\uE90F", "#A2845E"),
    };
    private static readonly PageDef AboutPage = new("about", "เกี่ยวกับ", "\uE946", "#8E8E93");

    // สีทั้งหมดมาจาก ThemeManager (แปรงตัวเดียวที่เปลี่ยนสีได้ เปลี่ยนธีมแล้วตามทันที)
    private static Brush CardBg => ThemeManager.Card;
    private static Brush DividerBrush => ThemeManager.Divider;
    private static Brush SegBg => ThemeManager.Input;
    private static Brush SegOn => ThemeManager.SegOn;
    private static Brush SubtleText => ThemeManager.Subtle;
    private static Brush AccentBlue => ThemeManager.Accent;

    private static Brush Frozen(string hex)
    {
        var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        b.Freeze();
        return b;
    }

    public SettingsWindow(MainWindow main)
    {
        _main = main;
        ThemeManager.Init();
        InitializeComponent();
        AppIcon.Apply(this);
        LocalizeChrome();

        // วางหน้าต่างให้อยู่ใต้ notch (ไม่ให้ทับ) จะได้เห็นตัวอย่างสดตอนปรับค่า
        WindowStartupLocation = WindowStartupLocation.Manual;
        var wa = SystemParameters.WorkArea;
        double top = wa.Top + (wa.Height - Height) / 2;
        if (main.NotchOnPrimary) top = Math.Max(top, main.NotchBottomDip);
        top = Math.Max(wa.Top, Math.Min(top, wa.Bottom - Height - 8));
        Left = wa.Left + (wa.Width - Width) / 2;
        Top = top;

        foreach (var p in Pages) { var rb = MakeNav(p); _navs[p.Key] = rb; Nav.Children.Add(rb); }
        var aboutRb = MakeNav(AboutPage);
        _navs[AboutPage.Key] = aboutRb;
        NavBottom.Children.Add(aboutRb);

        // ธีมเปลี่ยน (เช่น ตามธีม Windows): วาดหน้าใหม่ให้การ์ดที่สร้างด้วยโค้ดได้สีใหม่ด้วย
        Action<bool> onTheme = paletteChanged =>
        {
            if (!paletteChanged) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!IsLoaded) return;
                if (_searching) ShowSearchResults(SearchBox.Text.Trim());
                else Refresh();
            }));
        };
        ThemeManager.Applied += onTheme;
        Closed += (_, _) => ThemeManager.Applied -= onTheme;

        CloseBtn.MouseEnter += (_, _) =>
        {
            CloseBtn.Background = Frozen("#E81123");
            CloseX.Foreground = Brushes.White;
        };
        CloseBtn.MouseLeave += (_, _) =>
        {
            CloseBtn.Background = Brushes.Transparent;
            CloseX.SetResourceReference(TextBlock.ForegroundProperty, "ThSubtle");
        };

        ((RadioButton)Nav.Children[0]).IsChecked = true;
    }

    private void Drag_Down(object sender, MouseButtonEventArgs e)
    {
        if (e.Source is TextBox || e.OriginalSource is TextBox) return;
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void CloseDot_Click(object sender, MouseButtonEventArgs e) => Close();

    // ---------- เมนูซ้าย ----------
    private RadioButton MakeNav(PageDef p)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(IconTile(p.Glyph, p.Color, 28));
        row.Children.Add(new TextBlock
        {
            Text = p.Name, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(11, 0, 0, 0),
        });

        var rb = new RadioButton { Content = row, Style = (Style)FindResource("NavStyle"), GroupName = "nav" };
        string key = p.Key;
        rb.Checked += (_, _) => { ClearSearch(); ShowPage(key, keepScroll: false); };
        rb.Click += (_, _) => { if (_searching) { ClearSearch(); ShowPage(key, keepScroll: false); } };
        return rb;
    }

    private static Border IconTile(string glyph, string color, double size) => new()
    {
        Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.27),
        Background = Frozen(color),
        Child = new TextBlock
        {
            Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = size * 0.5, Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        },
    };

    // ---------- หน้า ----------
    private void ShowPage(string key, bool keepScroll)
    {
        double off = keepScroll ? PageScroll.VerticalOffset : 0;
        _current = key;
        _card = null;
        _rowElems.Clear();
        PageHost.Children.Clear();
        if (!keepScroll) _main.SetPreview(PageExpandedByDefault(key), PageTabKey(key));   // รีเฟรชหน้าเดิมไม่รีเซ็ตตัวอย่าง

        BuildPage(key);
        AddResetFooter(key);

        PageScroll.ScrollToVerticalOffset(off);
        if (keepScroll && off > 0)
            Dispatcher.BeginInvoke(new Action(() => PageScroll.ScrollToVerticalOffset(off)),
                System.Windows.Threading.DispatcherPriority.Loaded);

        if (_pendingFocus != null)
        {
            string t = _pendingFocus;
            _pendingFocus = null;
            FocusRow(t);
        }
    }

    private void BuildPage(string key)
    {
        switch (key)
        {
            case "general": BuildGeneral(); break;
            case "display": BuildDisplay(); break;
            case "appearance": BuildAppearance(); break;
            case "pages": BuildPages(); break;
            case "notify": BuildNotify(); break;
            case "ai": BuildAsk(); break;
            case "tools": BuildTools(); break;
            case "timer": BuildTimer(); break;
            case "hud": BuildHud(); break;
            case "music": BuildMusic(); break;
            case "shelf": BuildShelf(); break;
            case "weather": BuildWeather(); break;
            case "advanced": BuildAdvanced(); break;
            case "about": BuildAbout(); break;
        }
    }

    /// <summary>ข้อความของกรอบหน้าต่าง (ชื่อ แถบค้นหา ปุ่มปิด) ตามภาษาที่เลือก</summary>
    private void LocalizeChrome()
    {
        Title = Loc.T("NotchLite - ตั้งค่า", "NotchLite - Settings");
        SubTitleText.Text = Loc.T("การตั้งค่า", "Settings");
        SearchHint.Text = Loc.T("ค้นหาการตั้งค่า", "Search settings");
        CloseBtn.ToolTip = Loc.T("ปิด", "Close");
    }

    /// <summary>เปลี่ยนภาษาแล้วให้ทั้งหน้าต่างเปลี่ยนทันที (กรอบ เมนูซ้าย หน้าที่เปิดอยู่) ไม่ต้องปิดเปิดใหม่</summary>
    private void ApplyLanguage()
    {
        LocalizeChrome();
        foreach (var p in Pages.Append(AboutPage))
            if (_navs.TryGetValue(p.Key, out var rb) && rb.Content is StackPanel sp && sp.Children.OfType<TextBlock>().FirstOrDefault() is { } tb)
                tb.Text = p.Name;
        if (_searching) { ClearSearch(); }
        ShowPage(_current, keepScroll: true);
    }

    private void Refresh()
    {
        if (_searching) return;   // กำลังโชว์ผลค้นหาอยู่ อย่าเอาไปทับ
        ShowPage(_current, keepScroll: true);
    }

    private void BuildGeneral()
    {
        Heading(Loc.T("ทั่วไป", "General"));

        Group(Loc.T("เริ่มต้น", "Startup"));
        var startup = new CheckBox { Style = (Style)FindResource("SwitchStyle"), IsChecked = StartupRegistration.IsEnabled() };
        startup.Click += (_, _) =>
        {
            bool want = startup.IsChecked == true;
            if (!StartupRegistration.Set(want)) startup.IsChecked = !want;
        };
        Row(Loc.T("เปิดพร้อม Windows", "Open with Windows"), null,
            startup);

        Group("Notch");
        RowFull(Loc.T("ขนาด", "Size"), Loc.T("Auto = ตามความละเอียดจอ", "Auto = match your screen resolution"),
            Segmented(new[] { Loc.T("อัตโนมัติ", "Auto"), "100%", "115%", "130%", "150%" },
                () => S.SizePercent switch { 100 => 1, 115 => 2, 130 => 3, 150 => 4, _ => 0 },
                i => S.SizePercent = i switch { 1 => 100, 2 => 115, 3 => 130, 4 => 150, _ => 0 }));
        Row(Loc.T("Notch แบบเล็ก", "Small notch"), Loc.T("แคปซูลเล็กลงตอนไม่ได้เล่นเพลง", "A smaller capsule while no music is playing"),
            Toggle(() => S.MinimalNotch, v => S.MinimalNotch = v));
        Row(Loc.T("วันที่และเวลา", "Date and time"), Loc.T("โชว์วันที่ข้างนาฬิกา", "Show the date next to the clock"),
            Toggle(() => S.ShowDate, v => S.ShowDate = v));
        Row(Loc.T("นาฬิกา 24 ชั่วโมง", "24-hour clock"), null,
            Toggle(() => S.Clock24h, v => S.Clock24h = v));

        Group(Loc.T("เต็มจอ", "Full screen"));
        Row(Loc.T("ซ่อนเมื่อมีโปรแกรมเต็มจอ", "Hide when an app is full screen"), null,
            Toggle(() => S.HideInFullscreen, v => S.HideInFullscreen = v));
        AddGameSettings();

        Group(Loc.T("โปรแกรม", "Program"));
        Row(Loc.IsThai ? "ภาษา / Language" : "Language / ภาษา", Loc.T("ภาษาของหน้าจอ (อัตโนมัติ = ตามภาษาของ Windows)", "Interface language (Auto = follow Windows)"),
            Segmented(new[] { Loc.T("อัตโนมัติ", "Auto"), "ไทย", "English" },
                () => S.Language switch { "th" => 1, "en" => 2, _ => 0 },
                i => { S.Language = i switch { 1 => "th", 2 => "en", _ => "auto" }; Dispatcher.BeginInvoke(new Action(ApplyLanguage)); },
                width: 220));
        Row(Loc.T("วิธีเปิดหน้านี้", "How to open this window"), Loc.T("ปุ่มเฟืองบน notch หรือดับเบิลคลิกไอคอนใน tray", "The gear on the notch, or double-click the tray icon"),
            Label("v" + (System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "")));
        Row(Loc.T("ออกจาก NotchLite", "Quit NotchLite"), null,
            Button(Loc.T("ออกจากโปรแกรม", "Quit"), () => { if (Confirm(Loc.T("ออกจาก NotchLite เลยไหม?", "Quit NotchLite now?"))) _main.QuitApp(); }));
    }

    private void BuildDisplay()
    {
        Heading(Loc.T("จอแสดงผล", "Display"));

        GroupLabel(Loc.T("วงแหวนข้างนาฬิกา", "Ring next to the clock"));
        var rings = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3 };
        rings.Children.Add(RingCard(Loc.T("อัตโนมัติ", "Auto"), Loc.T("วงแหวนแบตเตอรี่ (เฉพาะแล็ปท็อป)", "Battery ring (laptops only)"), true, S.StatusRing == "auto", "auto"));
        rings.Children.Add(RingCard(Loc.T("แมว", "Cat"), Loc.T("มาสคอตแมวกลม ๆ", "A round cat mascot"), true, S.StatusRing == "cat", "cat"));
        rings.Children.Add(RingCard(Loc.T("ปิด", "Off"), Loc.T("ไม่แสดงอะไร", "Show nothing"), true, S.StatusRing == "off", "off"));
        Host.Children.Add(rings);
        Host.Children.Add(new TextBlock
        {
            Text = Loc.T("ตัวที่เลือกโชว์ทางซ้ายของ notch ตอนย่อ (เฉพาะตอนไม่ได้เล่นเพลง เพราะตอนเล่นเพลงตรงนั้นเป็นปกอัลบั้ม)  ตั้งค่าแมวเพิ่มเติมที่หน้า รูปลักษณ์", "Shown on the left of the collapsed notch (only while no music is playing; during playback that spot shows the album art).  More cat options are on the Appearance page."),
            FontSize = 11.5, Foreground = SubtleText, Margin = new Thickness(6, 8, 0, 0), TextWrapping = TextWrapping.Wrap,
        });

        GroupLabel(Loc.T("จอที่แสดง notch", "Screen for the notch"));
        var screens = System.Windows.Forms.Screen.AllScreens;
        if (screens.Length < 2)
        {
            Host.Children.Add(new Border
            {
                Background = CardBg, CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 14, 16, 16), Opacity = 0.7,
                Child = new StackPanel
                {
                    Children =
                    {
                        TitleBlock(Loc.T("จอแสดงผล", "Display")),
                        DescBlock(Loc.T("ต่อจอเพิ่มอีกจอ แล้วจะเลือกได้ว่า notch ให้ไปอยู่จอไหน", "Connect a second screen to choose which one shows the notch")),
                        MonitorPreview("1", $"{screens[0].Bounds.Width}×{screens[0].Bounds.Height} · จอหลัก", true),
                    },
                },
            });
        }
        else
        {
            var row = new System.Windows.Controls.Primitives.UniformGrid { Columns = Math.Min(screens.Length, 3) };
            for (int i = 0; i < screens.Length; i++)
            {
                var sc = screens[i];
                bool selected = string.IsNullOrEmpty(S.NotchScreen) ? sc.Primary : sc.DeviceName == S.NotchScreen;
                var card = new Border
                {
                    Background = CardBg, CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 0, i < screens.Length - 1 ? 8 : 0, 8),
                    Padding = new Thickness(10), Cursor = Cursors.Hand,
                    BorderThickness = new Thickness(2), BorderBrush = selected ? AccentBlue : ThemeManager.CardBorder,
                    Child = MonitorPreview((i + 1).ToString(),
                        $"{sc.Bounds.Width}×{sc.Bounds.Height}" + (sc.Primary ? Loc.T(" · จอหลัก", " · Primary") : ""), selected),
                };
                string dev = sc.Primary ? "" : sc.DeviceName;
                card.MouseLeftButtonUp += (_, _) =>
                {
                    if (S.NotchScreen == dev) return;
                    S.NotchScreen = dev;
                    AppSettings.Save();
                    Refresh();
                };
                row.Children.Add(card);
            }
            Host.Children.Add(row);
        }
    }

    private static FrameworkElement MonitorPreview(string number, string caption, bool selected) => new Border
    {
        Height = 74, CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 10, 0, 0),
        Background = SegBg,
        BorderThickness = new Thickness(1.5), BorderBrush = selected ? AccentBlue : DividerBrush,
        Child = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = number, FontSize = 18, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center },
                new TextBlock { Text = caption, FontSize = 11, Foreground = SubtleText, HorizontalAlignment = HorizontalAlignment.Center },
            },
        },
    };

    /// <summary>การ์ดเลือกของที่อยู่ซ้ายนาฬิกา (วงแหวนอัตโนมัติ / แมว / ปิด)</summary>
    private FrameworkElement RingCard(string title, string desc, bool enabled, bool selected, string value)
    {
        var pillContent = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (value == "cat")
        {
            var cat = new MascotView(14, compact: true) { Margin = new Thickness(0, 0, 5, 0) };
            pillContent.Children.Add(cat);
        }
        else if (value != "off")
            pillContent.Children.Add(new System.Windows.Shapes.Ellipse
            {
                Width = 10, Height = 10, StrokeThickness = 1.8, Margin = new Thickness(0, 0, 6, 0),
                Stroke = Frozen("#34C759"),
            });
        pillContent.Children.Add(new TextBlock { Text = "10:08", FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White });

        var preview = new Border
        {
            Height = 54, CornerRadius = new CornerRadius(7), Margin = new Thickness(0, 0, 0, 8),
            Background = new LinearGradientBrush(
                (Color)ColorConverter.ConvertFromString("#4B5278"), (Color)ColorConverter.ConvertFromString("#2B2E45"), 90),
            Child = new Border
            {
                Width = 74, Height = 18, Background = Brushes.Black, CornerRadius = new CornerRadius(0, 0, 9, 9),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
                Child = pillContent,
            },
        };

        var stack = new StackPanel { Margin = new Thickness(8) };
        stack.Children.Add(preview);
        stack.Children.Add(new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.SemiBold });
        stack.Children.Add(new TextBlock
        {
            Text = enabled ? desc : Loc.T("เร็ว ๆ นี้", "Coming soon"), FontSize = 10.5, Foreground = SubtleText, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 0),
        });

        var card = new Border
        {
            Background = CardBg, CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 0, 8, 0), Child = stack,
            BorderThickness = new Thickness(2), BorderBrush = selected ? AccentBlue : ThemeManager.CardBorder,
            Opacity = enabled ? 1 : 0.45, Cursor = enabled ? Cursors.Hand : Cursors.Arrow,
        };
        if (enabled)
            card.MouseLeftButtonUp += (_, _) =>
            {
                if (S.StatusRing == value) return;
                S.StatusRing = value;
                AppSettings.Save();
                Refresh();
            };
        return card;
    }

    private void BuildNotify()
    {
        Heading(Loc.T("แจ้งเตือน", "Notifications"));

        Group(Loc.T("แจ้งเตือนจาก Windows", "Windows notifications"));
        Row(Loc.T("โชว์ที่ notch", "Show on the notch"), Loc.T("โชว์แจ้งเตือนของแอปที่เลือกเป็นป้ายที่ notch อ่านในเครื่องนี้เท่านั้น ไม่ส่งไปที่ไหน", "Shows notifications from the chosen apps as a badge on the notch. Read on this PC only; nothing is sent anywhere."),
            Toggle(() => S.NotifyEnabled, v => S.NotifyEnabled = v));
        Row(Loc.T("ซ่อนข้อความ", "Hide text"), Loc.T("โชว์แค่ชื่อแอป ไม่โชว์ผู้ส่งและข้อความ (เหมาะตอนแชร์จอ)", "Show only the app name, not the sender or text (good for screen sharing)"),
            Toggle(() => S.NotifyHideText, v => S.NotifyHideText = v));
        Row(Loc.T("ป้ายค้างนาน", "Badge duration"), null,
            Slider(3, 10, 1, () => S.NotifySeconds, v => S.NotifySeconds = (int)v, v => Loc.T($"{v:0} วินาที", $"{v:0} s")));

        Group(Loc.T("แอปที่ให้โชว์ป้าย", "Apps that may show a badge"));
        var apps = S.NotifyAppNames
            .Select(kv => (Key: kv.Key, Name: NotifyApps.KnownName(kv.Key) ?? kv.Value, On: S.NotifyAppOn.TryGetValue(kv.Key, out bool b) && b))
            .OrderByDescending(a => a.On)
            .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        // ชื่อซ้ำกันเท่านั้นถึงโชว์รหัสแอปกำกับ (ปกติรหัสดิบอ่านยาก ไม่ช่วยอะไร)
        var dupNames = apps.GroupBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
                           .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        foreach (var app in apps)
        {
            string key = app.Key;
            string? note = key switch
            {
                NotifyApps.Gmail => Loc.T("แยกจากแจ้งเตือนเว็บอื่นของเบราว์เซอร์ด้วยชื่อเว็บ (mail.google.com) ที่แนบมากับแจ้งเตือน", "Told apart from other browser notifications by the site name (mail.google.com) attached to the notification"),
                NotifyApps.Line or NotifyApps.Discord => null,
                _ => dupNames.Contains(app.Name) ? Loc.T("รหัสแอป: ", "App ID: ") + key : null,
            };
            Row(app.Name, note, Toggle(() => S.NotifyAppOn.TryGetValue(key, out bool b) && b, v => S.NotifyAppOn[key] = v));
        }
        GroupLabel(Loc.T("แอปอื่นจะขึ้นในรายการนี้หลังมีแจ้งเตือนเด้งมาอย่างน้อยหนึ่งครั้ง", "Other apps appear here after they show a notification once"));

        Group(Loc.T("ตรวจสอบ", "Check"));
        Row(Loc.T("ทดสอบป้าย", "Test badge"), null,
            Button(Loc.T("ส่งป้ายทดสอบ", "Send test badge"), () => _main.TestNotify()));
        Row(Loc.T("สถานะการอ่านแจ้งเตือน", "Notification reader status"), _main.NotifyDiagnostics(_notifyDetail), Button(Loc.T("รีเฟรช", "Refresh"), () => { _notifyDetail = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift); Refresh(); }));
    }

    // ----- ถาม AI -----
    private string _askCheckText = Loc.T("กด \"ตรวจสอบ\" เพื่อดูว่า Claude Code พร้อมใช้ไหม", "Press \"Check\" to see whether Claude Code is ready.");
    private bool _askChecking;

    private void BuildAsk()
    {
        Heading(Loc.T("ถาม AI", "Ask AI"));

        Group(Loc.T("Claude Code (ในเครื่อง)", "Claude Code (local)"));
        Row(Loc.T("เปิดใช้", "Enable"), Loc.T("ถามจากแท็บ Ask AI บน notch พิมพ์แล้วกด Enter ข้อความถูกส่งเฉพาะตอนที่คุณกดส่งเอง", "Ask from the Ask AI tab on the notch: type and press Enter. Text is only sent when you send it."),
            Toggle(() => S.AskEnabled, v => S.AskEnabled = v));
        Row(Loc.T("โมเดล", "Model"), Loc.T("Sonnet = เร็วและประหยัด · Opus = เก่งสุดแต่ใช้โควตามาก · Haiku = เร็วสุด", "Sonnet = fast and light · Opus = smartest, uses more quota · Haiku = fastest"),
            Segmented(new[] { "Sonnet", "Opus", "Haiku" },
                () => S.AskModel == "opus" ? 1 : S.AskModel == "haiku" ? 2 : 0,
                i => S.AskModel = i == 1 ? "opus" : i == 2 ? "haiku" : "sonnet", width: 230));
        Row(Loc.T("ความลึกในการคิด", "Thinking depth"), Loc.T("เร็ว = ตอบไว · ลึก = คิดนานกว่า เหมาะกับโจทย์ยาก", "Fast = quick answers · Deep = thinks longer, for hard problems"),
            Segmented(new[] { Loc.T("เร็ว", "Fast"), Loc.T("กลาง", "Medium"), Loc.T("ลึก", "Deep") },
                () => S.AskEffort == "low" ? 0 : S.AskEffort == "high" ? 2 : 1,
                i => S.AskEffort = i == 0 ? "low" : i == 2 ? "high" : "medium", width: 200));

        Group(Loc.T("การเชื่อมต่อ", "Connection"));
        Row(Loc.T("สถานะ Claude Code", "Claude Code status"), _askCheckText,
            Button(_askChecking ? Loc.T("กำลังตรวจ…", "Checking…") : Loc.T("ตรวจสอบ", "Check"), () =>
            {
                if (_askChecking) return;
                _askChecking = true;
                _askCheckText = Loc.T("กำลังตรวจ…", "Checking…");
                Refresh();
                System.Threading.Tasks.Task.Run(() =>
                {
                    string? exe = AskService.FindClaude();
                    string msg;
                    if (exe == null) msg = AskService.InstallHelp;
                    else
                    {
                        string? v = AskService.Version(exe);
                        msg = v == null
                            ? Loc.T("พบ Claude Code ที่ ", "Found Claude Code at ") + exe + Loc.T(" แต่รันไม่ได้ ลองเปิด PowerShell แล้วพิมพ์ claude doctor", " but it will not run. Open PowerShell and type: claude doctor")
                            : Loc.T("พร้อมใช้: Claude Code ", "Ready: Claude Code ") + v + Loc.T("\nถ้าถามแล้วขึ้นว่ายังไม่ได้ล็อกอิน ให้เปิด PowerShell พิมพ์ claude แล้วล็อกอินด้วยบัญชี Pro", "\nIf it says you are not signed in, open PowerShell, type claude and sign in with your Pro account");
                    }
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        _askChecking = false;
                        _askCheckText = msg;
                        if (_current == "ai") Refresh();
                    }));
                });
            }));
        GroupLabel(Loc.T("ใช้ Claude Code ที่ลงไว้ในเครื่อง ใช้โควตา Claude Pro ร่วมกับแชต", "Uses the Claude Code installed on this PC; shares your Claude Pro quota"));

        BuildAiProviders();
    }

    // ----- เครื่องมือ: ตัวบอกไมค์/กล้อง, โน้ต, หน้าระบบ -----
    private string _privCheckText = Loc.T("กด \"ตรวจสอบ\" เพื่อดูว่าตอนนี้เห็นกล้อง/ไมค์อะไรใช้อยู่บ้าง", "Press \"Check\" to see which camera/mic uses are detected right now.");
    private bool _privChecking;
    private bool _notifyDetail;   // กด Shift ค้างตอนกดรีเฟรช/ตรวจสอบ = โชว์รายละเอียดเต็มไว้แก้ปัญหา

    private void BuildTools()
    {
        Heading(Loc.T("เครื่องมือ", "Tools"));

        Group(Loc.T("ไมค์และกล้อง", "Microphone and camera"));
        Row(Loc.T("เปิดใช้", "Enable"), Loc.T("จุดสีข้าง notch ตอนแอปใช้กล้อง (เขียว) หรือไมค์ (ส้ม) ชี้ที่จุดเพื่อดูชื่อแอป", "A coloured dot beside the notch while an app uses the camera (green) or mic (orange). Hover it for the app name."),
            Toggle(() => S.PrivacyEnabled, v => S.PrivacyEnabled = v));
        Row(Loc.T("ป้ายตอนเริ่มใช้", "Badge when it starts"), Loc.T("ป้ายสั้น ๆ ตอนแอปเริ่มใช้กล้องหรือไมค์", "A short badge when an app starts using the camera or mic"),
            Toggle(() => S.PrivacyBanner, v => S.PrivacyBanner = v));
        Row(Loc.T("กล้อง: ดูจากบริการของ Windows (ทดลอง)", "Camera: use the Windows service (experimental)"), Loc.T("ทดลอง: อาจขึ้นจุดกล้องทั้งที่ไม่มีใครใช้", "Experimental: the camera dot may appear when nobody is using it"),
            Toggle(() => S.PrivacyCameraGuess, v => S.PrivacyCameraGuess = v));
        Row(Loc.T("ตรวจสอบ", "Check"), _privCheckText,
            Button(_privChecking ? Loc.T("กำลังตรวจ…", "Checking…") : Loc.T("ตรวจสอบ", "Check"), () =>
            {
                if (_privChecking) return;
                bool detail = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
                _privChecking = true;
                _privCheckText = Loc.T("กำลังตรวจ…", "Checking…");
                Refresh();
                System.Threading.Tasks.Task.Run(() =>
                {
                    string msg;
                    try { msg = _main.PrivacyDiagnose(detail); } catch (Exception ex) { msg = Loc.T("ตรวจไม่สำเร็จ: ", "Check failed: ") + ex.Message; }
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        _privChecking = false;
                        _privCheckText = msg;
                        if (_current == "tools") Refresh();
                    }));
                });
            }));
        GroupLabel(Loc.T("อ่านอย่างเดียว ไม่เปิดกล้องหรือไมค์เอง ไม่เก็บและไม่ส่งอะไรออกไป", "Read-only: never turns on the camera or mic, and never stores or sends anything"));

        Group(Loc.T("โน้ต", "Notes"));
        Row(Loc.T("เปิดใช้", "Enable"), Loc.T("แท็บโน้ตช่องเดียว บันทึกให้เองตอนพิมพ์", "A single-box notes tab that saves as you type"),
            Toggle(() => S.NoteEnabled, v => S.NoteEnabled = v));
        Row(Loc.T("ไฟล์โน้ต", "Notes file"), Loc.T("เก็บเป็นไฟล์ note.txt ในเครื่องนี้", "Stored as note.txt on this PC"),
            Button(Loc.T("เปิดโฟลเดอร์", "Open folder"), () =>
            {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(AppSettings.DataDir) { UseShellExecute = true }); }
                catch { }
            }));
        GroupLabel(Loc.T("โน้ตเป็นส่วนตัว ไม่ถูกส่งให้ AI", "Notes stay private and are never sent to an AI"));

        Group(Loc.T("หน้าระบบ", "System page"));
        Row(Loc.T("เปิดใช้", "Enable"), Loc.T("แท็บ CPU / RAM / อุณหภูมิ / GPU", "The CPU / RAM / temperature / GPU tab"),
            Toggle(() => S.SysEnabled, v => S.SysEnabled = v));
        Group(Loc.T("เตือนเครื่อง", "Machine alerts"));
        Row(Loc.T("แรมเกือบเต็ม", "RAM almost full"), Loc.T("เตือนเมื่อ RAM เกือบเต็มต่อเนื่อง", "Warn when RAM stays almost full"),
            Toggle(() => S.WarnRam, v => S.WarnRam = v));
        Row(Loc.T("เครื่องหรือการ์ดจอร้อนจัด", "System or GPU overheating"), Loc.T("เตือนเมื่อเครื่องหรือ GPU ร้อนเกิน 90°C ต่อเนื่อง", "Warn when the system or GPU stays above 90°C"),
            Toggle(() => S.WarnHeat, v => S.WarnHeat = v));
        Row(Loc.T("เตือนทับตอนเต็มจอ/เล่นเกม", "Alert over full screen / games"), Loc.T("ให้ป้ายเตือนขึ้นแม้ notch ซ่อนอยู่เพราะเกมเต็มจอ", "Let alert badges appear even when the notch is hidden for a game"),
            Toggle(() => S.WarnInFullscreen, v => S.WarnInFullscreen = v));

    }

    private void BuildHud()
    {
        Heading(Loc.T("HUD และป๊อปอัป", "HUD and pop-ups"));

        Group(Loc.T("ตัวบอกสถานะ", "Indicators"));
        Row(Loc.T("เสียง", "Volume"), null, Toggle(() => S.HudVolume, v => S.HudVolume = v));
        Row(Loc.T("ความสว่าง", "Brightness"), Loc.T("เฉพาะจอแล็ปท็อป", "Laptop screens only"), Toggle(() => S.HudBrightness, v => S.HudBrightness = v));
        Row("Caps Lock", null, Toggle(() => S.HudCapsLock, v => S.HudCapsLock = v));
        Row(Loc.T("ภาษาที่พิมพ์", "Input language"), null, Toggle(() => S.HudInputLang, v => S.HudInputLang = v));

        Group(Loc.T("ป๊อปอัป", "Pop-ups"));
        Row(Loc.T("แบตเตอรี่", "Battery"), Loc.T("เสียบ/ถอดสายชาร์จ แบตต่ำ (20%, 10%) และแบตเต็ม", "Charger plugged/unplugged, low battery (20%, 10%), fully charged"), Toggle(() => S.PopupBattery, v => S.PopupBattery = v));
        Row("Wi-Fi", null, Toggle(() => S.PopupWifi, v => S.PopupWifi = v));
        Row(Loc.T("หูฟังบลูทูธ", "Bluetooth headphones"), null, Toggle(() => S.PopupBluetooth, v => S.PopupBluetooth = v));
        Row(Loc.T("ดาวน์โหลดเสร็จ", "Download finished"), Loc.T("ป้ายเมื่อไฟล์ในโฟลเดอร์ Downloads โหลดเสร็จ", "A badge when a file in your Downloads folder finishes"),
            Toggle(() => S.PopupDownload, v => S.PopupDownload = v));
        Row(Loc.T("เสียบ/ถอด USB", "USB plugged/unplugged"), Loc.T("ป้ายเมื่อเสียบหรือถอดอุปกรณ์ USB", "A badge when a USB device is plugged in or removed"),
            Toggle(() => S.PopupUsb, v => S.PopupUsb = v));
    }

    private void BuildAppearance()
    {
        Heading(Loc.T("รูปลักษณ์", "Appearance"));

        BuildThemeSection();

        GroupLabel(Loc.T("รูปแบบ notch", "Notch style"));
        var cards = new Grid { Margin = new Thickness(0, 0, 0, 0) };
        cards.ColumnDefinitions.Add(new ColumnDefinition());
        cards.ColumnDefinitions.Add(new ColumnDefinition());
        var classic = StyleCard("Classic", Loc.T("ติดขอบบนของจอ", "Attached to the top edge of the screen"), floating: false, selected: !S.FloatingStyle);
        var floating = StyleCard("Floating", Loc.T("ลอยอยู่ใต้ขอบบนเล็กน้อย", "Floating a little below the top edge"), floating: true, selected: S.FloatingStyle);
        classic.Margin = new Thickness(0, 0, 6, 0);
        floating.Margin = new Thickness(6, 0, 0, 0);
        Grid.SetColumn(floating, 1);
        cards.Children.Add(classic);
        cards.Children.Add(floating);
        AttachPreview(cards, false);
        Host.Children.Add(cards);

        Group(Loc.T("ขนาดและรูปทรงตอนย่อ", "Collapsed size and shape"));
        Row(Loc.T("ความกว้าง", "Width"), Loc.T("100% = พอดีกับเนื้อหา", "100% = fits the content"),
            Slider(60, 130, 1, () => S.NotchWidthPct, v => S.NotchWidthPct = (int)v, v => $"{v:0}%"), expanded: false);
        Row(Loc.T("ความสูง", "Height"), null,
            Slider(30, 48, 1, () => S.NotchHeight, v => S.NotchHeight = (int)v, v => $"{v:0}"), expanded: false);
        Row(Loc.T("ความโค้งมุมล่าง", "Bottom corner radius"), null,
            Slider(4, 24, 1, () => S.NotchRadius, v => S.NotchRadius = (int)v, v => $"{v:0}"), expanded: false);
        Row(Loc.T("ค่าเริ่มต้น", "Defaults"), null,
            Button(Loc.T("รีเซ็ต", "Reset"), () =>
            {
                S.NotchWidthPct = 100; S.NotchHeight = 34; S.NotchRadius = 13;
                AppSettings.Save();
                Refresh();
            }), expanded: false);

        Group("Notch");
        Row(Loc.T("เปิด notch ด้วย", "Open the notch by"), null,
            Segmented(new[] { Loc.T("ชี้", "Hover"), Loc.T("คลิก", "Click") }, () => S.OpenOnClick ? 1 : 0, i => S.OpenOnClick = i == 1, width: 130));

        Group(Loc.T("ฟอนต์", "Font"));
        RowFull(Loc.T("ฟอนต์ของ notch และหน้าตั้งค่า", "Font for the notch and settings"), Loc.T("ฟอนต์ไทยฝังในโปรแกรม ไม่ต้องติดตั้ง", "Thai fonts are built in; nothing to install"),
            FontPicker(), expanded: true);

        Group(Loc.T("การเคลื่อนไหว", "Motion"));
        Row(Loc.T("ความเร็วแอนิเมชัน", "Animation speed"), Loc.T("เร็ว = เร็วขึ้นราว 40%", "Fast = about 40% quicker"),
            Segmented(new[] { Loc.T("ปกติ", "Normal"), Loc.T("เร็ว", "Fast") }, () => S.FastAnimation ? 1 : 0, i => S.FastAnimation = i == 1, width: 130),
            expanded: true);
        Row("Motion blur", Loc.T("ลื่นขึ้นตอนเปลี่ยนหน้า ปิดได้ถ้ารู้สึกกระตุก", "Smoother transitions; turn off if it feels choppy"),
            Toggle(() => S.MotionBlur, v => S.MotionBlur = v), expanded: true);

        Group(Loc.T("กระจก", "Glass"));
        Row(Loc.T("โหมดกระจก", "Glass mode"), Loc.T("พื้น notch โปร่งแสง", "A see-through notch background"),
            Toggle(() => S.GlassEnabled, v => S.GlassEnabled = v), expanded: true);
        Row(Loc.T("ความทึบ", "Opacity"), null,
            Slider(40, 95, 1, () => S.GlassOpacity, v => S.GlassOpacity = (int)v, v => $"{v:0}%"), expanded: true);
        RowFull(Loc.T("สีกระจก", "Glass tint"), null, TintPicker(), expanded: true);

        Group(Loc.T("มาสคอตแมว", "Cat mascot"));
        Row(Loc.T("แมวในหน้าเพลง", "Cat on the music page"), Loc.T("ขึ้นในกรอบปกเพลงตอนไม่ได้เล่นเพลง", "Shown in the album-art frame when nothing is playing"),
            Toggle(() => S.MascotInMusic, v => S.MascotInMusic = v), expanded: true);
        Row(Loc.T("ให้แมวขยับ", "Animate the cat"), null,
            Toggle(() => S.MascotAnimate, v => S.MascotAnimate = v), expanded: true);
        Row(Loc.T("แมวหลับเมื่อไม่ได้ใช้เครื่อง", "Cat sleeps when you are away"), Loc.T("แมวหลับเมื่อไม่ได้ขยับเมาส์หรือคีย์บอร์ดนานเท่านี้", "The cat falls asleep after this long without mouse or keyboard input"),
            Segmented(new[] { Loc.T("ไม่หลับ", "Never"), Loc.T("1 นาที", "1 min"), Loc.T("3 นาที", "3 min"), Loc.T("10 นาที", "10 min") },
                () => S.MascotSleepMin switch { 1 => 1, 3 => 2, 10 => 3, _ => 0 },
                i => S.MascotSleepMin = i switch { 1 => 1, 2 => 3, 3 => 10, _ => 0 }, width: 300), expanded: true);
        Row(Loc.T("แมวข้างนาฬิกา", "Cat next to the clock"), Loc.T("ใช้แมวแทนวงแหวนแบตเตอรี่", "Use the cat instead of the battery ring"),
            Button(S.StatusRing == "cat" ? Loc.T("เลือกไว้แล้ว", "Selected") : Loc.T("เลือกเลย", "Use it"), () =>
            {
                S.StatusRing = "cat";
                AppSettings.Save();
                Refresh();
            }));
    }

    /// <summary>รายการฟอนต์ให้เลือก แต่ละตัวโชว์ตัวอย่างด้วยฟอนต์นั้นเอง (กดเลือกแล้วใช้ทันที)</summary>
    private FrameworkElement FontPicker()
    {
        var list = new StackPanel();
        foreach (var o in AppFonts.Options)
        {
            var opt = o;
            bool sel = S.FontKey == opt.Key;

            var text = new StackPanel();
            text.Children.Add(new TextBlock
            {
                Text = Loc.T("กำลังเล่นอยู่ · เพลง ไฟล์ วันนี้ · 12:45", "Now playing · Music Files Today · 12:45"), FontFamily = AppFonts.Get(opt.Key),
                FontSize = 15, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis,
            });
            text.Children.Add(new TextBlock
            {
                Text = opt.Title + "  ·  " + opt.Hint, FontSize = 11, Foreground = SubtleText, Margin = new Thickness(0, 3, 0, 0),
            });

            var card = new Border
            {
                Background = SegBg, CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 0, 0, 6), Cursor = Cursors.Hand, Child = text,
                BorderThickness = new Thickness(2), BorderBrush = sel ? AccentBlue : ThemeManager.CardBorder,
            };
            card.MouseLeftButtonUp += (_, _) =>
            {
                if (S.FontKey == opt.Key) return;
                S.FontKey = opt.Key;
                AppSettings.Save();
                Refresh();
            };
            list.Children.Add(card);
        }
        return list;
    }

    private static readonly string[] TintColors = { "none", "#0A84FF", "#64D2FF", "#30D158", "#FF9F0A", "#FF375F", "#BF5AF2" };

    /// <summary>แถวจุดสีให้เลือกสีกระจก (จุดแรก = ไม่ผสมสี)</summary>
    private FrameworkElement TintPicker()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var hex in TintColors)
        {
            bool sel = S.GlassTint == hex;
            string v = hex;
            var dot = new Border
            {
                Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Margin = new Thickness(0, 0, 10, 0), Cursor = Cursors.Hand,
                Background = v == "none" ? Frozen("#000000") : Frozen(v),
                BorderThickness = new Thickness(2), BorderBrush = sel ? ThemeManager.Text : DividerBrush,
                ToolTip = v == "none" ? Loc.T("ไม่ผสมสี", "No tint") : null,
                Child = v == "none"
                    ? new TextBlock { Text = "✕", FontSize = 11, Foreground = SubtleText, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
                    : null,
            };
            dot.MouseLeftButtonUp += (_, _) =>
            {
                if (S.GlassTint == v) return;
                S.GlassTint = v;
                AppSettings.Save();
                Refresh();
            };
            row.Children.Add(dot);
        }
        return row;
    }

    private void BuildPages()
    {
        Heading(Loc.T("หน้า", "Pages"));

        var order = PageConfig.Order();
        Group(Loc.T("ลำดับและการแสดงหน้าของ notch", "Order and visibility of notch pages"));
        for (int i = 0; i < order.Count; i++)
        {
            string key = order[i];
            bool available = PageConfig.Available(key);
            bool shown = available && !PageConfig.Hidden(key);
            int idx = i;

            var controls = new StackPanel { Orientation = Orientation.Horizontal };
            var up = Button("▲", () => { PageConfig.Move(key, -1); AppSettings.Save(); Refresh(); });
            var down = Button("▼", () => { PageConfig.Move(key, +1); AppSettings.Save(); Refresh(); });
            up.IsEnabled = idx > 0;
            down.IsEnabled = idx < order.Count - 1;
            up.Margin = new Thickness(0, 0, 6, 0);
            down.Margin = new Thickness(0, 0, 14, 0);
            controls.Children.Add(up);
            controls.Children.Add(down);

            var sw = new CheckBox { Style = (Style)FindResource("SwitchStyle"), IsChecked = shown, IsEnabled = available };
            sw.Click += (_, _) =>
            {
                bool want = sw.IsChecked == true;
                if (!PageConfig.SetHidden(key, !want)) { sw.IsChecked = true; return; }   // ต้องเหลืออย่างน้อยหนึ่งหน้า
                AppSettings.Save();
            };
            controls.Children.Add(sw);

            string? desc = key switch
            {
                "music" => Loc.T("ตัวเล่นเพลง เนื้อเพลง และแถบกรอ", "Music player, lyrics and seek bar"),
                "files" => Loc.T("ที่พักไฟล์ (ซ่อนแล้วจะลากไฟล์มาวางที่ notch ไม่ได้)", "File shelf (when hidden you cannot drop files on the notch)"),
                "clip" => available ? Loc.T("ประวัติคลิปบอร์ด", "Clipboard history") : Loc.T("ปิดอยู่ที่ ที่พักและคลิปบอร์ด", "Turned off in Shelf and Clipboard"),
                "today" => available ? Loc.T("สภาพอากาศ", "Weather") : Loc.T("ปิดอยู่ที่ สภาพอากาศ", "Turned off in Weather"),
                "ask" => available ? Loc.T("ถาม Claude ผ่าน Claude Code ในเครื่อง", "Ask an AI (Claude Code on this PC, or your own providers)") : Loc.T("ปิดอยู่ที่ ถาม AI", "Turned off in Ask AI"),
                "note" => available ? Loc.T("โน้ตช่องเดียว บันทึกให้เองในเครื่อง", "A single-box note, saved automatically on this PC") : Loc.T("ปิดอยู่ที่ เครื่องมือ", "Turned off in Tools"),
                "sys" => available ? Loc.T("CPU / RAM / อุณหภูมิ / GPU", "CPU / RAM / temperature / GPU") : Loc.T("ปิดอยู่ที่ เครื่องมือ", "Turned off in Tools"),
                "calc" => Loc.T("เครื่องคิดเลข แปลงหน่วย ประวัติสีที่จิ้ม + ปุ่มจิ้มสี/แคปจอ", "Calculator, unit converter, picked-colour history + colour picker / screenshot buttons"),
                "cal" => Loc.T("ปฏิทินรายเดือน นำเข้าไฟล์ .ics หรือติดตามลิงก์ .ics (ข้อมูลอยู่ในเครื่อง)", "Month calendar: import .ics files or follow an .ics link (data stays on this PC)"),
                "tools" => available ? Loc.T("Pomodoro จับเวลา เตือนความจำ งานที่ต้องทำ นาฬิกาโลก ปุ่มลัด", "Pomodoro, timers, reminders, to-do, world clock, launcher") : "ปิดอยู่ที่ เวลาและทางลัด",
                _ => null,
            };
            Row(PageConfig.Title(key), desc, controls);
        }

        Host.Children.Add(new TextBlock
        {
            Text = Loc.T("ลำดับนี้ใช้กับแถบแท็บและการเลื่อนลูกกลิ้ง ต้องเหลืออย่างน้อยหนึ่งหน้า", "This order applies to the tab bar and mouse-wheel switching. At least one page must stay on."),
            FontSize = 11.5, Foreground = SubtleText, Margin = new Thickness(6, 8, 0, 0), TextWrapping = TextWrapping.Wrap,
        });
    }

    private void BuildMusic()
    {
        Heading(Loc.T("เพลงและเนื้อเพลง", "Music and lyrics"));

        Group(Loc.T("เนื้อเพลง", "Lyrics"));
        Row(Loc.T("แสดงเนื้อเพลง", "Show lyrics"), Loc.T("เนื้อเพลงจาก LRCLIB (ปุ่ม CC บน notch สลับได้)", "Lyrics from LRCLIB (the CC button on the notch toggles it)"),
            Toggle(() => S.ShowLyrics, v => S.ShowLyrics = v));
        RowFull(Loc.T("ให้เนื้อเพลงขึ้นเร็วขึ้น", "Show lyrics earlier"), Loc.T("ใช้เมื่อเนื้อเพลงขึ้นช้าไปนิด", "Use this if lyrics feel slightly late"),
            Segmented(new[] { Loc.T("ปิด", "Off"), Loc.T("0.3 วิ", "0.3 s"), Loc.T("0.6 วิ", "0.6 s"), Loc.T("1 วิ", "1 s") },
                () => S.LyricsEarlierSec switch { >= 0.95 => 3, >= 0.55 => 2, >= 0.25 => 1, _ => 0 },
                i => S.LyricsEarlierSec = i switch { 1 => 0.3, 2 => 0.6, 3 => 1.0, _ => 0 }));

        Group(Loc.T("ข้อมูลเนื้อเพลง", "Lyrics data"));
        Row(Loc.T("แคชเนื้อเพลง", "Lyrics cache"), Loc.T("ใช้พื้นที่ ", "Uses ") + FormatBytes(_main.LyricsCacheBytes),
            Button(Loc.T("ล้างแคช", "Clear cache"), () => { _main.ClearLyricsCache(); Refresh(); }));
        Row(Loc.T("เวลาที่ปรับรายเพลง", "Per-song timing"), Loc.T("ลบเวลาที่ปรับรายเพลงทั้งหมด", "Remove all per-song timing"),
            Button(Loc.T("รีเซ็ต", "Reset"), () =>
            {
                if (Confirm(Loc.T("รีเซ็ตเวลาเนื้อเพลงที่ปรับรายเพลงทั้งหมด?", "Reset all per-song lyric timing?"))) _main.ResetLyricOffsets();
            }));
    }

    private static readonly int[] ClipMaxChoices = { 10, 20, 30, 50, 100 };

    private void BuildShelf()
    {
        Heading(Loc.T("ที่พักและคลิปบอร์ด", "Shelf and clipboard"));

        Group(Loc.T("ที่พักไฟล์", "File shelf"));
        Row(Loc.T("เริ่มด้วยที่พักว่าง", "Start with an empty shelf"), Loc.T("ล้างรายการจากครั้งก่อนตอนเปิดโปรแกรม", "Clear items from last time when the program starts"),
            Toggle(() => S.StartWithEmptyShelf, v => S.StartWithEmptyShelf = v));
        Row(Loc.T("สลับไปแท็บไฟล์เมื่อลากไฟล์มา", "Switch to Files when you drag a file in"), Loc.T("ปิด = ต้องเปิดแท็บไฟล์ไว้ก่อนถึงจะวางไฟล์ได้", "Off = the Files tab must be open before you can drop files"),
            Toggle(() => S.ShelfAutoSwitch, v => S.ShelfAutoSwitch = v));
        Row(Loc.T("ลากออกแล้วย้ายไฟล์", "Move files when dragging out"), Loc.T("ปิด = คัดลอก  เปิด = ย้ายไฟล์ไปที่ที่วาง", "Off = copy  On = move the file to where you drop it"),
            Toggle(() => S.ShelfMoveOnDrag, v => S.ShelfMoveOnDrag = v));

        Group(Loc.T("ประวัติคลิปบอร์ด", "Clipboard history"));
        Row(Loc.T("เปิดประวัติคลิปบอร์ด", "Keep clipboard history"), Loc.T("เก็บสิ่งที่คัดลอกไว้ในแท็บคลิปบอร์ด", "Keeps what you copy in the Clipboard tab"),
            Toggle(() => S.ClipboardEnabled, v => S.ClipboardEnabled = v));
        Row(Loc.T("เก็บสูงสุด", "Keep at most"), null,
            Segmented(new[] { "10", "20", "30", "50", "100" },
                () => Math.Max(0, Array.IndexOf(ClipMaxChoices, S.ClipboardMax)),
                i => S.ClipboardMax = ClipMaxChoices[Math.Clamp(i, 0, ClipMaxChoices.Length - 1)], width: 230));
        Row(Loc.T("จำประวัติหลังเปิดโปรแกรมใหม่", "Remember history after restart"), null,
            Toggle(() => S.ClipboardRemember, v => S.ClipboardRemember = v));
        Row(Loc.T("ข้ามข้อมูลลับ", "Skip sensitive data"), Loc.T("ข้ามสิ่งที่โปรแกรมจัดการรหัสผ่านคัดลอก", "Skip what password managers copy"),
            Toggle(() => S.ClipboardSkipSensitive, v => S.ClipboardSkipSensitive = v));

        Group(Loc.T("คัดลอกข้อความจากหน้าจอ (OCR)", "Copy text from the screen (OCR)"));
        Row(Loc.T("เปิดใช้ OCR", "Enable OCR"), Loc.T("กด Ctrl + Alt + T แล้วลากเลือกบริเวณบนจอ", "Press Ctrl + Alt + T and drag over part of the screen"),
            Toggle(() => S.OcrEnabled, v => S.OcrEnabled = v));
        Row(Loc.T("ปุ่มลัด", "Shortcut"),
            _main.OcrHotkeyBlocked ? Loc.T("ปุ่มนี้ถูกโปรแกรมอื่นใช้อยู่ ปิดโปรแกรมนั้นแล้วเปิด NotchLite ใหม่", "Another program is using this shortcut. Close it and restart NotchLite.") : null,
            Label(ScreenOcr.HotkeyText));
        Row(Loc.T("ภาษาที่อ่านได้", "Languages it can read"), Loc.T("ใช้แพ็กภาษา OCR ของ Windows ถ้าขาดภาษาไหน ติดตั้งที่ ตั้งค่า > เวลาและภาษา", "Uses Windows OCR language packs. Add more in Settings > Time & language."),
            Label(ScreenOcr.LanguageStatus()));

        Group(Loc.T("จิ้มสีและแคปจอ", "Colour picker and screenshot"));
        Row(Loc.T("จิ้มสีจากหน้าจอ", "Pick colour from screen"),
            Loc.T("กดปุ่มลัดแล้วคลิกสีบนจอ รหัส HEX จะเข้าคลิปบอร์ดและเก็บในประวัติ 10 สีล่าสุด (แท็บ คำนวณ > สี) ปุ่มในแท็บใช้ได้เสมอแม้ปิดปุ่มลัด",
                  "Press the hotkey and click a colour on screen - its HEX goes to the clipboard and your last 10 colours (Calc > Colour tab). The tab button works even with the hotkey off")
                + (_main.ColorPickHotkeyBlocked ? Loc.T("\nปุ่มนี้ถูกโปรแกรมอื่นใช้อยู่", "\nThis key is taken by another program") : ""),
            Toggle(() => S.ColorPickEnabled, v => S.ColorPickEnabled = v));
        Row(Loc.T("ปุ่มลัด", "Hotkey"), null, Label(ScreenTools.ColorHotkeyText));
        Row(Loc.T("แคปจอ", "Screenshot"), Loc.T("ปุ่มแคปจอในแท็บคำนวณ ลากเลือกพื้นที่ ภาพเข้าคลิปบอร์ดและที่พักไฟล์", "The Capture button in the Calc tab: drag an area; the image goes to the clipboard and shelf"),
            Label(Loc.T("ปุ่มในแท็บ", "Tab button")));

        int total = _main.ShelfCount, missing = _main.ShelfMissingCount;
        int clips = _main.ClipCount;

        Group(Loc.T("จัดการรายการ", "Manage items"));
        Row(Loc.T("ไฟล์ที่หายแล้ว", "Missing files"), Loc.T($"{missing} รายการ จากทั้งหมด {total} (ไฟล์ต้นทางถูกลบหรือย้าย)", $"{missing} of {total} items (the original file was deleted or moved)"),
            Button(Loc.T("เอาออกจากที่พัก", "Remove from shelf"), () => { _main.RemoveMissingFromShelf(); Refresh(); }));
        Row(Loc.T("ล้างประวัติคลิปบอร์ด", "Clear clipboard history"), Loc.T($"{clips} รายการในประวัติตอนนี้ (รวมที่ปักหมุด)", $"{clips} items in the history now (including pinned)"),
            Button(Loc.T("ล้างประวัติ", "Clear history"), () =>
            {
                if (clips > 0 && Confirm(Loc.T($"ล้างประวัติคลิปบอร์ดทั้ง {clips} รายการ?", $"Clear all {clips} clipboard history items?"))) _main.ClearClipboardHistory();
                Refresh();
            }));
        Row(Loc.T("ล้างที่พักทั้งหมด", "Clear the whole shelf"), Loc.T("เอาทุกรายการออก (ไม่ลบไฟล์จริง)", "Remove every item (files are not deleted)"),
            Button(Loc.T("ล้างทั้งหมด", "Clear all"), () =>
            {
                if (total > 0 && Confirm(Loc.T($"เอาทั้ง {total} รายการออกจากที่พัก? (ไฟล์จริงไม่ถูกลบ)", $"Remove all {total} items from the shelf? (the files are not deleted)"))) _main.ClearShelf();
                Refresh();
            }));
    }

    private void BuildWeather()
    {
        Heading(Loc.T("สภาพอากาศ", "Weather"));

        Group(Loc.T("ทั่วไป", "General"));
        Row(Loc.T("เปิดสภาพอากาศ", "Enable weather"), Loc.T("แท็บวันนี้และอุณหภูมิข้างนาฬิกา ข้อมูลจาก Open-Meteo (ฟรี ไม่ต้องใช้คีย์)", "The Today tab and the temperature by the clock. Data from Open-Meteo (free, no key)."),
            Toggle(() => S.WeatherEnabled, v => S.WeatherEnabled = v));
        Row(Loc.T("อุณหภูมิข้างนาฬิกา", "Temperature next to the clock"), Loc.T("ไอคอนและอุณหภูมิตอน notch ย่อ (ตอนไม่ได้เล่นเพลง)", "Icon and temperature on the collapsed notch (while no music plays)"),
            Toggle(() => S.WeatherShowInNotch, v => S.WeatherShowInNotch = v));
        Row(Loc.T("หน่วยอุณหภูมิ", "Temperature unit"), null,
            Segmented(new[] { "°C", "°F" }, () => S.WeatherFahrenheit ? 1 : 0, i => S.WeatherFahrenheit = i == 1, width: 130));

        Group(Loc.T("ตำแหน่ง", "Location"));
        RowFull(Loc.T("หาตำแหน่งจาก", "Find location from"), S.WeatherLocationMode == "manual" ? Loc.T("ใช้เมืองที่เลือกไว้ด้านล่าง", "Use the city chosen below") : Loc.T("ใช้ตำแหน่งของ Windows ถ้าไม่ได้จะเดาจาก IP", "Uses Windows location; falls back to your IP address"),
            Segmented(new[] { Loc.T("อัตโนมัติ", "Auto"), Loc.T("เลือกเมืองเอง", "Choose a city") },
                () => S.WeatherLocationMode == "manual" ? 1 : 0,
                i =>
                {
                    S.WeatherLocationMode = i == 1 ? "manual" : "auto";
                    Dispatcher.BeginInvoke(new Action(Refresh));
                }));

        if (S.WeatherLocationMode == "manual") AddCitySearch();

        Row(Loc.T("ตอนนี้", "Now"), _main.WeatherStatusText,
            Button(Loc.T("อัปเดตตอนนี้", "Update now"), () =>
            {
                _main.RefreshWeather();
                var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                t.Tick += (_, _) => { t.Stop(); if (IsLoaded && _current == "weather") Refresh(); };
                t.Start();
            }));

        Group(Loc.T("ข้อมูลในแท็บ \"วันนี้\"", "Data on the \"Today\" tab"));
        Row(Loc.T("พยากรณ์รายชั่วโมง", "Hourly forecast"), Loc.T("ตอนนี้ + 5 ชั่วโมงถัดไป", "Now + the next 5 hours"), Toggle(() => S.WeatherShowHourly, v => S.WeatherShowHourly = v), expanded: true);
        Row(Loc.T("โอกาสฝน", "Chance of rain"), null, Toggle(() => S.WeatherShowRain, v => S.WeatherShowRain = v), expanded: true);
        Row(Loc.T("ค่าฝุ่น PM2.5", "PM2.5 dust level"), Loc.T("ค่าประมาณจาก Open-Meteo อาจต่างจากเครื่องวัดจริงเล็กน้อย", "An estimate from Open-Meteo; may differ slightly from real stations"),
            Toggle(() => S.WeatherShowAir, v => S.WeatherShowAir = v), expanded: true);
    }

    /// <summary>ช่องพิมพ์ชื่อเมือง + ผลการค้นหา (เลือกแล้วใช้ทันที)</summary>
    private void AddCitySearch()
    {
        var box = new TextBox
        {
            MinWidth = 200, FontSize = 13, Padding = new Thickness(9, 6, 9, 6), Foreground = ThemeManager.Text, CaretBrush = ThemeManager.Text,
            Background = SegBg, BorderThickness = new Thickness(1), BorderBrush = DividerBrush, Text = S.WeatherCity,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        var status = new TextBlock { FontSize = 11.5, Foreground = SubtleText, Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap };
        var results = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };

        async void Search()
        {
            string q = box.Text.Trim();
            if (q.Length == 0) return;
            status.Text = Loc.T("กำลังค้นหา…", "Searching…");
            results.Children.Clear();
            var hits = await WeatherService.SearchCityAsync(q);
            if (!IsLoaded) return;
            if (hits.Count == 0) { status.Text = Loc.T("ไม่พบเมืองนี้ ลองพิมพ์ชื่ออื่นหรือสะกดใหม่", "City not found. Try another name or spelling."); return; }
            status.Text = hits.Count == 1 ? Loc.T("พบ 1 ที่", "Found 1 place") : Loc.T($"พบ {hits.Count} ที่ เลือกอันที่ต้องการ", $"Found {hits.Count} places, pick one");
            foreach (var h in hits)
            {
                var hit = h;
                var b = Button(hit.Label, () =>
                {
                    S.WeatherLocationMode = "manual";
                    S.WeatherCity = hit.Label;
                    S.WeatherLat = hit.Lat;
                    S.WeatherLon = hit.Lon;
                    AppSettings.Save();
                    Refresh();
                });
                b.HorizontalAlignment = HorizontalAlignment.Left;
                b.Margin = new Thickness(0, 0, 0, 4);
                results.Children.Add(b);
            }
        }

        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Search(); };

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(box);
        var go = Button(Loc.T("ค้นหา", "Search"), Search);
        go.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(go, 1);
        row.Children.Add(go);

        var panel = new StackPanel();
        panel.Children.Add(row);
        panel.Children.Add(status);
        panel.Children.Add(results);

        string current = S.WeatherLat != 0 || S.WeatherLon != 0
            ? Loc.T("ใช้อยู่: ", "In use: ") + (string.IsNullOrWhiteSpace(S.WeatherCity) ? Loc.T("ตำแหน่งที่เลือก", "Chosen location") : S.WeatherCity)
            : Loc.T("ยังไม่ได้เลือกเมือง", "No city chosen yet");
        RowFull(Loc.T("เมือง", "City"), current + Loc.T("  พิมพ์ชื่อเมืองหรือจังหวัด แล้วกดค้นหา", "  Type a city or province name, then press Search"), panel);
    }

    private void BuildAdvanced()
    {
        Heading(Loc.T("ขั้นสูง", "Advanced"));

        Group(Loc.T("การชี้เมาส์", "Mouse"));
        Row(Loc.T("หน่วงก่อนเปิด", "Open delay"), Loc.T("ชี้ค้างนานเท่าไรถึงจะเปิด", "How long you hover before it opens"),
            Slider(0, 500, 10, () => S.HoverDelayMs, v => S.HoverDelayMs = (int)v, v => $"{v:0} ms"));
        Row(Loc.T("หน่วงก่อนปิด", "Close delay"), Loc.T("รอนานเท่าไรหลังเมาส์ออกถึงจะหุบ", "How long to wait after the mouse leaves before it collapses"),
            Slider(100, 1500, 50, () => S.CloseDelayMs, v => S.CloseDelayMs = (int)v, v => $"{v:0} ms"));
        Row(Loc.T("กลับทิศลูกกลิ้งเมาส์", "Reverse mouse wheel"), null,
            Toggle(() => S.InvertWheel, v => S.InvertWheel = v));
        Row(Loc.T("จำแท็บล่าสุด", "Remember last tab"), Loc.T("ปิด = เริ่มที่แท็บเพลงทุกครั้ง", "Off = always start on the Music tab"),
            Toggle(() => S.RememberLastTab, v => S.RememberLastTab = v));

        Group(Loc.T("ประสิทธิภาพ", "Performance"));
        Row(Loc.T("ลดแรมตอนว่าง", "Trim memory when idle"), Loc.T("คืนแรมที่ไม่ได้ใช้ให้ระบบตอน notch ย่ออยู่ ไม่มีข้อมูลหาย", "Returns unused memory to the system while collapsed; no data is lost"),
            Toggle(() => S.TrimMemory, v => S.TrimMemory = v));
        var (wsMb, privMb) = MemoryTrimmer.Usage();
        Row(Loc.T("แรมที่ใช้ตอนนี้", "Memory in use now"), null,
            Label($"{wsMb:0} / {privMb:0} MB"));

        Group(Loc.T("ส่วนกลางของ notch ตอนย่อ", "Centre of the collapsed notch"));
        Row(Loc.T("แสดงแถบเวลาเพลง", "Show track progress"), Loc.T("ตอนเล่นเพลงที่ไม่มีเนื้อเพลงซิงก์", "While playing a song without synced lyrics"),
            Toggle(() => S.CollapsedProgress, v => S.CollapsedProgress = v));
        Row(Loc.T("แสดงนาฬิกา", "Show clock"), null,
            Toggle(() => S.CollapsedClock, v => S.CollapsedClock = v));
    }

    private void BuildAbout()
    {
        Heading(Loc.T("เกี่ยวกับ", "About"));

        var ver = Assembly.GetExecutingAssembly().GetName().Version;
        Group("NotchLite");
        Row(Loc.T("เวอร์ชัน", "Version"), null, Label(ver != null ? $"{ver.Major}.{ver.Minor}.{ver.Build}" : "-"));
        Row(Loc.T("โฟลเดอร์ข้อมูล", "Data folder"), null,
            Button(Loc.T("เปิดโฟลเดอร์", "Open folder"), () =>
            {
                try
                {
                    Directory.CreateDirectory(AppSettings.DataDir);
                    Process.Start(new ProcessStartInfo("explorer.exe", "\"" + AppSettings.DataDir + "\"") { UseShellExecute = true });
                }
                catch { }
            }));
        Row(Loc.T("ตั้งค่าทั้งหมดกลับเป็นค่าเริ่มต้น", "Reset all settings"), Loc.T("ไม่แตะที่พักไฟล์ ประวัติคลิปบอร์ด และแคชเนื้อเพลง", "Leaves the shelf, clipboard history and lyrics cache alone"),
            Button(Loc.T("รีเซ็ต", "Reset"), () =>
            {
                if (!Confirm(Loc.T("รีเซ็ตการตั้งค่าทั้งหมดกลับเป็นค่าเริ่มต้น?", "Reset all settings to their defaults?"))) return;
                AppSettings.ResetToDefaults();
                Refresh();
            }));
    }

    // ---------- ตัวช่วยสร้างหน้าจอ ----------
    private void Heading(string text)
    {
        Host.Children.Add(new TextBlock
        {
            Text = text, FontSize = 24, FontWeight = FontWeights.SemiBold, Margin = new Thickness(2, 0, 0, 2),
        });
        if (PageSubtitles.TryGetValue(_current, out var sub))
        {
            if (!Loc.IsThai && PageSubtitlesEn.TryGetValue(_current, out var subEn)) sub = subEn;
            Host.Children.Add(new TextBlock
            {
                Text = sub, FontSize = 12.5, Foreground = SubtleText, Margin = new Thickness(3, 0, 0, 4), TextWrapping = TextWrapping.Wrap,
            });
        }
    }

    private void GroupLabel(string text) => Host.Children.Add(new TextBlock
    {
        Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = SubtleText,
        Margin = new Thickness(6, 18, 0, 7), TextWrapping = TextWrapping.Wrap,
    });

    /// <summary>หัวข้อกลุ่ม + การ์ดว่างสำหรับเติมแถว</summary>
    private void Group(string label)
    {
        GroupLabel(label);
        _card = new StackPanel();
        Host.Children.Add(new Border
        {
            Background = CardBg, CornerRadius = new CornerRadius(12), Child = _card,
            BorderBrush = ThemeManager.CardBorder, BorderThickness = new Thickness(1),
        });
    }

    private void AddToCard(UIElement row)
    {
        if (_card == null) Group("");
        if (_card!.Children.Count > 0)
            _card.Children.Add(new Border { Height = 1, Background = DividerBrush, Margin = new Thickness(14, 0, 0, 0) });
        _card.Children.Add(row);
    }

    private static TextBlock TitleBlock(string title) => new() { Text = title, FontSize = 13.5 };

    private static TextBlock DescBlock(string desc) => new()
    {
        Text = desc, FontSize = 11.5, Foreground = SubtleText, TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 2, 0, 0),
    };

    // ----- ดูตัวอย่างสด -----
    // notch อยู่แบบย่อเป็นค่าเริ่มต้น; หน้าที่เกี่ยวกับตอนขยาย (หน้า/เพลง/ที่พัก) ขยายค้างให้ดูเลย
    // หน้าผสม (รูปลักษณ์/อากาศ) ระบุเป็นรายแถว: แตะแถวที่เป็นของตอนขยาย notch ก็ขยายมาให้ดู
    private static bool PageExpandedByDefault(string key) => key is "pages" or "music" or "shelf" or "ai" or "timer";

    /// <summary>หน้าในตั้งค่าที่เกี่ยวกับแท็บไหนของ notch (ไว้เปิดแท็บนั้นให้ดูตอนขยายค้าง)</summary>
    private static string? PageTabKey(string key) => key switch
    {
        "music" => "music",
        "shelf" => "files",
        "weather" => "today",
        "ai" => "ask",
        "timer" => "tools",
        _ => null,
    };

    private void AttachPreview(UIElement control, bool? expanded)
    {
        bool exp = expanded ?? PageExpandedByDefault(_current);
        string? tab = exp ? PageTabKey(_current) : null;
        control.PreviewMouseDown += (_, _) => _main.SetPreview(exp, tab);
    }

    /// <summary>ชื่อ + คำอธิบายทางซ้าย, ตัวควบคุมทางขวา</summary>
    private void Row(string title, string? desc, UIElement control, bool? expanded = null)
    {
        AttachPreview(control, expanded);
        var grid = new Grid { MinHeight = 48, Margin = new Thickness(14, 0, 14, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 9, 16, 9) };
        left.Children.Add(TitleBlock(title));
        if (!string.IsNullOrEmpty(desc)) left.Children.Add(DescBlock(desc));
        grid.Children.Add(left);

        if (control is FrameworkElement fe) fe.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(control, 1);
        grid.Children.Add(control);
        AddToCard(grid);
        Register(title, desc, grid);
    }

    /// <summary>ชื่อ + คำอธิบายด้านบน, ตัวควบคุมเต็มความกว้างด้านล่าง</summary>
    private void RowFull(string title, string? desc, UIElement control, bool? expanded = null)
    {
        AttachPreview(control, expanded);
        var panel = new StackPanel { Margin = new Thickness(14, 10, 14, 12) };
        panel.Children.Add(TitleBlock(title));
        if (!string.IsNullOrEmpty(desc)) panel.Children.Add(DescBlock(desc));
        if (control is FrameworkElement fe) fe.Margin = new Thickness(0, 10, 0, 0);
        panel.Children.Add(control);
        AddToCard(panel);
        Register(title, desc, panel);
    }

    private CheckBox Toggle(Func<bool> get, Action<bool> set)
    {
        var c = new CheckBox { Style = (Style)FindResource("SwitchStyle"), IsChecked = get() };
        c.Click += (_, _) => { set(c.IsChecked == true); AppSettings.Save(); };
        return c;
    }

    /// <summary>ตัวเลือกแบบแถบแบ่งช่อง (เช่น Auto / 100% / 115% ...)</summary>
    private FrameworkElement Segmented(string[] labels, Func<int> get, Action<int> set, double width = 0)
    {
        var grid = new Grid();
        var cells = new List<Border>();
        var texts = new List<TextBlock>();

        void Paint()
        {
            int sel = get();
            for (int i = 0; i < cells.Count; i++)
            {
                cells[i].Background = i == sel ? SegOn : Brushes.Transparent;
                texts[i].Opacity = i == sel ? 1 : 0.65;
            }
        }

        for (int i = 0; i < labels.Length; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            var t = new TextBlock
            {
                Text = labels[i], FontSize = 12.5,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };
            var cell = new Border
            {
                CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 6, 10, 6), Cursor = Cursors.Hand,
                Background = Brushes.Transparent, Child = t,
            };
            int idx = i;
            cell.MouseLeftButtonUp += (_, _) => { set(idx); AppSettings.Save(); Paint(); };
            Grid.SetColumn(cell, i);
            grid.Children.Add(cell);
            cells.Add(cell);
            texts.Add(t);
        }
        Paint();

        var outer = new Border
        {
            Background = SegBg, CornerRadius = new CornerRadius(8), Padding = new Thickness(2), Child = grid,
            HorizontalAlignment = width > 0 ? HorizontalAlignment.Right : HorizontalAlignment.Stretch,
        };
        if (width > 0) outer.Width = width;
        return outer;
    }

    private FrameworkElement Slider(double min, double max, double step,
        Func<double> get, Action<double> set, Func<double, string> format)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        var label = new TextBlock
        {
            Width = 70, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
            Foreground = SubtleText, Margin = new Thickness(0, 0, 12, 0),
        };
        var slider = new Slider
        {
            Style = (Style)FindResource("SliderStyle"),
            Minimum = min, Maximum = max, TickFrequency = step, IsSnapToTickEnabled = true,
            Width = 200, Value = Math.Clamp(get(), min, max),
        };
        label.Text = format(slider.Value);

        slider.ValueChanged += (_, e) =>
        {
            label.Text = format(e.NewValue);
            set(e.NewValue);
            AppSettings.Save();
        };

        panel.Children.Add(label);
        panel.Children.Add(slider);
        return panel;
    }

    private Button Button(string text, Action onClick)
    {
        var b = new Button { Content = text, Style = (Style)FindResource("FlatButton") };
        b.Click += (_, _) => onClick();
        return b;
    }

    private static TextBlock Label(string text) => new() { Text = text, Foreground = SubtleText };

    /// <summary>การ์ดตัวอย่างรูปแบบ notch (Classic / Floating)</summary>
    private FrameworkElement StyleCard(string title, string desc, bool floating, bool selected)
    {
        var preview = new Border
        {
            Height = 72, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 0, 8),
            Background = new LinearGradientBrush(
                (Color)ColorConverter.ConvertFromString("#4B5278"), (Color)ColorConverter.ConvertFromString("#2B2E45"), 90),
            ClipToBounds = true,
            Child = new Border
            {
                Width = 96, Height = 18, Background = Brushes.Black,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, floating ? 8 : 0, 0, 0),
                CornerRadius = floating ? new CornerRadius(9) : new CornerRadius(0, 0, 9, 9),
            },
        };

        var stack = new StackPanel { Margin = new Thickness(10) };
        stack.Children.Add(preview);
        stack.Children.Add(new TextBlock { Text = title, FontSize = 13.5, FontWeight = FontWeights.SemiBold });
        stack.Children.Add(DescBlock(desc));

        var card = new Border
        {
            Background = CardBg, CornerRadius = new CornerRadius(12), Cursor = Cursors.Hand, Child = stack,
            BorderThickness = new Thickness(2), BorderBrush = selected ? AccentBlue : ThemeManager.CardBorder,
        };
        card.MouseLeftButtonUp += (_, _) =>
        {
            if (S.FloatingStyle == floating) return;
            S.FloatingStyle = floating;
            AppSettings.Save();
            Refresh();
        };
        return card;
    }

    private bool Confirm(string message) =>
        MessageBox.Show(this, message, "NotchLite", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    private static string FormatBytes(long b) =>
        b < 1024 ? $"{b} B" : b < 1024 * 1024 ? $"{b / 1024.0:0.#} KB" : $"{b / 1024.0 / 1024.0:0.#} MB";
}

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace NotchLite;

/// <summary>
/// ธีมและสีเน้นของหน้าต่างตั้งค่า
/// สีทั้งหมดเป็น SolidColorBrush ตัวเดียวที่แก้ค่า Color ได้ (ไม่ freeze) และลงทะเบียนเป็นทรัพยากร "Th..." ของแอป
/// เปลี่ยนธีมแล้วทุกอย่างที่ใช้แปรงพวกนี้เปลี่ยนตามทันที ไม่ต้องสร้างหน้าต่างใหม่
/// </summary>
internal static class ThemeManager
{
    public sealed record Palette(
        string Key, bool Light,
        string Frame, string Sidebar, string Card, string CardBorder, string Divider, string Input, string SegOn,
        string Text, string Subtle, string LogoCard, string SideLine, string NavHover, string NavOn, string Track,
        string Btn, string BtnHover, string BtnPress);

    public static readonly Palette Dark = new("dark", false,
        "#1C1C1E", "#141416", "#2C2C2E", "#363638", "#3A3A3C", "#1C1C1E", "#636366",
        "#FFFFFF", "#98989D", "#232326", "#2A2A2C", "#26FFFFFF", "#3A3A3C", "#48484A",
        "#3A3A3C", "#4A4A4D", "#5A5A5D");

    public static readonly Palette Light = new("light", true,
        "#F5F5F7", "#E9E9ED", "#FFFFFF", "#E1E1E6", "#E5E5EA", "#E3E3E8", "#FFFFFF",
        "#1D1D1F", "#6E6E73", "#FFFFFF", "#D6D6DB", "#14000000", "#FFFFFF", "#C7C7CC",
        "#E5E5EA", "#D9D9DE", "#CCCCD2");

    private static readonly Palette Violet = new("violet", false,
        "#17142A", "#110F20", "#231F3D", "#2E2950", "#342F57", "#17142A", "#4B4480",
        "#F4F2FF", "#A8A3CC", "#1C1933", "#272244", "#26FFFFFF", "#342F57", "#4A4570",
        "#342F57", "#433D6C", "#524B80");

    private static readonly Palette Mint = new("mint", false,
        "#0F1F1D", "#0B1715", "#17302C", "#21423C", "#24443F", "#0F1F1D", "#3B6B63",
        "#F0FFFB", "#8FB5AD", "#12251F", "#1B332F", "#26FFFFFF", "#24443F", "#3A5F58",
        "#24443F", "#2E5750", "#386B62");

    private static readonly Palette Ember = new("ember", false,
        "#231712", "#1A110D", "#33231B", "#432E24", "#4A332A", "#231712", "#7A5440",
        "#FFF6F0", "#BFA595", "#2A1C15", "#2E1F18", "#26FFFFFF", "#4A332A", "#6A4A3B",
        "#4A332A", "#5C4034", "#6E4E40");

    /// <summary>ลำดับที่โชว์เป็นช่องเลือก (auto = ตามธีมของ Windows)</summary>
    public static readonly string[] ThemeKeys = { "auto", "dark", "light", "violet", "mint", "ember" };

    public static readonly string[] Accents =
    {
        "#0A84FF", "#5E5CE6", "#BF5AF2", "#FF375F", "#FF453A", "#FF9F0A",
        "#30D158", "#00C7BE", "#64D2FF", "#AC8E68", "#8E8E93",
    };

    public const string DefaultAccent = "#0A84FF";

    public static Palette Get(string key) => key switch
    {
        "light" => Light, "violet" => Violet, "mint" => Mint, "ember" => Ember, _ => Dark,
    };

    public static bool IsValidTheme(string? key) => Array.IndexOf(ThemeKeys, key) >= 0;

    // ----- แปรง -----
    // ใส่แปรงลง Application.Resources แล้ว WPF จะ freeze (แก้ Color ต่อไม่ได้) เลยไม่แก้ตัวเดิม
    // เปลี่ยนธีมด้วยการสร้างแปรงชุดใหม่แล้วเขียนทับทรัพยากรเดิม (DynamicResource ที่อ้างอยู่เปลี่ยนตามเอง)
    private static SolidColorBrush Make(string hex) => Make((Color)ColorConverter.ConvertFromString(hex));

    private static SolidColorBrush Make(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    public static SolidColorBrush Frame { get; private set; } = Make(Dark.Frame);
    public static SolidColorBrush Sidebar { get; private set; } = Make(Dark.Sidebar);
    public static SolidColorBrush Card { get; private set; } = Make(Dark.Card);
    public static SolidColorBrush CardBorder { get; private set; } = Make(Dark.CardBorder);
    public static SolidColorBrush Divider { get; private set; } = Make(Dark.Divider);
    public static SolidColorBrush Input { get; private set; } = Make(Dark.Input);
    public static SolidColorBrush SegOn { get; private set; } = Make(Dark.SegOn);
    public static SolidColorBrush Text { get; private set; } = Make(Dark.Text);
    public static SolidColorBrush Subtle { get; private set; } = Make(Dark.Subtle);
    public static SolidColorBrush LogoCard { get; private set; } = Make(Dark.LogoCard);
    public static SolidColorBrush SideLine { get; private set; } = Make(Dark.SideLine);
    public static SolidColorBrush NavHover { get; private set; } = Make(Dark.NavHover);
    public static SolidColorBrush NavOn { get; private set; } = Make(Dark.NavOn);
    public static SolidColorBrush Track { get; private set; } = Make(Dark.Track);
    public static SolidColorBrush Btn { get; private set; } = Make(Dark.Btn);
    public static SolidColorBrush BtnHover { get; private set; } = Make(Dark.BtnHover);
    public static SolidColorBrush BtnPress { get; private set; } = Make(Dark.BtnPress);
    public static SolidColorBrush Accent { get; private set; } = Make(DefaultAccent);

    /// <summary>ธีม/สีเน้นถูกเปลี่ยนแล้ว (true = เปลี่ยนชุดสีของธีม, false = เปลี่ยนแค่สีเน้น)</summary>
    public static event Action<bool>? Applied;

    public static Palette Current { get; private set; } = Dark;

    private static bool _inited;
    private static string _appliedKey = "";

    /// <summary>เริ่มติดตามการตั้งค่าและเขียนทรัพยากร Th... ลงแอป (เรียกซ้ำได้)</summary>
    public static void Init()
    {
        if (_inited) return;
        _inited = true;

        Apply();

        AppSettings.Changed += OnSettingsChanged;
        try { SystemEvents.UserPreferenceChanged += (_, _) => OnSettingsChanged(); }
        catch { /* ฟังการเปลี่ยนธีม Windows ไม่ได้ = ตามธีมตอนเปิดโปรแกรมอย่างเดียว */ }
    }

    /// <summary>เขียนแปรงปัจจุบันลง Application.Resources (เขียนทับ = DynamicResource ที่อ้างอยู่เปลี่ยนตาม)</summary>
    private static void Publish()
    {
        var app = Application.Current;
        if (app == null) return;
        var map = new (string, Brush)[]
        {
            ("ThFrame", Frame), ("ThSidebar", Sidebar), ("ThCard", Card), ("ThCardBorder", CardBorder),
            ("ThDivider", Divider), ("ThInput", Input), ("ThSegOn", SegOn), ("ThText", Text), ("ThSubtle", Subtle),
            ("ThLogoCard", LogoCard), ("ThSideLine", SideLine), ("ThNavHover", NavHover), ("ThNavOn", NavOn),
            ("ThTrack", Track), ("ThBtn", Btn), ("ThBtnHover", BtnHover), ("ThBtnPress", BtnPress), ("ThAccent", Accent),
        };
        foreach (var (k, v) in map) app.Resources[k] = v;
    }

    private static void OnSettingsChanged()
    {
        var d = Application.Current?.Dispatcher;
        if (d == null) return;
        if (d.CheckAccess()) Apply();
        else d.BeginInvoke(new Action(Apply));
    }

    /// <summary>Windows ตั้งโหมดแอปเป็นสว่างอยู่ไหม</summary>
    public static bool SystemIsLight()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("AppsUseLightTheme") is int v && v == 1;
        }
        catch { return false; }
    }

    public static Palette Resolve(string? key) => key == "auto" ? (SystemIsLight() ? Light : Dark) : Get(key ?? "dark");

    public static Color ParseAccent(string? hex)
    {
        if (ColorMath.TryParseHex(hex, out byte r, out byte g, out byte b)) return Color.FromRgb(r, g, b);
        ColorMath.TryParseHex(DefaultAccent, out r, out g, out b);
        return Color.FromRgb(r, g, b);
    }

    public static void Apply()
    {
        var s = AppSettings.Current;
        var p = Resolve(s.Theme);
        var accent = ParseAccent(s.AccentColor);
        string key = p.Key + "|" + accent;
        if (key == _appliedKey) return;

        bool paletteChanged = _appliedKey.Length == 0 || !_appliedKey.StartsWith(p.Key + "|", StringComparison.Ordinal);
        _appliedKey = key;
        Current = p;

        if (paletteChanged)
        {
            Frame = Make(p.Frame); Sidebar = Make(p.Sidebar); Card = Make(p.Card); CardBorder = Make(p.CardBorder);
            Divider = Make(p.Divider); Input = Make(p.Input); SegOn = Make(p.SegOn); Text = Make(p.Text); Subtle = Make(p.Subtle);
            LogoCard = Make(p.LogoCard); SideLine = Make(p.SideLine); NavHover = Make(p.NavHover); NavOn = Make(p.NavOn);
            Track = Make(p.Track); Btn = Make(p.Btn); BtnHover = Make(p.BtnHover); BtnPress = Make(p.BtnPress);
        }
        Accent = Make(accent);

        Publish();
        Applied?.Invoke(paletteChanged);
    }
}

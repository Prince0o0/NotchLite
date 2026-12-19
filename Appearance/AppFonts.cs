using System;
using System.Windows;
using System.Windows.Media;

namespace NotchLite;

/// <summary>
/// ฟอนต์ของโปรแกรม: ฝังฟอนต์ไทยไว้ในตัว exe (ไม่ต้องติดตั้ง ไม่ว่าเครื่องไหนก็หน้าตาเหมือนกัน)
/// ตัวที่เลือกอยู่เก็บเป็นทรัพยากร "AppFont" ทุกหน้าต่างอ้างผ่าน DynamicResource เลยเปลี่ยนแล้วเห็นผลทันที
/// </summary>
internal static class AppFonts
{
    public sealed record Option(string Key, string Title, string Hint, string Family);

    public static readonly Option[] Options =
    {
        new("sarabun", "Sarabun",            Loc.T("ตัวมีหัว อ่านสบาย", "Looped Thai, easy to read"),      "Sarabun"),
        new("plex",    "IBM Plex Sans Thai", Loc.T("สะอาด ดูเทคนิค", "Clean, technical look"),         "IBM Plex Sans Thai"),
        new("prompt",  "Prompt",             Loc.T("มนเล็กน้อย ทันสมัย", "Slightly rounded, modern"),     "Prompt"),
        new("noto",    "Noto Sans Thai",     Loc.T("กลาง ๆ ใช้กันแพร่หลาย", "Neutral, widely used"),  "Noto Sans Thai"),
        new("system",  Loc.T("ฟอนต์ระบบ", "System font"),          Loc.T("Segoe UI ของ Windows", "Windows' Segoe UI"),   "Segoe UI"),
    };

    public const string DefaultKey = "sarabun";
    public const string ResourceKey = "AppFont";

    private static readonly Uri PackBase = new("pack://application:,,,/");

    public static bool IsValid(string? key)
    {
        foreach (var o in Options) if (o.Key == key) return true;
        return false;
    }

    public static FontFamily Get(string? key)
    {
        string k = IsValid(key) ? key! : DefaultKey;
        try
        {
            if (k == "system") return new FontFamily("Segoe UI");
            foreach (var o in Options)
                if (o.Key == k) return new FontFamily(PackBase, "./Fonts/#" + o.Family);
        }
        catch { /* โหลดฟอนต์ฝังไม่ได้ = ใช้ฟอนต์ระบบ */ }
        return new FontFamily("Segoe UI");
    }

    /// <summary>ตั้งฟอนต์ตามค่าตั้งค่าปัจจุบัน (เรียกตอนเปิดโปรแกรมและทุกครั้งที่ค่าเปลี่ยน)</summary>
    public static void Apply()
    {
        var app = Application.Current;
        if (app == null) return;
        var ff = Get(AppSettings.Current.FontKey);
        if (app.Resources[ResourceKey] is FontFamily old && old.Source == ff.Source) return;
        app.Resources[ResourceKey] = ff;
    }
}

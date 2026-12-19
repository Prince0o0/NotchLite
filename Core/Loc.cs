using System;
using System.Globalization;

namespace NotchLite;

/// <summary>
/// ข้อความสองภาษา (ไทย / อังกฤษ) ของส่วนที่เขียนใหม่ ใช้แบบคู่ที่จุดใช้งานเลย: Loc.T("เริ่ม", "Start")
/// ภาษาตามการตั้งค่า Language ("auto" = ตามภาษาแสดงผลของ Windows: ไทย = ไทย, อื่น ๆ = อังกฤษ)
/// ส่วนเก่าของโปรแกรมที่ยังเป็นไทยล้วนจะย้ายมาใช้แบบนี้ในรอบเตรียมให้คนอื่นใช้
/// </summary>
internal static class Loc
{
    private static readonly bool SystemThai = DetectSystemThai();

    static Loc() { PureLoc.Thai = () => IsThai; }

    private static bool DetectSystemThai()
    {
        try { return string.Equals(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, "th", StringComparison.OrdinalIgnoreCase); }
        catch { return true; }
    }

    public static bool IsThai
    {
        get
        {
            string l;
            // ถ้าถูกเรียกระหว่างที่ AppSettings ยังโหลดไม่เสร็จ (เรียกวนกัน) ให้ตามภาษาของ Windows ไปก่อน ห้ามให้โปรแกรมล่ม
            try { l = AppSettings.Current.Language; } catch { return SystemThai; }
            return l == "th" || (l != "en" && SystemThai);
        }
    }

    public static string T(string th, string en) => IsThai ? th : en;

    public static string F(string th, string en, params object[] args) =>
        string.Format(CultureInfo.InvariantCulture, IsThai ? th : en, args);
}

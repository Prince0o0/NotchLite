using System;
using System.Collections.Generic;
using System.Linq;

namespace NotchLite;

/// <summary>ลำดับและการซ่อนหน้าของ notch (เพลง / ไฟล์ / คลิปบอร์ด / วันนี้ / ถาม AI / โน้ต / ระบบ / เครื่องมือ / คำนวณ) เก็บเป็นข้อความใน AppSettings</summary>
internal static class PageConfig
{
    public static readonly string[] AllKeys = { "music", "files", "clip", "today", "ask", "note", "sys", "tools", "calc", "cal" };

    private static AppSettings S => AppSettings.Current;

    public static string Title(string key) => key switch
    {
        "music" => Loc.T("เพลง", "Music"),
        "files" => Loc.T("ไฟล์", "Files"),
        "clip" => Loc.T("คลิปบอร์ด", "Clipboard"),
        "today" => Loc.T("วันนี้", "Today"),
        "ask" => Loc.T("ถาม AI", "Ask AI"),
        "note" => Loc.T("โน้ต", "Notes"),
        "sys" => Loc.T("ระบบ", "System"),
        "tools" => Loc.T("เครื่องมือ", "Tools"),
        "calc" => Loc.T("คำนวณ", "Calc"),
        "cal" => Loc.T("ปฏิทิน", "Calendar"),
        _ => key,
    };

    /// <summary>ลำดับที่ตั้งไว้ (ตัดชื่อที่ไม่รู้จัก/ซ้ำ แล้วต่อหน้าที่ขาดไว้ท้ายสุด)</summary>
    public static List<string> Order()
    {
        var list = new List<string>();
        foreach (var k in (S.PageOrder ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (AllKeys.Contains(k) && !list.Contains(k)) list.Add(k);
        foreach (var k in AllKeys) if (!list.Contains(k)) list.Add(k);
        return list;
    }

    private static HashSet<string> HiddenSet() =>
        new((S.PagesHidden ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    public static bool Hidden(string key) => HiddenSet().Contains(key);

    /// <summary>หน้านั้นใช้ได้ไหม (คลิปบอร์ด/วันนี้ต้องไม่ได้ถูกปิดทั้งฟีเจอร์ก่อน)</summary>
    public static bool Available(string key) => key switch
    {
        "clip" => S.ClipboardEnabled,
        "today" => S.WeatherEnabled,
        "ask" => S.AskEnabled,
        "note" => S.NoteEnabled,
        "sys" => S.SysEnabled,
        "tools" => S.ToolsEnabled,
        _ => true,
    };

    /// <summary>หน้าที่โชว์จริง ๆ ตามลำดับ (อย่างน้อยต้องเหลือหนึ่งหน้า)</summary>
    public static List<string> Shown()
    {
        var hidden = HiddenSet();
        var l = Order().Where(k => Available(k) && !hidden.Contains(k)).ToList();
        if (l.Count == 0) l.Add("music");
        return l;
    }

    /// <summary>ซ่อน/แสดงหน้า คืน false ถ้าจะซ่อนหน้าสุดท้ายที่เหลืออยู่ (ไม่ยอม)</summary>
    public static bool SetHidden(string key, bool hide)
    {
        var set = HiddenSet();
        if (hide)
        {
            var remaining = Order().Where(k => Available(k) && !set.Contains(k) && k != key).ToList();
            if (remaining.Count == 0) return false;
            set.Add(key);
        }
        else set.Remove(key);
        S.PagesHidden = string.Join(",", AllKeys.Where(set.Contains));
        return true;
    }

    public static void Move(string key, int delta)
    {
        var o = Order();
        int i = o.IndexOf(key), j = i + delta;
        if (i < 0 || j < 0 || j >= o.Count) return;
        (o[i], o[j]) = (o[j], o[i]);
        S.PageOrder = string.Join(",", o);
    }
}

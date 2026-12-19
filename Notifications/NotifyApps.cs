using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace NotchLite;

/// <summary>
/// จัดหมวดแจ้งเตือนเป็น "แอป" ที่ผู้ใช้เลือกเปิด/ปิดได้ (LINE, Discord, Gmail ที่มาทางเบราว์เซอร์ ฯลฯ)
/// ไม่แตะ WPF เลย จึงทดสอบแยกได้
/// </summary>
internal static class NotifyApps
{
    public const string Line = "line", Discord = "discord", Gmail = "gmail";

    /// <summary>แอปที่มีให้เลือกตั้งแต่แรก (ยังไม่เคยเห็นแจ้งเตือนก็ขึ้นในรายการ) และค่าเริ่มต้นว่าเปิดไหม</summary>
    public static readonly (string Key, string Name, bool On)[] Seeds =
    {
        (Line,    "LINE",                    true),
        (Discord, "Discord",                 true),
        (Gmail,   "Gmail",                   false),
    };

    private static readonly (string Token, string Key, string Name)[] Browsers =
    {
        ("chrome", "chrome", "Chrome"), ("edge", "edge", "Edge"), ("msedge", "edge", "Edge"),
        ("brave", "brave", "Brave"), ("firefox", "firefox", "Firefox"), ("opera", "opera", "Opera"),
        ("vivaldi", "vivaldi", "Vivaldi"),
    };

    private static readonly Regex GmailText = new(@"mail\.google\.com|\bgmail\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>คำ ๆ ในรหัสแอป (แยกตามตัวที่ไม่ใช่ตัวอักษร และตามตัวพิมพ์ใหญ่ camelCase) เป็นตัวพิมพ์เล็ก</summary>
    internal static HashSet<string> Tokens(string id)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var part in Regex.Split(id, @"[^A-Za-z0-9]+"))
        {
            if (part.Length == 0) continue;
            set.Add(part.ToLowerInvariant());
            foreach (var sub in Regex.Split(part, @"(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])"))
                if (sub.Length > 0) set.Add(sub.ToLowerInvariant());
        }
        return set;
    }

    /// <summary>คืน (key, ชื่อที่โชว์) ของแอปที่ส่งแจ้งเตือนนี้  text = ข้อความทั้งหมดใน toast (ไว้แยก Gmail ออกจากเว็บอื่นในเบราว์เซอร์เดียวกัน)</summary>
    public static (string Key, string Name) Classify(string? appId, string text)
    {
        string id = appId ?? "";
        var tk = Tokens(id);

        if (tk.Contains("discord")) return (Discord, "Discord");
        if (tk.Contains("line")) return (Line, "LINE");

        foreach (var (token, key, name) in Browsers)
        {
            if (!tk.Contains(token)) continue;
            if (GmailText.IsMatch(text)) return (Gmail, Loc.T("Gmail (ผ่านเบราว์เซอร์)", "Gmail (in browser)"));
            return (key, name + Loc.T(" (เว็บไซต์)", " (website)"));
        }

        string k = id.Trim().ToLowerInvariant();
        if (k.Length == 0) k = "unknown";
        return (k, FriendlyName(id));
    }

    private static readonly HashSet<string> Generic = new(StringComparer.OrdinalIgnoreCase)
        { "app", "stable", "desktop", "toast", "main", "client", "notification", "notifications" };

    /// <summary>ชื่อที่รู้จักของแอประบบ/แอปยอดนิยมที่รหัสอ่านไม่รู้เรื่อง (ตามส่วนของรหัส ตัวพิมพ์เล็ก)</summary>
    private static readonly (string Part, string Th, string En)[] Known =
    {
        ("nvidia.nvapp", "NVIDIA app", "NVIDIA app"),
        ("screensketch", "Snipping Tool", "Snipping Tool"),
        ("windows.defender.securitycenter", "ความปลอดภัยของ Windows", "Windows Security"),
        ("securityandmaintenance", "ความปลอดภัยและการบำรุงรักษา", "Security and Maintenance"),
        ("actioncenter.smartoptout", "คำแนะนำการแจ้งเตือนของ Windows", "Windows notification suggestions"),
        ("microsoft.windowsstore", "Microsoft Store", "Microsoft Store"),
        ("windowscommunicationsapps", "เมลและปฏิทิน", "Mail and Calendar"),
        ("microsoft.windows.explorer", "File Explorer", "File Explorer"),
        ("windows.immersivecontrolpanel", "การตั้งค่า Windows", "Windows Settings"),
        ("microsoft.windows.photos", "Photos", "Photos"),
        ("microsoft.getstarted", "Tips", "Tips"),
        ("microsoft.microsoftedge", "Microsoft Edge", "Microsoft Edge"),
    };

    /// <summary>ชื่อแสดงของแอปจากรหัส (ถ้ารู้จักจะได้ชื่อจริง ไม่ก็ null) ใช้ตอนวาดรายการ จึงเปลี่ยนตามภาษาได้</summary>
    public static string? KnownName(string? key)
    {
        string k = (key ?? "").ToLowerInvariant();
        foreach (var (part, th, en) in Known)
            if (k.Contains(part)) return Loc.T(th, en);
        return null;
    }

    /// <summary>ทำชื่อที่อ่านง่ายจากรหัสแอป เช่น Microsoft.WindowsStore_8wekyb3d8bbwe!App -> Windows Store</summary>
    public static string FriendlyName(string? appId)
    {
        string id = (appId ?? "").Trim();
        if (id.Length == 0) return Loc.T("ไม่ทราบแอป", "Unknown app");
        var known = KnownName(id);
        if (known != null) return known;

        int slash = id.TrimEnd('\\', '/').LastIndexOfAny(new[] { '\\', '/' });
        if (slash >= 0) id = id.TrimEnd('\\', '/')[(slash + 1)..];
        if (id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) id = id[..^4];
        int bang = id.IndexOf('!');
        if (bang > 0) id = id[..bang];
        int us = id.IndexOf('_');
        if (us > 0) id = id[..us];

        var segs = id.Split('.', StringSplitOptions.RemoveEmptyEntries);
        string pick = segs.Length == 0 ? id : segs[^1];
        for (int i = segs.Length - 1; i >= 0; i--)
            if (!Generic.Contains(segs[i])) { pick = segs[i]; break; }

        string spaced = Regex.Replace(pick, @"(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])", " ");
        return spaced.Length == 0 ? id : spaced;
    }
}

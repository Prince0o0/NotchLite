using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace NotchLite;

internal enum PrivacyKind { Camera, Mic }

/// <summary>แถวหนึ่งจาก ConsentStore ของ Windows (แอปหนึ่งตัว ต่อกล้อง/ไมค์หนึ่งอย่าง)</summary>
internal sealed record ConsentEntry(string Key, bool NonPackaged, long Start, long Stop);

internal sealed record PrivacyUse(PrivacyKind Kind, string Id, string Name);

/// <summary>
/// ตัวแปลงข้อมูลบอกว่าแอปไหนกำลังใช้กล้อง/ไมค์ (ไม่แตะ WPF/Registry จึงทดสอบแยกได้)
/// Windows จดไว้ที่ HKCU\...\CapabilityAccessManager\ConsentStore\{webcam|microphone}
/// ใช้อยู่ = LastUsedTimeStart มีค่า และ LastUsedTimeStop เป็น 0
/// </summary>
internal static class PrivacyModel
{
    public static string Label(PrivacyKind k) => k == PrivacyKind.Camera ? Loc.T("กล้อง", "Camera") : Loc.T("ไมค์", "Mic");

    /// <summary>
    /// รายการที่กำลังใช้อยู่ bootFileTime = เวลาบูตเครื่องแบบ FILETIME (0 = ไม่ใช้) แถวที่เริ่มก่อนบูตถือว่าค้างจากรอบก่อน
    /// </summary>
    public static List<PrivacyUse> ActiveUses(PrivacyKind kind, IEnumerable<ConsentEntry> entries, long bootFileTime = 0)
    {
        var list = new List<PrivacyUse>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in entries)
        {
            if (e.Start <= 0 || e.Stop != 0) continue;
            // 60 วินาทีเผื่อเวลานาฬิกากับเวลา uptime ไม่ตรงกันเป๊ะ
            if (bootFileTime > 0 && e.Start < bootFileTime - 60L * 10_000_000L) continue;
            if (!seen.Add(e.Key)) continue;
            list.Add(new PrivacyUse(kind, e.Key, FriendlyName(e.Key, e.NonPackaged)));
        }
        return list;
    }

    /// <summary>
    /// รวมรายการจากหลายแหล่ง (บันทึกของ Windows + เซสชันเสียง) แอปเดียวกันนับครั้งเดียว
    /// Id ใช้ชื่อที่อ่านรู้เรื่อง (ตัวพิมพ์เล็ก) เพื่อให้ตัวติดตาม "เพิ่งเริ่มใช้" ไม่สะดุ้งเวลาแหล่งข้อมูลสลับกัน
    /// </summary>
    public static List<PrivacyUse> Merge(IEnumerable<PrivacyUse> uses)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<PrivacyUse>();
        foreach (var u in uses)
            if (seen.Add(u.Kind + "|" + u.Name))
                list.Add(new PrivacyUse(u.Kind, u.Name.ToLowerInvariant(), u.Name));
        return list;
    }

    /// <summary>ชื่อที่ใช้เมื่อรู้ว่ามีแอปใช้กล้อง (จากบริการ Frame Server) แต่ Windows ไม่ได้บอกว่าแอปไหน</summary>
    public static string UnknownAppName => Loc.T("แอปที่ไม่ทราบชื่อ", "An unknown app");

    /// <summary>
    /// ถ้าบันทึกของ Windows ไม่เห็นแอปที่ใช้กล้องเลย แต่บริการ Frame Server กำลังทำงาน ให้ถือว่ามีแอปใช้กล้องอยู่ (ไม่ทราบชื่อ)
    /// ถ้ารู้ชื่อแอปจากบันทึกแล้วก็ใช้ชื่อนั้น ไม่เพิ่มรายการซ้ำ
    /// </summary>
    public static List<PrivacyUse> WithCameraFallback(IEnumerable<PrivacyUse> uses, bool frameServerRunning)
    {
        var list = uses.ToList();
        if (frameServerRunning && !list.Any(u => u.Kind == PrivacyKind.Camera))
            list.Add(new PrivacyUse(PrivacyKind.Camera, "frameserver", UnknownAppName));
        return list;
    }

    private static readonly Dictionary<string, string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["chrome"] = "Chrome", ["msedge"] = "Edge", ["firefox"] = "Firefox", ["brave"] = "Brave", ["opera"] = "Opera",
        ["discord"] = "Discord", ["zoom"] = "Zoom", ["teams"] = "Teams", ["ms-teams"] = "Teams",
        ["obs64"] = "OBS", ["obs32"] = "OBS", ["obs"] = "OBS", ["line"] = "LINE", ["skype"] = "Skype",
        ["slack"] = "Slack", ["telegram"] = "Telegram", ["whatsapp"] = "WhatsApp", ["streamlabs obs"] = "Streamlabs",
        ["notchlite"] = "NotchLite", ["msedgewebview2"] = "Edge WebView",
    };

    /// <summary>
    /// ชื่อที่คนอ่านรู้เรื่อง: แอปทั่วไปคีย์เป็นพาธที่ใช้ # แทน \ (C:#...#Discord.exe) ส่วนแอป Store เป็นชื่อแพ็กเกจ (Microsoft.WindowsCamera_8wekyb3d8bbwe)
    /// </summary>
    public static string FriendlyName(string key, bool nonPackaged)
    {
        key = (key ?? "").Trim();
        if (key.Length == 0) return Loc.T("ไม่ทราบแอป", "Unknown app");

        string name;
        if (nonPackaged || key.Contains('#') || key.Contains('\\') || key.Contains('/'))
        {
            string path = key.Replace('#', '\\');
            int cut = Math.Max(path.LastIndexOf('\\'), path.LastIndexOf('/'));
            string file = cut >= 0 ? path[(cut + 1)..] : path;
            if (file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) file = file[..^4];
            // เกมบางตัวใส่เลขบิลด์ในชื่อโปรเซส เช่น FiveM_b3889_GTAProcess -> FiveM
            file = Regex.Replace(file, @"_b\d+_.*$", "");
            name = file;
        }
        else
        {
            string pfn = key;
            int us = pfn.IndexOf('_');
            if (us > 0) pfn = pfn[..us];
            int dot = pfn.LastIndexOf('.');
            if (dot >= 0 && dot < pfn.Length - 1) pfn = pfn[(dot + 1)..];
            name = Regex.Replace(pfn, "(?<=[a-z0-9])(?=[A-Z])", " ");
        }

        name = name.Trim();
        if (name.Length == 0) return Loc.T("ไม่ทราบแอป", "Unknown app");
        if (Known.TryGetValue(name, out var nice)) return nice;
        return char.ToUpperInvariant(name[0]) + name[1..];
    }

    /// <summary>ชื่อแอปรวมกันเป็นบรรทัดเดียว (ซ้ำนับครั้งเดียว) เช่น "Chrome, Discord"</summary>
    public static string Names(IEnumerable<PrivacyUse> uses) =>
        string.Join(", ", uses.Select(u => u.Name).Distinct(StringComparer.OrdinalIgnoreCase));

    /// <summary>แบบสั้นสำหรับที่แคบ: ชื่อแรก + จำนวนที่เหลือ เช่น "ไลน์ +2" (ชื่อเต็มดูได้จากจุดตอนย่อ)</summary>
    public static string NamesShort(IEnumerable<PrivacyUse> uses, int maxName = 12)
    {
        var names = uses.Select(u => u.Name).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (names.Count == 0) return "";
        string first = names[0].Length > maxName ? names[0].Substring(0, maxName - 1) + "…" : names[0];
        return names.Count > 1 ? first + " +" + (names.Count - 1) : first;
    }
}

/// <summary>จำว่าตอนนี้ใครใช้อยู่ แล้วบอกว่ามีใครเพิ่งเริ่มใช้ (ครั้งแรกที่อ่านไม่นับ จะได้ไม่เด้งป้ายของที่เปิดค้างอยู่ก่อนแล้ว)</summary>
internal sealed class PrivacyTracker
{
    private HashSet<string> _prev = new(StringComparer.OrdinalIgnoreCase);
    private bool _first = true;

    public sealed record Result(List<PrivacyUse> Active, List<PrivacyUse> Started, bool Changed);

    public Result Update(IEnumerable<PrivacyUse> now)
    {
        var active = now.ToList();
        var ids = new HashSet<string>(active.Select(u => u.Kind + "|" + u.Id), StringComparer.OrdinalIgnoreCase);
        var started = _first ? new List<PrivacyUse>() : active.Where(u => !_prev.Contains(u.Kind + "|" + u.Id)).ToList();
        bool changed = _first ? active.Count > 0 : !ids.SetEquals(_prev);
        _prev = ids;
        _first = false;
        return new Result(active, started, changed);
    }

    /// <summary>ล้างความจำ (ใช้ตอนผู้ใช้ปิดฟีเจอร์แล้วเปิดใหม่ ของที่ใช้ค้างอยู่จะไม่ถูกนับเป็นเพิ่งเริ่ม)</summary>
    public void Reset() { _prev = new(StringComparer.OrdinalIgnoreCase); _first = true; }
}

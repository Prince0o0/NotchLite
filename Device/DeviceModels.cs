using System;
using System.Collections.Generic;
using System.Linq;

namespace NotchLite;

/// <summary>ตรรกะล้วน ๆ ของรอบ B (ดาวน์โหลด / USB / แบต Bluetooth) แยกไว้ให้ทดสอบได้โดยไม่ต้องมี Windows</summary>
internal static class DownloadLogic
{
    private static readonly string[] TempExts =
    {
        ".crdownload", ".part", ".partial", ".tmp", ".temp", ".download", ".opdownload", ".!ut", ".aria2", ".bc!", ".unconfirmed",
    };

    /// <summary>ไฟล์ชั่วคราวของเบราว์เซอร์/ตัวโหลด หรือไฟล์ที่ไม่ควรประกาศ</summary>
    public static bool IsTemp(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return true;
        string n = name.Trim();
        if (n.StartsWith("~$") || n.StartsWith(".")) return true;
        if (n.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) || n.Equals("thumbs.db", StringComparison.OrdinalIgnoreCase)) return true;
        string lower = n.ToLowerInvariant();
        foreach (var e in TempExts) if (lower.EndsWith(e)) return true;
        return false;
    }

    /// <summary>ย่อชื่อไฟล์ยาว ๆ โดยเก็บนามสกุลไว้</summary>
    public static string ShortName(string name, int max = 34)
    {
        if (max < 8) max = 8;
        if (name.Length <= max) return name;
        string ext = System.IO.Path.GetExtension(name);
        if (ext.Length > 8) ext = "";
        int keep = max - ext.Length - 1;
        if (keep < 3) keep = 3;
        return name.Substring(0, keep) + "…" + ext;
    }
}

/// <summary>ไฟล์ถือว่าโหลดเสร็จเมื่อขนาดไม่เปลี่ยนติดกันตามจำนวนครั้งที่กำหนด (ไม่เปิดไฟล์ ไม่ล็อกไฟล์)</summary>
internal sealed class StableGate
{
    private readonly int _need;
    private long _last = -1;
    private int _same;

    public StableGate(int needSame = 2) { _need = Math.Max(0, needSame); }

    /// <summary>ส่งขนาดล่าสุดเข้ามา คืน true เมื่อนิ่งพอแล้ว (ขนาด 0 ไม่นับว่าเสร็จ)</summary>
    public bool Update(long size)
    {
        if (size <= 0) { _last = size; _same = 0; return false; }
        if (size == _last) _same++;
        else { _last = size; _same = 0; }
        return _same >= _need;
    }
}

internal static class UsbLogic
{
    /// <summary>unitmask ของ DEV_BROADCAST_VOLUME -> ตัวอักษรไดรฟ์ (บิต 0 = A)</summary>
    public static List<char> Letters(uint mask)
    {
        var l = new List<char>();
        for (int i = 0; i < 26; i++) if ((mask & (1u << i)) != 0) l.Add((char)('A' + i));
        return l;
    }

    /// <summary>ขนาดแบบ Windows (หาร 1024) เช่น 14.5 GB</summary>
    public static string FormatSize(long bytes)
    {
        if (bytes <= 0) return "";
        string[] u = { "B", "KB", "MB", "GB", "TB" };
        double v = bytes;
        int i = 0;
        while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
        string num = v >= 100 || i == 0 ? v.ToString("0", System.Globalization.CultureInfo.InvariantCulture)
                                        : v.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        return num + " " + u[i];
    }

    /// <summary>เส้นทาง interface (\\\\?\\USB#VID_046D&PID_C077#5&2a3d#{guid}) -> instance id (USB\\VID_046D&PID_C077\\5&2A3D)</summary>
    public static string InstanceIdFromInterfacePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        string p = path.Trim();
        if (p.StartsWith("\\\\?\\") || p.StartsWith("\\\\.\\")) p = p.Substring(4);
        int g = p.LastIndexOf("#{", StringComparison.Ordinal);
        if (g > 0) p = p.Substring(0, g);
        p = p.Replace('#', '\\');
        return p.Split('\\').Length >= 3 ? p.ToUpperInvariant() : "";
    }

    /// <summary>ชื่อสำรองเมื่ออ่านชื่ออุปกรณ์ไม่ได้ เช่น "USB 046D:C077"</summary>
    public static string FallbackName(string instanceId)
    {
        string vid = "", pid = "";
        foreach (var part in (instanceId ?? "").Split('\\', '&'))
        {
            if (part.StartsWith("VID_", StringComparison.OrdinalIgnoreCase) && part.Length >= 8) vid = part.Substring(4, 4);
            else if (part.StartsWith("PID_", StringComparison.OrdinalIgnoreCase) && part.Length >= 8) pid = part.Substring(4, 4);
        }
        return vid.Length > 0 && pid.Length > 0 ? "USB " + vid.ToUpperInvariant() + ":" + pid.ToUpperInvariant() : "USB";
    }

    // ชนิดอุปกรณ์ที่ Windows รู้จักจาก "คลาส" ของอุปกรณ์ลูกในตัวเดียวกัน (เช่น เมาส์ USB มีลูกเป็นคลาส Mouse)
    private static readonly Dictionary<string, string> ClassKinds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["4D36E96F-E325-11CE-BFC1-08002BE10318"] = "mouse",
        ["4D36E96B-E325-11CE-BFC1-08002BE10318"] = "keyboard",
        ["6BDD1FC6-810F-11D0-BEC7-08002BE2092F"] = "camera",
        ["CA3E7AB9-B4C3-4AE6-8251-579EF933890F"] = "camera",
        ["4D36E96C-E325-11CE-BFC1-08002BE10318"] = "audio",
        ["C166523C-FE0C-4A94-A586-F1A80CFBBF3E"] = "audio",
        ["4D36E967-E325-11CE-BFC1-08002BE10318"] = "disk",
        ["4D36E979-E325-11CE-BFC1-08002BE10318"] = "printer",
    };

    public static string? KindFromClassGuid(Guid? g)
        => g is Guid x && ClassKinds.TryGetValue(x.ToString("D"), out var k) ? k : null;

    /// <summary>เดาชนิดจากชื่อ (ใช้เมื่อไม่มีคลาส หรือชื่ออุปกรณ์บอกชนิดอยู่แล้ว)</summary>
    public static string? KindFromName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        string n = name.ToLowerInvariant();
        if (n.Contains("mouse")) return "mouse";
        if (n.Contains("keyboard")) return "keyboard";
        if (n.Contains("webcam") || n.Contains("camera")) return "camera";
        if (n.Contains("headset") || n.Contains("headphone") || n.Contains("audio") || n.Contains("speaker") || n.Contains("microphone")) return "audio";
        if (n.Contains("game controller") || n.Contains("gamepad") || n.Contains("joystick") || n.Contains("controller")) return "gamepad";
        if (n.Contains("printer")) return "printer";
        return null;
    }

    /// <summary>"USB\\VID_248A&PID_5D2E\\xxx" -> "VID_248A&PID_5D2E" (ว่างถ้าไม่ใช่รูปแบบนี้)</summary>
    public static string VidPid(string? instanceId)
    {
        if (string.IsNullOrEmpty(instanceId)) return "";
        string u = instanceId.ToUpperInvariant();
        int v = u.IndexOf("VID_", StringComparison.Ordinal);
        if (v < 0 || u.Length < v + 8) return "";
        int p = u.IndexOf("PID_", v, StringComparison.Ordinal);
        if (p < 0 || u.Length < p + 8) return "";
        return u.Substring(v, 8) + "&" + u.Substring(p, 8);
    }

    /// <summary>คลาส PnP ที่ Windows ตั้งให้อุปกรณ์ (Win32_PnPEntity.PNPClass) -> ชนิด</summary>
    public static string? KindFromPnpClass(string? cls, string? name = null)
    {
        switch ((cls ?? "").Trim().ToLowerInvariant())
        {
            case "mouse": return "mouse";
            case "keyboard": return "keyboard";
            case "camera": case "image": return "camera";
            case "media": case "audioendpoint": return "audio";
            case "diskdrive": return "disk";
            case "printer": case "printqueue": return "printer";
            default: return KindFromName(name);   // เช่น HIDClass ที่ชื่อ "HID-compliant game controller"
        }
    }

    private static readonly string[] KindOrder = { "mouse", "keyboard", "gamepad", "camera", "audio", "printer", "disk" };

    /// <summary>เลือกชนิดที่เจาะจงที่สุดจากหลายชนิดที่เจอในตัวเดียวกัน</summary>
    public static string? PickKind(IEnumerable<string?> kinds)
    {
        var set = new HashSet<string>(kinds.Where(k => k != null)!);
        foreach (var k in KindOrder) if (set.Contains(k)) return k;
        return null;
    }

    public static string KindTitle(string? kind, bool arrived, bool thai)
    {
        string th = kind switch
        {
            "mouse" => "เมาส์", "keyboard" => "คีย์บอร์ด", "gamepad" => "จอยเกม", "camera" => "กล้อง",
            "audio" => "อุปกรณ์เสียง", "printer" => "เครื่องพิมพ์", "disk" => "ดิสก์", _ => "อุปกรณ์ USB",
        };
        string en = kind switch
        {
            "mouse" => "mouse", "keyboard" => "keyboard", "gamepad" => "game controller", "camera" => "camera",
            "audio" => "audio device", "printer" => "printer", "disk" => "disk", _ => "USB device",
        };
        return thai ? (arrived ? "เสียบ" : "ถอด") + th : (arrived ? "Connected: " : "Removed: ") + en;
    }

    /// <summary>ชื่อกลาง ๆ ที่ไม่บอกอะไร (Windows ตั้งให้อุปกรณ์ที่ไม่รายงานชื่อ)</summary>
    public static bool IsGenericName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return true;
        string n = name.Trim().ToLowerInvariant();
        return n is "usb input device" or "usb composite device" or "unknown usb device" or "usb device"
            || (n.StartsWith("usb ") && n.Length == 13 && n[8] == ':');   // ชื่อสำรองแบบ "USB 046D:C077"
    }

    /// <summary>ฮับ/โรงรวมพอร์ต ไม่ต้องแจ้ง</summary>
    public static bool IsNoise(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        string n = name.ToLowerInvariant();
        return n.Contains("root hub") || n.Contains("usb hub") || n.Contains("host controller");
    }

    public static string Describe(char letter, string? label, long size)
    {
        var parts = new List<string> { letter + ":" };
        if (!string.IsNullOrWhiteSpace(label)) parts.Add(label.Trim());
        string s = FormatSize(size);
        if (s.Length > 0) parts.Add(s);
        return string.Join(" · ", parts);
    }
}

internal sealed record BtBatteryItem(string Name, int Pct);

internal static class BtBatteryLogic
{
    /// <summary>ค่าจากคุณสมบัติ PnP (byte/int/uint ...) -> เปอร์เซ็นต์ 0-100 หรือ null ถ้าไม่ใช่ค่าที่ใช้ได้</summary>
    public static int? ToPercent(object? v)
    {
        long n;
        switch (v)
        {
            case byte b: n = b; break;
            case sbyte sb: n = sb; break;
            case short s: n = s; break;
            case ushort us: n = us; break;
            case int i: n = i; break;
            case uint ui: n = ui; break;
            case long l: n = l; break;
            case ulong ul: n = ul > long.MaxValue ? -1 : (long)ul; break;
            default: return null;
        }
        return n is >= 0 and <= 100 ? (int)n : null;
    }

    private static readonly string[] NameNoise =
    {
        "Hands-Free AG Audio", "Hands-Free AG", "Handsfree AG", "Hands-Free", "Handsfree", "AG Audio", "Avrcp Transport", "Stereo", "A2DP", "Headset",
    };

    /// <summary>ตัดท้ายชื่อที่ Windows ต่อให้แต่ละโปรไฟล์ (เช่น "GT808 Hands-Free AG") ให้เหลือชื่ออุปกรณ์จริง</summary>
    public static string CleanName(string? name)
    {
        string n = (name ?? "").Trim();
        bool again = true;
        while (again && n.Length > 0)
        {
            again = false;
            foreach (var t in NameNoise)
            {
                if (n.Length > t.Length + 1 && n.EndsWith(" " + t, StringComparison.OrdinalIgnoreCase))
                {
                    n = n.Substring(0, n.Length - t.Length - 1).TrimEnd(' ', '-', '_');
                    again = true;
                }
            }
        }
        return n;
    }

    /// <summary>รวมรายการอุปกรณ์เดียวกันที่ซ้ำ (เก็บค่าล่าสุดที่เจอ) เรียงตามชื่อ</summary>
    public static List<BtBatteryItem> Merge(IEnumerable<BtBatteryItem> items)
    {
        var d = new Dictionary<string, BtBatteryItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var it in items)
        {
            string nm = CleanName(it.Name);
            if (nm.Length == 0) continue;
            d[nm] = it with { Name = nm };
        }
        return d.Values.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public static string Summary(IReadOnlyList<BtBatteryItem> items, int maxItems = 3)
    {
        if (items.Count == 0) return "";
        var shown = items.Take(maxItems).Select(x => DownloadLogic.ShortName(x.Name, 18) + " " + x.Pct + "%");
        string s = string.Join("  ·  ", shown);
        if (items.Count > maxItems) s += "  +" + (items.Count - maxItems);
        return s;
    }
}

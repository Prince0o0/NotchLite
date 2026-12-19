using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NotchLite;

public enum ShelfKind { File, Text, Link }

/// <summary>หนึ่งรายการในที่พัก: ไฟล์/โฟลเดอร์ (Value = ที่อยู่) ข้อความ หรือลิงก์</summary>
public sealed class ShelfItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public ShelfKind Kind { get; set; } = ShelfKind.File;

    public string Value { get; set; } = "";
    public bool Pinned { get; set; }
    public DateTime Time { get; set; } = DateTime.Now;
}

/// <summary>ตรรกะล้วน ๆ ของที่พัก (ไม่แตะ WPF/ดิสก์ จึงทดสอบได้)</summary>
public static class ShelfLogic
{
    public const int MaxTextChars = 20_000;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
    };

    /// <summary>แยกว่าข้อความที่ลากมาเป็น "ลิงก์" (บรรทัดเดียว http/https ไม่มีเว้นวรรค) หรือข้อความทั่วไป คืน null ถ้าว่าง</summary>
    public static (ShelfKind Kind, string Value)? Classify(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        string t = raw.Trim();
        if (t.Length > MaxTextChars) t = t[..MaxTextChars];

        if (t.Length <= 2048 && t.IndexOfAny(new[] { ' ', '\t', '\r', '\n' }) < 0 &&
            Uri.TryCreate(t, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            return (ShelfKind.Link, t);

        return (ShelfKind.Text, t);
    }

    /// <summary>ชื่อสั้น ๆ ที่โชว์ใต้ไอคอน</summary>
    public static string Label(ShelfItem it)
    {
        switch (it.Kind)
        {
            case ShelfKind.Link:
            {
                if (!Uri.TryCreate(it.Value, UriKind.Absolute, out var u)) return it.Value;
                string host = u.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? u.Host[4..] : u.Host;
                string path = u.AbsolutePath == "/" ? "" : u.AbsolutePath;
                return host + path;
            }
            case ShelfKind.Text:
                return FirstLine(it.Value);
            default:
            {
                string p = it.Value.TrimEnd('\\', '/');
                int i = Math.Max(p.LastIndexOf('\\'), p.LastIndexOf('/'));
                string name = i >= 0 ? p[(i + 1)..] : p;
                return name.Length == 0 || name.EndsWith(':') ? it.Value : name;   // รากไดรฟ์ เช่น D:\
            }
        }
    }

    public static string FirstLine(string s)
    {
        foreach (var line in s.Split('\n'))
        {
            var t = line.Trim();
            if (t.Length > 0) return t.Length > 80 ? t[..80] : t;
        }
        return "";
    }

    /// <summary>ค้นหาแบบไม่สนตัวพิมพ์ใหญ่เล็ก แยกคำด้วยเว้นวรรค ทุกคำต้องเจอ (query ว่าง = ตรงทุกอัน)</summary>
    public static bool Matches(string? query, string? haystack)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        if (string.IsNullOrEmpty(haystack)) return false;
        foreach (var word in query.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            if (haystack.IndexOf(word, StringComparison.CurrentCultureIgnoreCase) < 0) return false;
        return true;
    }

    /// <summary>ข้อความที่ใช้ค้นหา: ชื่อ + ค่า</summary>
    public static string SearchText(ShelfItem it) => Label(it) + "\n" + it.Value;

    /// <summary>จัดลำดับ: ปักหมุดอยู่บน (ลำดับเดิมคงอยู่ในแต่ละกลุ่ม)</summary>
    public static void SortPinnedFirst(List<ShelfItem> items)
    {
        var pinned = items.FindAll(i => i.Pinned);
        var rest = items.FindAll(i => !i.Pinned);
        items.Clear();
        items.AddRange(pinned);
        items.AddRange(rest);
    }

    /// <summary>อ่าน shelf.json: รูปแบบเก่า = อาร์เรย์ของที่อยู่ไฟล์ (สตริง) รูปแบบใหม่ = อาร์เรย์ของอ็อบเจ็กต์</summary>
    public static List<ShelfItem> Parse(string json)
    {
        var list = new List<ShelfItem>();
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
        foreach (var el in doc.RootElement.EnumerateArray())
        {
            if (el.ValueKind == JsonValueKind.String)
            {
                var s = el.GetString();
                if (!string.IsNullOrWhiteSpace(s)) list.Add(new ShelfItem { Kind = ShelfKind.File, Value = s });
            }
            else if (el.ValueKind == JsonValueKind.Object)
            {
                try
                {
                    var it = el.Deserialize<ShelfItem>(JsonOpts);
                    if (it != null && !string.IsNullOrWhiteSpace(it.Value)) list.Add(it);
                }
                catch { }
            }
        }
        SortPinnedFirst(list);
        return list;
    }

    public static string Serialize(List<ShelfItem> items) => JsonSerializer.Serialize(items, JsonOpts);
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace NotchLite;

// ที่เก็บข้อมูลของแท็บเครื่องมือ: เตือนความจำ / to-do / ปุ่มลัด
// ทั้งหมดเป็นไฟล์ JSON ในโฟลเดอร์ข้อมูลของ NotchLite บนเครื่องนี้เท่านั้น เขียนแบบไฟล์ชั่วคราวแล้วสลับทับ ไม่ส่งออกไปไหน ไม่บันทึกลง log
// ไม่พึ่ง WPF (ทดสอบได้ตรง ๆ)

internal static class JsonFile
{
    private static readonly JsonSerializerOptions Opts = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
    };

    public static List<T> ReadList<T>(string path)
    {
        try
        {
            if (!File.Exists(path)) return new();
            return JsonSerializer.Deserialize<List<T>>(File.ReadAllText(path)) ?? new();
        }
        catch { return new(); }
    }

    public static bool WriteList<T>(string path, List<T> items)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(items, Opts));
            File.Move(tmp, path, overwrite: true);
            return true;
        }
        catch { return false; }
    }

    public static string NewId() => Guid.NewGuid().ToString("N")[..10];
}

// ---------------------------------------------------------------- เตือนความจำ

public sealed class ReminderItem
{
    public string Id { get; set; } = "";
    public string Text { get; set; } = "";
    public string Due { get; set; } = "";        // เวลาท้องถิ่น yyyy-MM-ddTHH:mm:ss
    public string Repeat { get; set; } = "none"; // none | daily | weekdays

    internal DateTime DueTime =>
        DateTime.TryParse(Due, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : DateTime.MaxValue;
}

/// <summary>เตือนที่ถึงเวลาแล้ว (Late = เลยเวลามานานตอนที่โปรแกรมเพิ่งเห็น เช่น เครื่องปิดอยู่)</summary>
internal sealed record ReminderFired(string Id, string Text, DateTime Due, bool Late, string Repeat);

internal sealed class ReminderStore
{
    public const int MaxItems = 50;
    private static readonly TimeSpan LateAfter = TimeSpan.FromMinutes(2);

    private readonly string _file;
    public List<ReminderItem> Items { get; private set; }

    public ReminderStore(string dir)
    {
        _file = Path.Combine(dir, "reminders.json");
        Items = JsonFile.ReadList<ReminderItem>(_file);
        Items.RemoveAll(i => string.IsNullOrEmpty(i.Id) || i.DueTime == DateTime.MaxValue);
    }

    private static string Iso(DateTime d) => d.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);

    public ReminderItem? Add(DateTime due, string text, string repeat)
    {
        if (Items.Count >= MaxItems) return null;
        text = (text ?? "").Trim();
        if (text.Length > ReminderParser.MaxText) text = text[..ReminderParser.MaxText];
        var item = new ReminderItem { Id = JsonFile.NewId(), Text = text, Due = Iso(due), Repeat = repeat is "daily" or "weekdays" ? repeat : "none" };
        Items.Add(item);
        Save();
        return item;
    }

    public bool Remove(string id)
    {
        int n = Items.RemoveAll(i => i.Id == id);
        if (n > 0) Save();
        return n > 0;
    }

    public List<ReminderItem> Sorted() => Items.OrderBy(i => i.DueTime).ToList();

    public DateTime? NextDue() => Items.Count == 0 ? null : Items.Min(i => i.DueTime);

    /// <summary>หยิบเตือนที่ถึงเวลาแล้ว: ไม่ซ้ำ = ลบทิ้ง, ซ้ำ = เลื่อนไปครั้งถัดไป</summary>
    public List<ReminderFired> TakeDue(DateTime now)
    {
        var fired = new List<ReminderFired>();
        foreach (var it in Items.Where(i => i.DueTime <= now).OrderBy(i => i.DueTime).ToList())
        {
            var due = it.DueTime;
            fired.Add(new ReminderFired(it.Id, it.Text, due, now - due > LateAfter, it.Repeat));
            var next = ReminderParser.NextOccurrence(due, it.Repeat, now);
            if (next is DateTime n) it.Due = Iso(n);
            else Items.Remove(it);
        }
        if (fired.Count > 0) Save();
        return fired;
    }

    public bool Save() => JsonFile.WriteList(_file, Items);
}

// ---------------------------------------------------------------- to-do

public sealed class TodoItem
{
    public string Id { get; set; } = "";
    public string Text { get; set; } = "";
    public bool Done { get; set; }
}

internal sealed class TodoStore
{
    public const int MaxItems = 200;
    public const int MaxText = 200;

    private readonly string _file;
    public List<TodoItem> Items { get; private set; }

    public TodoStore(string dir)
    {
        _file = Path.Combine(dir, "todo.json");
        Items = JsonFile.ReadList<TodoItem>(_file);
        Items.RemoveAll(i => string.IsNullOrEmpty(i.Id));
    }

    public TodoItem? Add(string text)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0 || Items.Count >= MaxItems) return null;
        if (text.Length > MaxText) text = text[..MaxText];
        var item = new TodoItem { Id = JsonFile.NewId(), Text = text };
        Items.Add(item);
        Save();
        return item;
    }

    public void Toggle(string id)
    {
        var it = Items.FirstOrDefault(i => i.Id == id);
        if (it == null) return;
        it.Done = !it.Done;
        Save();
    }

    public void Remove(string id)
    {
        if (Items.RemoveAll(i => i.Id == id) > 0) Save();
    }

    public int ClearDone()
    {
        int n = Items.RemoveAll(i => i.Done);
        if (n > 0) Save();
        return n;
    }

    public int OpenCount => Items.Count(i => !i.Done);

    /// <summary>ที่ยังไม่เสร็จอยู่บน แล้วตามด้วยที่เสร็จแล้ว (ลำดับเดิมในแต่ละกลุ่ม)</summary>
    public List<TodoItem> Ordered() => Items.Where(i => !i.Done).Concat(Items.Where(i => i.Done)).ToList();

    public bool Save() => JsonFile.WriteList(_file, Items);
}

// ---------------------------------------------------------------- ปุ่มลัดเปิดแอป/เว็บ/โฟลเดอร์

public sealed class LauncherItem
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Target { get; set; } = "";
    public string Kind { get; set; } = "file";   // app | file | folder | url
}

internal static class LauncherModel
{
    private static readonly string[] AppExt = { ".exe", ".lnk", ".url", ".bat", ".cmd", ".msi" };

    public static bool IsWebUrl(string s)
    {
        s = (s ?? "").Trim();
        return Uri.TryCreate(s, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps);
    }

    /// <summary>ที่อยู่เว็บ: http(s)://... ใช้ตามนั้น, "www.x.com" เติม https:// ให้ (อย่างอื่นรวมถึงชื่อไฟล์ ไม่เดา คืน null)</summary>
    public static string? NormalizeUrl(string? s)
    {
        s = (s ?? "").Trim();
        if (s.Length == 0 || s.Contains(' ') || s.Contains('\\')) return null;
        if (IsWebUrl(s)) return s;
        if (s.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
        {
            string cand = "https://" + s;
            if (Uri.TryCreate(cand, UriKind.Absolute, out var u) && u.Host.Contains('.')) return cand;
        }
        return null;
    }

    /// <summary>จัดประเภทเป้าหมาย: เว็บ / โฟลเดอร์ / แอป (.exe .lnk ...) / ไฟล์อื่น ๆ ไม่รู้จัก = null</summary>
    public static string? Classify(string target)
    {
        target = (target ?? "").Trim().Trim('"');
        if (target.Length == 0) return null;
        if (IsWebUrl(target)) return "url";
        try
        {
            if (Directory.Exists(target)) return "folder";
            if (File.Exists(target))
                return AppExt.Contains(Path.GetExtension(target), StringComparer.OrdinalIgnoreCase) ? "app" : "file";
        }
        catch { }
        return null;
    }

    public static string TitleFor(string target, string kind)
    {
        try
        {
            if (kind == "url")
            {
                var u = new Uri(target);
                string h = u.Host;
                return h.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? h[4..] : h;
            }
            string t = target.TrimEnd('\\', '/');
            string name = kind == "folder" ? Path.GetFileName(t) : Path.GetFileNameWithoutExtension(t);
            if (string.IsNullOrEmpty(name)) name = t;
            return name.Length > 40 ? name[..40] : name;
        }
        catch { return target.Length > 40 ? target[..40] : target; }
    }
}

internal sealed class LauncherStore
{
    public const int MaxItems = 24;

    private readonly string _file;
    public List<LauncherItem> Items { get; private set; }

    public LauncherStore(string dir)
    {
        _file = Path.Combine(dir, "launcher.json");
        Items = JsonFile.ReadList<LauncherItem>(_file);
        Items.RemoveAll(i => string.IsNullOrEmpty(i.Id) || string.IsNullOrEmpty(i.Target));
    }

    public enum AddResult { Added, Duplicate, Full, Unknown }

    /// <summary>ปักปุ่มลัดจากไฟล์/โฟลเดอร์/ลิงก์ที่ลากมาวางหรือพิมพ์มา</summary>
    public AddResult Add(string target)
    {
        target = (target ?? "").Trim().Trim('"');
        string? norm = LauncherModel.NormalizeUrl(target);
        string? kind = LauncherModel.Classify(norm ?? target);
        if (kind == null) return AddResult.Unknown;
        if (norm != null && kind == "url") target = norm;
        if (Items.Any(i => string.Equals(i.Target, target, StringComparison.OrdinalIgnoreCase))) return AddResult.Duplicate;
        if (Items.Count >= MaxItems) return AddResult.Full;
        Items.Add(new LauncherItem { Id = JsonFile.NewId(), Title = LauncherModel.TitleFor(target, kind), Target = target, Kind = kind });
        Save();
        return AddResult.Added;
    }

    public void Remove(string id)
    {
        if (Items.RemoveAll(i => i.Id == id) > 0) Save();
    }

    public void Clear()
    {
        if (Items.Count == 0) return;
        Items.Clear();
        Save();
    }

    public bool Save() => JsonFile.WriteList(_file, Items);
}

// ---------------------------------------------------------------- นาฬิกาโลก

internal sealed record WorldCity(string Key, string Th, string En, string WinId, string Iana);

internal static class WorldClockModel
{
    public static readonly WorldCity[] Cities =
    {
        new("bangkok", "กรุงเทพฯ", "Bangkok", "SE Asia Standard Time", "Asia/Bangkok"),
        new("tokyo", "โตเกียว", "Tokyo", "Tokyo Standard Time", "Asia/Tokyo"),
        new("seoul", "โซล", "Seoul", "Korea Standard Time", "Asia/Seoul"),
        new("shanghai", "เซี่ยงไฮ้ / ปักกิ่ง", "Shanghai / Beijing", "China Standard Time", "Asia/Shanghai"),
        new("hongkong", "ฮ่องกง", "Hong Kong", "China Standard Time", "Asia/Hong_Kong"),
        new("taipei", "ไทเป", "Taipei", "Taipei Standard Time", "Asia/Taipei"),
        new("singapore", "สิงคโปร์", "Singapore", "Singapore Standard Time", "Asia/Singapore"),
        new("manila", "มะนิลา", "Manila", "Singapore Standard Time", "Asia/Manila"),
        new("jakarta", "จาการ์ตา", "Jakarta", "SE Asia Standard Time", "Asia/Jakarta"),
        new("delhi", "นิวเดลี / มุมไบ", "New Delhi / Mumbai", "India Standard Time", "Asia/Kolkata"),
        new("dubai", "ดูไบ", "Dubai", "Arabian Standard Time", "Asia/Dubai"),
        new("moscow", "มอสโก", "Moscow", "Russian Standard Time", "Europe/Moscow"),
        new("istanbul", "อิสตันบูล", "Istanbul", "Turkey Standard Time", "Europe/Istanbul"),
        new("cairo", "ไคโร", "Cairo", "Egypt Standard Time", "Africa/Cairo"),
        new("london", "ลอนดอน", "London", "GMT Standard Time", "Europe/London"),
        new("paris", "ปารีส", "Paris", "Romance Standard Time", "Europe/Paris"),
        new("berlin", "เบอร์ลิน", "Berlin", "W. Europe Standard Time", "Europe/Berlin"),
        new("sydney", "ซิดนีย์", "Sydney", "AUS Eastern Standard Time", "Australia/Sydney"),
        new("auckland", "โอ๊คแลนด์", "Auckland", "New Zealand Standard Time", "Pacific/Auckland"),
        new("honolulu", "โฮโนลูลู", "Honolulu", "Hawaiian Standard Time", "Pacific/Honolulu"),
        new("losangeles", "ลอสแอนเจลิส", "Los Angeles", "Pacific Standard Time", "America/Los_Angeles"),
        new("denver", "เดนเวอร์", "Denver", "Mountain Standard Time", "America/Denver"),
        new("chicago", "ชิคาโก", "Chicago", "Central Standard Time", "America/Chicago"),
        new("newyork", "นิวยอร์ก", "New York", "Eastern Standard Time", "America/New_York"),
        new("toronto", "โทรอนโต", "Toronto", "Eastern Standard Time", "America/Toronto"),
        new("mexico", "เม็กซิโกซิตี", "Mexico City", "Central Standard Time (Mexico)", "America/Mexico_City"),
        new("saopaulo", "เซาเปาลู", "São Paulo", "E. South America Standard Time", "America/Sao_Paulo"),
        new("utc", "UTC", "UTC", "UTC", "UTC"),
    };

    public const int MaxSlots = 4;

    public static WorldCity? Find(string key) =>
        Cities.FirstOrDefault(c => string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>คีย์เมืองจากข้อความตั้งค่า (คั่นด้วย ,) ตัดที่ไม่รู้จัก/ซ้ำ จำกัดไม่เกิน MaxSlots</summary>
    public static List<WorldCity> Parse(string? csv)
    {
        var list = new List<WorldCity>();
        foreach (var k in (csv ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var c = Find(k);
            if (c != null && !list.Contains(c)) list.Add(c);
            if (list.Count >= MaxSlots) break;
        }
        return list;
    }

    private static readonly Dictionary<string, TimeZoneInfo?> Zones = new();

    /// <summary>เขตเวลา: ลองรหัสแบบ Windows ก่อน แล้วค่อยรหัส IANA (Windows 10/11 รับได้ทั้งสองแบบ) หาไม่เจอ = null</summary>
    public static TimeZoneInfo? Zone(WorldCity c)
    {
        if (Zones.TryGetValue(c.Key, out var z)) return z;
        z = null;
        foreach (var id in new[] { c.WinId, c.Iana })
        {
            try { z = TimeZoneInfo.FindSystemTimeZoneById(id); break; }
            catch { }
        }
        Zones[c.Key] = z;
        return z;
    }

    /// <summary>เวลาของเมืองนั้น ณ ตอนนี้ (null ถ้าไม่มีข้อมูลเขตเวลาในเครื่อง)</summary>
    public static DateTime? LocalTime(WorldCity c, DateTime utcNow)
    {
        var z = Zone(c);
        return z == null ? null : TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), z);
    }

    /// <summary>เทียบกับวันที่ของเครื่องนี้: -1 เมื่อวาน, 0 วันเดียวกัน, 1 พรุ่งนี้</summary>
    public static int DayDelta(DateTime city, DateTime here) => (int)(city.Date - here.Date).TotalDays;
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace NotchLite;

/// <summary>ปฏิทินหนึ่งแหล่ง: ไฟล์ .ics ที่นำเข้า หรือลิงก์ .ics ที่ติดตาม</summary>
internal sealed class CalSource
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "file";        // "file" | "url"
    public string? Path { get; set; }                  // ไฟล์ต้นทาง (ใช้อ่านซ้ำตอนรีเฟรช)
    public string? UrlProtected { get; set; }          // ลิงก์ที่เข้ารหัสด้วย DPAPI (ลิงก์ลับของ Google ฯลฯ ไม่เก็บเป็นข้อความเปล่า)
    public string Host { get; set; } = "";            // แสดงเฉพาะชื่อโฮสต์ (ไม่โชว์ลิงก์ลับ)
    public int ColorIdx { get; set; }
    public bool Enabled { get; set; } = true;
    public DateTime? LastFetchUtc { get; set; }
    public string? LastError { get; set; }
    public int EventCount { get; set; }
}

internal sealed class CalFile
{
    public List<CalSource> Sources { get; set; } = new();
}

/// <summary>เก็บปฏิทินในเครื่อง: calendar.json (รายการแหล่ง) + cal-&lt;id&gt;.ics (สำเนาไว้ใช้ตอนออฟไลน์)  ตรรกะอ่าน/ขยายนัดอยู่ใน CalendarModels.cs</summary>
internal sealed class CalendarStore
{
    public static readonly string[] Palette = { "#FF6B5E", "#FFB340", "#34C759", "#40C8E0", "#0A84FF", "#BF5AF2", "#FF6B9D", "#FFD60A" };
    private const long MaxBytes = 6L * 1024 * 1024;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private static readonly HttpClient Http = MakeClient();

    private readonly string _dir;
    private readonly object _lock = new();
    private CalFile _file = new();
    private readonly Dictionary<string, List<IcsEvent>> _events = new();

    public CalendarStore(string dataDir)
    {
        _dir = dataDir;
        Load();
    }

    public IReadOnlyList<CalSource> Sources => _file.Sources;
    public bool HasAny => _file.Sources.Count > 0;

    private string JsonPath => Path.Combine(_dir, "calendar.json");
    private string IcsPath(string id) => Path.Combine(_dir, "cal-" + id + ".ics");

    private static HttpClient MakeClient()
    {
        var c = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 5 }) { Timeout = TimeSpan.FromSeconds(25) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("NotchLite");
        return c;
    }

    private void Load()
    {
        try
        {
            if (File.Exists(JsonPath))
                _file = JsonSerializer.Deserialize<CalFile>(File.ReadAllText(JsonPath)) ?? new CalFile();
        }
        catch { _file = new CalFile(); }
        foreach (var s in _file.Sources) LoadEvents(s.Id);
    }

    private void LoadEvents(string id)
    {
        try
        {
            string p = IcsPath(id);
            _events[id] = File.Exists(p) ? IcsParser.Parse(File.ReadAllText(p)) : new List<IcsEvent>();
        }
        catch { _events[id] = new List<IcsEvent>(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(_dir);
            string tmp = JsonPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_file, Json));
            File.Move(tmp, JsonPath, overwrite: true);
        }
        catch { }
    }

    private int NextColor() => Enumerable.Range(0, Palette.Length)
        .OrderBy(i => _file.Sources.Count(s => s.ColorIdx == i)).ThenBy(i => i).First();

    // ---------------------------------------------------------------- เพิ่ม / ลบ / เปิดปิด
    /// <summary>ข้อความที่ผู้ใช้วาง: ลิงก์ (http/https/webcal) หรือพาธไฟล์ .ics</summary>
    public static bool LooksLikeUrl(string t)
    {
        t = t.Trim();
        return t.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || t.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase) || t.StartsWith("webcals://", StringComparison.OrdinalIgnoreCase);
    }

    public static string? NormalizeUrl(string t)
    {
        t = t.Trim().Trim('"');
        if (t.StartsWith("webcals://", StringComparison.OrdinalIgnoreCase)) t = "https://" + t.Substring(10);
        else if (t.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)) t = "https://" + t.Substring(9);
        return Uri.TryCreate(t, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp) ? u.AbsoluteUri : null;
    }

    /// <summary>นำเข้าไฟล์ .ics (โยน InvalidDataException ถ้าไม่ใช่ปฏิทิน/ไม่มีนัด) คืนแหล่งที่เพิ่ม</summary>
    public CalSource AddFile(string path)
    {
        path = path.Trim().Trim('"');
        var fi = new FileInfo(path);
        if (!fi.Exists) throw new FileNotFoundException(path);
        if (fi.Length > MaxBytes) throw new InvalidDataException("big");
        string text = File.ReadAllText(path);
        var evs = IcsParser.Parse(text);
        if (evs.Count == 0) throw new InvalidDataException("empty");

        // ไฟล์เดิมที่เคยนำเข้า: อัปเดตแทนเพิ่มซ้ำ
        var existing = _file.Sources.FirstOrDefault(s => s.Kind == "file" && string.Equals(s.Path, fi.FullName, StringComparison.OrdinalIgnoreCase));
        var src = existing ?? new CalSource
        {
            Id = Guid.NewGuid().ToString("N").Substring(0, 10), Kind = "file", Path = fi.FullName, ColorIdx = NextColor(),
        };
        string nm = IcsParser.CalendarName(text);
        src.Name = nm.Length > 0 ? nm : System.IO.Path.GetFileNameWithoutExtension(fi.Name);
        src.EventCount = evs.Count; src.LastFetchUtc = DateTime.UtcNow; src.LastError = null;
        Directory.CreateDirectory(_dir);
        File.WriteAllText(IcsPath(src.Id), text);
        lock (_lock) { _events[src.Id] = evs; if (existing == null) _file.Sources.Add(src); }
        Save();
        return src;
    }

    /// <summary>ติดตามลิงก์ .ics (ดึงครั้งแรกทันที) โยน InvalidDataException/HttpRequestException ถ้าดึงไม่ได้</summary>
    public async Task<CalSource> AddUrlAsync(string url, CancellationToken ct = default)
    {
        string? norm = NormalizeUrl(url);
        if (norm == null) throw new InvalidDataException("url");
        string text = await FetchAsync(norm, ct).ConfigureAwait(false);
        var evs = IcsParser.Parse(text);
        if (evs.Count == 0) throw new InvalidDataException("empty");

        var uri = new Uri(norm);
        var src = new CalSource
        {
            Id = Guid.NewGuid().ToString("N").Substring(0, 10), Kind = "url", ColorIdx = NextColor(),
            UrlProtected = Dpapi.Protect(norm), Host = uri.Host, EventCount = evs.Count, LastFetchUtc = DateTime.UtcNow,
        };
        if (src.UrlProtected == null) throw new InvalidDataException("protect");   // เข้ารหัสไม่ได้ = ไม่ยอมเก็บลิงก์เป็นข้อความเปล่า
        string nm = IcsParser.CalendarName(text);
        src.Name = nm.Length > 0 ? nm : uri.Host;
        Directory.CreateDirectory(_dir);
        File.WriteAllText(IcsPath(src.Id), text);
        lock (_lock) { _events[src.Id] = evs; _file.Sources.Add(src); }
        Save();
        return src;
    }

    /// <summary>ดึง/อ่านแหล่งนี้ใหม่ (ไฟล์ = อ่านจากพาธเดิม, ลิงก์ = ดึงจากเน็ต) คืนข้อความ error หรือ null ถ้าสำเร็จ</summary>
    public async Task<string?> RefreshAsync(CalSource s, CancellationToken ct = default)
    {
        try
        {
            string text;
            if (s.Kind == "url")
            {
                string? url = Dpapi.Unprotect(s.UrlProtected);
                if (url == null) throw new InvalidDataException("decrypt");
                text = await FetchAsync(url, ct).ConfigureAwait(false);
            }
            else
            {
                if (s.Path == null || !File.Exists(s.Path)) throw new FileNotFoundException(s.Path);
                if (new FileInfo(s.Path).Length > MaxBytes) throw new InvalidDataException("big");
                text = File.ReadAllText(s.Path);
            }
            var evs = IcsParser.Parse(text);
            if (evs.Count == 0) throw new InvalidDataException("empty");
            Directory.CreateDirectory(_dir);
            File.WriteAllText(IcsPath(s.Id), text);
            lock (_lock) _events[s.Id] = evs;
            s.EventCount = evs.Count; s.LastFetchUtc = DateTime.UtcNow; s.LastError = null;
            Save();
            return null;
        }
        catch (Exception ex)
        {
            s.LastError = Describe(ex);
            Save();
            return s.LastError;
        }
    }

    public static string Describe(Exception ex) => ex switch
    {
        OperationCanceledException or TaskCanceledException => "timeout",
        HttpRequestException h => h.StatusCode != null ? "HTTP " + (int)h.StatusCode : "network",
        FileNotFoundException => "file missing",
        InvalidDataException i => i.Message,
        _ => ex.GetType().Name,
    };

    private static async Task<string> FetchAsync(string url, CancellationToken ct)
    {
        using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        if (resp.Content.Headers.ContentLength is long n && n > MaxBytes) throw new InvalidDataException("big");
        await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buf = new byte[16 * 1024]; int r;
        while ((r = await stream.ReadAsync(buf, 0, buf.Length, ct).ConfigureAwait(false)) > 0)
        {
            ms.Write(buf, 0, r);
            if (ms.Length > MaxBytes) throw new InvalidDataException("big");
        }
        return System.Text.Encoding.UTF8.GetString(ms.ToArray());
    }

    public void Remove(string id)
    {
        lock (_lock) { _file.Sources.RemoveAll(s => s.Id == id); _events.Remove(id); }
        try { File.Delete(IcsPath(id)); } catch { }
        Save();
    }

    public void SetEnabled(string id, bool on)
    {
        var s = _file.Sources.FirstOrDefault(x => x.Id == id);
        if (s == null) return;
        s.Enabled = on;
        Save();
    }

    public void Rename(string id, string name)
    {
        var s = _file.Sources.FirstOrDefault(x => x.Id == id);
        if (s == null || string.IsNullOrWhiteSpace(name)) return;
        s.Name = name.Trim();
        Save();
    }

    public void CycleColor(string id)
    {
        var s = _file.Sources.FirstOrDefault(x => x.Id == id);
        if (s == null) return;
        s.ColorIdx = (s.ColorIdx + 1) % Palette.Length;
        Save();
    }

    // ---------------------------------------------------------------- อ่านนัด
    /// <summary>นัดทั้งหมดของแหล่งที่เปิดอยู่ในช่วง [from, to) เวลาท้องถิ่น</summary>
    public List<CalOccurrence> Occurrences(DateTime from, DateTime to)
    {
        var res = new List<CalOccurrence>();
        List<(string Id, List<IcsEvent> Ev)> snap;
        lock (_lock)
            snap = _file.Sources.Where(s => s.Enabled && _events.ContainsKey(s.Id)).Select(s => (s.Id, _events[s.Id])).ToList();
        foreach (var (id, ev) in snap)
        {
            try { res.AddRange(IcsExpander.Occurrences(ev, from, to, id, TimeZoneInfo.Local)); }
            catch { /* ปฏิทินเสียหนึ่งไฟล์ไม่ควรทำให้ทั้งหน้าล่ม */ }
        }
        res.Sort((a, b) => a.Start != b.Start ? a.Start.CompareTo(b.Start) : string.CompareOrdinal(a.Title, b.Title));
        return res;
    }

    public CalSource? Find(string id) => _file.Sources.FirstOrDefault(s => s.Id == id);
}

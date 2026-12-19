using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Data.Sqlite;

namespace NotchLite;

/// <summary>แจ้งเตือน (toast) หนึ่งรายการที่อ่านจากฐานข้อมูลแจ้งเตือนของ Windows</summary>
internal sealed record WpnToast(
    long Order,            // ลำดับในตาราง (ใช้ตามว่าอ่านถึงไหนแล้ว)
    string AppId,          // รหัสแอป (PrimaryId)
    string Title,
    string Body,
    string Attribution,    // ข้อความ attribution เช่นเว็บที่ส่ง (ถ้ามี)
    string? ImageSrc,      // ภาพโลโก้แอปใน toast (ถ้ามีเป็นไฟล์ในเครื่อง)
    DateTime ArrivalUtc,
    long ArrivalRaw = 0);   // ค่า ArrivalTime ดิบ (FILETIME) ไว้เลื่อนจุดอ่าน

/// <summary>
/// อ่านแจ้งเตือนจาก %LocalAppData%\Microsoft\Windows\Notifications\wpndatabase.db (SQLite, โหมด WAL)
/// - อ่านอย่างเดียว ไม่เขียนอะไรลงฐานข้อมูลของ Windows
/// - เปิดแบบอ่านอย่างเดียวตรง ๆ ก่อน ถ้าไม่ได้ (ล็อก/สิทธิ์) ค่อยคัดลอกไฟล์ไปอ่านที่สำเนา
/// - ตรวจโครงสร้างตารางด้วย PRAGMA ก่อนใช้ ถ้าโครงสร้างต่างจากที่คาดจะบอกสาเหตุแทนที่จะพัง
/// - ไม่ส่งข้อมูลไปที่ไหนเลย และไม่เก็บเนื้อหาแจ้งเตือนลงดิสก์ (สำเนาชั่วคราวลบทิ้งทุกครั้งที่อ่านเสร็จ)
/// ไม่แตะ WPF เลย จึงทดสอบแยกได้
/// </summary>
internal sealed class WpnReader
{
    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Microsoft", "Windows", "Notifications", "wpndatabase.db");

    private readonly string _path;
    private readonly string _cacheDir;
    private long _last;       // เลข rowid ล่าสุดที่อ่านถึง
    private long _lastArr;     // ArrivalTime ล่าสุดของ toast ที่อ่านถึง (กัน Windows เอาเลขแถวเดิมกลับมาใช้)
    private long _scanOrd, _scanArr;   // ค่าสูงสุดของแถวที่เพิ่งสแกน (รวมแถวที่อ่านข้อความไม่ได้)

    /// <summary>จำนวนแถวที่อ่านข้อความไม่ได้ (รูปแบบ toast แปลก) นับสะสม</summary>
    public long ParseFailed { get; private set; }
    public long Cursor => _last;
    private int _liveFail;
    private bool _useCopy;
    private DateTime _lastCopyUtc = DateTime.MinValue;
    private string _stamp = "";

    private string _toastFilter = "";
    private string _arrivalExpr = "0";
    private string _handlerKey = "RecordId";

    public bool Ready { get; private set; }
    public string Mode => _useCopy ? "copy" : "live";
    public string SchemaInfo { get; private set; } = "";
    public string? LastError { get; private set; }

    public WpnReader(string? path = null, string? cacheDir = null)
    {
        _path = path ?? DefaultPath;
        _cacheDir = cacheDir ?? Path.Combine(Path.GetTempPath(), "NotchLite-wpn");
    }

    public bool DatabaseExists => File.Exists(_path);

    /// <summary>บังคับใช้โหมดสำเนา (ไว้ทดสอบ/ไว้ใช้เมื่ออ่านตรงไม่ได้)</summary>
    public void ForceCopyMode() => _useCopy = true;

    // ---------- API ----------

    /// <summary>ตรวจโครงสร้างตาราง ตั้งจุดเริ่มอ่าน (ข้ามของเก่า) และคืนแจ้งเตือนล่าสุดไม่เกิน backlog รายการไว้ใช้สร้างรายชื่อแอป</summary>
    public IReadOnlyList<WpnToast> Init(int backlog = 200)
    {
        Ready = false;
        LastError = null;
        if (!File.Exists(_path))
        {
            LastError = Loc.T("ไม่พบไฟล์ wpndatabase.db (Windows ยังไม่เคยเก็บแจ้งเตือน หรือปิดแจ้งเตือนทั้งระบบ)", "wpndatabase.db not found (Windows has not stored notifications yet, or notifications are off system-wide)");
            return Array.Empty<WpnToast>();
        }

        try
        {
            var (max, maxArr, recent) = Run(c =>
            {
                Discover(c);
                long m = Scalar(c, "SELECT COALESCE(MAX(rowid),0) FROM Notification");
                long a = 0;
                if (_arrivalExpr != "0")
                {
                    try { a = Scalar(c, $"SELECT COALESCE(MAX(n.ArrivalTime),0) FROM Notification n WHERE 1=1{_toastFilter}"); }
                    catch { a = 0; }
                }
                var list = Query(c, Select("1=1", "DESC", backlog), -1, 0, false);
                list.Reverse();
                return (m, a, list);
            });
            _last = max;
            _lastArr = maxArr;
            Ready = true;
            return recent;
        }
        catch (Exception ex)
        {
            LastError = Short(ex);
            return Array.Empty<WpnToast>();
        }
    }

    /// <summary>แจ้งเตือนที่เพิ่มเข้ามาหลังครั้งก่อน (เรียงเก่า -> ใหม่) ถ้าอ่านพลาดจะคืนว่างแล้วลองใหม่รอบหน้า</summary>
    public IReadOnlyList<WpnToast> Poll()
    {
        if (!Ready)
        {
            Init(0);   // รอบแรก/หลังพลาด: ตั้งจุดเริ่มอ่านก่อน (ไม่ปล่อยของเก่าออกมาเป็นของใหม่)
            return Array.Empty<WpnToast>();
        }
        try
        {
            if (_useCopy && !CopyDue()) return Array.Empty<WpnToast>();
            // อ่านแถวที่ "เลขแถวใหม่กว่า" หรือ "เวลามาถึงใหม่กว่า" จุดที่อ่านถึง
            // (Windows ลบแถวแล้วใช้เลขแถวเดิมซ้ำได้ ถ้าดูแค่เลขแถว แจ้งเตือนใหม่จะถูกข้าม)
            string where = _arrivalExpr != "0"
                ? "(n.rowid > $last OR n.ArrivalTime > $lastArr)"
                : "n.rowid > $last";
            var list = Run(c => Query(c, Select(where, "ASC", 200), _last, _lastArr, true));
            LastError = null;
            _last = Math.Max(_last, _scanOrd);
            _lastArr = Math.Max(_lastArr, _scanArr);
            return list;
        }
        catch (Exception ex)
        {
            LastError = Short(ex);
            return Array.Empty<WpnToast>();
        }
    }

    /// <summary>สรุปตัวเลขในฐานข้อมูล (ไม่มีเนื้อหา) ไว้โชว์ในหน้าตรวจสอบ ว่างถ้าอ่านไม่ได้ ควรเรียกจากเธรดเดียวกับ Poll</summary>
    public string Stats()
    {
        if (!Ready || _useCopy) return "";
        try
        {
            return Run(c =>
            {
                long cnt = Scalar(c, $"SELECT COUNT(*) FROM Notification n WHERE 1=1{_toastFilter}");
                long mxToast = Scalar(c, $"SELECT COALESCE(MAX(n.rowid),0) FROM Notification n WHERE 1=1{_toastFilter}");
                long mxAll = Scalar(c, "SELECT COALESCE(MAX(rowid),0) FROM Notification");
                return Loc.T($"toast {cnt} รายการ · แถว toast ล่าสุด #{mxToast} · แถวล่าสุดทุกชนิด #{mxAll} · จุดอ่าน #{_last}", $"toast {cnt} items · latest toast row #{mxToast} · latest row of any kind #{mxAll} · read position #{_last}");
            });
        }
        catch { return ""; }
    }

    /// <summary>จำนวนรายการในตารางตอนนี้ (ไว้โชว์ในหน้าตรวจสอบ) -1 = อ่านไม่ได้</summary>
    public long CountToasts()
    {
        try { return Run(c => Scalar(c, "SELECT COUNT(*) FROM Notification")); }
        catch { return -1; }
    }

    // ---------- เชื่อมต่อ ----------

    private T Run<T>(Func<SqliteConnection, T> work)
    {
        string? liveMsg = null;
        if (!_useCopy)
        {
            try
            {
                var r = RunLive(work);
                _liveFail = 0;
                return r;
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
            {
                liveMsg = ex.Message;
                if (++_liveFail >= 3) _useCopy = true;
            }
        }

        try { return RunCopy(work); }
        catch (Exception ex) when (liveMsg != null)
        {
            throw new InvalidOperationException(Loc.T($"อ่านตรง: {liveMsg} | อ่านสำเนา: {ex.Message}", $"direct read: {liveMsg} | copy read: {ex.Message}"), ex);
        }
    }

    private T RunLive<T>(Func<SqliteConnection, T> work)
    {
        var cs = new SqliteConnectionStringBuilder
        {
            DataSource = _path,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString();
        using var conn = new SqliteConnection(cs);
        conn.Open();
        return work(conn);
    }

    // โหมดสำเนา: คัดลอก db แล้วตามด้วย -wal (ลำดับนี้ปลอดภัยกว่า) ไปอ่านที่สำเนา เสร็จแล้วลบทิ้งทันที
    private T RunCopy<T>(Func<SqliteConnection, T> work)
    {
        Directory.CreateDirectory(_cacheDir);
        string copy = Path.Combine(_cacheDir, "wpn.db");
        CleanCopy(copy);
        try
        {
            CopyShared(_path, copy);
            if (File.Exists(_path + "-wal")) CopyShared(_path + "-wal", copy + "-wal");
            _lastCopyUtc = DateTime.UtcNow;
            _stamp = Stamp();

            var cs = new SqliteConnectionStringBuilder
            {
                DataSource = copy,
                Mode = SqliteOpenMode.ReadWrite,   // ต้องเขียนได้เพื่อกู้ WAL ที่สำเนา (เป็นไฟล์ของเราเอง)
                Pooling = false,
            }.ToString();
            using var conn = new SqliteConnection(cs);
            conn.Open();
            return work(conn);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            CleanCopy(copy);
        }
    }

    // โหมดสำเนาไม่ควรคัดลอกถี่ ๆ (เปลืองดิสก์): คัดลอกเมื่อไฟล์เปลี่ยนและห่างจากครั้งก่อน >= 6 วินาที หรือครบ 24 วินาที
    private bool CopyDue()
    {
        double age = (DateTime.UtcNow - _lastCopyUtc).TotalSeconds;
        if (age < 6) return false;
        if (age >= 24) return true;
        return Stamp() != _stamp;
    }

    private string Stamp()
    {
        try
        {
            var a = new FileInfo(_path);
            var b = new FileInfo(_path + "-wal");
            return $"{(a.Exists ? a.Length : -1)}|{(a.Exists ? a.LastWriteTimeUtc.Ticks : 0)}|{(b.Exists ? b.Length : -1)}|{(b.Exists ? b.LastWriteTimeUtc.Ticks : 0)}";
        }
        catch { return ""; }
    }

    private static void CopyShared(string src, string dst)
    {
        using var i = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var o = new FileStream(dst, FileMode.Create, FileAccess.Write, FileShare.None);
        i.CopyTo(o);
    }

    private static void CleanCopy(string copy)
    {
        foreach (var f in new[] { copy, copy + "-wal", copy + "-shm", copy + "-journal" })
        {
            try { if (File.Exists(f)) File.Delete(f); } catch { }
        }
    }

    // ---------- โครงสร้างตาราง + คำสั่ง ----------

    private void Discover(SqliteConnection c)
    {
        var notif = Columns(c, "Notification");
        var handler = Columns(c, "NotificationHandler");
        SchemaInfo = $"Notification({string.Join(",", notif)}) NotificationHandler({string.Join(",", handler)})";

        if (notif.Count == 0) throw new InvalidOperationException(Loc.T("ไม่พบตาราง Notification (โครงสร้างฐานข้อมูลของ Windows เปลี่ยนไป)", "Notification table not found (Windows changed the database layout)"));
        if (!Has(notif, "Payload") || !Has(notif, "HandlerId"))
            throw new InvalidOperationException(Loc.T("ตาราง Notification ไม่มีคอลัมน์ Payload/HandlerId (โครงสร้างเปลี่ยนไป)", "The Notification table has no Payload/HandlerId column (layout changed)"));

        _toastFilter = Has(notif, "Type") ? " AND n.Type = 'toast' COLLATE NOCASE" : "";
        _arrivalExpr = Has(notif, "ArrivalTime") ? "n.ArrivalTime" : "0";
        _handlerKey = Has(handler, "RecordId") ? "RecordId" : "rowid";
        if (!Has(handler, "PrimaryId"))
            throw new InvalidOperationException(Loc.T("ตาราง NotificationHandler ไม่มีคอลัมน์ PrimaryId (โครงสร้างเปลี่ยนไป)", "The NotificationHandler table has no PrimaryId column (layout changed)"));
    }

    private static bool Has(List<string> cols, string name) =>
        cols.Any(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase));

    private static List<string> Columns(SqliteConnection c, string table)
    {
        var list = new List<string>();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info('{table}')";
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(r.GetString(1));
        return list;
    }

    private string Select(string where, string order, int limit) =>
        $"SELECT n.rowid, h.PrimaryId, n.Payload, {_arrivalExpr} " +
        $"FROM Notification n LEFT JOIN NotificationHandler h ON n.HandlerId = h.{_handlerKey} " +
        $"WHERE {where}{_toastFilter} ORDER BY n.rowid {order} LIMIT {Math.Max(limit, 1)}";

    private static long Scalar(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.CommandTimeout = 5;
        var v = cmd.ExecuteScalar();
        return v == null || v is DBNull ? 0 : Convert.ToInt64(v);
    }

    private List<WpnToast> Query(SqliteConnection c, string sql, long last, long lastArr, bool bindCursor)
    {
        var list = new List<WpnToast>();
        _scanOrd = 0;
        _scanArr = 0;
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.CommandTimeout = 5;
        if (bindCursor)
        {
            cmd.Parameters.AddWithValue("$last", last);
            if (sql.Contains("$lastArr")) cmd.Parameters.AddWithValue("$lastArr", lastArr);
        }
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            long ord = r.GetInt64(0);
            string app = r.IsDBNull(1) ? "" : r.GetString(1);
            object payload = r.IsDBNull(2) ? Array.Empty<byte>() : r.GetValue(2);
            long arr = r.IsDBNull(3) ? 0 : ToLongOrZero(r.GetValue(3));

            // เลื่อนจุดอ่านตามทุกแถวที่สแกน แม้ข้อความอ่านไม่ได้ (ไม่งั้นแถวนั้นจะถูกอ่านซ้ำทุกรอบ)
            if (ord > _scanOrd) _scanOrd = ord;
            if (arr > _scanArr) _scanArr = arr;

            if (!ToastXml.TryParse(payload, out var title, out var body, out var attr, out var image))
            {
                ParseFailed++;
                continue;
            }
            list.Add(new WpnToast(ord, app, title, body, attr, image, FileTimeToUtc(arr), arr));
        }
        return list;
    }

    private static long ToLongOrZero(object v)
    {
        try { return Convert.ToInt64(v); } catch { return 0; }
    }

    private static DateTime FileTimeToUtc(long ft)
    {
        try { if (ft > 0) return DateTime.FromFileTimeUtc(ft); } catch { }
        return DateTime.UtcNow;
    }

    private static string Short(Exception ex)
    {
        string m = ex.Message.Replace('\r', ' ').Replace('\n', ' ');
        return m.Length > 220 ? m[..220] : m;
    }
}

/// <summary>อ่านข้อความออกจาก XML ของ toast (ToastGeneric และแบบเก่า ToastText0x)</summary>
internal static class ToastXml
{
    public static bool TryParse(object payload, out string title, out string body, out string attribution, out string? image)
    {
        title = body = attribution = "";
        image = null;

        string xml = payload switch
        {
            byte[] b => Decode(b),
            string s => s,
            _ => "",
        };
        xml = xml.Trim('\0', ' ', '\r', '\n', '\t', '\uFEFF');
        if (xml.Length == 0 || !xml.Contains("<toast", StringComparison.OrdinalIgnoreCase)) return false;

        var texts = new List<string>();
        var attrs = new List<string>();
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, CheckCharacters = false };
            using var sr = new StringReader(xml);
            using var xr = XmlReader.Create(sr, settings);
            var doc = XDocument.Load(xr);

            var binding = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "binding" && e.Descendants().Any(d => d.Name.LocalName == "text"))
                          ?? doc.Root;
            if (binding != null)
            {
                foreach (var t in binding.Descendants().Where(e => e.Name.LocalName == "text"))
                {
                    string v = Clean(t.Value);
                    if (v.Length == 0) continue;
                    if (string.Equals((string?)t.Attribute("placement"), "attribution", StringComparison.OrdinalIgnoreCase)) attrs.Add(v);
                    else texts.Add(v);
                }
                var img = binding.Descendants().FirstOrDefault(e =>
                    e.Name.LocalName == "image" &&
                    string.Equals((string?)e.Attribute("placement"), "appLogoOverride", StringComparison.OrdinalIgnoreCase));
                image = LocalImage((string?)img?.Attribute("src"));
            }
        }
        catch
        {
            // XML เพี้ยน (อักขระแปลก ๆ): ดึงข้อความด้วย regex แทน
            foreach (Match m in Regex.Matches(xml, @"<text(?<a>[^>]*)>(?<v>.*?)</text>", RegexOptions.Singleline | RegexOptions.IgnoreCase))
            {
                string v = Clean(WebUtility.HtmlDecode(Regex.Replace(m.Groups["v"].Value, "<[^>]+>", "")));
                if (v.Length == 0) continue;
                if (m.Groups["a"].Value.Contains("attribution", StringComparison.OrdinalIgnoreCase)) attrs.Add(v);
                else texts.Add(v);
            }
        }

        if (texts.Count == 0 && attrs.Count == 0) return false;
        title = texts.Count > 0 ? texts[0] : "";
        body = texts.Count > 1 ? string.Join(" ", texts.Skip(1)) : "";
        attribution = string.Join(" ", attrs);
        return true;
    }

    private static string Clean(string s) => Regex.Replace(s, @"\s+", " ").Trim();

    /// <summary>รับเฉพาะรูปที่เป็นไฟล์ในเครื่อง (ไม่โหลดอะไรจากเน็ต)</summary>
    private static string? LocalImage(string? src)
    {
        if (string.IsNullOrWhiteSpace(src)) return null;
        try
        {
            string p = src.Trim();
            if (p.StartsWith("file:///", StringComparison.OrdinalIgnoreCase)) p = new Uri(p).LocalPath;
            if (!Path.IsPathRooted(p)) return null;
            return File.Exists(p) ? p : null;
        }
        catch { return null; }
    }

    private static string Decode(byte[] b)
    {
        if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) return Encoding.Unicode.GetString(b, 2, b.Length - 2);
        if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(b, 2, b.Length - 2);
        if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) return Encoding.UTF8.GetString(b, 3, b.Length - 3);
        if (b.Length >= 4 && b[1] == 0 && b[3] == 0 && b[0] != 0) return Encoding.Unicode.GetString(b);   // UTF-16LE ไม่มี BOM
        return Encoding.UTF8.GetString(b);
    }
}

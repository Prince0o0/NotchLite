using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace NotchLite;

// ตรรกะล้วน ๆ ของปฏิทิน: อ่านไฟล์ .ics (iCalendar) + ขยายรายการที่ซ้ำ (RRULE) เป็นนัดในช่วงที่ขอ
// ไม่พึ่ง WPF/เน็ต ทดสอบได้ตรง ๆ  ครอบคลุมที่ Google/Outlook/Apple ส่งออกจริง: ทั้งวัน, UTC, TZID, DURATION,
// RRULE (DAILY/WEEKLY/MONTHLY/YEARLY + INTERVAL/COUNT/UNTIL/BYDAY/BYMONTHDAY/BYMONTH/BYSETPOS), EXDATE, RECURRENCE-ID, STATUS:CANCELLED

/// <summary>นัดหนึ่งรายการตามที่อยู่ในไฟล์ (ยังไม่ขยายการซ้ำ) เวลาเป็น "เวลาบนนาฬิกา" ของโซนเวลานัดนั้นเอง</summary>
internal sealed class IcsEvent
{
    public string Uid = "";
    public string Summary = "";
    public string Location = "";
    public DateTime Start;              // เวลาบนนาฬิกา (Kind = Unspecified) ของโซน Zone; ถ้าทั้งวัน = วันที่ 00:00
    public TimeZoneInfo? Zone;          // null = เวลาลอย (ใช้โซนของเครื่อง)
    public bool AllDay;
    public TimeSpan Duration;
    public RRule? Rule;
    public List<DateTime> ExDatesUtc = new();   // วันที่ยกเว้น เก็บเป็น UTC เทียบกับเวลาเริ่มของแต่ละรอบ (ทั้งวันเก็บเป็นวันที่ 00:00)
    public List<DateTime> RDates = new();       // รอบที่เพิ่มเอง (เวลาบนนาฬิกาเดียวกับ Start)
    public DateTime? RecurrenceIdUtc;           // นัดนี้เป็นตัวแทนของรอบเดิมที่เวลานี้ (ทั้งวัน = วันที่ 00:00)
    public bool Cancelled;
}

internal sealed class RRule
{
    public string Freq = "";            // DAILY | WEEKLY | MONTHLY | YEARLY
    public int Interval = 1;
    public int? Count;
    public DateTime? UntilUtc;          // เทียบแบบ UTC (ทั้งวัน = สิ้นวันนั้น)
    public List<(int Ord, DayOfWeek Day)> ByDay = new();
    public List<int> ByMonthDay = new();
    public List<int> ByMonth = new();
    public List<int> BySetPos = new();
    public DayOfWeek WeekStart = DayOfWeek.Monday;
}

/// <summary>นัดหนึ่งรอบหลังขยายแล้ว เวลาเป็นเวลาท้องถิ่นของเครื่อง (ทั้งวัน: Start = 00:00 ของวันแรก, End = 00:00 ของวันถัดจากวันสุดท้าย)</summary>
internal sealed record CalOccurrence(string Title, DateTime Start, DateTime End, bool AllDay, string Location, string SourceId)
{
    /// <summary>วันสุดท้ายที่นัดนี้ครอบคลุม (นับวัน; นัดที่จบเที่ยงคืนพอดีไม่นับวันถัดไป)</summary>
    public DateTime LastDay => (End > Start ? End.AddTicks(-1) : Start).Date;
}

internal static class IcsParser
{
    // ---------- อ่านบรรทัด ----------
    private sealed class Line
    {
        public string Name = "";
        public Dictionary<string, string> Params = new(StringComparer.OrdinalIgnoreCase);
        public string Value = "";
    }

    private static List<string> Unfold(string text)
    {
        var res = new List<string>();
        var sb = new StringBuilder();
        bool any = false;
        foreach (var raw in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            if (raw.Length > 0 && (raw[0] == ' ' || raw[0] == '\t') && any) { sb.Append(raw, 1, raw.Length - 1); continue; }
            if (any) res.Add(sb.ToString());
            sb.Clear();
            sb.Append(raw);
            any = true;
        }
        if (any) res.Add(sb.ToString());
        return res;
    }

    private static Line? ParseLine(string s)
    {
        if (s.Length == 0) return null;
        // หา ':' ตัวแรกที่ไม่อยู่ในเครื่องหมายคำพูด
        bool q = false; int colon = -1;
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '"') q = !q;
            else if (s[i] == ':' && !q) { colon = i; break; }
        }
        if (colon <= 0) return null;
        string head = s.Substring(0, colon);
        var l = new Line { Value = s.Substring(colon + 1) };

        var parts = new List<string>();
        var cur = new StringBuilder(); q = false;
        foreach (char c in head)
        {
            if (c == '"') { q = !q; cur.Append(c); }
            else if (c == ';' && !q) { parts.Add(cur.ToString()); cur.Clear(); }
            else cur.Append(c);
        }
        parts.Add(cur.ToString());
        l.Name = parts[0].Trim().ToUpperInvariant();
        for (int i = 1; i < parts.Count; i++)
        {
            int eq = parts[i].IndexOf('=');
            if (eq <= 0) continue;
            l.Params[parts[i].Substring(0, eq).Trim()] = parts[i].Substring(eq + 1).Trim().Trim('"');
        }
        return l;
    }

    /// <summary>ชื่อปฏิทินจาก X-WR-CALNAME (ไม่มี = ว่าง)</summary>
    public static string CalendarName(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        foreach (var l in Unfold(text))
        {
            if (!l.StartsWith("X-WR-CALNAME", StringComparison.OrdinalIgnoreCase)) continue;
            var pl = ParseLine(l);
            if (pl != null && pl.Name == "X-WR-CALNAME") return Unescape(pl.Value).Trim();
        }
        return "";
    }

    public static string Unescape(string s)
    {
        if (s.IndexOf('\\') < 0) return s;
        var sb = new StringBuilder();
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '\\' && i + 1 < s.Length)
            {
                char n = s[++i];
                sb.Append(n == 'n' || n == 'N' ? '\n' : n);
            }
            else sb.Append(s[i]);
        }
        return sb.ToString();
    }

    // ---------- วันเวลา ----------
    /// <summary>ผลอ่านวันเวลา: เวลาบนนาฬิกา + โซน (null = ลอย) + ทั้งวันไหม</summary>
    private readonly record struct Dt(DateTime Wall, TimeZoneInfo? Zone, bool DateOnly, bool Ok);

    private static Dt ParseDt(string value, Dictionary<string, string> prm, Dictionary<string, TimeZoneInfo> vtz)
    {
        string v = value.Trim();
        bool dateOnly = prm.TryGetValue("VALUE", out var vt) && vt.Equals("DATE", StringComparison.OrdinalIgnoreCase) || v.Length == 8;
        if (dateOnly)
        {
            return DateTime.TryParseExact(v.Length >= 8 ? v.Substring(0, 8) : v, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                ? new Dt(d, null, true, true) : default;
        }
        bool utc = v.EndsWith("Z", StringComparison.OrdinalIgnoreCase);
        if (utc) v = v.Substring(0, v.Length - 1);
        if (!DateTime.TryParseExact(v, "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)
            && !DateTime.TryParseExact(v, "yyyyMMdd'T'HHmm", CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
            return default;
        if (utc) return new Dt(dt, TimeZoneInfo.Utc, false, true);
        if (prm.TryGetValue("TZID", out var tzid) && FindZone(tzid, vtz) is TimeZoneInfo z) return new Dt(dt, z, false, true);
        return new Dt(dt, null, false, true);   // เวลาลอย หรือโซนที่ไม่รู้จัก -> ใช้เวลาเครื่อง
    }

    private static TimeZoneInfo? FindZone(string tzid, Dictionary<string, TimeZoneInfo> vtz)
    {
        string id = tzid.Trim().Trim('"');
        if (id.StartsWith("/")) id = id.TrimStart('/');
        if (id.Length == 0) return null;
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); } catch { }
        return vtz.TryGetValue(tzid.Trim(), out var z) ? z : null;
    }

    private static TimeSpan? ParseDuration(string v)
    {
        v = v.Trim();
        if (v.Length < 2) return null;
        bool neg = false; int i = 0;
        if (v[i] == '-') { neg = true; i++; } else if (v[i] == '+') i++;
        if (i >= v.Length || v[i] != 'P') return null;
        i++;
        double days = 0, secs = 0; bool time = false; var num = new StringBuilder();
        for (; i < v.Length; i++)
        {
            char c = v[i];
            if (c == 'T') { time = true; continue; }
            if (char.IsDigit(c)) { num.Append(c); continue; }
            if (num.Length == 0 || !double.TryParse(num.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) return null;
            num.Clear();
            switch (c)
            {
                case 'W': days += n * 7; break;
                case 'D': days += n; break;
                case 'H': secs += n * 3600; break;
                case 'M': if (time) secs += n * 60; else return null; break;
                case 'S': secs += n; break;
                default: return null;
            }
        }
        var ts = TimeSpan.FromDays(days) + TimeSpan.FromSeconds(secs);
        return neg ? -ts : ts;
    }

    private static readonly Dictionary<string, DayOfWeek> Days = new(StringComparer.OrdinalIgnoreCase)
    {
        ["SU"] = DayOfWeek.Sunday, ["MO"] = DayOfWeek.Monday, ["TU"] = DayOfWeek.Tuesday, ["WE"] = DayOfWeek.Wednesday,
        ["TH"] = DayOfWeek.Thursday, ["FR"] = DayOfWeek.Friday, ["SA"] = DayOfWeek.Saturday,
    };

    private static List<int> Ints(string v) =>
        v.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => int.TryParse(x.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : int.MinValue).Where(n => n != int.MinValue).ToList();

    private static RRule? ParseRule(string value, bool startIsDate, Dictionary<string, TimeZoneInfo> vtz, TimeZoneInfo? zone)
    {
        var r = new RRule();
        foreach (var part in value.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = part.IndexOf('=');
            if (eq <= 0) continue;
            string k = part.Substring(0, eq).Trim().ToUpperInvariant(), v = part.Substring(eq + 1).Trim();
            switch (k)
            {
                case "FREQ": r.Freq = v.ToUpperInvariant(); break;
                case "INTERVAL": if (int.TryParse(v, out var iv) && iv > 0) r.Interval = iv; break;
                case "COUNT": if (int.TryParse(v, out var cn) && cn > 0) r.Count = cn; break;
                case "UNTIL":
                {
                    var d = ParseDt(v, new Dictionary<string, string>(), vtz);
                    if (d.Ok)
                    {
                        if (d.DateOnly) r.UntilUtc = ToUtc(d.Wall.Date.AddDays(1).AddTicks(-1), zone);   // ถึงสิ้นวันนั้น
                        else r.UntilUtc = ToUtc(d.Wall, d.Zone ?? zone);
                    }
                    break;
                }
                case "BYDAY":
                    foreach (var tok in v.Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        string t = tok.Trim();
                        if (t.Length < 2) continue;
                        string dd = t.Substring(t.Length - 2);
                        if (!Days.TryGetValue(dd, out var dow)) continue;
                        int ord = 0;
                        if (t.Length > 2 && !int.TryParse(t.Substring(0, t.Length - 2), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out ord)) continue;
                        r.ByDay.Add((ord, dow));
                    }
                    break;
                case "BYMONTHDAY": r.ByMonthDay = Ints(v); break;
                case "BYMONTH": r.ByMonth = Ints(v); break;
                case "BYSETPOS": r.BySetPos = Ints(v); break;
                case "WKST": if (Days.TryGetValue(v, out var ws)) r.WeekStart = ws; break;
            }
        }
        return r.Freq is "DAILY" or "WEEKLY" or "MONTHLY" or "YEARLY" ? r : null;
    }

    /// <summary>เวลาบนนาฬิกาของโซน -> UTC (zone null = โซนเครื่อง)</summary>
    public static DateTime ToUtc(DateTime wall, TimeZoneInfo? zone)
    {
        var z = zone ?? TimeZoneInfo.Local;
        var unspec = DateTime.SpecifyKind(wall, DateTimeKind.Unspecified);
        if (z == TimeZoneInfo.Utc) return unspec;
        try
        {
            // เวลาที่ไม่มีอยู่จริงช่วงเปลี่ยนเวลาออมแสง: ขยับไปข้างหน้าหนึ่งชั่วโมง
            if (z.IsInvalidTime(unspec)) unspec = unspec.AddHours(1);
            return TimeZoneInfo.ConvertTimeToUtc(unspec, z);
        }
        catch { return unspec; }
    }

    // ---------- ตัวอ่านหลัก ----------
    /// <summary>อ่านไฟล์ .ics ทั้งก้อน คืนรายการนัด (ข้ามรายการที่อ่านไม่ได้แทนที่จะล้มทั้งไฟล์)</summary>
    public static List<IcsEvent> Parse(string text)
    {
        var events = new List<IcsEvent>();
        if (string.IsNullOrWhiteSpace(text)) return events;
        var lines = Unfold(text).Select(ParseLine).Where(l => l != null).Select(l => l!).ToList();

        // โซนเวลาที่ประกาศในไฟล์ (ใช้เป็นตัวสำรองเมื่อระบบไม่รู้จักชื่อโซน): ออฟเซตมาตรฐานคงที่
        var vtz = new Dictionary<string, TimeZoneInfo>(StringComparer.OrdinalIgnoreCase);
        string? tzName = null; TimeSpan? tzOffset = null; bool inTz = false, inStd = false;
        foreach (var l in lines)
        {
            if (l.Name == "BEGIN" && l.Value.Equals("VTIMEZONE", StringComparison.OrdinalIgnoreCase)) { inTz = true; tzName = null; tzOffset = null; }
            else if (inTz && l.Name == "TZID") tzName = l.Value.Trim();
            else if (inTz && l.Name == "BEGIN" && l.Value.Equals("STANDARD", StringComparison.OrdinalIgnoreCase)) inStd = true;
            else if (inTz && l.Name == "END" && l.Value.Equals("STANDARD", StringComparison.OrdinalIgnoreCase)) inStd = false;
            else if (inTz && l.Name == "TZOFFSETTO" && (inStd || tzOffset == null)) tzOffset = ParseOffset(l.Value);
            else if (inTz && l.Name == "END" && l.Value.Equals("VTIMEZONE", StringComparison.OrdinalIgnoreCase))
            {
                inTz = false;
                if (tzName != null && tzOffset is TimeSpan off)
                {
                    try { vtz[tzName] = TimeZoneInfo.CreateCustomTimeZone(tzName, off, tzName, tzName); } catch { }
                }
            }
        }

        IcsEvent? cur = null; int alarmDepth = 0;
        Dt dtStart = default; Dt dtEnd = default; TimeSpan? dur = null; string? rrule = null;
        var exRaw = new List<(string Value, Dictionary<string, string> Prm)>();
        var rdRaw = new List<(string Value, Dictionary<string, string> Prm)>();
        (string Value, Dictionary<string, string> Prm)? recId = null;

        foreach (var l in lines)
        {
            if (l.Name == "BEGIN")
            {
                if (l.Value.Equals("VEVENT", StringComparison.OrdinalIgnoreCase))
                {
                    cur = new IcsEvent(); alarmDepth = 0; dtStart = default; dtEnd = default; dur = null; rrule = null; exRaw.Clear(); rdRaw.Clear(); recId = null;
                }
                else if (cur != null) alarmDepth++;   // VALARM ฯลฯ ในนัด: ข้ามคุณสมบัติข้างใน
                continue;
            }
            if (l.Name == "END")
            {
                if (cur == null) continue;
                if (alarmDepth > 0) { alarmDepth--; continue; }
                if (l.Value.Equals("VEVENT", StringComparison.OrdinalIgnoreCase))
                {
                    if (Finish(cur, dtStart, dtEnd, dur, rrule, exRaw, rdRaw, recId, vtz)) events.Add(cur);
                    cur = null;
                }
                continue;
            }
            if (cur == null || alarmDepth > 0) continue;

            switch (l.Name)
            {
                case "UID": cur.Uid = l.Value.Trim(); break;
                case "SUMMARY": cur.Summary = Unescape(l.Value).Trim(); break;
                case "LOCATION": cur.Location = Unescape(l.Value).Trim(); break;
                case "STATUS": cur.Cancelled = l.Value.Trim().Equals("CANCELLED", StringComparison.OrdinalIgnoreCase); break;
                case "DTSTART": dtStart = ParseDt(l.Value, l.Params, vtz); break;
                case "DTEND": dtEnd = ParseDt(l.Value, l.Params, vtz); break;
                case "DURATION": dur = ParseDuration(l.Value); break;
                case "RRULE": rrule = l.Value; break;
                case "EXDATE": exRaw.Add((l.Value, l.Params)); break;
                case "RDATE": rdRaw.Add((l.Value, l.Params)); break;
                case "RECURRENCE-ID": recId = (l.Value, l.Params); break;
            }
        }
        return events;
    }

    private static TimeSpan? ParseOffset(string v)
    {
        v = v.Trim();
        if (v.Length < 5) return null;
        int sign = v[0] == '-' ? -1 : 1;
        if (!int.TryParse(v.Substring(1, 2), out var h) || !int.TryParse(v.Substring(3, 2), out var m)) return null;
        int s = v.Length >= 7 && int.TryParse(v.Substring(5, 2), out var ss) ? ss : 0;
        return sign * new TimeSpan(h, m, s);
    }

    private static bool Finish(IcsEvent e, Dt start, Dt end, TimeSpan? dur, string? rrule,
        List<(string Value, Dictionary<string, string> Prm)> ex, List<(string Value, Dictionary<string, string> Prm)> rd,
        (string Value, Dictionary<string, string> Prm)? recId, Dictionary<string, TimeZoneInfo> vtz)
    {
        if (!start.Ok) return false;
        e.Start = start.DateOnly ? start.Wall.Date : start.Wall;
        e.Zone = start.DateOnly ? null : start.Zone;
        e.AllDay = start.DateOnly;

        if (dur is TimeSpan d && d >= TimeSpan.Zero) e.Duration = d;
        else if (end.Ok)
        {
            if (start.DateOnly) e.Duration = end.Wall.Date - start.Wall.Date;
            else e.Duration = ToUtc(end.Wall, end.Zone) - ToUtc(start.Wall, start.Zone);
            if (e.Duration < TimeSpan.Zero) e.Duration = TimeSpan.Zero;
        }
        else e.Duration = start.DateOnly ? TimeSpan.FromDays(1) : TimeSpan.Zero;
        if (e.AllDay && e.Duration < TimeSpan.FromDays(1)) e.Duration = TimeSpan.FromDays(1);

        if (rrule != null) e.Rule = ParseRule(rrule, start.DateOnly, vtz, e.Zone);

        foreach (var (value, prm) in ex)
            foreach (var one in value.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var x = ParseDt(one, prm, vtz);
                if (!x.Ok) continue;
                e.ExDatesUtc.Add(x.DateOnly ? x.Wall.Date : ToUtc(x.Wall, x.Zone ?? e.Zone));
            }
        foreach (var (value, prm) in rd)
            foreach (var one in value.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                if (one.Contains('/')) continue;   // ช่วงเวลาแบบ PERIOD ไม่รองรับ
                var x = ParseDt(one, prm, vtz);
                if (x.Ok) e.RDates.Add(x.DateOnly ? x.Wall.Date : (x.Zone == null || x.Zone == e.Zone ? x.Wall : TimeZoneInfo.ConvertTime(x.Wall, x.Zone, e.Zone ?? TimeZoneInfo.Local)));
            }
        if (recId is { } rid)
        {
            var x = ParseDt(rid.Value, rid.Prm, vtz);
            if (x.Ok) e.RecurrenceIdUtc = x.DateOnly ? x.Wall.Date : ToUtc(x.Wall, x.Zone ?? e.Zone);
        }
        return true;
    }
}

internal static class IcsExpander
{
    private const int MaxPeriods = 20000;

    /// <summary>ขยายนัดทั้งหมดเป็นรอบ ๆ ที่ซ้อนกับช่วง [from, to) (เวลาท้องถิ่น) แล้วเรียงตามเวลาเริ่ม</summary>
    public static List<CalOccurrence> Occurrences(IEnumerable<IcsEvent> events, DateTime from, DateTime to, string sourceId, TimeZoneInfo local)
    {
        var res = new List<CalOccurrence>();
        var list = events.ToList();

        // ตัวแทนของรอบเดิม (RECURRENCE-ID): แทนรอบนั้นในนัดหลัก และไม่ถูกนับซ้ำ
        var overrides = list.Where(e => e.RecurrenceIdUtc != null).GroupBy(e => e.Uid).ToDictionary(g => g.Key, g => g.ToList());

        foreach (var e in list)
        {
            if (e.RecurrenceIdUtc != null) continue;
            overrides.TryGetValue(e.Uid, out var ovs);

            foreach (var (startWall, utcKey) in Instances(e, from, to, local))
            {
                var ov = ovs?.FirstOrDefault(o => o.RecurrenceIdUtc == utcKey);
                if (ov != null) continue;            // รอบนี้ถูกแทนด้วยตัวแทน (หรือยกเลิก) จะเพิ่มตัวแทนทีหลัง
                if (e.Cancelled) continue;
                Add(res, e, startWall, from, to, sourceId, local);
            }
        }
        foreach (var o in list.Where(x => x.RecurrenceIdUtc != null && !x.Cancelled))
            Add(res, o, o.Start, from, to, sourceId, local);

        // นัดที่ยกเลิกทั้งก้อน: ข้ามไปแล้วข้างบน
        res.Sort((a, b) => a.Start != b.Start ? a.Start.CompareTo(b.Start) : string.CompareOrdinal(a.Title, b.Title));
        return res;
    }

    private static void Add(List<CalOccurrence> res, IcsEvent e, DateTime startWall, DateTime from, DateTime to, string sourceId, TimeZoneInfo local)
    {
        DateTime s, en;
        if (e.AllDay) { s = startWall.Date; en = s + e.Duration; }
        else
        {
            s = ToLocal(startWall, e.Zone, local);
            en = s + e.Duration;
        }
        if (en <= from && !(en == s && s >= from)) { if (en <= from) return; }
        if (s >= to) return;
        res.Add(new CalOccurrence(e.Summary, s, en, e.AllDay, e.Location, sourceId));
    }

    private static DateTime ToLocal(DateTime wall, TimeZoneInfo? zone, TimeZoneInfo local)
    {
        if (zone == null) return DateTime.SpecifyKind(wall, DateTimeKind.Unspecified);   // เวลาลอย = เวลาของเครื่อง
        if (zone == TimeZoneInfo.Utc)
            return TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(wall, DateTimeKind.Utc), local);
        var utc = IcsParser.ToUtc(wall, zone);
        return TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), local);
    }

    /// <summary>รอบของนัดหนึ่ง (ตัดรอบที่ถูก EXDATE และรอบที่ไกลเกินช่วงออก) คืน (เวลาบนนาฬิกาของนัด, คีย์ UTC ไว้เทียบ EXDATE/RECURRENCE-ID)</summary>
    private static IEnumerable<(DateTime Wall, DateTime Key)> Instances(IcsEvent e, DateTime from, DateTime to, TimeZoneInfo local)
    {
        DateTime Key(DateTime wall) => e.AllDay ? wall.Date : IcsParser.ToUtc(wall, e.Zone);
        var ex = new HashSet<DateTime>(e.ExDatesUtc);

        // ขอบช่วงในเวลานาฬิกาของนัด: เผื่อไว้สองวัน กันความต่างโซนและนัดที่ยาวหลายวัน
        DateTime lookFrom = from - e.Duration - TimeSpan.FromDays(2);
        DateTime lookTo = to + TimeSpan.FromDays(2);

        if (e.Rule == null && e.RDates.Count == 0)
        {
            if (!ex.Contains(Key(e.Start))) yield return (e.Start, Key(e.Start));
            yield break;
        }

        var seen = new HashSet<DateTime>();
        if (e.Rule == null || true)
        {
            // รอบแรก (DTSTART เสมอเป็นรอบหนึ่ง) + RDATE
            foreach (var w in new[] { e.Start }.Concat(e.RDates))
            {
                if (e.Rule != null && w == e.Start) continue;   // มี RRULE: รอบแรกถูกสร้างจากกฎอยู่แล้ว
                var k = Key(w);
                if (!ex.Contains(k) && seen.Add(k) && InRange(w, lookFrom, lookTo)) yield return (w, k);
            }
        }
        if (e.Rule == null) yield break;

        var r = e.Rule;
        int count = 0;
        var (k0, step) = PeriodStart(e.Start, r, lookFrom);
        if (r.Count != null) k0 = 0;   // ต้องนับจากรอบแรกเพื่อให้ COUNT ถูก

        for (int k = k0, guard = 0; guard < MaxPeriods; k++, guard++)
        {
            DateTime periodStart = step(k);
            if (periodStart > lookTo.Date.AddDays(1) && periodStart > e.Start) break;

            foreach (var day in Candidates(e.Start, r, periodStart))
            {
                var wall = day.Date + e.Start.TimeOfDay;
                if (wall < e.Start) continue;
                var key = Key(wall);
                if (r.UntilUtc is DateTime u && key > u) yield break;
                if (r.Count != null && ++count > r.Count) yield break;
                if (ex.Contains(key) || !seen.Add(key)) continue;
                if (InRange(wall, lookFrom, lookTo)) yield return (wall, key);
            }
        }
    }

    private static bool InRange(DateTime wall, DateTime from, DateTime to) => wall >= from && wall < to;

    // ---------- เดินตามกฎ ----------
    /// <summary>จุดเริ่มของ "คาบ" ลำดับ k (ทุก Interval วัน/สัปดาห์/เดือน/ปี) และตัวช่วยกระโดดไปใกล้ช่วงที่ขอ</summary>
    private static (int K0, Func<int, DateTime> Step) PeriodStart(DateTime dtstart, RRule r, DateTime lookFrom)
    {
        int n = Math.Max(1, r.Interval);
        switch (r.Freq)
        {
            case "DAILY":
            {
                var b = dtstart.Date;
                int k0 = Math.Max(0, (int)Math.Floor((lookFrom.Date - b).TotalDays / n) - 1);
                return (k0, k => b.AddDays((long)k * n));
            }
            case "WEEKLY":
            {
                var b = StartOfWeek(dtstart.Date, r.WeekStart);
                int k0 = Math.Max(0, (int)Math.Floor((lookFrom.Date - b).TotalDays / (7.0 * n)) - 1);
                return (k0, k => b.AddDays(7L * n * k));
            }
            case "MONTHLY":
            {
                var b = new DateTime(dtstart.Year, dtstart.Month, 1);
                int months = (lookFrom.Year - b.Year) * 12 + lookFrom.Month - b.Month;
                int k0 = Math.Max(0, months / n - 1);
                return (k0, k => AddMonthsSafe(b, (long)k * n));
            }
            default:
            {
                var b = new DateTime(dtstart.Year, 1, 1);
                int k0 = Math.Max(0, (lookFrom.Year - b.Year) / n - 1);
                return (k0, k => AddMonthsSafe(b, 12L * k * n));
            }
        }
    }

    private static DateTime AddMonthsSafe(DateTime d, long months)
    {
        long total = (long)d.Year * 12 + (d.Month - 1) + months;
        if (total / 12 > 9990) return DateTime.MaxValue.Date;
        return new DateTime((int)(total / 12), (int)(total % 12) + 1, 1);
    }

    private static DateTime StartOfWeek(DateTime d, DayOfWeek wkst)
    {
        int diff = ((int)d.DayOfWeek - (int)wkst + 7) % 7;
        return d.AddDays(-diff);
    }

    /// <summary>วันที่ที่ตรงกฎในคาบนั้น (เรียงตามวัน) หลังใช้ BYSETPOS แล้ว</summary>
    private static List<DateTime> Candidates(DateTime dtstart, RRule r, DateTime periodStart)
    {
        var c = new List<DateTime>();
        switch (r.Freq)
        {
            case "DAILY":
                c.Add(periodStart);
                c = c.Where(d => (r.ByMonth.Count == 0 || r.ByMonth.Contains(d.Month))
                                 && (r.ByMonthDay.Count == 0 || MatchMonthDay(d, r.ByMonthDay))
                                 && (r.ByDay.Count == 0 || r.ByDay.Any(b => b.Day == d.DayOfWeek))).ToList();
                break;
            case "WEEKLY":
            {
                var days = r.ByDay.Count > 0 ? r.ByDay.Select(b => b.Day).Distinct().ToList() : new List<DayOfWeek> { dtstart.DayOfWeek };
                for (int i = 0; i < 7; i++)
                {
                    var d = periodStart.AddDays(i);
                    if (days.Contains(d.DayOfWeek) && (r.ByMonth.Count == 0 || r.ByMonth.Contains(d.Month))) c.Add(d);
                }
                break;
            }
            case "MONTHLY":
                if (r.ByMonth.Count > 0 && !r.ByMonth.Contains(periodStart.Month)) break;
                c.AddRange(MonthDays(dtstart, r, periodStart.Year, periodStart.Month));
                break;
            default:   // YEARLY
            {
                var months = r.ByMonth.Count > 0 ? r.ByMonth : new List<int> { dtstart.Month };
                foreach (int m in months.OrderBy(x => x))
                {
                    if (m < 1 || m > 12) continue;
                    c.AddRange(MonthDays(dtstart, r, periodStart.Year, m));
                }
                break;
            }
        }
        c.Sort();
        if (r.BySetPos.Count > 0 && c.Count > 0)
        {
            var pick = new List<DateTime>();
            foreach (int p in r.BySetPos)
            {
                int i = p > 0 ? p - 1 : c.Count + p;
                if (i >= 0 && i < c.Count) pick.Add(c[i]);
            }
            c = pick.Distinct().OrderBy(x => x).ToList();
        }
        return c;
    }

    private static bool MatchMonthDay(DateTime d, List<int> mds)
    {
        int dim = DateTime.DaysInMonth(d.Year, d.Month);
        return mds.Any(m => m > 0 ? m == d.Day : dim + m + 1 == d.Day);
    }

    /// <summary>วันที่ในเดือนที่ตรงกฎ: BYMONTHDAY, BYDAY (มีเลขลำดับได้) หรือวันที่เดียวกับ DTSTART</summary>
    private static IEnumerable<DateTime> MonthDays(DateTime dtstart, RRule r, int year, int month)
    {
        int dim = DateTime.DaysInMonth(year, month);
        var set = new SortedSet<DateTime>();
        if (r.ByMonthDay.Count > 0)
        {
            foreach (int m in r.ByMonthDay)
            {
                int d = m > 0 ? m : dim + m + 1;
                if (d >= 1 && d <= dim) set.Add(new DateTime(year, month, d));
            }
            if (r.ByDay.Count > 0)   // BYDAY ทำหน้าที่กรองเมื่อมี BYMONTHDAY ด้วย
                set.RemoveWhere(d => !r.ByDay.Any(b => b.Day == d.DayOfWeek));
        }
        else if (r.ByDay.Count > 0)
        {
            foreach (var (ord, dow) in r.ByDay)
            {
                var all = Enumerable.Range(1, dim).Select(d => new DateTime(year, month, d)).Where(d => d.DayOfWeek == dow).ToList();
                if (ord == 0) { foreach (var d in all) set.Add(d); }
                else
                {
                    int i = ord > 0 ? ord - 1 : all.Count + ord;
                    if (i >= 0 && i < all.Count) set.Add(all[i]);
                }
            }
        }
        else if (dtstart.Day <= dim) set.Add(new DateTime(year, month, dtstart.Day));
        return set;
    }
}

/// <summary>ตัวช่วยของหน้าปฏิทินรายเดือน (ไม่พึ่ง WPF)</summary>
internal static class CalGrid
{
    /// <summary>ตารางเดือน 6 แถว x 7 คอลัมน์ เริ่มวันตามที่ตั้ง (mondayFirst = เริ่มวันจันทร์)</summary>
    public static DateTime[] MonthCells(int year, int month, bool mondayFirst)
    {
        var first = new DateTime(year, month, 1);
        int lead = ((int)first.DayOfWeek - (mondayFirst ? 1 : 0) + 7) % 7;
        var start = first.AddDays(-lead);
        var cells = new DateTime[42];
        for (int i = 0; i < 42; i++) cells[i] = start.AddDays(i);
        return cells;
    }

    /// <summary>นัดที่ครอบคลุมวันนั้น (ทั้งวันก่อน แล้วตามเวลาเริ่ม)</summary>
    public static List<CalOccurrence> ForDay(IEnumerable<CalOccurrence> occ, DateTime day)
    {
        var d = day.Date;
        return occ.Where(o => o.Start.Date <= d && o.LastDay >= d)
                  .OrderByDescending(o => o.AllDay).ThenBy(o => o.Start).ThenBy(o => o.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>เวลาของนัดในรายการวัน: "ทั้งวัน", "09:30", "09:30-10:30", หรือ "ต่อเนื่อง" ถ้าคาบเกี่ยววันอื่น</summary>
    public static string TimeText(CalOccurrence o, DateTime day, bool thai, bool h24 = true)
    {
        if (o.AllDay) return thai ? "ทั้งวัน" : "All day";
        string F(DateTime t) => t.ToString(h24 ? "HH:mm" : "h:mm tt", CultureInfo.InvariantCulture);
        bool startsToday = o.Start.Date == day.Date, endsToday = o.LastDay == day.Date;
        if (!startsToday && !endsToday) return thai ? "ต่อเนื่อง" : "Ongoing";
        if (!startsToday) return (thai ? "ถึง " : "until ") + F(o.End);
        if (o.End > o.Start && endsToday) return F(o.Start) + "–" + F(o.End);
        return F(o.Start);
    }
}

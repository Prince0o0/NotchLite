using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace NotchLite;

// ตัวจับเวลาทั้งหมดคิดจากเวลาสิ้นสุดจริง (ไม่ได้นับทีละวินาที) เครื่องหลับ/โปรแกรมค้างครู่หนึ่งแล้วเวลาก็ยังไม่เพี้ยน
// ไฟล์นี้ไม่พึ่ง WPF เลย ใส่เวลาปัจจุบันเข้ามาเองจึงทดสอบได้ตรง ๆ

internal enum FocusPhase { Focus, ShortBreak, LongBreak }

/// <summary>Pomodoro: โฟกัส -> พักสั้น (ซ้ำ N รอบ) -> พักยาว</summary>
internal sealed class PomodoroEngine
{
    public int FocusMin { get; private set; } = 25;
    public int ShortMin { get; private set; } = 5;
    public int LongMin { get; private set; } = 15;
    public int Rounds { get; private set; } = 4;
    public bool AutoNext { get; private set; } = true;

    public FocusPhase Phase { get; private set; } = FocusPhase.Focus;
    public bool Running { get; private set; }
    /// <summary>รอบโฟกัสที่กำลังทำอยู่ในชุดนี้ (1..Rounds)</summary>
    public int Round { get; private set; } = 1;

    private DateTime _endsAt;
    private TimeSpan _pausedLeft = TimeSpan.FromMinutes(25);

    public PomodoroEngine() { }

    public TimeSpan PhaseSpan => PhaseSpanOf(Phase);

    private TimeSpan PhaseSpanOf(FocusPhase p) => TimeSpan.FromMinutes(p switch
    {
        FocusPhase.Focus => FocusMin,
        FocusPhase.ShortBreak => ShortMin,
        _ => LongMin,
    });

    /// <summary>ปรับความยาวช่วง: ถ้ายังไม่เริ่มช่วงนี้ (เวลายังเต็ม) ก็เปลี่ยนตามค่าใหม่ทันที ถ้ากำลังเดินอยู่ช่วงนี้ไม่ถูกแตะ</summary>
    public void Configure(int focusMin, int shortMin, int longMin, int rounds, bool autoNext)
    {
        bool atFull = !Running && _pausedLeft == PhaseSpan;
        FocusMin = Math.Clamp(focusMin, 1, 180);
        ShortMin = Math.Clamp(shortMin, 1, 60);
        LongMin = Math.Clamp(longMin, 1, 120);
        Rounds = Math.Clamp(rounds, 1, 12);
        AutoNext = autoNext;
        if (Round > Rounds) Round = Rounds;
        if (atFull) _pausedLeft = PhaseSpan;
    }

    public TimeSpan Left(DateTime now)
    {
        if (!Running) return _pausedLeft;
        var l = _endsAt - now;
        return l < TimeSpan.Zero ? TimeSpan.Zero : l;
    }

    /// <summary>0..1 ความคืบหน้าของช่วงปัจจุบัน</summary>
    public double Progress(DateTime now)
    {
        double total = PhaseSpan.TotalSeconds;
        if (total <= 0) return 0;
        return Math.Clamp(1 - Left(now).TotalSeconds / total, 0, 1);
    }

    /// <summary>เริ่มแล้วหรือพักอยู่กลางช่วง (ใช้ตัดสินว่าจะโชว์ที่ notch ตอนหุบไหม)</summary>
    public bool InProgress => Running || _pausedLeft < PhaseSpan;

    public void Start(DateTime now)
    {
        if (Running) return;
        if (_pausedLeft <= TimeSpan.Zero) _pausedLeft = PhaseSpan;
        _endsAt = now + _pausedLeft;
        Running = true;
    }

    public void Pause(DateTime now)
    {
        if (!Running) return;
        _pausedLeft = Left(now);
        Running = false;
    }

    public void Toggle(DateTime now)
    {
        if (Running) Pause(now); else Start(now);
    }

    public void Reset()
    {
        Phase = FocusPhase.Focus;
        Round = 1;
        Running = false;
        _pausedLeft = PhaseSpan;
    }

    /// <summary>ข้ามไปช่วงถัดไป (สถานะเดินอยู่/หยุดอยู่คงเดิม)</summary>
    public void Skip(DateTime now)
    {
        bool was = Running;
        Advance();
        _pausedLeft = PhaseSpan;
        Running = was;
        if (was) _endsAt = now + _pausedLeft;
    }

    /// <summary>เรียกเป็นระยะ: ถ้าหมดเวลาช่วงนี้ จะสลับช่วงให้แล้วคืนช่วงที่เพิ่งจบ (ไม่หมดก็คืน null)</summary>
    public FocusPhase? Tick(DateTime now)
    {
        if (!Running || now < _endsAt) return null;
        var finished = Phase;
        Advance();
        _pausedLeft = PhaseSpan;
        if (AutoNext)
        {
            Running = true;
            _endsAt = now + _pausedLeft;   // เริ่มนับจากตอนนี้ (ไม่ใช่เวลาที่ควรจบ) กันไล่จบรัว ๆ หลังเครื่องตื่นจากหลับ
        }
        else Running = false;
        return finished;
    }

    private void Advance()
    {
        switch (Phase)
        {
            case FocusPhase.Focus:
                Phase = Round >= Rounds ? FocusPhase.LongBreak : FocusPhase.ShortBreak;
                break;
            case FocusPhase.ShortBreak:
                Round++;
                Phase = FocusPhase.Focus;
                break;
            default:
                Round = 1;
                Phase = FocusPhase.Focus;
                break;
        }
    }
}

/// <summary>นับถอยหลังอันเดียว</summary>
internal sealed class CountdownTimer
{
    public TimeSpan Total { get; private set; } = TimeSpan.FromMinutes(5);
    public bool Running { get; private set; }
    /// <summary>จบแล้วและยังไม่ได้รีเซ็ต</summary>
    public bool Done { get; private set; }

    private DateTime _endsAt;
    private TimeSpan _left = TimeSpan.FromMinutes(5);

    public TimeSpan Left(DateTime now)
    {
        if (!Running) return _left;
        var l = _endsAt - now;
        return l < TimeSpan.Zero ? TimeSpan.Zero : l;
    }

    public bool InProgress => Running || (!Done && _left < Total);

    /// <summary>ตั้งเวลาใหม่ (หยุดของเดิม)</summary>
    public void Set(TimeSpan total)
    {
        if (total < TimeSpan.FromSeconds(1)) total = TimeSpan.FromSeconds(1);
        if (total > TimeSpan.FromHours(99)) total = TimeSpan.FromHours(99);
        Total = total;
        _left = total;
        Running = false;
        Done = false;
    }

    public void Start(DateTime now)
    {
        if (Running) return;
        if (Done || _left <= TimeSpan.Zero) { _left = Total; Done = false; }
        _endsAt = now + _left;
        Running = true;
    }

    public void Pause(DateTime now)
    {
        if (!Running) return;
        _left = Left(now);
        Running = false;
    }

    public void Toggle(DateTime now)
    {
        if (Running) Pause(now); else Start(now);
    }

    public void Reset()
    {
        Running = false;
        Done = false;
        _left = Total;
    }

    /// <summary>เพิ่มเวลา (ใช้ได้ทั้งตอนเดินและตอนหยุด)</summary>
    public void Add(TimeSpan extra, DateTime now)
    {
        if (Done) { Done = false; _left = TimeSpan.Zero; }
        if (Running) _endsAt += extra;
        else _left += extra;
        Total += extra;
        if (Total > TimeSpan.FromHours(99)) Total = TimeSpan.FromHours(99);
    }

    /// <summary>true = เพิ่งหมดเวลาตอนนี้ (คืน true แค่ครั้งเดียว)</summary>
    public bool Tick(DateTime now)
    {
        if (!Running || now < _endsAt) return false;
        Running = false;
        Done = true;
        _left = TimeSpan.Zero;
        return true;
    }
}

/// <summary>นาฬิกาจับเวลา + บันทึกรอบ</summary>
internal sealed class StopwatchModel
{
    public readonly record struct Lap(int Index, TimeSpan LapTime, TimeSpan Total);

    public const int MaxLaps = 99;

    public bool Running { get; private set; }
    public List<Lap> Laps { get; } = new();

    private DateTime _startedAt;
    private TimeSpan _accum;

    public TimeSpan Elapsed(DateTime now) => Running ? _accum + (now - _startedAt) : _accum;

    public bool InProgress => Running || _accum > TimeSpan.Zero;

    public void Start(DateTime now)
    {
        if (Running) return;
        _startedAt = now;
        Running = true;
    }

    public void Stop(DateTime now)
    {
        if (!Running) return;
        _accum += now - _startedAt;
        Running = false;
    }

    public void Toggle(DateTime now)
    {
        if (Running) Stop(now); else Start(now);
    }

    public void Reset()
    {
        Running = false;
        _accum = TimeSpan.Zero;
        Laps.Clear();
    }

    /// <summary>บันทึกรอบ (ทำได้เฉพาะตอนเดินอยู่) คืนรอบที่เพิ่มเข้าไป</summary>
    public Lap? AddLap(DateTime now)
    {
        if (!Running || Laps.Count >= MaxLaps) return null;
        var total = Elapsed(now);
        var prev = Laps.Count > 0 ? Laps[^1].Total : TimeSpan.Zero;
        var lap = new Lap(Laps.Count + 1, total - prev, total);
        Laps.Add(lap);
        return lap;
    }
}

internal static class TimeFmt
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>นับถอยหลัง: ปัดวินาทีขึ้น (เหลือ 0.4 วินาที ยังโชว์ 0:01 ไม่ใช่ 0:00) รูปแบบ MM:SS หรือ H:MM:SS</summary>
    public static string Countdown(TimeSpan t)
    {
        long s = (long)Math.Ceiling(Math.Max(0, t.TotalSeconds));
        return Hms(s);
    }

    /// <summary>จับเวลา: ปัดวินาทีลง</summary>
    public static string Elapsed(TimeSpan t)
    {
        long s = (long)Math.Floor(Math.Max(0, t.TotalSeconds));
        return Hms(s);
    }

    /// <summary>ส่วนทศนิยม .t (หนึ่งหลัก)</summary>
    public static string Tenth(TimeSpan t)
    {
        long ms = (long)Math.Max(0, t.TotalMilliseconds);
        return "." + ((ms / 100) % 10).ToString(Inv);
    }

    private static string Hms(long s)
    {
        long h = s / 3600, m = s / 60 % 60, sec = s % 60;
        return h > 0
            ? h.ToString(Inv) + ":" + m.ToString("00", Inv) + ":" + sec.ToString("00", Inv)
            : m.ToString("00", Inv) + ":" + sec.ToString("00", Inv);
    }

    /// <summary>"5 นาที" / "1 ชม. 30 นาที" สำหรับป้ายสั้น ๆ (th = ไทย)</summary>
    public static string Short(TimeSpan t, bool th)
    {
        long mins = (long)Math.Round(t.TotalMinutes);
        if (mins < 60) return mins.ToString(Inv) + (th ? " นาที" : " min");
        long h = mins / 60, m = mins % 60;
        return m == 0
            ? h.ToString(Inv) + (th ? " ชม." : " h")
            : h.ToString(Inv) + (th ? " ชม. " : " h ") + m.ToString(Inv) + (th ? " นาที" : " min");
    }
}

/// <summary>ผลจากการอ่านข้อความเตือนความจำ (Text ว่างได้ ให้ผู้เรียกใส่ข้อความตั้งต้นเอง)</summary>
internal sealed record ParsedReminder(DateTime Due, string Text, string Repeat);

/// <summary>
/// อ่านข้อความเตือนความจำแบบพิมพ์สั้น ๆ
///   15:30 ส่งงาน        = วันนี้ 15:30 (ถ้าเลยแล้ว = พรุ่งนี้)
///   พรุ่งนี้ 9:00 ประชุม
///   +10 ดื่มน้ำ  /  10m ...  /  2h ...  /  30 นาที ...  /  1.5ชม ...
///   ลงท้ายด้วย "ทุกวัน" หรือ "จันทร์-ศุกร์" (daily / weekdays) = เตือนซ้ำ
/// </summary>
internal static class ReminderParser
{
    public const int MaxText = 120;

    private static readonly Regex RepeatRx = new(
        @"(?:^|\s)(ทุกวัน|daily|everyday|จันทร์-ศุกร์|วันธรรมดา|weekdays)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex TomorrowRx = new(@"^(พรุ่งนี้|tomorrow|tmr)(?:\s+|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex ClockRx = new(@"^(\d{1,2})[:.](\d{2})(?:\s+|$)", RegexOptions.CultureInvariant);

    private static readonly Regex RelRx = new(
        @"^(?:\+\s*)?(\d+(?:\.\d+)?)\s*(h|hr|hrs|hour|hours|ชม\.?|ชั่วโมง|m|min|mins|minute|minutes|นาที|s|sec|secs|วินาที)(?:\s+|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex PlusRx = new(@"^\+\s*(\d+)(?:\s+|$)", RegexOptions.CultureInvariant);

    public static ParsedReminder? Parse(string? input, DateTime now)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        string s = input.Trim();

        string repeat = "none";
        var rm = RepeatRx.Match(s);
        if (rm.Success)
        {
            string w = rm.Groups[1].Value.ToLowerInvariant();
            repeat = w is "ทุกวัน" or "daily" or "everyday" ? "daily" : "weekdays";
            s = s[..rm.Index].TrimEnd();
        }

        int dayOffset = 0;
        var tm = TomorrowRx.Match(s);
        if (tm.Success)
        {
            dayOffset = 1;
            s = s[tm.Length..].TrimStart();
        }

        DateTime due;
        string rest;

        var cm = ClockRx.Match(s);
        if (cm.Success)
        {
            int h = int.Parse(cm.Groups[1].Value, CultureInfo.InvariantCulture);
            int mi = int.Parse(cm.Groups[2].Value, CultureInfo.InvariantCulture);
            if (h > 23 || mi > 59) return null;
            due = now.Date.AddDays(dayOffset).AddHours(h).AddMinutes(mi);
            if (dayOffset == 0 && due <= now) due = due.AddDays(1);
            rest = s[cm.Length..];
        }
        else if (dayOffset == 0 && RelRx.Match(s) is { Success: true } rel)
        {
            if (!double.TryParse(rel.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) || n <= 0) return null;
            string u = rel.Groups[2].Value.ToLowerInvariant();
            TimeSpan span = u switch
            {
                "h" or "hr" or "hrs" or "hour" or "hours" or "ชม" or "ชม." or "ชั่วโมง" => TimeSpan.FromHours(n),
                "s" or "sec" or "secs" or "วินาที" => TimeSpan.FromSeconds(n),
                _ => TimeSpan.FromMinutes(n),
            };
            if (span > TimeSpan.FromDays(14) || span < TimeSpan.FromSeconds(5)) return null;
            due = now + span;
            rest = s[rel.Length..];
        }
        else if (dayOffset == 0 && PlusRx.Match(s) is { Success: true } pl)
        {
            if (!double.TryParse(pl.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) || n <= 0 || n > 14 * 24 * 60) return null;
            due = now.AddMinutes(n);
            rest = s[pl.Length..];
        }
        else return null;

        string text = rest.Trim();
        if (text.Length > MaxText) text = text[..MaxText];
        return new ParsedReminder(due, text, repeat);
    }

    /// <summary>เวลาเตือนครั้งถัดไปของเตือนซ้ำ (หลังจาก now เสมอ) ไม่ซ้ำ = null</summary>
    public static DateTime? NextOccurrence(DateTime due, string repeat, DateTime now)
    {
        if (repeat is not ("daily" or "weekdays")) return null;
        var next = due;
        if (next <= now)
        {
            double days = Math.Ceiling((now - next).TotalDays);
            next = next.AddDays(Math.Max(1, days));
            while (next <= now) next = next.AddDays(1);
        }
        else next = next.AddDays(1);

        if (repeat == "weekdays")
            while (next.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) next = next.AddDays(1);
        return next;
    }
}

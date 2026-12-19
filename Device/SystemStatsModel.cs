using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace NotchLite;

internal sealed record GpuInfo(string Name, double? UtilPct, double? TempC, double? MemUsedMb, double? MemTotalMb);

/// <summary>ส่วนคำนวณ/แปลงค่าของหน้าระบบ (ไม่แตะ Windows API จึงทดสอบแยกได้)</summary>
internal static class SystemStatsModel
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>
    /// CPU รวมทั้งเครื่อง จาก GetSystemTimes สองครั้ง (หน่วยใดก็ได้ ขอแค่เหมือนกัน)
    /// เวลา kernel รวมเวลา idle อยู่แล้ว เลยใช้งานจริง = (kernel + user) - idle
    /// </summary>
    public static double CpuPercent(ulong idle0, ulong kernel0, ulong user0, ulong idle1, ulong kernel1, ulong user1)
    {
        if (idle1 < idle0 || kernel1 < kernel0 || user1 < user0) return 0;   // ตัวนับย้อน (ไม่น่าเกิด)
        ulong dIdle = idle1 - idle0, dKernel = kernel1 - kernel0, dUser = user1 - user0;
        ulong total = dKernel + dUser;
        if (total == 0) return 0;
        double busy = total > dIdle ? (double)(total - dIdle) : 0;
        return Math.Clamp(busy * 100.0 / total, 0, 100);
    }

    /// <summary>
    /// ผลของ: nvidia-smi --query-gpu=name,utilization.gpu,temperature.gpu,memory.used,memory.total --format=csv,noheader,nounits
    /// เช่น "NVIDIA GeForce RTX 4060 Laptop GPU, 12, 45, 512, 8188"  ค่าที่อ่านไม่ได้ nvidia-smi จะพิมพ์ [N/A] หรือ [Not Supported]
    /// </summary>
    public static GpuInfo? ParseNvidiaSmi(string? output)
    {
        if (string.IsNullOrWhiteSpace(output)) return null;
        string? line = output.Replace("\r", "").Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
        if (line == null) return null;

        var parts = line.Split(',').Select(p => p.Trim()).ToList();
        if (parts.Count < 5) return null;

        // ชื่อการ์ดอาจมีเครื่องหมายจุลภาคได้ในทางทฤษฎี: เอาสี่ช่องท้ายเป็นตัวเลข ที่เหลือเป็นชื่อ
        int n = parts.Count;
        string name = string.Join(", ", parts.Take(n - 4));
        if (name.Length == 0) return null;
        double? util = Num(parts[n - 4]), temp = Num(parts[n - 3]), used = Num(parts[n - 2]), total = Num(parts[n - 1]);
        if (util == null && temp == null && used == null && total == null) return null;   // ข้อความ error ที่บังเอิญมี 5 ช่อง
        return new GpuInfo(name, util, temp, used, total);
    }

    private static double? Num(string s)
    {
        s = s.Trim();
        if (s.Length == 0 || s.StartsWith("[", StringComparison.Ordinal)) return null;
        return double.TryParse(s, NumberStyles.Float, Inv, out double v) && !double.IsNaN(v) && !double.IsInfinity(v) ? v : null;
    }

    /// <summary>
    /// อุณหภูมิโซนความร้อน ACPI จาก WMI: HighPrecisionTemperature = หน่วยสิบของเคลวิน, Temperature = เคลวิน
    /// ค่านอกช่วง 1-125 องศาถือว่าอ่านผิด (บางรุ่นคืนค่าตายตัวหรือ 0)
    /// </summary>
    public static double? ThermalToCelsius(double? tenthsKelvin, double? kelvin)
    {
        double? c = null;
        if (tenthsKelvin is > 0) c = tenthsKelvin.Value / 10.0 - 273.15;
        else if (kelvin is > 0) c = kelvin.Value - 273.15;
        if (c == null || c < 1 || c > 125) return null;
        return Math.Round(c.Value, 1);
    }

    public static string Gb(double bytes) => (bytes / 1073741824.0).ToString("0.0", Inv);
    public static string GbFromMb(double mb) => (mb / 1024.0).ToString("0.0", Inv);

    public static string Pct(double v) => Math.Round(v).ToString("0", Inv) + "%";
    public static string Temp(double c) => Math.Round(c).ToString("0", Inv) + "°C";

    /// <summary>ระดับความร้อน 0 ปกติ / 1 อุ่น / 2 ร้อน (ไว้เปลี่ยนสีตัวเลข)</summary>
    public static int TempLevel(double c) => c >= 85 ? 2 : c >= 70 ? 1 : 0;
    public static int LoadLevel(double pct) => pct >= 90 ? 2 : pct >= 70 ? 1 : 0;

    // ---------- ความเร็วเน็ต ----------

    /// <summary>ไบต์ต่อวินาทีจากตัวนับรวมสองครั้ง (ตัวนับลดลง = อแดปเตอร์เปลี่ยน/รีเซ็ต คืน 0 แทนค่าติดลบ)</summary>
    public static double NetRate(long prevTotal, long nowTotal, double seconds)
    {
        if (seconds <= 0.05 || nowTotal < prevTotal) return 0;
        return (nowTotal - prevTotal) / seconds;
    }

    public static string FormatRate(double bytesPerSec)
    {
        if (double.IsNaN(bytesPerSec) || bytesPerSec < 0) bytesPerSec = 0;
        if (bytesPerSec >= 1024 * 1024 * 1024) return (bytesPerSec / (1024.0 * 1024 * 1024)).ToString("0.0", Inv) + " GB/s";
        if (bytesPerSec >= 1024 * 1024) return (bytesPerSec / (1024.0 * 1024)).ToString(bytesPerSec >= 100 * 1024 * 1024 ? "0" : "0.0", Inv) + " MB/s";
        if (bytesPerSec >= 1024) return Math.Round(bytesPerSec / 1024.0).ToString("0", Inv) + " KB/s";
        return Math.Round(bytesPerSec).ToString("0", Inv) + " B/s";
    }

    /// <summary>อแดปเตอร์ที่ไม่ควรนับ (เสมือน/อุโมงค์ จะนับซ้ำกับการ์ดจริง)</summary>
    public static bool IgnoreAdapter(string? name, string? description)
    {
        string t = ((name ?? "") + " " + (description ?? "")).ToLowerInvariant();
        foreach (var k in new[] { "vethernet", "virtual", "vmware", "vbox", "hyper-v", "loopback", "pseudo", "wsl", "tap-", "wintun", "bluetooth" })
            if (t.Contains(k)) return true;
        return false;
    }
}

/// <summary>
/// ตัวกันเตือนซ้ำ: เตือนครั้งเดียวต่อ "ช่วงที่ค่าสูง" ต้องสูงติดกัน N รอบก่อนถึงเตือน
/// เตือนแล้วจะไม่เตือนอีกจนกว่าค่าจะลงต่ำกว่า rearm และเว้นอย่างน้อย cooldown
/// </summary>
internal sealed class WarnGate
{
    private readonly double _trigger, _rearm;
    private readonly TimeSpan _cooldown;
    private readonly int _need;
    private int _hits;
    private bool _armed = true;
    private DateTime _last = DateTime.MinValue;

    public WarnGate(double trigger, double rearm, TimeSpan cooldown, int consecutive = 1)
    {
        _trigger = trigger; _rearm = rearm; _cooldown = cooldown; _need = Math.Max(1, consecutive);
    }

    /// <summary>ส่งค่าล่าสุด (null = อ่านไม่ได้) คืน true = ควรเตือนตอนนี้</summary>
    public bool Update(double? value, DateTime now)
    {
        if (value is not double v) { _hits = 0; return false; }
        if (v < _rearm) _armed = true;
        _hits = v >= _trigger ? _hits + 1 : 0;
        if (_armed && _hits >= _need && now - _last >= _cooldown)
        {
            _armed = false;
            _last = now;
            _hits = 0;
            return true;
        }
        return false;
    }
}

/// <summary>รายชื่อเกม (ชื่อโปรเซสไม่มี .exe ตัวพิมพ์เล็ก คั่นด้วย ,)</summary>
internal static class GameList
{
    public static string Normalize(string? name)
    {
        string t = (name ?? "").Trim().Trim('"');
        int slash = Math.Max(t.LastIndexOf('\\'), t.LastIndexOf('/'));
        if (slash >= 0) t = t[(slash + 1)..];
        if (t.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) t = t[..^4];
        t = t.Trim().ToLowerInvariant();
        foreach (char c in t)
            if (c == ',' || char.IsControl(c) || "<>:\"/\\|?*".IndexOf(c) >= 0) return "";   // อักขระที่ชื่อไฟล์ Windows ใช้ไม่ได้
        return t;
    }

    public static List<string> Parse(string? s)
    {
        var list = new List<string>();
        foreach (var part in (s ?? "").Split(','))
        {
            var n = Normalize(part);
            if (n.Length > 0 && !list.Contains(n)) list.Add(n);
        }
        return list;
    }

    public static string Join(IEnumerable<string> names) => string.Join(",", names);

    public static bool Contains(string? list, string? processName)
    {
        var n = Normalize(processName);
        return n.Length > 0 && Parse(list).Contains(n);
    }
}

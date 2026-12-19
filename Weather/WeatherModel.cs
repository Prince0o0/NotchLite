using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace NotchLite;

internal enum WxKind { Sun, Moon, PartSun, PartMoon, Cloud, Fog, Rain, Storm, Snow }

public sealed class HourPoint
{
    public DateTime Time { get; set; }
    public double Temp { get; set; }      // °C
    public int Rain { get; set; }         // % โอกาสฝน
    public int Code { get; set; }         // WMO weather code
    public bool IsDay { get; set; }
}

public sealed class WeatherData
{
    public double Temp { get; set; }      // °C ตอนนี้
    public double Feels { get; set; }
    public int Humidity { get; set; }
    public int Code { get; set; }
    public bool IsDay { get; set; }
    public double TodayMax { get; set; }
    public double TodayMin { get; set; }
    public int RainNow { get; set; }      // % ชั่วโมงนี้
    public int RainMax { get; set; }      // % สูงสุดของวันนี้
    public double? Pm25 { get; set; }     // µg/m³ (ค่าประมาณจากแบบจำลอง)
    public List<HourPoint> Hours { get; set; } = new(); // ชั่วโมงถัดไป
    public DateTime Updated { get; set; }
}

/// <summary>แปลงผลจาก Open-Meteo เป็นข้อมูลที่ UI ใช้ (ไม่ผูกกับ WPF)</summary>
internal static class WeatherParser
{
    public const int HoursShown = 6;

    public static WeatherData Parse(string forecastJson, string? airJson, DateTime now)
    {
        using var doc = JsonDocument.Parse(forecastJson);
        var root = doc.RootElement;
        var cur = root.GetProperty("current");

        var d = new WeatherData
        {
            Temp = Num(cur, "temperature_2m") ?? 0,
            Feels = Num(cur, "apparent_temperature") ?? Num(cur, "temperature_2m") ?? 0,
            Humidity = (int)Math.Round(Num(cur, "relative_humidity_2m") ?? 0),
            Code = (int)(Num(cur, "weather_code") ?? 0),
            IsDay = (Num(cur, "is_day") ?? 1) > 0.5,
            Updated = now,
        };

        // วันนี้ = ช่องแรกของ daily
        if (root.TryGetProperty("daily", out var daily))
        {
            d.TodayMax = Arr(daily, "temperature_2m_max", 0) ?? d.Temp;
            d.TodayMin = Arr(daily, "temperature_2m_min", 0) ?? d.Temp;
            d.RainMax = (int)Math.Round(Arr(daily, "precipitation_probability_max", 0) ?? 0);
        }

        // รายชั่วโมง: หาชั่วโมงปัจจุบัน แล้วเอาชั่วโมงถัด ๆ ไป
        if (root.TryGetProperty("hourly", out var hourly) && hourly.TryGetProperty("time", out var times))
        {
            var curTime = ParseTime(cur.TryGetProperty("time", out var ct) ? ct.GetString() : null) ?? now;
            var floor = new DateTime(curTime.Year, curTime.Month, curTime.Day, curTime.Hour, 0, 0);

            int n = times.GetArrayLength(), i0 = -1;
            for (int i = 0; i < n; i++)
            {
                var t = ParseTime(times[i].GetString());
                if (t != null && t.Value >= floor) { i0 = i; break; }
            }

            if (i0 >= 0)
            {
                d.RainNow = (int)Math.Round(Arr(hourly, "precipitation_probability", i0) ?? 0);
                for (int i = i0 + 1; i < n && d.Hours.Count < HoursShown; i++)
                {
                    var t = ParseTime(times[i].GetString());
                    if (t == null) continue;
                    d.Hours.Add(new HourPoint
                    {
                        Time = t.Value,
                        Temp = Arr(hourly, "temperature_2m", i) ?? d.Temp,
                        Rain = (int)Math.Round(Arr(hourly, "precipitation_probability", i) ?? 0),
                        Code = (int)(Arr(hourly, "weather_code", i) ?? 0),
                        IsDay = (Arr(hourly, "is_day", i) ?? 1) > 0.5,
                    });
                }
            }
        }

        if (!string.IsNullOrEmpty(airJson))
        {
            try
            {
                using var a = JsonDocument.Parse(airJson);
                if (a.RootElement.TryGetProperty("current", out var ac)) d.Pm25 = Num(ac, "pm2_5");
            }
            catch { }
        }
        return d;
    }

    private static double? Num(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Number) return null;
        return v.GetDouble();
    }

    private static double? Arr(JsonElement obj, string name, int index)
    {
        if (!obj.TryGetProperty(name, out var a) || a.ValueKind != JsonValueKind.Array || index < 0 || index >= a.GetArrayLength())
            return null;
        var v = a[index];
        return v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
    }

    private static DateTime? ParseTime(string? s) =>
        s != null && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null;

    // ---------- ตัวช่วยแสดงผล ----------

    public static WxKind KindOf(int code, bool isDay) => code switch
    {
        0 or 1 => isDay ? WxKind.Sun : WxKind.Moon,
        2 => isDay ? WxKind.PartSun : WxKind.PartMoon,
        3 => WxKind.Cloud,
        45 or 48 => WxKind.Fog,
        >= 51 and <= 67 => WxKind.Rain,
        >= 71 and <= 77 => WxKind.Snow,
        >= 80 and <= 82 => WxKind.Rain,
        85 or 86 => WxKind.Snow,
        >= 95 => WxKind.Storm,
        _ => WxKind.Cloud,
    };

    public static string Describe(int code) => code switch
    {
        0 => Loc.T("ท้องฟ้าแจ่มใส", "Clear sky"),
        1 => Loc.T("ส่วนใหญ่แจ่มใส", "Mostly clear"),
        2 => Loc.T("มีเมฆบางส่วน", "Partly cloudy"),
        3 => Loc.T("เมฆมาก", "Overcast"),
        45 or 48 => Loc.T("หมอก", "Fog"),
        51 or 53 or 55 => Loc.T("ฝนปรอย", "Drizzle"),
        56 or 57 => Loc.T("ฝนปรอยเยือกแข็ง", "Freezing drizzle"),
        61 => Loc.T("ฝนเล็กน้อย", "Light rain"),
        63 => Loc.T("ฝนปานกลาง", "Moderate rain"),
        65 => Loc.T("ฝนหนัก", "Heavy rain"),
        66 or 67 => Loc.T("ฝนเยือกแข็ง", "Freezing rain"),
        71 or 73 or 75 or 77 => Loc.T("หิมะ", "Snow"),
        80 => Loc.T("ฝนโปรยเป็นช่วง", "Light showers"),
        81 => Loc.T("ฝนตกเป็นช่วง", "Showers"),
        82 => Loc.T("ฝนตกหนักเป็นช่วง", "Heavy showers"),
        85 or 86 => Loc.T("หิมะโปรย", "Snow showers"),
        95 => Loc.T("พายุฝนฟ้าคะนอง", "Thunderstorm"),
        96 or 99 => Loc.T("พายุฝนฟ้าคะนองลูกเห็บ", "Thunderstorm with hail"),
        _ => Loc.T("ไม่ทราบ", "Unknown"),
    };

    /// <summary>ระดับ PM2.5 ตามเกณฑ์ AQI ของกรมควบคุมมลพิษ (ใช้ตั้งแต่ 1 มิ.ย. 2566)</summary>
    public static (string label, string color) Pm25Level(double pm)
    {
        if (pm <= 15) return (Loc.T("ดีมาก", "Very good"), "#32ADE6");
        if (pm <= 25) return (Loc.T("ดี", "Good"), "#34C759");
        if (pm <= 37.5) return (Loc.T("ปานกลาง", "Moderate"), "#FFD60A");
        if (pm <= 75) return (Loc.T("เริ่มกระทบสุขภาพ", "Unhealthy for sensitive groups"), "#FF9F0A");
        return (Loc.T("กระทบสุขภาพ", "Unhealthy"), "#FF453A");
    }
}

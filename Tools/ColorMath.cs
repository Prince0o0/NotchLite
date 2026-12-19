using System;
using System.Globalization;

namespace NotchLite;

/// <summary>คำนวณสี (hex ⇄ RGB ⇄ HSV) ไม่ผูกกับ WPF เลยทดสอบแยกได้</summary>
internal static class ColorMath
{
    /// <summary>รับ "#RRGGBB", "RRGGBB", "#RGB" (ช่องว่างหัวท้ายไม่เป็นไร)</summary>
    public static bool TryParseHex(string? text, out byte r, out byte g, out byte b)
    {
        r = g = b = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string t = text.Trim().TrimStart('#');
        if (t.Length == 3) t = string.Concat(t[0], t[0], t[1], t[1], t[2], t[2]);
        if (t.Length != 6) return false;
        if (!int.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int v)) return false;
        r = (byte)(v >> 16);
        g = (byte)(v >> 8);
        b = (byte)v;
        return true;
    }

    public static string ToHex(byte r, byte g, byte b) => $"#{r:X2}{g:X2}{b:X2}";

    /// <summary>H 0-360, S 0-100, V 0-100</summary>
    public static (double H, double S, double V) ToHsv(byte r, byte g, byte b)
    {
        double rf = r / 255.0, gf = g / 255.0, bf = b / 255.0;
        double max = Math.Max(rf, Math.Max(gf, bf)), min = Math.Min(rf, Math.Min(gf, bf));
        double d = max - min;
        double h = 0;
        if (d > 1e-9)
        {
            if (max == rf) h = 60 * (((gf - bf) / d) % 6);
            else if (max == gf) h = 60 * (((bf - rf) / d) + 2);
            else h = 60 * (((rf - gf) / d) + 4);
            if (h < 0) h += 360;
        }
        double s = max <= 1e-9 ? 0 : d / max;
        return (h, s * 100, max * 100);
    }

    /// <summary>H 0-360, S และ L เป็นเปอร์เซ็นต์ 0-100</summary>
    public static (double H, double S, double L) ToHsl(byte r, byte g, byte b)
    {
        double rf = r / 255.0, gf = g / 255.0, bf = b / 255.0;
        double max = Math.Max(rf, Math.Max(gf, bf)), min = Math.Min(rf, Math.Min(gf, bf));
        double l = (max + min) / 2, d = max - min, h = 0, s = 0;
        if (d > 1e-9)
        {
            s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
            if (max == rf) h = ((gf - bf) / d + (gf < bf ? 6 : 0)) * 60;
            else if (max == gf) h = ((bf - rf) / d + 2) * 60;
            else h = ((rf - gf) / d + 4) * 60;
        }
        return (h, s * 100, l * 100);
    }

    public static (byte R, byte G, byte B) FromHsv(double h, double s, double v)
    {
        h = ((h % 360) + 360) % 360;
        s = Math.Clamp(s, 0, 100) / 100.0;
        v = Math.Clamp(v, 0, 100) / 100.0;
        double c = v * s;
        double x = c * (1 - Math.Abs((h / 60) % 2 - 1));
        double m = v - c;
        (double r, double g, double b) = h switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        return (To255(r + m), To255(g + m), To255(b + m));
    }

    private static byte To255(double v) => (byte)Math.Clamp((int)Math.Round(v * 255), 0, 255);
}

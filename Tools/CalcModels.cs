using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace NotchLite;

// ตรรกะของแท็บ "คำนวณ": ตัวคิดเลขจากข้อความ / แปลงหน่วย / ประวัติสีที่จิ้มไว้
// ไม่พึ่ง WPF (ทดสอบได้ตรง ๆ) และไม่ส่งอะไรออกจากเครื่อง

/// <summary>ตัวคิดเลขจากข้อความ: + - * / ^ % วงเล็บ, ฟังก์ชัน (sqrt abs sin cos tan ln log exp round floor ceil), ค่าคงที่ pi e</summary>
internal static class ExprEval
{
    public const int MaxLength = 200;
    private const int MaxDepth = 60;

    public sealed class EvalError : Exception
    {
        public EvalError(string msg) : base(msg) { }
    }

    /// <summary>คำนวณ true = ได้ค่า (value เป็นจำนวนจริงจำกัด) false = error บอกสั้น ๆ (ภาษาไทย)</summary>
    public static bool TryEval(string? text, out double value, out string error)
    {
        value = 0;
        error = "";
        if (string.IsNullOrWhiteSpace(text)) { error = PureLoc.T("ว่าง", "empty"); return false; }
        if (text.Length > MaxLength) { error = PureLoc.T("ยาวเกินไป", "too long"); return false; }
        try
        {
            var p = new Parser(Normalize(text));
            value = p.ParseAll();
            if (double.IsNaN(value) || double.IsInfinity(value)) { error = PureLoc.T("คำนวณไม่ได้", "cannot calculate"); return false; }
            if (value == 0) value = 0;   // -0 -> 0
            return true;
        }
        catch (EvalError e) { error = e.Message; return false; }
        catch (Exception) { error = PureLoc.T("คำนวณไม่ได้", "cannot calculate"); return false; }
    }

    /// <summary>เลขไทย -> เลขอารบิก, สัญลักษณ์คูณหารลบแบบอื่น -> มาตรฐาน</summary>
    public static string Normalize(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s)
        {
            if (c >= '\u0E50' && c <= '\u0E59') sb.Append((char)('0' + (c - '\u0E50')));
            else if (c == '×' || c == '✕' || c == '·') sb.Append('*');
            else if (c == '÷' || c == '∕') sb.Append('/');
            else if (c == '−' || c == '–' || c == '—') sb.Append('-');
            else if (c == '＋') sb.Append('+');
            else if (c == '（') sb.Append('(');
            else if (c == '）') sb.Append(')');
            else sb.Append(c);
        }
        return sb.ToString();
    }

    private struct Val
    {
        public double V;
        public bool Pct;   // ค่านี้มาจาก "ตัวเลข%" ล้วน ๆ (ใช้กับ 100+10% = 110)
    }

    private sealed class Parser
    {
        private readonly string _s;
        private int _i;
        private int _depth;

        public Parser(string s) { _s = s; }

        public double ParseAll()
        {
            var v = ParseExpr();
            SkipWs();
            if (_i < _s.Length) throw new EvalError(PureLoc.T("อ่านไม่ออกตรง '" + _s[_i] + "'", "cannot read at '" + _s[_i] + "'"));
            return v.V;
        }

        private void SkipWs() { while (_i < _s.Length && char.IsWhiteSpace(_s[_i])) _i++; }

        private bool Peek(char c)
        {
            SkipWs();
            return _i < _s.Length && _s[_i] == c;
        }

        private Val ParseExpr()
        {
            var left = ParseTerm();
            while (true)
            {
                if (Peek('+'))
                {
                    _i++;
                    var r = ParseTerm();
                    double add = r.Pct ? left.V * r.V : r.V;
                    left = new Val { V = left.V + add };
                }
                else if (Peek('-'))
                {
                    _i++;
                    var r = ParseTerm();
                    double sub = r.Pct ? left.V * r.V : r.V;
                    left = new Val { V = left.V - sub };
                }
                else return left;
            }
        }

        private Val ParseTerm()
        {
            var left = ParseUnary();
            while (true)
            {
                if (Peek('*')) { _i++; left = new Val { V = left.V * ParseUnary().V }; }
                else if (Peek('/'))
                {
                    _i++;
                    double d = ParseUnary().V;
                    if (d == 0) throw new EvalError(PureLoc.T("หารด้วยศูนย์ไม่ได้", "cannot divide by zero"));
                    left = new Val { V = left.V / d };
                }
                else if (StartsImplicit()) left = new Val { V = left.V * ParseUnary().V };   // 2(3+4)  2pi  3sqrt(4)
                else return left;
            }
        }

        private bool StartsImplicit()
        {
            SkipWs();
            if (_i >= _s.Length) return false;
            char c = _s[_i];
            return c == '(' || char.IsLetter(c);
        }

        private Val ParseUnary()
        {
            SkipWs();
            if (_i < _s.Length && (_s[_i] == '-' || _s[_i] == '+'))
            {
                bool neg = _s[_i] == '-';
                _i++;
                if (++_depth > MaxDepth) throw new EvalError(PureLoc.T("ซ้อนลึกเกินไป", "nested too deeply"));
                var v = ParseUnary();
                _depth--;
                return new Val { V = neg ? -v.V : v.V };
            }
            return ParsePow();
        }

        private Val ParsePow()
        {
            var b = ParsePostfix();
            if (Peek('^'))
            {
                _i++;
                if (++_depth > MaxDepth) throw new EvalError(PureLoc.T("ซ้อนลึกเกินไป", "nested too deeply"));
                var e = ParseUnary();   // ยกกำลังเป็นแบบชิดขวา และรับเลขยกกำลังติดลบได้ (2^-2)
                _depth--;
                double r = Math.Pow(b.V, e.V);
                if (double.IsNaN(r) || double.IsInfinity(r)) throw new EvalError(PureLoc.T("คำนวณไม่ได้", "cannot calculate"));
                return new Val { V = r };
            }
            return b;
        }

        private Val ParsePostfix()
        {
            var v = ParsePrimary();
            bool pct = false;
            while (Peek('%'))
            {
                _i++;
                v.V /= 100.0;
                pct = true;
            }
            v.Pct = pct;
            return v;
        }

        private Val ParsePrimary()
        {
            SkipWs();
            if (_i >= _s.Length) throw new EvalError(PureLoc.T("นิพจน์ไม่ครบ", "incomplete expression"));
            char c = _s[_i];

            if (c == '(')
            {
                _i++;
                if (++_depth > MaxDepth) throw new EvalError(PureLoc.T("ซ้อนลึกเกินไป", "nested too deeply"));
                var v = ParseExpr();
                _depth--;
                if (!Peek(')')) throw new EvalError(PureLoc.T("วงเล็บไม่ครบ", "missing bracket"));
                _i++;
                return new Val { V = v.V };
            }

            if (char.IsDigit(c) || c == '.') return new Val { V = ParseNumber() };

            if (char.IsLetter(c))
            {
                int st = _i;
                while (_i < _s.Length && (char.IsLetter(_s[_i]) || char.IsDigit(_s[_i]) && _i > st && FuncDigitOk(st))) _i++;
                string name = _s.Substring(st, _i - st).ToLowerInvariant();

                if (name == "pi" || name == "π") return new Val { V = Math.PI };
                if (name == "e") return new Val { V = Math.E };

                if (!Peek('(')) throw new EvalError(PureLoc.T("ไม่รู้จัก '" + name + "'", "unknown '" + name + "'"));
                _i++;
                if (++_depth > MaxDepth) throw new EvalError(PureLoc.T("ซ้อนลึกเกินไป", "nested too deeply"));
                var arg = ParseExpr();
                _depth--;
                if (!Peek(')')) throw new EvalError(PureLoc.T("วงเล็บไม่ครบ", "missing bracket"));
                _i++;
                return new Val { V = Apply(name, arg.V) };
            }

            throw new EvalError(PureLoc.T("อ่านไม่ออกตรง '" + c + "'", "cannot read at '" + c + "'"));
        }

        // ชื่อฟังก์ชันที่มีเลขลงท้าย (log2) เท่านั้นที่ให้มีตัวเลขในชื่อ
        private bool FuncDigitOk(int start) => _s.Substring(start, _i - start).StartsWith("log", StringComparison.OrdinalIgnoreCase);

        private static double Apply(string f, double x)
        {
            double r;
            switch (f)
            {
                case "sqrt": if (x < 0) throw new EvalError(PureLoc.T("รากของเลขติดลบไม่ได้", "square root of a negative number")); r = Math.Sqrt(x); break;
                case "abs": r = Math.Abs(x); break;
                case "sin": r = Math.Sin(x * Math.PI / 180.0); break;
                case "cos": r = Math.Cos(x * Math.PI / 180.0); break;
                case "tan": r = Math.Tan(x * Math.PI / 180.0); break;
                case "asin": r = Math.Asin(x) * 180.0 / Math.PI; break;
                case "acos": r = Math.Acos(x) * 180.0 / Math.PI; break;
                case "atan": r = Math.Atan(x) * 180.0 / Math.PI; break;
                case "ln": if (x <= 0) throw new EvalError(PureLoc.T("ln ต้องใช้เลขมากกว่า 0", "ln needs a number above 0")); r = Math.Log(x); break;
                case "log": case "log10": if (x <= 0) throw new EvalError(PureLoc.T("log ต้องใช้เลขมากกว่า 0", "log needs a number above 0")); r = Math.Log10(x); break;
                case "log2": if (x <= 0) throw new EvalError(PureLoc.T("log ต้องใช้เลขมากกว่า 0", "log needs a number above 0")); r = Math.Log2(x); break;
                case "exp": r = Math.Exp(x); break;
                case "round": r = Math.Round(x, MidpointRounding.AwayFromZero); break;
                case "floor": r = Math.Floor(x); break;
                case "ceil": r = Math.Ceiling(x); break;
                default: throw new EvalError(PureLoc.T("ไม่รู้จักฟังก์ชัน '" + f + "'", "unknown function '" + f + "'"));
            }
            if (double.IsNaN(r) || double.IsInfinity(r)) throw new EvalError(PureLoc.T("คำนวณไม่ได้", "cannot calculate"));
            // sin(180) ควรได้ 0 ไม่ใช่ 1.2e-16, cos(60) ควรได้ 0.5 พอดี
            if (f is "sin" or "cos" or "tan" or "asin" or "acos" or "atan") r = Math.Round(r, 12);
            if (Math.Abs(r) < 1e-14) r = 0;
            return r;
        }

        private double ParseNumber()
        {
            var sb = new StringBuilder();
            bool dot = false;
            while (_i < _s.Length)
            {
                char c = _s[_i];
                if (char.IsDigit(c)) { sb.Append(c); _i++; }
                else if (c == '.' && !dot) { dot = true; sb.Append(c); _i++; }
                else if (c == ',' && !dot && IsThousandsComma(_i)) { _i++; }   // 1,234,567
                else break;
            }
            // เลขชี้กำลังแบบ 1e3 / 2.5e-4 (ต้องตามด้วยตัวเลขจริง ไม่งั้นปล่อยให้ e เป็นค่าคงที่ของ 2e)
            if (_i < _s.Length && (_s[_i] == 'e' || _s[_i] == 'E'))
            {
                int j = _i + 1;
                if (j < _s.Length && (_s[j] == '+' || _s[j] == '-')) j++;
                if (j < _s.Length && char.IsDigit(_s[j]))
                {
                    sb.Append('E');
                    _i++;
                    if (_s[_i] == '+' || _s[_i] == '-') { sb.Append(_s[_i]); _i++; }
                    while (_i < _s.Length && char.IsDigit(_s[_i])) { sb.Append(_s[_i]); _i++; }
                }
            }
            string t = sb.ToString();
            if (t == "." || t.Length == 0) throw new EvalError(PureLoc.T("อ่านตัวเลขไม่ออก", "cannot read the number"));
            if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                throw new EvalError(PureLoc.T("อ่านตัวเลขไม่ออก", "cannot read the number"));
            return v;
        }

        // คอมมาที่ตามด้วยเลข 3 หลักพอดี (และไม่มีเลขต่อ) = ตัวคั่นหลักพัน
        private bool IsThousandsComma(int at)
        {
            if (at + 3 >= _s.Length) return false;
            for (int k = 1; k <= 3; k++) if (!char.IsDigit(_s[at + k])) return false;
            if (at + 4 < _s.Length && char.IsDigit(_s[at + 4])) return false;
            return true;
        }
    }

    // ---------- แสดงผล ----------

    /// <summary>จัดรูปตัวเลขให้อ่านง่าย: ไม่เกิน ~10 หลักสำคัญ ตัดศูนย์ท้าย (group = ใส่คอมมาหลักพัน)</summary>
    public static string Format(double v, bool group = false)
    {
        if (double.IsNaN(v) || double.IsInfinity(v)) return "—";
        if (v == 0) return "0";
        double a = Math.Abs(v);
        if (a >= 1e15) return v.ToString("G10", CultureInfo.InvariantCulture).Replace("E+", "e").Replace("E", "e");
        if (a < 1e-9) return v.ToString("G6", CultureInfo.InvariantCulture).Replace("E-0", "e-").Replace("E-", "e-");

        // 10 หลักสำคัญ: เลขตั้งแต่ 1 ขึ้นไป = 10 - จำนวนหลักหน้าจุด, เลขน้อยกว่า 1 = 10 + จำนวนศูนย์หลังจุด
        int decimals = a >= 1
            ? Math.Max(0, 10 - ((int)Math.Floor(Math.Log10(a)) + 1))
            : 10 + (int)Math.Floor(-Math.Log10(a));
        decimals = Math.Min(decimals, 15);
        double rounded = Math.Round(v, decimals, MidpointRounding.AwayFromZero);
        string fmt = (group ? "#,##0." : "0.") + new string('#', Math.Max(1, decimals));
        string s = rounded.ToString(fmt, CultureInfo.InvariantCulture);
        if (s == "-0") s = "0";
        return s;
    }
}

// ------------------------------------------------------------------ แปลงหน่วย

internal sealed record UnitDef(string Sym, string Th, string En, double ToBase, double Offset = 0);

internal sealed record UnitCategory(string Key, string Th, string En, UnitDef[] Units)
{
    public string Name(bool thai) => thai ? Th : En;
}

internal static class UnitConv
{
    // ค่าแปลงเป็นหน่วยฐาน: base = value * ToBase + Offset  (ใช้ Offset กับอุณหภูมิเท่านั้น ฐาน = °C)
    public static readonly UnitCategory[] Categories =
    {
        new("length", "ความยาว", "Length", new UnitDef[]
        {
            new("mm", "มิลลิเมตร", "millimetre", 0.001),
            new("cm", "เซนติเมตร", "centimetre", 0.01),
            new("m", "เมตร", "metre", 1),
            new("km", "กิโลเมตร", "kilometre", 1000),
            new("in", "นิ้ว", "inch", 0.0254),
            new("ft", "ฟุต", "foot", 0.3048),
            new("yd", "หลา", "yard", 0.9144),
            new("mi", "ไมล์", "mile", 1609.344),
            new("วา", "วา (2 เมตร)", "wa (Thai, 2 m)", 2),
        }),
        new("weight", "น้ำหนัก", "Weight", new UnitDef[]
        {
            new("mg", "มิลลิกรัม", "milligram", 0.000001),
            new("g", "กรัม", "gram", 0.001),
            new("ขีด", "ขีด (100 กรัม)", "khit (Thai, 100 g)", 0.1),
            new("kg", "กิโลกรัม", "kilogram", 1),
            new("t", "ตัน", "tonne", 1000),
            new("oz", "ออนซ์", "ounce", 0.028349523125),
            new("lb", "ปอนด์", "pound", 0.45359237),
        }),
        new("area", "พื้นที่", "Area", new UnitDef[]
        {
            new("cm²", "ตารางเซนติเมตร", "square cm", 0.0001),
            new("m²", "ตารางเมตร", "square metre", 1),
            new("ตร.ว.", "ตารางวา (4 ตร.ม.)", "square wa (4 m²)", 4),
            new("งาน", "งาน (400 ตร.ม.)", "ngan (400 m²)", 400),
            new("ไร่", "ไร่ (1,600 ตร.ม.)", "rai (1,600 m²)", 1600),
            new("ha", "เฮกตาร์", "hectare", 10000),
            new("km²", "ตารางกิโลเมตร", "square km", 1000000),
            new("ft²", "ตารางฟุต", "square foot", 0.09290304),
            new("ac", "เอเคอร์", "acre", 4046.8564224),
        }),
        new("volume", "ปริมาตร", "Volume", new UnitDef[]
        {
            new("mL", "มิลลิลิตร", "millilitre", 0.001),
            new("L", "ลิตร", "litre", 1),
            new("m³", "ลูกบาศก์เมตร", "cubic metre", 1000),
            new("tsp", "ช้อนชา (US)", "teaspoon (US)", 0.00492892159375),
            new("tbsp", "ช้อนโต๊ะ (US)", "tablespoon (US)", 0.01478676478125),
            new("cup", "ถ้วย (US)", "cup (US)", 0.2365882365),
            new("fl oz", "ฟลูอิดออนซ์ (US)", "fluid ounce (US)", 0.0295735295625),
            new("gal", "แกลลอน (US)", "gallon (US)", 3.785411784),
        }),
        new("temp", "อุณหภูมิ", "Temperature", new UnitDef[]
        {
            new("°C", "เซลเซียส", "Celsius", 1, 0),
            new("°F", "ฟาเรนไฮต์", "Fahrenheit", 5.0 / 9.0, -32.0 * 5.0 / 9.0),
            new("K", "เคลวิน", "Kelvin", 1, -273.15),
        }),
        new("speed", "ความเร็ว", "Speed", new UnitDef[]
        {
            new("m/s", "เมตรต่อวินาที", "metre/second", 1),
            new("km/h", "กิโลเมตรต่อชั่วโมง", "km/hour", 1.0 / 3.6),
            new("mph", "ไมล์ต่อชั่วโมง", "miles/hour", 0.44704),
            new("kn", "นอต", "knot", 1852.0 / 3600.0),
            new("ft/s", "ฟุตต่อวินาที", "feet/second", 0.3048),
        }),
        new("data", "ข้อมูล", "Data", new UnitDef[]
        {
            new("bit", "บิต", "bit", 0.125),
            new("B", "ไบต์", "byte", 1),
            new("KB", "กิโลไบต์ (1,024 B)", "kilobyte (1,024 B)", 1024),
            new("MB", "เมกะไบต์", "megabyte", 1024.0 * 1024),
            new("GB", "กิกะไบต์", "gigabyte", 1024.0 * 1024 * 1024),
            new("TB", "เทระไบต์", "terabyte", 1024.0 * 1024 * 1024 * 1024),
        }),
        new("time", "เวลา", "Time", new UnitDef[]
        {
            new("ms", "มิลลิวินาที", "millisecond", 0.001),
            new("s", "วินาที", "second", 1),
            new("min", "นาที", "minute", 60),
            new("h", "ชั่วโมง", "hour", 3600),
            new("d", "วัน", "day", 86400),
            new("wk", "สัปดาห์", "week", 604800),
        }),
    };

    /// <summary>แปลงค่าจากหน่วย from เป็นหน่วย to ในหมวดเดียวกัน</summary>
    public static double Convert(UnitCategory cat, int from, int to, double value)
    {
        var f = cat.Units[from];
        var t = cat.Units[to];
        double b = value * f.ToBase + f.Offset;
        return (b - t.Offset) / t.ToBase;
    }
}

// ------------------------------------------------------------------ สี

internal static class ColorText
{
    public static string Rgb(byte r, byte g, byte b) => $"rgb({r}, {g}, {b})";

    public static string Hsl(byte r, byte g, byte b)
    {
        var (h, s, l) = ColorMath.ToHsl(r, g, b);
        return string.Create(CultureInfo.InvariantCulture, $"hsl({Math.Round(h):0}, {Math.Round(s):0}%, {Math.Round(l):0}%)");
    }

    /// <summary>"#RRGGBB" ตัวพิมพ์ใหญ่ หรือ null ถ้าอ่านไม่ได้</summary>
    public static string? NormalizeHex(string? s)
        => ColorMath.TryParseHex(s, out byte r, out byte g, out byte b) ? ColorMath.ToHex(r, g, b) : null;
}

/// <summary>ประวัติสีที่จิ้มไว้ล่าสุด (ใหม่สุดอยู่หน้า ไม่ซ้ำ) เก็บเป็นไฟล์ colors.json ในโฟลเดอร์ข้อมูลของ NotchLite</summary>
internal sealed class ColorHistoryStore
{
    public const int Max = 10;
    private readonly string _file;
    public List<string> Items { get; private set; }

    public ColorHistoryStore(string dir)
    {
        _file = Path.Combine(dir, "colors.json");
        var raw = JsonFile.ReadList<string>(_file);
        Items = new List<string>();
        foreach (var s in raw)
        {
            var h = ColorText.NormalizeHex(s);
            if (h != null && !Items.Contains(h) && Items.Count < Max) Items.Add(h);
        }
    }

    /// <summary>เพิ่มสี (ถ้ามีอยู่แล้วย้ายขึ้นหน้าสุด) คืน hex ที่จัดรูปแล้ว หรือ null ถ้าสีอ่านไม่ได้</summary>
    public string? Add(string hex)
    {
        var h = ColorText.NormalizeHex(hex);
        if (h == null) return null;
        Items.Remove(h);
        Items.Insert(0, h);
        if (Items.Count > Max) Items.RemoveRange(Max, Items.Count - Max);
        Save();
        return h;
    }

    public bool Remove(string hex)
    {
        var h = ColorText.NormalizeHex(hex);
        if (h == null || !Items.Remove(h)) return false;
        Save();
        return true;
    }

    public void Clear()
    {
        if (Items.Count == 0) return;
        Items.Clear();
        Save();
    }

    public bool Save() => JsonFile.WriteList(_file, Items);
}

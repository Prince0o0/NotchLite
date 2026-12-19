using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace NotchLite;

/// <summary>
/// OCR คัดลอกข้อความจากหน้าจอ: กด Ctrl+Alt+T -> ลากเลือกพื้นที่ -> อ่านด้วย Windows OCR
/// -> ข้อความเข้าคลิปบอร์ด + แจ้งที่ notch
/// ภาษาที่อ่านได้ขึ้นกับแพ็กภาษา OCR ที่ติดตั้งใน Windows (ไทย / อังกฤษ)
/// </summary>
internal sealed class ScreenOcr : IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const int HotkeyId = 0x4E4C;
    private const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_NOREPEAT = 0x4000;
    private const uint VK_T = 0x54;

    public const string HotkeyText = "Ctrl + Alt + T";

    private static AppSettings S => AppSettings.Current;

    /// <summary>กำลังให้ลากเลือกพื้นที่อยู่ (ให้ notch งดตอบสนองการชี้เมาส์)</summary>
    public static volatile bool Selecting;

    private readonly MessageWindow _msg;
    private readonly Action<HudMessage> _hud;
    private readonly System.Windows.Threading.Dispatcher _ui;
    private bool _registered, _running, _disposed;

    /// <summary>true = ลงทะเบียนปุ่มลัดไม่ได้ (มีโปรแกรมอื่นใช้อยู่)</summary>
    public bool HotkeyBlocked { get; private set; }

    public ScreenOcr(System.Windows.Threading.Dispatcher ui, Action<HudMessage> hud)
    {
        _ui = ui;
        _hud = hud;
        _msg = new MessageWindow("NotchLiteOcr");
        _msg.Message += (m, w, lp) =>
        {
            if (m == WM_HOTKEY && w.ToInt32() == HotkeyId)
                _ui.BeginInvoke(new Action(() => _ = RunAsync()));
        };
        Apply();
    }

    /// <summary>เปิด/ปิดปุ่มลัดตามการตั้งค่า</summary>
    public void Apply()
    {
        if (_disposed) return;
        if (S.OcrEnabled && !_registered)
        {
            _registered = RegisterHotKey(_msg.Handle, HotkeyId, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VK_T);
            HotkeyBlocked = !_registered;
        }
        else if (!S.OcrEnabled && _registered)
        {
            UnregisterHotKey(_msg.Handle, HotkeyId);
            _registered = false;
            HotkeyBlocked = false;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_registered) UnregisterHotKey(_msg.Handle, HotkeyId);
        _msg.Dispose();
    }

    // ---------- ขั้นตอนหลัก ----------

    private async Task RunAsync()
    {
        if (_running || Selecting || !S.OcrEnabled) return;
        _running = true;
        try
        {
            // จับภาพจอที่เมาส์อยู่ก่อนจะมีอะไรมาบัง
            var screen = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position);
            using var shot = OcrOverlayWindow.Capture(screen.Bounds);

            System.Drawing.Rectangle? sel;
            Selecting = true;
            try
            {
                var win = new OcrOverlayWindow(OcrOverlayWindow.ToBitmapSource(shot), screen.Bounds);
                win.Show();
                sel = await win.Result;
            }
            finally { Selecting = false; }
            if (sel == null) return;

            string text;
            try { text = await RecognizeAsync(shot, sel.Value); }
            catch (NoOcrLanguageException)
            {
                _hud(new HudMessage("\uE7BA", Loc.T("ไม่มีแพ็กภาษา OCR", "No OCR language pack"), Loc.T("ดูที่ตั้งค่า", "See Settings"), "#FF9F0A", null, 3200));
                return;
            }

            text = text.Trim();
            if (text.Length == 0)
            {
                _hud(new HudMessage("\uE7BA", Loc.T("ไม่พบข้อความ", "No text found"), "", null, null, 1800));
                return;
            }

            if (!SetClipboard(text))
            {
                _hud(new HudMessage("\uE7BA", Loc.T("คัดลอกไม่สำเร็จ", "Copy failed"), "", "#FF453A", null, 2000));
                return;
            }
            _hud(new HudMessage("\uE8C8", Loc.T("คัดลอกข้อความแล้ว", "Text copied"), Loc.T($"{text.Length} ตัวอักษร", $"{text.Length} characters"), "#34C759", null, 2000));
        }
        catch
        {
            _hud(new HudMessage("\uE7BA", Loc.T("อ่านข้อความไม่สำเร็จ", "Could not read the text"), "", "#FF453A", null, 2200));
        }
        finally
        {
            Selecting = false;
            _running = false;
        }
    }

    private static bool SetClipboard(string text)
    {
        for (int i = 0; i < 3; i++)
        {
            try { System.Windows.Clipboard.SetDataObject(text, true); return true; }
            catch { System.Threading.Thread.Sleep(80); }
        }
        return false;
    }

    // ---------- OCR ----------

    private sealed class NoOcrLanguageException : Exception { }

    private static List<(string tag, Windows.Media.Ocr.OcrEngine engine)> CreateEngines()
    {
        var list = new List<(string, Windows.Media.Ocr.OcrEngine)>();
        var langs = Windows.Media.Ocr.OcrEngine.AvailableRecognizerLanguages;
        foreach (var prefix in new[] { "th", "en" })
        {
            var lang = langs.FirstOrDefault(l => l.LanguageTag.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
            if (lang == null) continue;
            var e = Windows.Media.Ocr.OcrEngine.TryCreateFromLanguage(lang);
            if (e != null) list.Add((prefix, e));
        }
        if (list.Count == 0)
        {
            var e = Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages();
            if (e != null) list.Add((e.RecognizerLanguage.LanguageTag, e));
        }
        return list;
    }

    /// <summary>บอกว่า Windows นี้อ่านภาษาอะไรได้บ้าง (โชว์ในหน้าตั้งค่า)</summary>
    public static string LanguageStatus()
    {
        try
        {
            var tags = Windows.Media.Ocr.OcrEngine.AvailableRecognizerLanguages.Select(l => l.LanguageTag).ToList();
            bool th = tags.Any(t => t.StartsWith("th", StringComparison.OrdinalIgnoreCase));
            bool en = tags.Any(t => t.StartsWith("en", StringComparison.OrdinalIgnoreCase));
            if (th && en) return Loc.T("พร้อมอ่าน: ไทย + อังกฤษ", "Ready: Thai + English");
            if (th) return Loc.T("พร้อมอ่าน: ไทย (ยังไม่มีแพ็กอังกฤษ)", "Ready: Thai (no English pack yet)");
            if (en) return Loc.T("พร้อมอ่าน: อังกฤษ (ยังไม่มีแพ็กภาษาไทย)", "Ready: English (no Thai pack yet)");
            if (tags.Count > 0) return Loc.T("พร้อมอ่าน: ", "Ready: ") + string.Join(", ", tags);
            return Loc.T("ยังไม่มีแพ็กภาษา OCR ในเครื่อง", "No OCR language pack on this PC");
        }
        catch { return Loc.T("ตรวจสอบภาษา OCR ไม่ได้", "Could not check OCR languages"); }
    }

    private static async Task<string> RecognizeAsync(System.Drawing.Bitmap shot, System.Drawing.Rectangle r)
    {
        var engines = CreateEngines();
        if (engines.Count == 0) throw new NoOcrLanguageException();

        using var crop = Prepare(shot, r);
        string text = await RunEnginesAsync(engines, crop);

        // ตัวหนังสือสว่างบนพื้นมืด (ธีมมืด) Windows OCR มักอ่านพลาด: ลองกลับสีอีกรอบถ้าได้น้อยมาก
        if (text.Trim().Length < 3)
        {
            using var inv = Invert(crop);
            string t2 = await RunEnginesAsync(engines, inv);
            if (t2.Trim().Length > text.Trim().Length) text = t2;
        }
        return text;
    }

    private static async Task<string> RunEnginesAsync(
        List<(string tag, Windows.Media.Ocr.OcrEngine engine)> engines, System.Drawing.Bitmap bmp)
    {
        byte[] png;
        using (var ms = new MemoryStream())
        {
            bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
            png = ms.ToArray();
        }

        using var ras = new Windows.Storage.Streams.InMemoryRandomAccessStream();
        using (var w = new Windows.Storage.Streams.DataWriter(ras))
        {
            w.WriteBytes(png);
            await w.StoreAsync();
            w.DetachStream();
        }
        ras.Seek(0);

        var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(ras);
        using var sb = await decoder.GetSoftwareBitmapAsync(
            Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied);

        string? thText = null, enText = null, other = null;
        foreach (var (tag, eng) in engines)
        {
            var res = await eng.RecognizeAsync(sb);
            string t = Format(res, thai: tag.StartsWith("th", StringComparison.OrdinalIgnoreCase));
            if (tag.StartsWith("th", StringComparison.OrdinalIgnoreCase)) thText = t;
            else if (tag.StartsWith("en", StringComparison.OrdinalIgnoreCase)) enText = t;
            else other = t;
        }

        if (thText != null && enText != null)
        {
            // ถ้าที่อ่านโดยเอนจินไทยส่วนใหญ่เป็นตัวไทย ใช้ผลนั้น ไม่งั้นใช้ผลอังกฤษ (ตัวละตินแม่นกว่า)
            int letters = thText.Count(char.IsLetter);
            int thai = thText.Count(IsThai);
            if (letters > 0 && thai * 10 >= letters * 3) return thText;
            return enText.Trim().Length > 0 ? enText : thText;
        }
        return thText ?? enText ?? other ?? "";
    }

    private static bool IsThai(char c) => c >= '\u0E00' && c <= '\u0E7F';

    private static readonly Regex ThaiGap = new(@"(?<=[\u0E00-\u0E7F]) (?=[\u0E00-\u0E7F])", RegexOptions.Compiled);

    private static string Format(Windows.Media.Ocr.OcrResult res, bool thai)
    {
        var sb = new StringBuilder();
        foreach (var line in res.Lines)
        {
            string t = line.Text;
            // Windows OCR ใส่ช่องว่างระหว่างคำไทยเกินจริง ตัดช่องว่างระหว่างตัวอักษรไทยออก
            if (thai) t = ThaiGap.Replace(t, "");
            if (sb.Length > 0) sb.Append('\n');
            sb.Append(t);
        }
        return sb.ToString();
    }

    /// <summary>ตัดภาพและขยายภาพเล็กเป็น 2 เท่า (อ่านแม่นขึ้น) ไม่เกินขนาดสูงสุดที่เอนจินรับได้</summary>
    private static System.Drawing.Bitmap Prepare(System.Drawing.Bitmap src, System.Drawing.Rectangle r)
    {
        double scale = (long)r.Width * r.Height < 1_000_000 ? 2.0 : 1.0;
        double max = Windows.Media.Ocr.OcrEngine.MaxImageDimension;
        scale = Math.Min(scale, max / Math.Max(r.Width, r.Height));
        int w = Math.Max(1, (int)(r.Width * scale));
        int h = Math.Max(1, (int)(r.Height * scale));

        var bmp = new System.Drawing.Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = System.Drawing.Graphics.FromImage(bmp);
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
        g.DrawImage(src, new System.Drawing.Rectangle(0, 0, w, h), r, System.Drawing.GraphicsUnit.Pixel);
        return bmp;
    }

    private static System.Drawing.Bitmap Invert(System.Drawing.Bitmap src)
    {
        var bmp = new System.Drawing.Bitmap(src.Width, src.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = System.Drawing.Graphics.FromImage(bmp);
        var m = new System.Drawing.Imaging.ColorMatrix(new[]
        {
            new float[] { -1, 0, 0, 0, 0 },
            new float[] { 0, -1, 0, 0, 0 },
            new float[] { 0, 0, -1, 0, 0 },
            new float[] { 0, 0, 0, 1, 0 },
            new float[] { 1, 1, 1, 0, 1 },
        });
        using var ia = new System.Drawing.Imaging.ImageAttributes();
        ia.SetColorMatrix(m);
        g.DrawImage(src, new System.Drawing.Rectangle(0, 0, src.Width, src.Height),
            0, 0, src.Width, src.Height, System.Drawing.GraphicsUnit.Pixel, ia);
        return bmp;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}

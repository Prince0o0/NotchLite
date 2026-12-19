using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace NotchLite;

public enum ClipKind { Text, Image, Files }

/// <summary>หนึ่งรายการในประวัติคลิปบอร์ด</summary>
public sealed class ClipItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public ClipKind Kind { get; set; }

    public string? Text { get; set; }            // ข้อความ
    public string[]? Paths { get; set; }         // ไฟล์ที่คัดลอก
    public int Width { get; set; }               // รูป
    public int Height { get; set; }
    public DateTime Time { get; set; } = DateTime.Now;
    public string Hash { get; set; } = "";
    public bool Pinned { get; set; }             // ปักหมุด: อยู่บนสุด ไม่ถูกตัดตามจำนวนและไม่ถูกล้าง
}

/// <summary>
/// ฟังคลิปบอร์ดของ Windows แล้วเก็บประวัติ (ข้อความ / รูป / ไฟล์ที่คัดลอก) ล่าสุดอยู่บนสุด
/// รูปเก็บเป็น PNG ที่ %LocalAppData%\NotchLite\clips รายการเก็บใน clipboard.json
/// </summary>
internal sealed class ClipboardService : IDisposable
{
    private const int WM_CLIPBOARDUPDATE = 0x031D;
    private const int MaxTextChars = 200_000;
    private const long MaxImagePixels = 36_000_000;

    private static AppSettings S => AppSettings.Current;

    public static readonly string Dir = Path.Combine(AppSettings.DataDir, "clips");
    private static readonly string IndexFile = Path.Combine(AppSettings.DataDir, "clipboard.json");

    private readonly MessageWindow _msg;
    private readonly DispatcherTimer _debounce;
    private readonly List<ClipItem> _items = new(); // ใหม่สุดอยู่หน้าสุด
    private uint _selfSeq;
    private bool _busy, _again, _disposed;
    private bool _lastRemember = AppSettings.Current.ClipboardRemember;

    /// <summary>รายการทั้งหมด (ใหม่สุดก่อน)</summary>
    public IReadOnlyList<ClipItem> Items => _items;

    /// <summary>รายการเปลี่ยน (เรียกบน UI thread)</summary>
    public event Action? Changed;

    public ClipboardService(Dispatcher ui)
    {
        Load();

        _debounce = new DispatcherTimer(DispatcherPriority.Background, ui) { Interval = TimeSpan.FromMilliseconds(150) };
        _debounce.Tick += (_, _) => { _debounce.Stop(); _ = CaptureAsync(); };

        _msg = new MessageWindow("NotchLiteClipboard");
        _msg.Message += (m, _, _) =>
        {
            if (m == WM_CLIPBOARDUPDATE) { _debounce.Stop(); _debounce.Start(); }
        };
        AddClipboardFormatListener(_msg.Handle);
    }

    public static string ImagePath(ClipItem it) => Path.Combine(Dir, it.Id + ".png");

    /// <summary>เรียกเมื่อตั้งค่าเปลี่ยน</summary>
    public void ApplySettings()
    {
        bool pruned = Prune();
        bool remChanged = _lastRemember != S.ClipboardRemember;
        _lastRemember = S.ClipboardRemember;
        if (pruned) Changed?.Invoke();
        if (pruned || remChanged) Persist();
    }

    // ---------- อ่านคลิปบอร์ด ----------

    private async Task CaptureAsync()
    {
        if (_disposed) return;
        if (_busy) { _again = true; return; }
        _busy = true;
        try
        {
            do
            {
                _again = false;
                if (!S.ClipboardEnabled) continue;
                if (_selfSeq != 0 && GetClipboardSequenceNumber() == _selfSeq) continue; // เราเขียนเองจากการกดรายการ

                ClipItem? item = null;
                byte[]? png = null;
                for (int attempt = 0; attempt < 6; attempt++)
                {
                    try { (item, png) = Read(); break; }
                    catch (System.Runtime.InteropServices.ExternalException) { await Task.Delay(60); }
                    catch { break; }
                }
                if (item != null) Add(item, png);
            }
            while (_again && !_disposed);
        }
        finally { _busy = false; }
    }

    private (ClipItem? item, byte[]? png) Read()
    {
        var data = Clipboard.GetDataObject();
        if (data == null) return (null, null);
        if (S.ClipboardSkipSensitive && IsSensitive(data)) return (null, null);

        // 1) ไฟล์ที่คัดลอกจาก Explorer
        if (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            var paths = files.Take(60).ToArray();
            return (new ClipItem
            {
                Kind = ClipKind.Files,
                Paths = paths,
                Hash = Sha("F|" + string.Join("|", paths)),
            }, null);
        }

        // 2) ข้อความ (มาก่อนรูป เพราะ Excel/Word ใส่ทั้งสองอย่างมา)
        if (data.GetDataPresent(DataFormats.UnicodeText) && data.GetData(DataFormats.UnicodeText) is string text
            && !string.IsNullOrWhiteSpace(text))
        {
            if (text.Length > MaxTextChars) text = text[..MaxTextChars];
            return (new ClipItem { Kind = ClipKind.Text, Text = text, Hash = Sha("T|" + text) }, null);
        }

        // 3) รูปภาพ
        if (Clipboard.ContainsImage())
        {
            var bmp = Clipboard.GetImage();
            if (bmp == null || (long)bmp.PixelWidth * bmp.PixelHeight > MaxImagePixels) return (null, null);

            bmp = FixAlpha(bmp);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var ms = new MemoryStream();
            enc.Save(ms);
            var png = ms.ToArray();
            return (new ClipItem
            {
                Kind = ClipKind.Image,
                Width = bmp.PixelWidth,
                Height = bmp.PixelHeight,
                Hash = Sha("I|" + Convert.ToHexString(SHA1.HashData(png))),
            }, png);
        }

        return (null, null);
    }

    /// <summary>รูปจากบางโปรแกรมมีช่อง alpha เป็น 0 ทั้งภาพ (จะกลายเป็นภาพโปร่งใส) ให้ทิ้งช่อง alpha</summary>
    private static BitmapSource FixAlpha(BitmapSource src)
    {
        try
        {
            if (src.Format != PixelFormats.Bgra32 && src.Format != PixelFormats.Pbgra32) return src;
            int stride = src.PixelWidth * 4;
            var buf = new byte[stride * src.PixelHeight];
            src.CopyPixels(buf, stride, 0);
            for (int i = 3; i < buf.Length; i += 4)
                if (buf[i] != 0) return src;
            var fixedSrc = new FormatConvertedBitmap(src, PixelFormats.Bgr32, null, 0);
            fixedSrc.Freeze();
            return fixedSrc;
        }
        catch { return src; }
    }

    /// <summary>โปรแกรมจัดการรหัสผ่านติดธงนี้ไว้ ไม่ให้เก็บประวัติ</summary>
    private static bool IsSensitive(IDataObject data)
    {
        try
        {
            if (data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing")) return true;
            if (data.GetDataPresent("CanIncludeInClipboardHistory") &&
                data.GetData("CanIncludeInClipboardHistory") is MemoryStream ms && ms.Length >= 4)
            {
                var b = new byte[4];
                ms.Position = 0;
                ms.ReadExactly(b, 0, 4);
                if (BitConverter.ToInt32(b, 0) == 0) return true;
            }
        }
        catch { }
        return false;
    }

    private static string Sha(string s) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(s)));

    // ---------- แก้รายการ ----------

    private void Add(ClipItem it, byte[]? png)
    {
        var dup = _items.FirstOrDefault(x => x.Hash == it.Hash);
        if (dup != null)
        {
            _items.Remove(dup);
            dup.Time = DateTime.Now;
            _items.Insert(dup.Pinned ? 0 : PinnedCount, dup);
        }
        else
        {
            if (png != null)
            {
                try
                {
                    Directory.CreateDirectory(Dir);
                    File.WriteAllBytes(ImagePath(it), png);
                }
                catch { return; }
            }
            _items.Insert(PinnedCount, it);   // ใหม่สุด แต่อยู่ใต้รายการที่ปักหมุด
            Prune();
        }
        Persist();
        Changed?.Invoke();
    }

    /// <summary>ตัดรายการเก่าที่เกินจำนวนที่ตั้งไว้ (คืน true ถ้ามีการตัด)</summary>
    private bool Prune()
    {
        bool cut = false;
        int max = Math.Max(1, S.ClipboardMax);
        // จำนวนที่ตั้งไว้นับเฉพาะรายการที่ไม่ได้ปักหมุด
        while (_items.Count - PinnedCount > max)
        {
            int last = _items.FindLastIndex(x => !x.Pinned);
            if (last < 0) break;
            DeleteImage(_items[last]);
            _items.RemoveAt(last);
            cut = true;
        }
        return cut;
    }

    private int PinnedCount => _items.Count(x => x.Pinned);

    /// <summary>ปักหมุด/เลิกปักหมุด (ปักใหม่ = บนสุด)</summary>
    public void TogglePin(ClipItem it)
    {
        if (!_items.Remove(it)) return;
        it.Pinned = !it.Pinned;
        _items.Insert(it.Pinned ? 0 : PinnedCount, it);
        Prune();
        Persist();
        Changed?.Invoke();
    }

    /// <summary>ข้อความที่ใช้ค้นหา</summary>
    public static string SearchText(ClipItem it) => it.Kind switch
    {
        ClipKind.Text => it.Text ?? "",
        ClipKind.Files => string.Join("\n", it.Paths ?? Array.Empty<string>()),
        _ => $"รูปภาพ image {it.Width}x{it.Height}",
    };

    public void Remove(ClipItem it)
    {
        if (!_items.Remove(it)) return;
        DeleteImage(it);
        Persist();
        Changed?.Invoke();
    }

    /// <summary>ล้างประวัติ keepPinned = เก็บที่ปักหมุดไว้</summary>
    public void Clear(bool keepPinned)
    {
        if (keepPinned)
        {
            foreach (var it in _items.Where(x => !x.Pinned)) DeleteImage(it);
            _items.RemoveAll(x => !x.Pinned);
        }
        else
        {
            foreach (var it in _items) DeleteImage(it);
            _items.Clear();
            WipeImages();
        }
        Persist();
        Changed?.Invoke();
    }

    private static void DeleteImage(ClipItem it)
    {
        if (it.Kind != ClipKind.Image) return;
        try { File.Delete(ImagePath(it)); } catch { }
    }

    /// <summary>ลบไฟล์รูปที่ไม่มีรายการอ้างถึง (ตอนไม่จำข้ามการเปิดโปรแกรม แต่ยังเก็บรูปที่ปักหมุด)</summary>
    private void DeleteOrphanImages()
    {
        try
        {
            if (!Directory.Exists(Dir)) return;
            var keep = new HashSet<string>(_items.Where(x => x.Kind == ClipKind.Image).Select(x => x.Id));
            foreach (var f in Directory.EnumerateFiles(Dir, "*.png"))
                if (!keep.Contains(Path.GetFileNameWithoutExtension(f))) { try { File.Delete(f); } catch { } }
        }
        catch { }
    }

    private static void WipeImages()
    {
        try { if (Directory.Exists(Dir)) Directory.Delete(Dir, recursive: true); } catch { }
    }

    /// <summary>คัดลอกรายการกลับเข้าคลิปบอร์ด (ไม่ถูกนับเป็นรายการใหม่)</summary>
    public bool CopyBack(ClipItem it)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                switch (it.Kind)
                {
                    case ClipKind.Text:
                        Clipboard.SetDataObject(it.Text ?? "", true);
                        break;
                    case ClipKind.Image:
                    {
                        var bmp = new BitmapImage();
                        bmp.BeginInit();
                        bmp.UriSource = new Uri(ImagePath(it));
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.EndInit();
                        bmp.Freeze();
                        Clipboard.SetImage(bmp);
                        break;
                    }
                    case ClipKind.Files:
                    {
                        var col = new StringCollection();
                        foreach (var p in it.Paths ?? Array.Empty<string>()) col.Add(p);
                        Clipboard.SetFileDropList(col);
                        break;
                    }
                }
                _selfSeq = GetClipboardSequenceNumber();
                return true;
            }
            catch { System.Threading.Thread.Sleep(80); }
        }
        return false;
    }

    // ---------- เก็บลงไฟล์ ----------

    private void Load()
    {
        try
        {
            if (!File.Exists(IndexFile))
            {
                if (!S.ClipboardRemember) WipeImages();
                return;
            }
            var list = JsonSerializer.Deserialize<List<ClipItem>>(File.ReadAllText(IndexFile));
            if (list == null) return;
            foreach (var it in list)
            {
                // ไม่จำข้ามการเปิดโปรแกรม: เริ่มใหม่ทุกครั้ง ยกเว้นรายการที่ปักหมุดไว้
                if (!S.ClipboardRemember && !it.Pinned) continue;
                if (it.Kind == ClipKind.Image && !File.Exists(ImagePath(it))) continue;
                _items.Add(it);
            }
            // ปักหมุดอยู่บนสุดเสมอ (ลำดับเดิมคงอยู่ในแต่ละกลุ่ม)
            var pinned = _items.Where(x => x.Pinned).ToList();
            var rest = _items.Where(x => !x.Pinned).ToList();
            _items.Clear();
            _items.AddRange(pinned);
            _items.AddRange(rest);
            if (!S.ClipboardRemember) DeleteOrphanImages();
            Prune();
        }
        catch { }
    }

    private void Persist()
    {
        try
        {
            // ไม่จำข้ามการเปิดโปรแกรม = เก็บลงไฟล์เฉพาะรายการที่ปักหมุด
            var toSave = S.ClipboardRemember ? _items : _items.Where(x => x.Pinned).ToList();
            if (toSave.Count == 0 && !S.ClipboardRemember)
            {
                try { File.Delete(IndexFile); } catch { }
                return;
            }
            Directory.CreateDirectory(AppSettings.DataDir);
            string tmp = IndexFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(toSave));
            File.Move(tmp, IndexFile, overwrite: true);
        }
        catch { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _debounce.Stop();
        try { RemoveClipboardFormatListener(_msg.Handle); } catch { }
        _msg.Dispose();
        if (!S.ClipboardRemember) WipeImages();
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool AddClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
}

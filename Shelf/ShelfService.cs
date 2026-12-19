using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NotchLite;

/// <summary>
/// ที่พัก: เก็บ "ที่อยู่ไฟล์" (ไม่ก๊อปปี้ตัวไฟล์) กับข้อความ/ลิงก์ที่ลากมาวาง ไว้ที่ %LocalAppData%\NotchLite\shelf.json
/// ใหม่สุดอยู่หน้าสุด ยกเว้นรายการที่ปักหมุดซึ่งอยู่บนสุดเสมอ
/// </summary>
public sealed class ShelfService
{
    private readonly string _dir;
    private readonly string _file;
    private readonly List<ShelfItem> _items = new();

    public IReadOnlyList<ShelfItem> Items => _items;

    public ShelfService()
    {
        _dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NotchLite");
        _file = Path.Combine(_dir, "shelf.json");
        Load();
    }

    public static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    /// <summary>ไฟล์ที่ต้นทางหายไปแล้ว (ข้อความ/ลิงก์ไม่มีวันหาย)</summary>
    public static bool IsMissing(ShelfItem it) => it.Kind == ShelfKind.File && !Exists(it.Value);

    private int PinnedCount => _items.FindAll(i => i.Pinned).Count;

    /// <summary>เพิ่มไฟล์/โฟลเดอร์ (ข้ามอันที่ซ้ำหรือไม่มีอยู่จริง) คืนจำนวนที่เพิ่ม</summary>
    public int Add(IEnumerable<string> paths)
    {
        int added = 0;
        int at = PinnedCount;
        foreach (var raw in paths)
        {
            string full;
            try { full = Path.GetFullPath(raw); }
            catch { continue; }

            if (!Exists(full)) continue;
            if (_items.Exists(p => p.Kind == ShelfKind.File && string.Equals(p.Value, full, StringComparison.OrdinalIgnoreCase))) continue;

            _items.Insert(at + added, new ShelfItem { Kind = ShelfKind.File, Value = full });
            added++;
        }
        if (added > 0) Save();
        return added;
    }

    /// <summary>เพิ่มข้อความ/ลิงก์ (แยกชนิดให้เอง) คืน true ถ้าเพิ่มใหม่ ถ้ามีอยู่แล้วจะดันขึ้นมาไว้ใหม่สุดแทน</summary>
    public bool AddText(string? raw)
    {
        var c = ShelfLogic.Classify(raw);
        if (c == null) return false;
        var (kind, value) = c.Value;

        int dupIdx = _items.FindIndex(i => i.Kind == kind && i.Value == value);
        if (dupIdx >= 0)
        {
            var dup = _items[dupIdx];
            _items.RemoveAt(dupIdx);
            dup.Time = DateTime.Now;
            _items.Insert(dup.Pinned ? 0 : PinnedCount, dup);
            Save();
            return false;
        }

        _items.Insert(PinnedCount, new ShelfItem { Kind = kind, Value = value });
        Save();
        return true;
    }

    public void Remove(ShelfItem it)
    {
        if (_items.Remove(it)) Save();
    }

    public void TogglePin(ShelfItem it)
    {
        if (!_items.Remove(it)) return;
        it.Pinned = !it.Pinned;
        _items.Insert(it.Pinned ? 0 : PinnedCount, it);   // ปักใหม่ = บนสุดของกลุ่มปัก, เลิกปัก = บนสุดของกลุ่มทั่วไป
        Save();
    }

    /// <summary>เอารายการที่เข้าเงื่อนไขออก (รวมที่ปักหมุดด้วย) คืนจำนวนที่เอาออก</summary>
    public int RemoveWhere(Predicate<ShelfItem> match)
    {
        int n = _items.RemoveAll(match);
        if (n > 0) Save();
        return n;
    }

    /// <summary>ล้างทั้งหมด keepPinned = เก็บที่ปักหมุดไว้</summary>
    public void Clear(bool keepPinned)
    {
        int n = keepPinned ? _items.RemoveAll(i => !i.Pinned) : _items.Count;
        if (!keepPinned) _items.Clear();
        if (n > 0) Save();
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_file)) return;
            _items.AddRange(ShelfLogic.Parse(File.ReadAllText(_file)));
        }
        catch { /* ไฟล์เสีย = เริ่มใหม่ */ }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(_dir);
            string tmp = _file + ".tmp";
            File.WriteAllText(tmp, ShelfLogic.Serialize(_items));
            File.Move(tmp, _file, overwrite: true);
        }
        catch { }
    }
}

/// <summary>ดึงไอคอนของไฟล์จาก Windows (ใช้ได้แม้ไฟล์ไม่อยู่แล้ว โดยดูจากนามสกุล)</summary>
internal static class FileIcons
{
    private const uint SHGFI_ICON = 0x100;
    private const uint SHGFI_LARGEICON = 0x0;
    private const uint SHGFI_USEFILEATTRIBUTES = 0x10;
    private const uint FILE_ATTRIBUTE_NORMAL = 0x80;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes,
        ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr hIcon);

    private static readonly HashSet<string> ImageExt = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".webp",
    };

    /// <summary>รูปย่อสำหรับไฟล์ภาพ (null ถ้าไม่ใช่ภาพหรืออ่านไม่ได้)</summary>
    public static ImageSource? Thumbnail(string path)
    {
        try
        {
            if (!ImageExt.Contains(Path.GetExtension(path)) || !File.Exists(path)) return null;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri(path);
            bmp.DecodePixelWidth = 96;
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    public static ImageSource? Icon(string path, bool exists)
    {
        try
        {
            var info = new SHFILEINFO();
            uint flags = SHGFI_ICON | SHGFI_LARGEICON;
            uint attrs = 0;
            if (!exists)
            {
                flags |= SHGFI_USEFILEATTRIBUTES;
                attrs = FILE_ATTRIBUTE_NORMAL;
            }

            IntPtr r = SHGetFileInfo(path, attrs, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(), flags);
            if (r == IntPtr.Zero || info.hIcon == IntPtr.Zero) return null;

            try
            {
                var src = Imaging.CreateBitmapSourceFromHIcon(
                    info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                return src;
            }
            finally { DestroyIcon(info.hIcon); }
        }
        catch { return null; }
    }
}

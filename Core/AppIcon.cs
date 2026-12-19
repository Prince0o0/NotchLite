using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NotchLite;

/// <summary>
/// ไอคอนโปรแกรม (NotchLite.ico ที่ฝังไว้) สำหรับหน้าต่าง WPF และ tray
/// ตั้งให้หน้าต่างทั้งทาง WPF (Window.Icon) และส่ง WM_SETICON ตรง ๆ กันพลาด
/// โหลดหลายทางสำรองกัน (resource → ไอคอนในตัว exe → ไอคอนทั่วไป) ถ้าทางไหนพลาดจะจดลง error.log
/// </summary>
internal static class AppIcon
{
    private static readonly Uri IcoUri = new("pack://application:,,,/Assets/NotchLite.ico", UriKind.Absolute);
    private static ImageSource? _wpf;
    private static bool _wpfTried;
    private static System.Drawing.Icon? _tray;
    private static BitmapDecoder? _decoder;
    private static readonly Dictionary<int, IntPtr> _hicons = new();

    private const int WM_SETICON = 0x0080;
    private const int WM_GETICON = 0x007F;
    private const int ICON_SMALL = 0;
    private const int ICON_BIG = 1;
    private const int GCLP_HICON = -14;
    private const int GCLP_HICONSM = -34;
    private const int SM_CXICON = 11;
    private const int SM_CXSMICON = 49;

    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int nIndex);
    [DllImport("user32.dll", EntryPoint = "SetClassLongPtrW")] private static extern IntPtr SetClassLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
    [DllImport("shell32.dll")] private static extern int SetCurrentProcessExplicitAppUserModelID([MarshalAs(UnmanagedType.LPWStr)] string appId);

    private static void Log(string what, Exception ex)
    {
        try { File.AppendAllText(App.LogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] AppIcon {what}: {ex.GetType().Name}: {ex.Message}\r\n"); }
        catch { }
    }

    /// <summary>บันทึกผลตรวจไอคอนไว้ที่ icon.log เฉพาะตอนสร้างแบบ Debug (ตัว Release ไม่เขียนไฟล์นี้)</summary>
    [System.Diagnostics.Conditional("DEBUG")]
    private static void Note(string line)
    {
        try
        {
            var path = Path.Combine(Path.GetDirectoryName(App.LogPath) ?? ".", "icon.log");
            if (File.Exists(path) && new FileInfo(path).Length > 16 * 1024) File.Delete(path);
            File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {line}\r\n");
        }
        catch { }
    }

    /// <summary>เรียกครั้งเดียวตอนเริ่มโปรแกรม: ตั้งชื่อแอปให้ Windows (AppUserModelID) แยกจากรายการจำไอคอนเก่าของไฟล์ exe</summary>
    public static void InitProcess()
    {
        try
        {
            int hr = SetCurrentProcessExplicitAppUserModelID("NotchLite.App");
            Note($"AppUserModelID set hr=0x{hr:X}");
        }
        catch (Exception ex) { Log("aumid", ex); }
    }

    private static BitmapDecoder? Decoder()
    {
        if (_decoder != null) return _decoder;
        try { _decoder = BitmapDecoder.Create(IcoUri, BitmapCreateOptions.None, BitmapCacheOption.OnLoad); }
        catch (Exception ex) { Log("decoder", ex); }
        return _decoder;
    }

    /// <summary>เฟรมจาก .ico ที่ขนาดพอดีที่สุด (เล็กสุดที่ไม่ต่ำกว่า px ถ้าไม่มีใช้ใหญ่สุด) แล้วย่อ/ขยายเป็น px พอดี</summary>
    private static Bitmap? FrameBitmap(int px)
    {
        var dec = Decoder();
        if (dec == null) return null;
        BitmapFrame? best = null;
        foreach (var fr in dec.Frames)
            if (fr.PixelWidth >= px && (best == null || fr.PixelWidth < best.PixelWidth)) best = fr;
        if (best == null)
            foreach (var fr in dec.Frames)
                if (best == null || fr.PixelWidth > best.PixelWidth) best = fr;
        if (best == null) return null;

        var enc = new PngBitmapEncoder();
        enc.Frames.Add(best);
        using var ms = new MemoryStream();
        enc.Save(ms);
        ms.Position = 0;
        using var src = new Bitmap(ms);
        return new Bitmap(src, new System.Drawing.Size(px, px));
    }

    /// <summary>HICON ขนาด px (เก็บไว้ใช้ตลอดอายุโปรแกรม ไม่ทำลาย)</summary>
    private static IntPtr Hicon(int px)
    {
        if (_hicons.TryGetValue(px, out var h)) return h;
        try
        {
            using var bmp = FrameBitmap(px);
            if (bmp != null) h = bmp.GetHicon();
        }
        catch (Exception ex) { Log($"hicon{px}", ex); }
        _hicons[px] = h;
        return h;
    }

    /// <summary>ไอคอนสำหรับ Window.Icon (หลายขนาดในไฟล์เดียว WPF เลือกขนาดที่พอดีให้เอง)</summary>
    public static ImageSource? Wpf
    {
        get
        {
            if (_wpfTried) return _wpf;
            _wpfTried = true;
            try
            {
                var f = BitmapFrame.Create(IcoUri, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                f.Freeze();
                _wpf = f;
            }
            catch (Exception ex)
            {
                Log("wpf-resource", ex);
                // ถอยไปดึงไอคอนจากตัว exe เอง
                try
                {
                    var path = Environment.ProcessPath;
                    if (!string.IsNullOrEmpty(path))
                    {
                        using var ico = System.Drawing.Icon.ExtractAssociatedIcon(path);
                        if (ico != null)
                        {
                            var src = Imaging.CreateBitmapSourceFromHIcon(
                                ico.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                            src.Freeze();
                            _wpf = src;
                        }
                    }
                }
                catch (Exception ex2) { Log("wpf-exe", ex2); }
            }
            return _wpf;
        }
    }

    /// <summary>
    /// ตั้งไอคอนให้หน้าต่าง ทำให้ปุ่มบนแถบงานและภาพตัวอย่างขึ้นไอคอนของเรา
    /// ตั้งทาง Window.Icon ก่อน แล้วพอหน้าต่างถูกสร้างจริงส่ง WM_SETICON ซ้ำตรง ๆ (กันกรณี WPF ไม่ตั้งให้)
    /// </summary>
    public static void Apply(Window w)
    {
        try
        {
            if (w.Icon == null)
            {
                var ic = Wpf;
                if (ic != null) w.Icon = ic;
            }
        }
        catch (Exception ex) { Log("apply", ex); }

        try
        {
            if (new WindowInteropHelper(w).Handle != IntPtr.Zero) Force(w, "now");
            else w.SourceInitialized += (_, _) => Force(w, "init");
            w.ContentRendered += (_, _) => Force(w, "rendered");   // ส่งซ้ำหลังวาดครั้งแรก เผื่อ WPF ตั้งทับ
        }
        catch (Exception ex) { Log("hook", ex); }
    }

    private static void Force(Window w, string stage)
    {
        try
        {
            var hwnd = new WindowInteropHelper(w).Handle;
            if (hwnd == IntPtr.Zero) return;

            int small = Math.Max(16, GetSystemMetrics(SM_CXSMICON));
            int big = Math.Max(32, GetSystemMetrics(SM_CXICON));
            var hs = Hicon(small);
            var hb = Hicon(big);

            // ก่อนส่ง: ดูว่าตอนนี้หน้าต่างถือไอคอนของใครอยู่ (ถ้าไม่ใช่ของเรา แปลว่าเดิม WPF ตั้งไว้เอง)
            var beforeS = SendMessage(hwnd, WM_GETICON, (IntPtr)ICON_SMALL, IntPtr.Zero);
            var beforeB = SendMessage(hwnd, WM_GETICON, (IntPtr)ICON_BIG, IntPtr.Zero);

            if (hs != IntPtr.Zero) SendMessage(hwnd, WM_SETICON, (IntPtr)ICON_SMALL, hs);
            if (hb != IntPtr.Zero) SendMessage(hwnd, WM_SETICON, (IntPtr)ICON_BIG, hb);
            if (hs != IntPtr.Zero) SetClassLongPtr(hwnd, GCLP_HICONSM, hs);
            if (hb != IntPtr.Zero) SetClassLongPtr(hwnd, GCLP_HICON, hb);

            var gs = SendMessage(hwnd, WM_GETICON, (IntPtr)ICON_SMALL, IntPtr.Zero);
            var gb = SendMessage(hwnd, WM_GETICON, (IntPtr)ICON_BIG, IntPtr.Zero);
            Note($"{w.GetType().Name} [{stage}]: ours small={small}px/big={big}px {(hs != IntPtr.Zero && hb != IntPtr.Zero ? "ok" : "FAIL")} | before small={(beforeS == hs ? "ours" : beforeS == IntPtr.Zero ? "none" : "other")} big={(beforeB == hb ? "ours" : beforeB == IntPtr.Zero ? "none" : "other")} | after small={(gs == hs ? "ours" : "other")} big={(gb == hb ? "ours" : "other")} | Window.Icon={(w.Icon != null)}");
        }
        catch (Exception ex) { Log("force", ex); }
    }

    /// <summary>ไอคอนสำหรับ tray ขนาดเล็กของเครื่อง (ไม่ปิด/ไม่ dispose ใช้ตลอดอายุโปรแกรม)</summary>
    public static System.Drawing.Icon Tray()
    {
        if (_tray != null) return _tray;
        var size = System.Windows.Forms.SystemInformation.SmallIconSize;
        int px = Math.Max(16, size.Width);

        // 1) เลือกเฟรมขนาดที่พอดีจาก .ico ด้วย WPF แล้วแปลงเป็นไอคอน (ไม่ผ่านตัวอ่าน .ico ของ System.Drawing)
        try
        {
            var h = Hicon(px);
            if (h != IntPtr.Zero)
            {
                _tray = System.Drawing.Icon.FromHandle(h);
                Note($"tray: from ico frame {px}px ok");
                return _tray;
            }
        }
        catch (Exception ex) { Log("tray-wpf", ex); }

        // 2) อ่านไฟล์ .ico ตรง ๆ จาก resource
        try
        {
            var info = Application.GetResourceStream(IcoUri);
            if (info != null)
            {
                using var st = info.Stream;
                _tray = new System.Drawing.Icon(st, size);
                Note("tray: from ico stream ok");
                return _tray;
            }
        }
        catch (Exception ex) { Log("tray-ico", ex); }

        // 3) ไอคอนที่ฝังในตัว exe
        try
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(path))
            {
                var ico = System.Drawing.Icon.ExtractAssociatedIcon(path);
                if (ico != null) { _tray = ico; Note("tray: from exe ok"); return _tray; }
            }
        }
        catch (Exception ex) { Log("tray-exe", ex); }

        Note("tray: FALLBACK generic icon");
        _tray = System.Drawing.SystemIcons.Application;
        return _tray;
    }
}

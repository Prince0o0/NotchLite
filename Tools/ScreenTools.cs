using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;

namespace NotchLite;

/// <summary>
/// เครื่องมือจับหน้าจอสองอย่าง ใช้หน้าต่างเลือกพื้นที่ตัวเดียวกับ OCR:
///  - จิ้มสี (Ctrl + Alt + C หรือปุ่มในแท็บคำนวณ): แว่นขยายตามเมาส์ คลิกสีไหนก็ได้สีนั้น
///  - แคปจอ (ปุ่มในแท็บคำนวณ): ลากเลือกพื้นที่ -> คัดลอกภาพเข้าคลิปบอร์ด + เซฟไฟล์ PNG ไว้ใน %LocalAppData%\NotchLite\Shots
/// ก่อนจับภาพจะซ่อนหน้าต่าง notch ชั่วครู่ (ไม่งั้น notch จะติดไปในภาพ/สีที่จิ้ม) ภาพไม่ถูกส่งออกไปไหน
/// </summary>
internal sealed class ScreenTools : IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const int HotkeyId = 0x4E4D;
    private const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_NOREPEAT = 0x4000;
    private const uint VK_C = 0x43;

    public const string ColorHotkeyText = "Ctrl + Alt + C";
    private const int HideForCaptureMs = 70;

    private static AppSettings S => AppSettings.Current;

    private readonly MessageWindow _msg;
    private readonly System.Windows.Threading.Dispatcher _ui;
    private readonly Window _host;
    private bool _registered, _running, _disposed;

    /// <summary>จิ้มสีได้แล้ว: ส่ง #RRGGBB (เกิดบน UI thread)</summary>
    public event Action<string>? ColorPicked;

    /// <summary>แคปจอได้แล้ว: ส่งที่อยู่ไฟล์ PNG (ภาพเข้าคลิปบอร์ดไปแล้ว) (เกิดบน UI thread)</summary>
    public event Action<string>? ShotTaken;

    /// <summary>ทำไม่สำเร็จ: ส่งข้อความสั้น ๆ</summary>
    public event Action<string>? Failed;

    /// <summary>true = ลงทะเบียนปุ่มลัดจิ้มสีไม่ได้ (มีโปรแกรมอื่นใช้อยู่)</summary>
    public bool HotkeyBlocked { get; private set; }

    public ScreenTools(System.Windows.Threading.Dispatcher ui, Window host)
    {
        _ui = ui;
        _host = host;
        _msg = new MessageWindow("NotchLiteScreenTools");
        _msg.Message += (m, w, lp) =>
        {
            if (m == WM_HOTKEY && w.ToInt32() == HotkeyId)
                _ui.BeginInvoke(new Action(() => _ = PickColorAsync()));
        };
        Apply();
    }

    public static string ShotsDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NotchLite", "Shots");

    /// <summary>เปิด/ปิดปุ่มลัดจิ้มสีตามการตั้งค่า</summary>
    public void Apply()
    {
        if (_disposed) return;
        if (S.ColorPickEnabled && !_registered)
        {
            _registered = RegisterHotKey(_msg.Handle, HotkeyId, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VK_C);
            HotkeyBlocked = !_registered;
        }
        else if (!S.ColorPickEnabled && _registered)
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

    // ---------- จิ้มสี ----------

    public Task PickColorAsync() => RunAsync(pick: true);

    // ---------- แคปจอ ----------

    public Task ScreenshotAsync() => RunAsync(pick: false);

    private async Task RunAsync(bool pick)
    {
        if (_running || _disposed || ScreenOcr.Selecting) return;
        _running = true;
        double oldOpacity = _host.Opacity;
        System.Drawing.Bitmap? shot = null;
        try
        {
            // จอที่เมาส์อยู่ตอนนี้ (ก่อนซ่อน notch)
            var screen = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position);

            // ซ่อน notch ชั่วครู่ให้ไม่ติดไปในภาพ (ใส่ ScreenOcr.Selecting กันไม่ให้ notch ตอบสนองเมาส์ระหว่างนี้)
            ScreenOcr.Selecting = true;
            _host.Opacity = 0;
            await Task.Delay(HideForCaptureMs);
            shot = OcrOverlayWindow.Capture(screen.Bounds);

            var win = pick
                ? new OcrOverlayWindow(OcrOverlayWindow.ToBitmapSource(shot), screen.Bounds, pickColor: true)
                : new OcrOverlayWindow(OcrOverlayWindow.ToBitmapSource(shot), screen.Bounds, hint:
                    Loc.T("ลากเลือกพื้นที่ที่จะแคป    Esc หรือคลิกขวา = ยกเลิก", "Drag to choose the area to capture    Esc or right-click = cancel"));
            win.Show();
            _host.Opacity = oldOpacity;   // หน้าต่างเลือกพื้นที่บังอยู่แล้ว คืนค่า notch ได้เลย
            var sel = await win.Result;
            if (sel == null) return;

            if (pick)
            {
                var p = sel.Value.Location;
                if (p.X < 0 || p.Y < 0 || p.X >= shot.Width || p.Y >= shot.Height) return;
                var c = shot.GetPixel(p.X, p.Y);
                ColorPicked?.Invoke(ColorMath.ToHex(c.R, c.G, c.B));
            }
            else
            {
                string? path = SaveShot(shot, sel.Value);
                if (path == null) { Failed?.Invoke(Loc.T("แคปจอไม่สำเร็จ", "Capture failed")); return; }
                ShotTaken?.Invoke(path);
            }
        }
        catch
        {
            Failed?.Invoke(pick ? Loc.T("จิ้มสีไม่สำเร็จ", "Colour pick failed") : Loc.T("แคปจอไม่สำเร็จ", "Capture failed"));
        }
        finally
        {
            _host.Opacity = oldOpacity;
            ScreenOcr.Selecting = false;
            shot?.Dispose();
            _running = false;
        }
    }

    /// <summary>ตัดพื้นที่ที่เลือก -> คลิปบอร์ด (ภาพ) + ไฟล์ PNG คืนที่อยู่ไฟล์ (null = ล้มเหลว)</summary>
    private static string? SaveShot(System.Drawing.Bitmap shot, System.Drawing.Rectangle r)
    {
        r.Intersect(new System.Drawing.Rectangle(0, 0, shot.Width, shot.Height));
        if (r.Width < 2 || r.Height < 2) return null;

        using var crop = shot.Clone(r, System.Drawing.Imaging.PixelFormat.Format32bppRgb);

        string path;
        try
        {
            Directory.CreateDirectory(ShotsDir);
            path = Path.Combine(ShotsDir, "NotchLite_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".png");
            int n = 1;
            while (File.Exists(path))
                path = Path.Combine(ShotsDir, "NotchLite_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + (n++) + ".png");
            crop.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        }
        catch { return null; }

        // คัดลอกภาพเข้าคลิปบอร์ด (ไฟล์ก็ยังอยู่ ถึงคลิปบอร์ดล้มเหลวก็ไม่ถือว่าแคปพัง)
        try
        {
            var src = OcrOverlayWindow.ToBitmapSource(crop);
            for (int i = 0; i < 3; i++)
            {
                try { Clipboard.SetImage(src); break; }
                catch { System.Threading.Thread.Sleep(80); }
            }
        }
        catch { }
        return path;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}

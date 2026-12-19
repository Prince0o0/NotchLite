using System;
using System.Windows.Interop;

namespace NotchLite;

/// <summary>
/// หน้าต่างล่องหนแบบ message-only ไว้รับข้อความจาก Windows (เช่น คลิปบอร์ดเปลี่ยน, ฮอตคีย์)
/// ต้องสร้างบน UI thread
/// </summary>
internal sealed class MessageWindow : IDisposable
{
    private HwndSource? _src;

    public IntPtr Handle => _src?.Handle ?? IntPtr.Zero;

    /// <summary>(msg, wParam, lParam)</summary>
    public event Action<int, IntPtr, IntPtr>? Message;

    /// <param name="topLevel">true = หน้าต่างระดับบนที่ซ่อนอยู่ (ไว้รับข้อความแบบกระจายอย่าง WM_DEVICECHANGE ซึ่ง message-only ไม่ได้รับ)</param>
    public MessageWindow(string name, bool topLevel = false)
    {
        var p = new HwndSourceParameters(name)
        {
            ParentWindow = topLevel ? IntPtr.Zero : new IntPtr(-3), // HWND_MESSAGE
            WindowStyle = topLevel ? unchecked((int)0x80000000) : 0,  // WS_POPUP
            Width = 0,
            Height = 0,
        };
        if (topLevel) p.ExtendedWindowStyle = 0x00000080 | 0x08000000;   // TOOLWINDOW | NOACTIVATE
        _src = new HwndSource(p);
        _src.AddHook(Hook);
    }

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        try { Message?.Invoke(msg, wParam, lParam); } catch { }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        _src?.RemoveHook(Hook);
        _src?.Dispose();
        _src = null;
    }
}

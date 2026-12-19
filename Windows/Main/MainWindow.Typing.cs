using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;

namespace NotchLite;

// พิมพ์ในช่องของ notch (ช่องถาม AI และช่องโน้ต)
// notch ปกติไม่รับโฟกัส (NOACTIVATE) เพื่อไม่แย่งแป้นพิมพ์จากแอปอื่น
// ตอนคลิกช่องพิมพ์ถึงรับโฟกัสชั่วคราว พิมพ์เสร็จ/กด Esc/คลิกที่อื่นแล้วคืนให้เหมือนเดิม
public partial class MainWindow
{
    private bool _typing;               // กำลังพิมพ์ในช่องใดช่องหนึ่ง (notch รับแป้นพิมพ์อยู่ชั่วคราว)
    private TextBox? _typingBox;
    private IntPtr _typingPrevFg = IntPtr.Zero;

    [DllImport("user32.dll", EntryPoint = "GetForegroundWindow")] private static extern IntPtr TypGetForeground();
    [DllImport("user32.dll", EntryPoint = "SetForegroundWindow")] private static extern bool TypSetForeground(IntPtr hWnd);
    [DllImport("user32.dll", EntryPoint = "IsWindow")] private static extern bool TypIsWindow(IntPtr hWnd);

    private void HookTyping()
    {
        // คลิกไปที่อื่น (หน้าต่างอื่นได้โฟกัส) = เลิกพิมพ์ ไม่ดึงโฟกัสกลับ
        Deactivated += (_, _) => { if (_typing) EndTyping(restoreFocus: false); };
    }

    private void BeginTyping(TextBox box)
    {
        if (_typing)
        {
            // เปลี่ยนช่องระหว่างพิมพ์ (ไม่น่าเกิด เพราะอยู่คนละหน้า) แค่ย้ายโฟกัส
            _typingBox = box;
            box.Focus();
            Keyboard.Focus(box);
            return;
        }
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        var fg = TypGetForeground();
        _typingPrevFg = fg != hwnd ? fg : IntPtr.Zero;

        int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, ex & ~WS_EX_NOACTIVATE);
        Focusable = true;
        _typing = true;
        _typingBox = box;

        Activate();
        box.Focus();
        Keyboard.Focus(box);
        _leaveSince = DateTime.MinValue;
    }

    private void EndTyping(bool restoreFocus)
    {
        if (!_typing) return;
        _typing = false;
        var box = _typingBox;
        _typingBox = null;

        try { Keyboard.ClearFocus(); } catch { }
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
            SetWindowLong(hwnd, GWL_EXSTYLE, ex | WS_EX_NOACTIVATE);
        }
        Focusable = false;

        var prev = _typingPrevFg;
        _typingPrevFg = IntPtr.Zero;
        if (restoreFocus && prev != IntPtr.Zero && TypIsWindow(prev))
        {
            try { TypSetForeground(prev); } catch { }
        }

        // โน้ต: เลิกพิมพ์ = บันทึกทันที ไม่รอ debounce
        if (ReferenceEquals(box, NoteText)) NoteFlush();
    }
}

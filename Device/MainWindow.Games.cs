using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace NotchLite;

// ซ่อน notch ตามเกมที่เลือกไว้: ดูโปรแกรมที่อยู่หน้าสุด (foreground) ถ้าชื่อโปรเซสอยู่ในรายการ = ซ่อน
// ใช้ควบคู่กับตัวตรวจเต็มจอเดิม เกมแบบ borderless ที่ระบบมองไม่ออกว่าเต็มจอก็ซ่อนได้
// สลับไปแอปอื่น notch กลับมาเอง ไม่อ่านอะไรจากตัวเกม อ่านแค่ชื่อโปรเซส
public partial class MainWindow
{
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out FsRect rect);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(IntPtr hMon, ref FsMonitorInfo info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder sb, int max);

    [StructLayout(LayoutKind.Sequential)] private struct FsRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct FsMonitorInfo { public int Size; public FsRect Monitor, Work; public uint Flags; }

    /// <summary>
    /// หน้าต่างหน้าสุดครอบทั้งจอจริงหรือไม่ (ใช้ยืนยันซ้ำกับสถานะ "มีแอปเต็มจอ" ของ Windows ที่บางทีตอบค้างผิดหลังปิดแอปเต็มจอไปแล้ว
    /// ทำให้ notch ซ่อนตัวเองค้าง) ไม่นับหน้าต่างของ NotchLite เอง และเดสก์ท็อป/แถบงาน
    /// </summary>
    private static bool ForegroundCoversMonitor()
    {
        try
        {
            var h = GetForegroundWindow();
            if (h == IntPtr.Zero) return false;
            GetWindowThreadProcessId(h, out uint pid);
            if (pid == (uint)Environment.ProcessId) return false;

            var cls = new System.Text.StringBuilder(64);
            GetClassName(h, cls, cls.Capacity);
            string c = cls.ToString();
            if (c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd") return false;

            if (!GetWindowRect(h, out var r)) return false;
            var mon = MonitorFromWindow(h, 2 /* MONITOR_DEFAULTTONEAREST */);
            var mi = new FsMonitorInfo { Size = Marshal.SizeOf<FsMonitorInfo>() };
            if (mon == IntPtr.Zero || !GetMonitorInfo(mon, ref mi)) return true;   // อ่านจอไม่ได้ = เชื่อ Windows ตามเดิม
            return r.Left <= mi.Monitor.Left && r.Top <= mi.Monitor.Top && r.Right >= mi.Monitor.Right && r.Bottom >= mi.Monitor.Bottom;
        }
        catch { return true; }
    }

    private uint _gamePid;
    private string _gameName = "";

    /// <summary>หน้าต่างหน้าสุดเป็นเกมในรายการหรือไม่ (เรียกจาก SlowTick ทุก 0.5 วินาที จึงจำชื่อโปรเซสของ pid ล่าสุดไว้)</summary>
    private bool IsGameForeground()
    {
        if (!S.HideForGames || string.IsNullOrEmpty(S.GameExes)) return false;
        try
        {
            var h = GetForegroundWindow();
            if (h == IntPtr.Zero) return false;
            GetWindowThreadProcessId(h, out uint pid);
            if (pid == 0 || pid == (uint)Environment.ProcessId) return false;

            if (pid != _gamePid)
            {
                _gamePid = pid;
                try { using var p = Process.GetProcessById((int)pid); _gameName = p.ProcessName; }
                catch { _gameName = ""; }
            }
            return GameList.Contains(S.GameExes, _gameName);
        }
        catch { return false; }
    }
}

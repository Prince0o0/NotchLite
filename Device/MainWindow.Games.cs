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

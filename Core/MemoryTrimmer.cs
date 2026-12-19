using System;
using System.Runtime;
using System.Runtime.InteropServices;

namespace NotchLite;

/// <summary>
/// คืนแรมที่ไม่ได้ใช้ให้ระบบตอนโปรแกรมว่าง (เก็บขยะแบบบีบอัดกอง แล้วย่อ working set)
/// หน้าหน่วยความจำที่ยังจำเป็นจะถูกโหลดกลับเองเมื่อใช้ ไม่มีข้อมูลหาย
/// </summary>
internal static class MemoryTrimmer
{
    [DllImport("kernel32.dll", EntryPoint = "GetCurrentProcess")]
    private static extern IntPtr CurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessWorkingSetSize(IntPtr process, nint minimum, nint maximum);

    public static void Trim()
    {
        try
        {
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            SetProcessWorkingSetSize(CurrentProcess(), -1, -1);
        }
        catch { /* ล้มเหลวก็แค่ไม่ได้ลดแรม ไม่กระทบการทำงาน */ }
    }

    /// <summary>แรมที่ Windows นับให้โปรแกรมนี้ตอนนี้ (working set) และที่โปรแกรมจองไว้จริง (private) หน่วย MB</summary>
    public static (double WorkingSetMb, double PrivateMb) Usage()
    {
        try
        {
            using var p = System.Diagnostics.Process.GetCurrentProcess();
            return (p.WorkingSet64 / 1048576.0, p.PrivateMemorySize64 / 1048576.0);
        }
        catch { return (0, 0); }
    }
}

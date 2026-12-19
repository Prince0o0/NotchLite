using System;
using System.Runtime.InteropServices;

namespace NotchLite;

/// <summary>
/// ดูว่าบริการ "Windows Camera Frame Server" (ชื่อบริการ FrameServer) ทำงานอยู่ไหม
/// บริการนี้ Windows จะเปิดให้เมื่อมีแอปดึงภาพจากกล้อง และปิดเองเมื่อไม่มีใครใช้ จึงใช้เป็นสัญญาณ "ตอนนี้มีแอปใช้กล้องอยู่"
/// ได้เมื่อบันทึกความเป็นส่วนตัวของ Windows ว่างเปล่า (แต่บอกชื่อแอปไม่ได้ และอาจค้างอยู่ครู่หนึ่งหลังปิดกล้อง)
/// อ่านสถานะอย่างเดียวผ่าน Service Control Manager ไม่ต้องใช้สิทธิ์ผู้ดูแล ไม่ได้เปิดกล้อง ไม่เก็บและไม่ส่งอะไรออกไป
/// </summary>
internal static class CameraServiceProbe
{
    public enum State { Unknown, Stopped, Running }

    private const uint SC_MANAGER_CONNECT = 0x0001;
    private const uint SERVICE_QUERY_STATUS = 0x0004;
    private const uint SERVICE_STOPPED = 1, SERVICE_START_PENDING = 2, SERVICE_RUNNING = 4;

    [StructLayout(LayoutKind.Sequential)]
    private struct SERVICE_STATUS
    {
        public uint ServiceType, CurrentState, ControlsAccepted, Win32ExitCode, ServiceSpecificExitCode, CheckPoint, WaitHint;
    }

    [DllImport("advapi32.dll", EntryPoint = "OpenSCManagerW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenSCManager(string? machine, string? database, uint access);

    [DllImport("advapi32.dll", EntryPoint = "OpenServiceW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenService(IntPtr scm, string name, uint access);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool QueryServiceStatus(IntPtr service, out SERVICE_STATUS status);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool CloseServiceHandle(IntPtr handle);

    /// <summary>สถานะบริการ FrameServer (Unknown = อ่านไม่ได้ เช่นไม่มีบริการนี้หรือไม่มีสิทธิ์ถาม)</summary>
    public static State Query()
    {
        IntPtr scm = IntPtr.Zero, svc = IntPtr.Zero;
        try
        {
            scm = OpenSCManager(null, null, SC_MANAGER_CONNECT);
            if (scm == IntPtr.Zero) return State.Unknown;
            svc = OpenService(scm, "FrameServer", SERVICE_QUERY_STATUS);
            if (svc == IntPtr.Zero) return State.Unknown;
            if (!QueryServiceStatus(svc, out var st)) return State.Unknown;
            return st.CurrentState == SERVICE_RUNNING || st.CurrentState == SERVICE_START_PENDING ? State.Running
                 : st.CurrentState == SERVICE_STOPPED ? State.Stopped
                 : State.Unknown;   // กำลังหยุด / ค้างกลางทาง: ไม่ตัดสิน
        }
        catch { return State.Unknown; }
        finally
        {
            if (svc != IntPtr.Zero) CloseServiceHandle(svc);
            if (scm != IntPtr.Zero) CloseServiceHandle(scm);
        }
    }

    public static bool IsRunning() => Query() == State.Running;

    public static string Describe(State s) => s switch
    {
        State.Running => Loc.T("ทำงานอยู่", "running"),
        State.Stopped => Loc.T("หยุดอยู่", "stopped"),
        _ => Loc.T("อ่านสถานะไม่ได้", "status unknown"),
    };
}

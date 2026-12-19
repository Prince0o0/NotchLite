using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace NotchLite;

/// <summary>
/// ดูว่าแอปไหนกำลังอัดเสียงจากไมค์อยู่ผ่าน Core Audio ของ Windows (เซสชันเสียงของอุปกรณ์รับเสียง)
/// ไม่พึ่งบันทึกความเป็นส่วนตัวของ Windows จึงใช้ได้แม้บันทึกนั้นไม่ถูกอัปเดต อ่านอย่างเดียว ไม่ได้เปิดไมค์เอง
/// ใช้ได้เฉพาะ "ไมค์" (กล้องไม่มีทางเทียบเท่า)
/// </summary>
internal sealed class AudioCaptureSource : IConsentSource
{
    // โปรเซสของระบบที่แตะไมค์เป็นปกติ ไม่นับ (ไม่ใช่แอปที่ผู้ใช้เปิดเอง)
    private static readonly HashSet<string> Ignored = new(StringComparer.OrdinalIgnoreCase)
    {
        "audiodg", "svchost", "SearchHost", "SearchApp", "RuntimeBroker", "ShellExperienceHost", "NotchLite",
    };

    /// <summary>ผลการอ่านล่าสุด (เพื่อให้ปุ่ม "ตรวจสอบ" บอกได้ว่าเห็นกี่อุปกรณ์/เซสชัน)</summary>
    public string LastNote { get; private set; } = "";

    public List<ConsentEntry> Read(string capability)
    {
        var list = new List<ConsentEntry>();
        if (!capability.Equals("microphone", StringComparison.OrdinalIgnoreCase)) return list;

        long now = DateTime.UtcNow.ToFileTimeUtc();
        int devices = 0, sessions = 0;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int self = Environment.ProcessId;
        object? enumObj = null;
        try
        {
            enumObj = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"))!);
            var en = (IMMDeviceEnumerator)enumObj!;
            if (en.EnumAudioEndpoints(1 /* eCapture */, 1 /* DEVICE_STATE_ACTIVE */, out var coll) != 0 || coll == null)
            {
                LastNote = Loc.T("อ่านรายการไมค์ไม่ได้", "Could not read the microphone list");
                return list;
            }
            try
            {
                coll.GetCount(out uint n);
                devices = (int)n;
                for (uint i = 0; i < n; i++)
                {
                    IMMDevice? dev = null;
                    object? mgrObj = null;
                    try
                    {
                        if (coll.Item(i, out dev) != 0 || dev == null) continue;
                        var iid = new Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");   // IAudioSessionManager2
                        if (dev.Activate(ref iid, 23 /* CLSCTX_ALL */, IntPtr.Zero, out mgrObj) != 0 || mgrObj == null) continue;
                        var mgr = (IAudioSessionManager2)mgrObj;
                        if (mgr.GetSessionEnumerator(out var sessEnum) != 0 || sessEnum == null) continue;
                        try
                        {
                            sessEnum.GetCount(out int sc);
                            for (int s = 0; s < sc; s++)
                            {
                                IAudioSessionControl? ctl = null;
                                try
                                {
                                    if (sessEnum.GetSession(s, out ctl) != 0 || ctl == null) continue;
                                    var c2 = (IAudioSessionControl2)ctl;
                                    if (c2.GetState(out int state) != 0 || state != 1 /* Active */) continue;
                                    if (c2.GetProcessId(out uint pid) != 0 || pid == 0 || pid == (uint)self) continue;
                                    sessions++;
                                    string? name = ProcName((int)pid);
                                    if (name == null || Ignored.Contains(name)) continue;
                                    string key = name + ".exe";
                                    if (seen.Add(key)) list.Add(new ConsentEntry(key, true, now, 0));
                                }
                                catch { }
                                finally { Release(ctl); }
                            }
                        }
                        finally { Release(sessEnum); }
                    }
                    catch { }
                    finally { Release(mgrObj); Release(dev); }
                }
            }
            finally { Release(coll); }
            LastNote = Loc.T(devices + " อุปกรณ์รับเสียง, " + sessions + " เซสชันที่กำลังอัดอยู่", devices + " input devices, " + sessions + " sessions recording");
        }
        catch (Exception ex)
        {
            LastNote = Loc.T("อ่านเซสชันเสียงไม่ได้: ", "Could not read audio sessions: ") + ex.Message;
        }
        finally { Release(enumObj); }
        return list;
    }

    private static string? ProcName(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            string n = p.ProcessName;
            return string.IsNullOrWhiteSpace(n) ? null : n;
        }
        catch { return null; }
    }

    private static void Release(object? o)
    {
        try { if (o != null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o); } catch { }
    }

    // ---------- COM (ลำดับเมธอดต้องตรงกับ vtable ของ Windows) ----------
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, uint stateMask, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr client);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, uint clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        [PreserveSig] int OpenPropertyStore(uint access, out IntPtr properties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out uint state);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        // IAudioSessionManager
        [PreserveSig] int GetAudioSessionControl(IntPtr sessionGuid, uint streamFlags, out IAudioSessionControl control);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr sessionGuid, uint streamFlags, out IntPtr volume);
        // IAudioSessionManager2
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessionEnum);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index, out IAudioSessionControl session);
    }

    [ComImport, Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl
    {
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, ref Guid context);
        [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);
        [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, ref Guid context);
        [PreserveSig] int GetGroupingParam(out Guid param);
        [PreserveSig] int SetGroupingParam(ref Guid param, ref Guid context);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr events);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr events);
    }

    // IAudioSessionControl2 ประกาศเมธอดของ IAudioSessionControl ซ้ำไว้ข้างหน้า เพื่อให้ลำดับ vtable ตรงแน่นอน
    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, ref Guid context);
        [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);
        [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, ref Guid context);
        [PreserveSig] int GetGroupingParam(out Guid param);
        [PreserveSig] int SetGroupingParam(ref Guid param, ref Guid context);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr events);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr events);
        // IAudioSessionControl2
        [PreserveSig] int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetProcessId(out uint pid);
        [PreserveSig] int IsSystemSoundsSession();
        [PreserveSig] int SetDuckingPreference([MarshalAs(UnmanagedType.Bool)] bool optOut);
    }
}

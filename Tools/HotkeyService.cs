using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace NotchLite;

/// <summary>
/// คีย์ลัดทั่วระบบของ notch (เปิด/ปิด notch, เริ่ม/หยุด Pomodoro, ไปแท็บที่ 1–9)
/// ลงทะเบียนผ่าน RegisterHotKey (ไม่ได้ดักทุกแป้นที่พิมพ์ ไม่ใช้ keyboard hook) คีย์ที่ลงทะเบียนแล้วโปรแกรมอื่นจะไม่เห็นคีย์นั้น
/// เลยมีสวิตช์พักคีย์ลัดตอนเล่นเกมเต็มจอ (ถอนการลงทะเบียนชั่วคราว เกมจะได้รับคีย์ตามปกติ)
/// ต้องสร้างและใช้บน UI thread
/// </summary>
internal sealed class HotkeyService : IDisposable
{
    public const string Toggle = "toggle";
    public const string Pomodoro = "pomodoro";
    public static string Tab(int n) => "tab" + n;   // n = 1..9

    public const string DefaultToggle = "Ctrl+Alt+Space";
    public const string DefaultPomodoro = "Ctrl+Alt+P";
    public const string DefaultTabMods = "Ctrl+Alt";

    private const int WM_HOTKEY = 0x0312;
    private const int IdBase = 0x4E60;
    private const uint MOD_NOREPEAT = 0x4000;

    private static AppSettings S => AppSettings.Current;

    /// <summary>เกิดบน UI thread: รหัสการกระทำ เช่น "toggle", "pomodoro", "tab3"</summary>
    public event Action<string>? Pressed;

    private readonly MessageWindow _msg;
    private readonly Dictionary<int, string> _byId = new();
    private string _sig = "\0";
    private bool _disposed;

    /// <summary>รหัสการกระทำ -> ลงทะเบียนสำเร็จไหม (false = มีโปรแกรมอื่นใช้คีย์นี้อยู่แล้ว หรือตั้งซ้ำกัน)</summary>
    public Dictionary<string, bool> Status { get; } = new();

    public HotkeyService()
    {
        _msg = new MessageWindow("NotchLiteHotkeys");
        _msg.Message += (m, w, _) =>
        {
            if (m != WM_HOTKEY) return;
            if (_byId.TryGetValue(w.ToInt32(), out var action)) Pressed?.Invoke(action);
        };
    }

    /// <summary>คีย์ที่ตั้งไว้ทั้งหมด (ตามการตั้งค่า) การกระทำ -> คีย์</summary>
    public static List<(string Action, HotkeySpec Spec)> Wanted()
    {
        var list = new List<(string, HotkeySpec)>();
        if (!S.HotkeysEnabled) return list;
        if (HotkeySpec.TryParse(S.HkToggle, out var t)) list.Add((Toggle, t));
        if (HotkeySpec.TryParse(S.HkPomodoro, out var p)) list.Add((Pomodoro, p));
        uint mods = HotkeySpec.ParseMods(S.HkTabMods);
        if ((mods & (HotkeySpec.Alt | HotkeySpec.Ctrl | HotkeySpec.Win)) != 0)
            for (int i = 1; i <= 9; i++) list.Add((Tab(i), new HotkeySpec(mods, (uint)(0x30 + i))));
        return list;
    }

    /// <summary>ลงทะเบียนใหม่ตามการตั้งค่า (ไม่เปลี่ยนอะไรก็ไม่ทำ) suspended = พักไว้ก่อน (เช่น กำลังเต็มจอ)</summary>
    public void Apply(bool suspended)
    {
        if (_disposed) return;
        var want = suspended ? new List<(string Action, HotkeySpec Spec)>() : Wanted();
        string sig = string.Join(";", want.Select(w => w.Action + "=" + w.Spec.Mods + ":" + w.Spec.Vk));
        if (sig == _sig) return;
        _sig = sig;

        foreach (var id in _byId.Keys) UnregisterHotKey(_msg.Handle, id);
        _byId.Clear();
        Status.Clear();

        var taken = new HashSet<(uint, uint)>();
        int next = IdBase;
        foreach (var (action, spec) in want)
        {
            // ตั้งซ้ำกันเอง: อันหลังไม่ได้ (บอกในหน้าตั้งค่า)
            if (!taken.Add((spec.Mods, spec.Vk))) { Status[action] = false; continue; }
            int id = next++;
            bool ok = RegisterHotKey(_msg.Handle, id, spec.Mods | MOD_NOREPEAT, spec.Vk);
            Status[action] = ok;
            if (ok) _byId[id] = action;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var id in _byId.Keys) UnregisterHotKey(_msg.Handle, id);
        _byId.Clear();
        _msg.Dispose();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Networking.Connectivity;

namespace NotchLite;

/// <summary>ข้อความที่จะให้ notch โผล่ชั่วคราว (HUD / ป๊อปอัป)</summary>
internal sealed record HudMessage(
    string Glyph,                 // ตัวอักษรไอคอน (Segoe MDL2 Assets)
    string Title,                 // ข้อความฝั่งซ้าย
    string Value = "",            // ข้อความฝั่งขวา
    string? ValueColor = null,    // สีของข้อความฝั่งขวา (#RRGGBB)
    double? Level = null,         // 0..1 = มีแถบระดับ (เสียง/ความสว่าง)
    int DurationMs = 1800,
    string? Swatch = null);       // #RRGGBB = โชว์ป้ายสีเล็ก ๆ ข้างค่า (ใช้ตอนจิ้มสี)

internal readonly record struct BatteryInfo(bool HasBattery, double Percent, bool PluggedIn);

/// <summary>
/// ตัวคอยดูสถานะระบบ: Caps Lock, ภาษาคีย์บอร์ด, เสียง, ความสว่าง, แบตเตอรี่, Wi-Fi, หูฟัง Bluetooth
/// เจออะไรเปลี่ยนก็ยิง Hud ออกไปให้ notch แสดง (ตามสวิตช์ในหน้าตั้งค่า HUD &amp; popups)
/// แต่ละส่วนแยกกันและกลืน error ไว้ทั้งหมด ถ้าเครื่องไม่มีฮาร์ดแวร์นั้น ส่วนนั้นก็เงียบไปเฉย ๆ
/// </summary>
internal sealed class SystemOverlays : IDisposable
{
    public event Action<HudMessage>? Hud;
    public event Action? BatteryChanged;
    public BatteryInfo Battery { get; private set; }

    private static AppSettings S => AppSettings.Current;

    private readonly Dispatcher _ui;
    private readonly DispatcherTimer _fast = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly DispatcherTimer _mid = new() { Interval = TimeSpan.FromMilliseconds(1000) };
    private readonly CancellationTokenSource _cts = new();

    // สถานะรอบก่อน (ใช้จับว่าเปลี่ยนไหม) -- เริ่มต้นอ่านค่าไว้เฉย ๆ ไม่ยิง HUD
    private bool _caps;
    private string? _lang;
    private IntPtr _fg;
    private CoreAudio.Vol? _vol;

    public SystemOverlays(Dispatcher ui)
    {
        _ui = ui;

        try { _caps = IsCapsOn(); } catch { }
        try { _lang = CurrentLang(out _fg); } catch { }
        try { _vol = CoreAudio.Read(); } catch { }
        try { Battery = ReadBattery(); } catch { }

        _fast.Tick += (_, _) => FastTick();
        _mid.Tick += (_, _) => MidTick();
        _fast.Start();
        _mid.Start();

        StartBrightness();
        StartNetwork();
        StartBluetooth();
    }

    private void Emit(HudMessage m) => Hud?.Invoke(m);

    // ------------------------------------------------------------------
    // ถี่ ๆ (200 ms): Caps Lock, ภาษา, เสียง
    // ------------------------------------------------------------------
    [DllImport("user32.dll")] private static extern short GetKeyState(int vKey);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] private static extern IntPtr GetKeyboardLayout(uint threadId);

    private static bool IsCapsOn() => (GetKeyState(0x14) & 1) != 0;

    private static string? CurrentLang(out IntPtr fg)
    {
        fg = GetForegroundWindow();
        if (fg == IntPtr.Zero) return null;
        uint tid = GetWindowThreadProcessId(fg, out _);
        int langId = (int)((long)GetKeyboardLayout(tid) & 0xFFFF);
        try { return CultureInfo.GetCultureInfo(langId).TwoLetterISOLanguageName.ToUpperInvariant(); }
        catch { return langId.ToString("X4"); }
    }

    private void FastTick()
    {
        try
        {
            bool caps = IsCapsOn();
            if (caps != _caps)
            {
                _caps = caps;
                if (S.HudCapsLock)
                    Emit(new HudMessage("\uE752", "Caps Lock", Loc.T(caps ? "เปิด" : "ปิด", caps ? Loc.T("เปิด", "On") : Loc.T("ปิด", "Off")), caps ? "#34C759" : "#98989D", null, 1500));
            }
        }
        catch { }

        try
        {
            string? lang = CurrentLang(out var fg);
            if (fg != _fg) { _fg = fg; _lang = lang; }      // สลับหน้าต่าง: แค่จดค่าใหม่ ไม่โชว์
            else if (lang != null && lang != _lang)
            {
                _lang = lang;
                if (S.HudInputLang)
                    Emit(new HudMessage("\uE765", Loc.T("ภาษาที่พิมพ์", "Input language"), lang, "#FFFFFF", null, 1500));
            }
        }
        catch { }

        try
        {
            var v = CoreAudio.Read();
            if (v != null)
            {
                var old = _vol;
                _vol = v;
                // เปลี่ยนอุปกรณ์เสียง (เช่นเสียบหูฟัง) = จดค่าใหม่เฉย ๆ
                if (old != null && old.Value.DeviceId == v.Value.DeviceId &&
                    (Math.Abs(old.Value.Level - v.Value.Level) >= 0.005f || old.Value.Mute != v.Value.Mute)
                    && S.HudVolume)
                {
                    int pct = (int)Math.Round(v.Value.Level * 100);
                    Emit(new HudMessage(v.Value.Mute || pct == 0 ? "\uE74F" : "\uE767", Loc.T("เสียง", "Volume"),
                        v.Value.Mute ? Loc.T("ปิดเสียง", "Muted") : pct + "%", "#FFFFFF", v.Value.Mute ? 0 : v.Value.Level, 1500));
                }
            }
        }
        catch { }
    }

    // ------------------------------------------------------------------
    // ช้าลงมา (1 วินาที): แบตเตอรี่
    // ------------------------------------------------------------------
    private static BatteryInfo ReadBattery()
    {
        var ps = System.Windows.Forms.SystemInformation.PowerStatus;
        var st = ps.BatteryChargeStatus;
        bool has = (st & System.Windows.Forms.BatteryChargeStatus.NoSystemBattery) == 0
                   && st != System.Windows.Forms.BatteryChargeStatus.Unknown;
        double pct = Math.Clamp(ps.BatteryLifePercent, 0f, 1f) * 100;
        bool plugged = ps.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online;
        return new BatteryInfo(has, pct, plugged);
    }

    private void MidTick()
    {
        try
        {
            var prev = Battery;
            var b = ReadBattery();
            if (b == prev) return;
            Battery = b;
            BatteryChanged?.Invoke();

            if (!b.HasBattery || !prev.HasBattery || !S.PopupBattery) return;
            int pct = (int)Math.Round(b.Percent);

            if (b.PluggedIn != prev.PluggedIn)
                Emit(new HudMessage(b.PluggedIn ? "\uE945" : "\uE83F",
                    b.PluggedIn ? Loc.T("กำลังชาร์จ", "Charging") : Loc.T("ใช้แบตเตอรี่", "On battery"), pct + "%", b.PluggedIn ? "#34C759" : "#FFFFFF", null, 2200));
            else if (!b.PluggedIn && prev.Percent > 10 && b.Percent <= 10)
                Emit(new HudMessage("\uE83F", Loc.T("แบตเตอรี่ใกล้หมด", "Battery critical"), pct + "%", "#FF453A", null, 3500));
            else if (!b.PluggedIn && prev.Percent > 20 && b.Percent <= 20)
                Emit(new HudMessage("\uE83F", Loc.T("แบตเตอรี่ต่ำ", "Battery low"), pct + "%", "#FF9F0A", null, 3000));
            else if (b.PluggedIn && prev.Percent < 99.5 && b.Percent >= 99.5)
                Emit(new HudMessage("\uE945", Loc.T("ชาร์จเต็มแล้ว", "Fully charged"), "100%", "#34C759", null, 2500));
        }
        catch { }
    }

    // ------------------------------------------------------------------
    // ความสว่าง: อ่าน WMI ในเธรดพื้นหลัง (เฉพาะจอแล็ปท็อป จอนอกไม่มีค่านี้)
    // ------------------------------------------------------------------
    private void StartBrightness()
    {
        var ct = _cts.Token;
        Task.Run(async () =>
        {
            int fails = 0, last = -1;
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    int? b = ReadBrightness();
                    if (b == null) { if (++fails >= 3) return; }   // เครื่องนี้ไม่มีค่าความสว่างให้อ่าน
                    else
                    {
                        fails = 0;
                        if (last >= 0 && b.Value != last)
                        {
                            int v = b.Value;
                            _ = _ui.BeginInvoke(new Action(() =>
                            {
                                if (S.HudBrightness)
                                    Emit(new HudMessage("\uE706", Loc.T("ความสว่าง", "Brightness"), v + "%", "#FFFFFF", v / 100.0, 1500));
                            }));
                        }
                        last = b.Value;
                    }
                }
                catch { if (++fails >= 3) return; }

                try { await Task.Delay(700, ct); } catch { return; }
            }
        }, ct);
    }

    // ใช้ตัวค้นหาตัวเดียวซ้ำ (ไม่สร้างใหม่ทุก 0.7 วินาที) เสียหายเมื่อไรค่อยทิ้งแล้วสร้างใหม่
    private static ManagementObjectSearcher? _brightSearcher;

    private static int? ReadBrightness()
    {
        try
        {
            _brightSearcher ??= new ManagementObjectSearcher(@"root\WMI",
                "SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active=TRUE");
            foreach (ManagementBaseObject o in _brightSearcher.Get())
            {
                using (o) return Convert.ToInt32(o["CurrentBrightness"]);
            }
            return null;
        }
        catch
        {
            try { _brightSearcher?.Dispose(); } catch { }
            _brightSearcher = null;
            throw;
        }
    }

    // ------------------------------------------------------------------
    // Wi-Fi
    // ------------------------------------------------------------------
    private readonly record struct NetState(bool Online, bool Wlan, string Name);

    private NetState _net;
    private DispatcherTimer? _netDebounce;
    private NetworkStatusChangedEventHandler? _netHandler;

    private static NetState ReadNet()
    {
        var p = NetworkInformation.GetInternetConnectionProfile();
        if (p == null) return new NetState(false, false, "");
        return new NetState(true, p.IsWlanConnectionProfile, p.ProfileName ?? "");
    }

    private void StartNetwork()
    {
        try
        {
            _net = ReadNet();
            _netDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
            _netDebounce.Tick += (_, _) => { _netDebounce!.Stop(); OnNetChanged(); };

            // เหตุการณ์มาจากเธรดอื่น และมักยิงรัว ๆ หลายครั้ง เลยหน่วงให้นิ่งก่อนค่อยอ่าน
            _netHandler = _ => _ui.BeginInvoke(new Action(() => { _netDebounce.Stop(); _netDebounce.Start(); }));
            NetworkInformation.NetworkStatusChanged += _netHandler;
        }
        catch { }
    }

    private void OnNetChanged()
    {
        try
        {
            var old = _net;
            var now = ReadNet();
            _net = now;
            if (!S.PopupWifi) return;

            if (now.Wlan && (!old.Wlan || old.Name != now.Name))
                Emit(new HudMessage("\uE701", Loc.T("เชื่อมต่อ Wi-Fi", "Wi-Fi connected"), now.Name, "#34C759", null, 2500));
            else if (old.Wlan && !now.Online)
                Emit(new HudMessage("\uE701", Loc.T("Wi-Fi ขาดการเชื่อมต่อ", "Wi-Fi disconnected"), old.Name, "#FF9F0A", null, 2500));
        }
        catch { }
    }

    // ------------------------------------------------------------------
    // หูฟังบลูทูธ
    // ------------------------------------------------------------------
    private DeviceWatcher? _btWatcher;
    private volatile bool _btReady;
    private readonly Dictionary<string, (string Name, bool Audio)> _btDevices = new();

    private void StartBluetooth()
    {
        try
        {
            string selector = BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected);
            _btWatcher = DeviceInformation.CreateWatcher(selector);

            _btWatcher.Added += async (w, info) =>
            {
                bool wasReady = _btReady;   // อุปกรณ์ที่ต่ออยู่แล้วตอนเปิดโปรแกรมจะไม่ถูกประกาศ
                string name = info.Name ?? "";
                bool audio = false;
                try
                {
                    using var dev = await BluetoothDevice.FromIdAsync(info.Id);
                    audio = dev?.ClassOfDevice.MajorClass == BluetoothMajorClass.AudioVideo;
                }
                catch { }

                lock (_btDevices) _btDevices[info.Id] = (name, audio);
                if (wasReady && audio) _ = _ui.BeginInvoke(new Action(() => EmitBluetooth(true, name)));
            };

            _btWatcher.Removed += (w, upd) =>
            {
                (string Name, bool Audio) d;
                bool found;
                lock (_btDevices) found = _btDevices.Remove(upd.Id, out d);
                if (found && d.Audio && _btReady) _ui.BeginInvoke(new Action(() => EmitBluetooth(false, d.Name)));
            };

            _btWatcher.EnumerationCompleted += (_, _) => _btReady = true;
            _btWatcher.Start();
        }
        catch { }
    }

    private void EmitBluetooth(bool connected, string name)
    {
        if (!S.PopupBluetooth) return;
        Emit(new HudMessage("\uE7F6", connected ? Loc.T("เชื่อมต่อหูฟังแล้ว", "Headphones connected") : Loc.T("หูฟังตัดการเชื่อมต่อ", "Headphones disconnected"), name,
            connected ? "#34C759" : "#FF9F0A", null, 2500));
    }

    public void Dispose()
    {
        _fast.Stop();
        _mid.Stop();
        _netDebounce?.Stop();
        _cts.Cancel();
        try { _brightSearcher?.Dispose(); _brightSearcher = null; } catch { }
        try { if (_netHandler != null) NetworkInformation.NetworkStatusChanged -= _netHandler; } catch { }
        try { if (_btWatcher != null && _btWatcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted) _btWatcher.Stop(); } catch { }
    }
}

/// <summary>อ่านระดับเสียงหลักของอุปกรณ์ลำโพงตัวเริ่มต้น ผ่าน Windows Core Audio (COM)</summary>
internal static class CoreAudio
{
    public readonly record struct Vol(string DeviceId, float Level, bool Mute);

    // ตัวไล่หาอุปกรณ์เสียงเก็บไว้ใช้ซ้ำ (เดิมสร้างใหม่ทุกครั้งที่อ่าน) ถ้าอ่านพังก็ทิ้งแล้วสร้างใหม่รอบหน้า
    private static IMMDeviceEnumerator? _enum;

    private static void ResetEnumerator()
    {
        Release(_enum);
        _enum = null;
    }

    public static Vol? Read()
    {
        IMMDevice? device = null;
        object? raw = null;
        try
        {
            _enum ??= (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            if (_enum.GetDefaultAudioEndpoint(0 /* eRender */, 1 /* eMultimedia */, out device) != 0 || device == null)
            {
                ResetEnumerator();
                return null;
            }

            Guid iid = typeof(IAudioEndpointVolume).GUID;
            if (device.Activate(ref iid, 23 /* CLSCTX_ALL */, IntPtr.Zero, out raw) != 0 || raw == null)
                return null;

            var vol = (IAudioEndpointVolume)raw;
            if (vol.GetMasterVolumeLevelScalar(out float level) != 0) return null;
            if (vol.GetMute(out bool mute) != 0) return null;
            device.GetId(out string id);
            return new Vol(id ?? "", level, mute);
        }
        catch { ResetEnumerator(); return null; }
        finally
        {
            Release(raw);
            Release(device);
        }
    }

    /// <summary>ตั้งระดับเสียง (0..1) และ/หรือปิด-เปิดเสียงของลำโพงตัวเริ่มต้น (ไม่แตะค่าที่เป็น null)</summary>
    public static bool Write(float? level, bool? mute)
    {
        IMMDevice? device = null;
        object? raw = null;
        try
        {
            _enum ??= (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            if (_enum.GetDefaultAudioEndpoint(0, 1, out device) != 0 || device == null) { ResetEnumerator(); return false; }
            Guid iid = typeof(IAudioEndpointVolume).GUID;
            if (device.Activate(ref iid, 23, IntPtr.Zero, out raw) != 0 || raw == null) return false;

            var vol = (IAudioEndpointVolume)raw;
            Guid ctx = Guid.Empty;
            if (level is float l && vol.SetMasterVolumeLevelScalar(Math.Clamp(l, 0f, 1f), ref ctx) != 0) return false;
            if (mute is bool m && vol.SetMute(m, ref ctx) != 0) return false;
            return true;
        }
        catch { ResetEnumerator(); return false; }
        finally
        {
            Release(raw);
            Release(device);
        }
    }

    private static void Release(object? o)
    {
        try { if (o != null && Marshal.IsComObject(o)) Marshal.FinalReleaseComObject(o); } catch { }
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumeratorComObject { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IntPtr ppDevices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string pwstrId, out IMMDevice ppDevice);
        [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr pClient);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr pClient);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams,
            [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        [PreserveSig] int OpenPropertyStore(int stgmAccess, out IntPtr ppProperties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
        [PreserveSig] int GetState(out int pdwState);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr pNotify);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr pNotify);
        [PreserveSig] int GetChannelCount(out uint pnChannelCount);
        [PreserveSig] int SetMasterVolumeLevel(float fLevelDB, ref Guid pguidEventContext);
        [PreserveSig] int SetMasterVolumeLevelScalar(float fLevel, ref Guid pguidEventContext);
        [PreserveSig] int GetMasterVolumeLevel(out float pfLevelDB);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float pfLevel);
        [PreserveSig] int SetChannelVolumeLevel(uint nChannel, float fLevelDB, ref Guid pguidEventContext);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, ref Guid pguidEventContext);
        [PreserveSig] int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid pguidEventContext);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
    }
}

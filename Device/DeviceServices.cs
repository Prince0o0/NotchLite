using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Threading;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;

namespace NotchLite;

/// <summary>
/// ดูโฟลเดอร์ ดาวน์โหลด: รู้แค่ว่ามีไฟล์ใหม่ชื่ออะไรขนาดเท่าไร (ไม่เปิดอ่านเนื้อไฟล์ ไม่แตะไฟล์ ไม่ล็อกไฟล์)
/// ไฟล์ชั่วคราวของเบราว์เซอร์ (.crdownload ฯลฯ) จะรอจนเปลี่ยนชื่อเป็นชื่อจริง แล้วรอให้ขนาดนิ่งก่อนค่อยแจ้ง
/// </summary>
internal sealed class DownloadWatcher : IDisposable
{
    private sealed class Pending { public StableGate Gate = new(2); public DateTime Since = DateTime.UtcNow; }

    private readonly Dispatcher _ui;
    private FileSystemWatcher? _fsw;
    private DispatcherTimer? _timer;
    private string _dir = "";
    private readonly Dictionary<string, Pending> _pending = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>ชื่อไฟล์, ขนาด (ไบต์)</summary>
    public event Action<string, long>? Completed;

    public DownloadWatcher(Dispatcher ui) { _ui = ui; }

    public static string DownloadsFolder()
    {
        try
        {
            var id = new Guid("374DE290-123F-4565-9164-39C4925E467B");
            if (SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out var p) == 0 && p != IntPtr.Zero)
            {
                try { var s = Marshal.PtrToStringUni(p); if (!string.IsNullOrEmpty(s)) return s; }
                finally { Marshal.FreeCoTaskMem(p); }
            }
        }
        catch { }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(ref Guid rfid, uint dwFlags, IntPtr hToken, out IntPtr ppszPath);

    public void SetEnabled(bool on)
    {
        if (on) Start(); else Stop();
    }

    private void Start()
    {
        if (_fsw != null) return;
        try
        {
            _dir = DownloadsFolder();
            if (!Directory.Exists(_dir)) return;
            _fsw = new FileSystemWatcher(_dir)
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName,
                InternalBufferSize = 16 * 1024,
            };
            _fsw.Created += (_, e) => Post(() => OnCreated(e.Name));
            _fsw.Renamed += (_, e) => Post(() => OnRenamed(e.OldName, e.Name));
            _fsw.Error += (_, _) => { };
            _fsw.EnableRaisingEvents = true;
        }
        catch { Stop(); }
    }

    private void Stop()
    {
        try { if (_fsw != null) { _fsw.EnableRaisingEvents = false; _fsw.Dispose(); } } catch { }
        _fsw = null;
        _timer?.Stop();
        _pending.Clear();
    }

    private void Post(Action a) { try { _ui.BeginInvoke(a, DispatcherPriority.Normal); } catch { } }

    private void OnCreated(string? name)
    {
        if (name == null || DownloadLogic.IsTemp(name)) return;
        Track(name, 2);
    }

    private void OnRenamed(string? oldName, string? newName)
    {
        if (newName == null || DownloadLogic.IsTemp(newName)) return;
        if (!DownloadLogic.IsTemp(oldName)) return;   // ผู้ใช้เปลี่ยนชื่อไฟล์เองไม่ถือเป็นการโหลด
        Track(newName, 0);   // เบราว์เซอร์เปลี่ยนชื่อเมื่อโหลดจบแล้ว ไม่ต้องรอให้ขนาดนิ่ง
    }

    private void Track(string name, int needSame)
    {
        if (_pending.Count >= 200) return;
        _pending[name] = new Pending { Gate = new StableGate(needSame) };
        _timer ??= new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(300) };
        _timer.Tick -= TimerTick;
        _timer.Tick += TimerTick;
        if (!_timer.IsEnabled) _timer.Start();
    }

    private void TimerTick(object? s, EventArgs e)
    {
        foreach (var name in _pending.Keys.ToList())
        {
            var p = _pending[name];
            try
            {
                string full = Path.Combine(_dir, name);
                var fi = new FileInfo(full);
                if (!fi.Exists || (DateTime.UtcNow - p.Since) > TimeSpan.FromMinutes(10)) { _pending.Remove(name); continue; }
                if (!p.Gate.Update(fi.Length)) continue;
                _pending.Remove(name);
                try { Completed?.Invoke(name, fi.Length); } catch { }
            }
            catch { _pending.Remove(name); }
        }
        if (_pending.Count == 0) _timer?.Stop();
    }

    public void Dispose() => Stop();
}

/// <summary>
/// เสียบ/ถอด USB ผ่านข้อความ WM_DEVICECHANGE ของ Windows (ไม่วนอ่านดิสก์/อุปกรณ์เลย)
/// - ไดรฟ์ (แฟลชไดรฟ์ ฮาร์ดดิสก์ภายนอก การ์ดรีดเดอร์): ประกาศตัวอักษรไดรฟ์ ชื่อ ขนาด
/// - อุปกรณ์ USB อื่น ๆ (เมาส์ คีย์บอร์ด หูฟัง กล้อง ฯลฯ): ประกาศชื่ออุปกรณ์
/// ต้องใช้หน้าต่างระดับบนที่ซ่อนไว้ เพราะหน้าต่างแบบ message-only ไม่ได้รับข้อความแบบกระจาย
/// </summary>
internal sealed record UsbInfo(string Name, bool Storage, string? Kind);

internal sealed class UsbWatcher : IDisposable
{
    private const int WM_DEVICECHANGE = 0x0219, DBT_ARRIVAL = 0x8000, DBT_REMOVE = 0x8004;
    private const int DBT_DEVTYP_VOLUME = 2, DBT_DEVTYP_DEVICEINTERFACE = 5, DBTF_NET = 2;
    private static readonly Guid UsbDeviceGuid = new("A5DCBF10-6530-11D2-901F-00C04FB951ED");

    private readonly Dispatcher _ui;
    private MessageWindow? _win;
    private IntPtr _notifyHandle;
    private readonly HashSet<char> _known = new();
    private readonly Dictionary<string, UsbInfo> _devices = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _recent = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _lastVolume = DateTime.MinValue;

    /// <summary>true = เสียบ, ตัวอักษรไดรฟ์, ป้ายชื่อ, ขนาด</summary>
    public event Action<bool, char, string, long>? Changed;
    /// <summary>true = เสียบ, ชื่ออุปกรณ์ USB, ชนิด (mouse/keyboard/... หรือ null) (ไม่ใช่ไดรฟ์)</summary>
    public event Action<bool, string, string?>? DeviceChanged;

    public UsbWatcher(Dispatcher ui) { _ui = ui; }

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr RegisterDeviceNotificationW(IntPtr hRecipient, IntPtr notificationFilter, uint flags);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterDeviceNotification(IntPtr handle);

    public void SetEnabled(bool on)
    {
        if (on == (_win != null)) return;
        if (!on) { Stop(); return; }
        try
        {
            _known.Clear();
            foreach (var d in DriveInfo.GetDrives())
                if (d.DriveType is DriveType.Removable or DriveType.Fixed) _known.Add(char.ToUpperInvariant(d.Name[0]));
            _win = new MessageWindow("NotchLiteDevices", topLevel: true);
            _win.Message += OnMsg;
            RegisterUsbInterface();
            _ = SeedKnownDevices();
        }
        catch { Stop(); }
    }

    private void RegisterUsbInterface()
    {
        // ไดรฟ์ (volume) มาเองโดยไม่ต้องลงทะเบียน แต่อุปกรณ์ USB ทั่วไปต้องลงทะเบียนรับ interface class
        IntPtr buf = Marshal.AllocHGlobal(32);
        try
        {
            for (int i = 0; i < 32; i++) Marshal.WriteByte(buf, i, 0);
            Marshal.WriteInt32(buf, 0, 32);
            Marshal.WriteInt32(buf, 4, DBT_DEVTYP_DEVICEINTERFACE);
            Marshal.Copy(UsbDeviceGuid.ToByteArray(), 0, buf + 12, 16);
            _notifyHandle = RegisterDeviceNotificationW(_win!.Handle, buf, 0);
        }
        catch { _notifyHandle = IntPtr.Zero; }
        finally { Marshal.FreeHGlobal(buf); }
    }

    private void Stop()
    {
        try { if (_notifyHandle != IntPtr.Zero) UnregisterDeviceNotification(_notifyHandle); } catch { }
        _notifyHandle = IntPtr.Zero;
        try { _win?.Dispose(); } catch { }
        _win = null;
        _devices.Clear();
        _recent.Clear();
    }

    private void OnMsg(int msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg != WM_DEVICECHANGE) return;
        int what = wParam.ToInt32();
        if (what != DBT_ARRIVAL && what != DBT_REMOVE) return;
        if (lParam == IntPtr.Zero) return;
        bool arrive = what == DBT_ARRIVAL;

        int type;
        try { type = Marshal.ReadInt32(lParam, 4); } catch { return; }

        if (type == DBT_DEVTYP_VOLUME)
        {
            uint mask;
            try
            {
                mask = (uint)Marshal.ReadInt32(lParam, 12);
                if ((Marshal.ReadInt16(lParam, 16) & DBTF_NET) != 0) return;
            }
            catch { return; }

            _lastVolume = DateTime.UtcNow;
            foreach (char c in UsbLogic.Letters(mask))
            {
                char letter = c;
                // อ่านชื่อ/ขนาดช้าลงครู่หนึ่ง ให้ Windows เมานต์เสร็จก่อน
                var t = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(arrive ? 700 : 50) };
                t.Tick += (_, _) => { t.Stop(); HandleVolume(arrive, letter); };
                t.Start();
            }
        }
        else if (type == DBT_DEVTYP_DEVICEINTERFACE)
        {
            string path;
            try { path = Marshal.PtrToStringUni(lParam + 28) ?? ""; } catch { return; }
            if (path.Length == 0) return;
            _ = HandleDevice(arrive, path);   // อ่านชื่ออุปกรณ์แบบไม่บล็อก UI
        }
    }

    private void HandleVolume(bool arrive, char letter)
    {
        try
        {
            if (arrive)
            {
                var d = new DriveInfo(letter.ToString());
                if (d.DriveType is not (DriveType.Removable or DriveType.Fixed)) return;
                string label = ""; long size = 0;
                try { if (d.IsReady) { label = d.VolumeLabel; size = d.TotalSize; } } catch { }
                _known.Add(letter);
                Changed?.Invoke(true, letter, label, size);
            }
            else if (_known.Remove(letter))
            {
                Changed?.Invoke(false, letter, "", 0);
            }
        }
        catch { }
    }

    private async Task HandleDevice(bool arrive, string path)
    {
        try
        {
            string instance = UsbLogic.InstanceIdFromInterfacePath(path);
            if (instance.Length == 0) return;

            // เหตุการณ์ซ้ำของอุปกรณ์เดียวกันในเวลาใกล้กัน (เช่น อุปกรณ์รีเซ็ตตัวเอง) แจ้งครั้งเดียว
            string key = (arrive ? "+" : "-") + instance;
            var now = DateTime.UtcNow;
            if (_recent.TryGetValue(key, out var last) && (now - last) < TimeSpan.FromSeconds(2)) return;
            _recent[key] = now;
            if (_recent.Count > 64) _recent.Clear();

            UsbInfo info;
            if (arrive)
            {
                info = await Identify(instance);
                _devices[instance] = info;
            }
            else if (!_devices.Remove(instance, out info!))
            {
                info = new UsbInfo(UsbLogic.FallbackName(instance), false, null);
            }

            if (info.Storage) return;                                      // แฟลชไดรฟ์/ดิสก์ มีป้ายไดรฟ์ของมันเองแล้ว
            if (UsbLogic.IsNoise(info.Name)) return;                       // ฮับ/โรงรวมพอร์ต
            if ((DateTime.UtcNow - _lastVolume) < TimeSpan.FromSeconds(4)) return;   // กำลังมีป้ายไดรฟ์อยู่
            DeviceChanged?.Invoke(arrive, info.Name, info.Kind);
        }
        catch { }
    }

    /// <summary>
    /// รู้ว่าเป็นอุปกรณ์อะไร: ดูรายการอุปกรณ์ของ Windows (WMI Win32_PnPEntity) ที่มี VID/PID เดียวกัน
    /// เมาส์/คีย์บอร์ด USB จะมีตัวลูกที่ Windows ตั้งคลาสให้ (Mouse, Keyboard ...) จึงรู้ชนิดได้แม้ชื่อรุ่นเป็นแค่ "USB Input Device"
    /// ตัวลูกอาจโผล่ช้ากว่าตัวแม่เล็กน้อย ถ้ายังไม่เจอชนิดจะรอครู่หนึ่งแล้วดูใหม่
    /// </summary>
    private static async Task<UsbInfo> Identify(string instanceId)
    {
        string vp = UsbLogic.VidPid(instanceId);
        string fallback = UsbLogic.FallbackName(instanceId);
        try
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                var all = await Task.Run(QueryPnp);
                var info = Summarize(all, vp, fallback);
                bool generic = info.Name == fallback;   // Summarize ใส่ชื่อสำรองให้เมื่อชื่อที่ได้เป็นชื่อกลาง ๆ
                if (info.Kind != null || info.Storage || !generic || attempt == 1) return info;
                await Task.Delay(1200);
            }
        }
        catch (Exception ex) { LogUsb("identify", ex); }
        return new UsbInfo(fallback, false, null);
    }

    private sealed record Pnp(string DeviceId, string Name, string Class, string[] Compat);

    private static List<Pnp> QueryPnp()
    {
        var list = new List<Pnp>();
        using var searcher = new System.Management.ManagementObjectSearcher(
            "SELECT DeviceID, Name, PNPClass, CompatibleID FROM Win32_PnPEntity WHERE DeviceID LIKE '%VID%'");
        foreach (System.Management.ManagementBaseObject o in searcher.Get())
        {
            try
            {
                string id = (o["DeviceID"] as string ?? "").ToUpperInvariant();
                if (id.Length == 0) continue;
                list.Add(new Pnp(id, (o["Name"] as string ?? "").Trim(), o["PNPClass"] as string ?? "", o["CompatibleID"] as string[] ?? Array.Empty<string>()));
            }
            catch { }
            finally { o.Dispose(); }
        }
        return list;
    }

    private static UsbInfo Summarize(List<Pnp> all, string vidPid, string fallback)
    {
        if (vidPid.Length == 0) return new UsbInfo(fallback, false, null);
        var group = all.Where(r => r.DeviceId.Contains(vidPid, StringComparison.Ordinal)).ToList();
        var usbNode = group.FirstOrDefault(r => r.DeviceId.StartsWith("USB\\VID_", StringComparison.Ordinal) && !r.DeviceId.Contains("&MI_"));
        string name = usbNode?.Name ?? "";
        bool storage = group.Any(r => r.Compat.Any(x => x.StartsWith("USB\\Class_08", StringComparison.OrdinalIgnoreCase)) || r.Class.Equals("DiskDrive", StringComparison.OrdinalIgnoreCase));
        string? kind = UsbLogic.KindFromName(name) ?? UsbLogic.PickKind(group.Select(r => UsbLogic.KindFromPnpClass(r.Class, r.Name)));
        return new UsbInfo(UsbLogic.IsGenericName(name) ? fallback : name, storage, storage ? "disk" : kind);
    }

    /// <summary>เก็บชื่อ/ชนิดของอุปกรณ์ USB ที่เสียบอยู่ก่อนเปิดโปรแกรม ไว้ใช้ตอนถอด (ไม่งั้นจะรู้แค่รหัส VID:PID)</summary>
    private async Task SeedKnownDevices()
    {
        try
        {
            var all = await Task.Run(QueryPnp);
            foreach (var r in all)
            {
                if (!r.DeviceId.StartsWith("USB\\VID_", StringComparison.Ordinal) || r.DeviceId.Contains("&MI_")) continue;
                if (_devices.ContainsKey(r.DeviceId)) continue;
                _devices[r.DeviceId] = Summarize(all, UsbLogic.VidPid(r.DeviceId), UsbLogic.FallbackName(r.DeviceId));
            }
        }
        catch (Exception ex) { LogUsb("seed", ex); }
    }

    private static void LogUsb(string what, Exception ex)
    {
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NotchLite");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "error.log"), DateTime.Now.ToString("s") + " usb " + what + ": " + ex.GetType().Name + " " + ex.Message + "\n");
        }
        catch { }
    }

    public void Dispose() => Stop();
}

/// <summary>แบตของอุปกรณ์บลูทูธที่ต่ออยู่ตอนนี้และรายงานแบตให้ Windows (ไม่ต่อ/ไม่รายงานก็ไม่อยู่ในรายการ) อ่านเฉพาะตอนเปิดหน้าระบบ</summary>
internal static class BtBatteryReader
{
    private const string BatteryKey = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
    private static readonly string[] ContainerKeys = { "System.Devices.ContainerId", "System.Devices.Aep.ContainerId" };

    private static Guid? Container(DeviceInformation d)
    {
        foreach (var k in ContainerKeys)
            if (d.Properties.TryGetValue(k, out var v) && v is Guid g && g != Guid.Empty) return g;
        return null;
    }

    public static async Task<(List<BtBatteryItem> Items, string Note)> ReadAsync()
    {
        var log = new System.Text.StringBuilder();
        log.AppendLine("bt battery read " + DateTime.Now.ToString("s"));
        try
        {
            var props = new[] { BatteryKey, "System.Devices.ContainerId", "System.Devices.DeviceInstanceId", "System.Devices.Present" };
            var nodes = await DeviceInformation.FindAllAsync("", props, DeviceInformationKind.Device);

            var found = new List<(Guid? Container, string NodeName, int Pct)>();
            foreach (var n in nodes)
            {
                try
                {
                    if (!n.Properties.TryGetValue(BatteryKey, out var raw)) continue;
                    int? pct = BtBatteryLogic.ToPercent(raw);
                    string inst = n.Properties.TryGetValue("System.Devices.DeviceInstanceId", out var i) ? i as string ?? "" : "";
                    bool present = !(n.Properties.TryGetValue("System.Devices.Present", out var pr) && pr is bool b && !b);
                    Guid? c = Container(n);
                    log.AppendLine($"node name='{n.Name}' inst='{inst}' container={c} pct={pct} present={present}");
                    if (pct == null || !present) continue;
                    if (inst.Length > 0 && !inst.StartsWith("BTH", StringComparison.OrdinalIgnoreCase)) continue;
                    found.Add((c, n.Name ?? "", pct.Value));
                }
                catch { }
            }
            if (found.Count == 0) { Flush(log, "no battery nodes"); return (new List<BtBatteryItem>(), "none"); }

            // Windows เก็บค่าแบตล่าสุดของอุปกรณ์ที่จับคู่ไว้แม้ตอนนี้ไม่ได้ต่ออยู่ จึงต้องกรองให้เหลือเฉพาะที่ต่ออยู่จริงตอนนี้
            // (ถ้าถามสถานะการเชื่อมต่อไม่ได้ จะไม่โชว์อะไรเลยดีกว่าโชว์ค่าเก่าเป็นค่าสด)
            // จับคู่ได้สองทาง: container เดียวกัน หรือชื่อที่ตัดคำท้ายแล้วตรงกัน (อุปกรณ์ BLE บางตัวรายงาน container ไม่ตรงกับโหนดแบต)
            var connectedContainers = new HashSet<Guid>();
            var connectedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (label, selector) in new[]
            {
                ("classic", Windows.Devices.Bluetooth.BluetoothDevice.GetDeviceSelectorFromConnectionStatus(Windows.Devices.Bluetooth.BluetoothConnectionStatus.Connected)),
                ("le", Windows.Devices.Bluetooth.BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(Windows.Devices.Bluetooth.BluetoothConnectionStatus.Connected)),
            })
            {
                var conn = await DeviceInformation.FindAllAsync(selector, ContainerKeys);
                foreach (var d in conn)
                {
                    var c = Container(d);
                    log.AppendLine($"connected[{label}] name='{d.Name}' id='{d.Id}' container={c}");
                    if (c is Guid g) connectedContainers.Add(g);
                    string cn = BtBatteryLogic.CleanName(d.Name);
                    if (cn.Length > 0) connectedNames.Add(cn);
                }
            }

            var kept = found.Where(f => (f.Container is Guid c && connectedContainers.Contains(c))
                                        || connectedNames.Contains(BtBatteryLogic.CleanName(f.NodeName))).ToList();
            log.AppendLine($"kept {kept.Count} of {found.Count}");
            if (kept.Count == 0) { Flush(log, "none connected"); return (new List<BtBatteryItem>(), "none"); }

            var items = kept.Select(f => new BtBatteryItem(f.NodeName, f.Pct));
            var result = BtBatteryLogic.Merge(items);
            Flush(log, "ok");
            return (result, "");
        }
        catch (Exception ex)
        {
            Flush(log, "error " + ex);
            return (new List<BtBatteryItem>(), "error: " + ex.GetType().Name);
        }
    }

    /// <summary>จดผลอ่านล่าสุดไว้ใน bt.log เฉพาะตอนสร้างแบบ Debug (ตัว Release ไม่เขียนไฟล์นี้)</summary>
    [System.Diagnostics.Conditional("DEBUG")]
    private static void Flush(System.Text.StringBuilder log, string result)
    {
        try
        {
            log.AppendLine("result: " + result);
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NotchLite");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "bt.log"), log.ToString());
        }
        catch { }
    }
}

/// <summary>สวิตช์วิทยุ Wi-Fi / Bluetooth ของ Windows (ต้องผ่านระบบขอสิทธิ์ของ Windows ถ้าถูกปฏิเสธจะบอกตรง ๆ)</summary>
internal static class RadioSwitch
{
    public readonly record struct State(bool Found, bool On);

    private static bool _asked, _allowed;

    private static async Task<bool> EnsureAccess()
    {
        if (_asked) return _allowed;
        _asked = true;
        try { _allowed = await Radio.RequestAccessAsync() == RadioAccessStatus.Allowed; }
        catch { _allowed = false; }
        return _allowed;
    }

    public static async Task<(State Wifi, State Bt, bool Denied)> ReadAsync()
    {
        try
        {
            if (!await EnsureAccess()) return (default, default, true);
            var radios = await Radio.GetRadiosAsync();
            return (Of(radios, RadioKind.WiFi), Of(radios, RadioKind.Bluetooth), false);
        }
        catch { return (default, default, false); }
    }

    private static State Of(IReadOnlyList<Radio> radios, RadioKind k)
    {
        var l = radios.Where(r => r.Kind == k).ToList();
        return l.Count == 0 ? default : new State(true, l.Any(r => r.State == RadioState.On));
    }

    /// <summary>สลับสถานะ ถ้ามีวิทยุหลายตัวชนิดเดียวกันจะสลับทุกตัว คืน true เมื่อสำเร็จ</summary>
    public static async Task<bool> SetAsync(RadioKind kind, bool on)
    {
        try
        {
            if (!await EnsureAccess()) return false;
            var radios = (await Radio.GetRadiosAsync()).Where(r => r.Kind == kind).ToList();
            if (radios.Count == 0) return false;
            bool ok = true;
            foreach (var r in radios)
                ok &= await r.SetStateAsync(on ? RadioState.On : RadioState.Off) == RadioAccessStatus.Allowed;
            return ok;
        }
        catch { return false; }
    }
}

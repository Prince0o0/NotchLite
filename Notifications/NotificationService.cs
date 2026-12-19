using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace NotchLite;

/// <summary>แจ้งเตือนที่จะให้ notch โชว์เป็นป้าย</summary>
internal sealed record NotifyMessage(string AppKey, string AppName, string Title, string Body, string? ImageSrc, bool AlwaysShowText = false);

/// <summary>
/// คอยดูแจ้งเตือนจาก Windows (อ่านฐานข้อมูลแจ้งเตือนของ Windows ในเครื่อง ผ่าน WpnReader)
/// แล้วยิง Notify ให้ notch โชว์ เฉพาะแอปที่ผู้ใช้เลือกเปิดไว้
/// - ทำงานในเครื่องเท่านั้น ไม่ส่งเนื้อหาไปที่ไหน และไม่บันทึกเนื้อหาแจ้งเตือนลงไฟล์ใด ๆ (log เก็บแค่สถานะ/ข้อผิดพลาด)
/// - ปิดสวิตช์ "แจ้งเตือนจาก Windows" = ไม่แตะฐานข้อมูลเลย
/// </summary>
internal sealed class NotificationService : IDisposable
{
    public event Action<NotifyMessage>? Notify;   // ยิงบน UI thread

    private static AppSettings S => AppSettings.Current;
    private static readonly string LogPath = Path.Combine(AppSettings.DataDir, "notify.log");

    private readonly Dispatcher _ui;
    private readonly WpnReader _reader = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly Dictionary<string, DateTime> _recent = new();   // กันแจ้งซ้ำ (key+ข้อความ) ภายในไม่กี่วินาที
    private bool _wasOn;
    private int _retryWait;
    private string _lastLogged = "";
    private int _seen, _shown;
    private int _read, _stale, _off, _dup;          // ตัวนับไว้ตรวจว่าแจ้งเตือนหลุดตรงไหน (ไม่มีเนื้อหา)
    private long _parseFailedLogged;
    private string _lastEvent = "-";
    private string _dbInfo = "";
    private DateTime _statsAt = DateTime.MinValue;
    private string _status = Loc.T("ยังไม่เริ่ม", "Not started");

    public string Status => _status;

    public NotificationService(Dispatcher ui)
    {
        _ui = ui;
        _ = Task.Run(() => LoopAsync(_cts.Token));
    }

    // ---------- ลูปหลัก (thread พื้นหลัง) ----------

    private async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await Task.Delay(1500, ct); } catch { break; }
            try { Tick(); }
            catch (Exception ex) { Log("tick: " + ex.Message); }
        }
    }

    private void Tick()
    {
        if (!S.NotifyEnabled)
        {
            _wasOn = false;
            _status = Loc.T("ปิดอยู่", "Off");
            return;
        }

        if (!_wasOn || !_reader.Ready)
        {
            if (_retryWait > 0) { _retryWait--; return; }
            Start();
            return;
        }

        var toasts = _reader.Poll();
        if (_reader.LastError != null) Log("poll: " + _reader.LastError);

        foreach (var t in toasts)
        {
            _read++;
            var (key, name) = NotifyApps.Classify(t.AppId, t.Title + " " + t.Body + " " + t.Attribution);

            // ของค้างเก่า ไม่เอามาโชว์ (เช็กเฉพาะเมื่อเวลาที่อ่านได้ดูสมเหตุสมผล ถ้าเพี้ยนมากถือว่าเป็นของใหม่)
            double age = (DateTime.UtcNow - t.ArrivalUtc).TotalSeconds;
            if (age > 120 && age < 86400)
            {
                _stale++;
                Trace($"toast row={t.Order} app={key} เก่าเกิน age={age:0}s -> ทิ้ง");
                continue;
            }

            _seen++;
            _ui.BeginInvoke(DispatcherPriority.Background, new Action(() => Handle(key, name, t)));
        }

        if (_reader.ParseFailed != _parseFailedLogged)
        {
            _parseFailedLogged = _reader.ParseFailed;
            Trace($"อ่านข้อความจากแถวไม่ได้สะสม {_parseFailedLogged} แถว");
        }

        // สรุปตัวเลขฐานข้อมูลทุก ~10 วินาที (ไว้ดูในหน้าตั้งค่า และใน log ตอนเปิดโหมดละเอียด)
        if ((DateTime.UtcNow - _statsAt).TotalSeconds >= 10)
        {
            _statsAt = DateTime.UtcNow;
            string info = _reader.Stats();
            if (info.Length > 0 && info != _dbInfo) Trace("db " + info);
            if (info.Length > 0) _dbInfo = info;
        }

        UpdateStatus();
    }

    private void Start()
    {
        var recent = _reader.Init(200);
        if (!_reader.Ready)
        {
            _status = Loc.T("อ่านไม่ได้: ", "Cannot read: ") + (_reader.LastError ?? Loc.T("ไม่ทราบสาเหตุ", "unknown reason"));
            Log("init failed: " + _reader.LastError);
            _retryWait = 10;   // ลองใหม่ทุก ~15 วินาที
            _wasOn = true;
            return;
        }

        _wasOn = true;
        Log($"init ok mode={_reader.Mode} backlog={recent.Count} | {_reader.SchemaInfo}");

        // ใช้แจ้งเตือนเก่า ๆ สร้างรายชื่อแอปให้หน้าตั้งค่า (ไม่โชว์เป็นป้าย)
        var found = new Dictionary<string, string>();
        foreach (var t in recent)
        {
            var (key, name) = NotifyApps.Classify(t.AppId, t.Title + " " + t.Body + " " + t.Attribution);
            found[key] = name;
        }
        _ui.BeginInvoke(DispatcherPriority.Background, new Action(() => RegisterApps(found)));
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        _status = _reader.LastError != null
            ? Loc.T("อ่านพลาดชั่วคราว: ", "Temporary read error: ") + _reader.LastError
            : Loc.T($"ทำงานปกติ (อ่านแบบ{(_reader.Mode == "live" ? "ตรง" : "สำเนา")}) · เห็นแจ้งเตือนใหม่ {_seen} · โชว์ป้าย {_shown}", $"Working (reading {(_reader.Mode == "live" ? "directly" : "from a copy")}) · new notifications seen {_seen} · badges shown {_shown}");
    }

    // ---------- บน UI thread ----------

    private void RegisterApps(Dictionary<string, string> found)
    {
        bool changed = false;
        foreach (var (key, name) in found)
        {
            if (S.NotifyAppNames.ContainsKey(key)) continue;
            if (S.NotifyAppNames.Count >= 80) break;
            S.NotifyAppNames[key] = name;
            changed = true;
        }
        if (changed) AppSettings.Save();
    }

    private void Handle(string key, string name, WpnToast t)
    {
        RegisterApps(new Dictionary<string, string> { [key] = name });

        if (!S.NotifyEnabled) return;
        if (!S.NotifyAppOn.TryGetValue(key, out bool on) || !on)
        {
            _off++;
            _lastEvent = Loc.T($"{name} -> สวิตช์แอปนี้ปิดอยู่", $"{name} -> this app is switched off");
            Trace($"toast row={t.Order} app={key} สวิตช์แอปปิดอยู่");
            return;
        }

        string sig = key + "|" + t.Title + "|" + t.Body;
        var now = DateTime.UtcNow;
        if (_recent.TryGetValue(sig, out var prev) && (now - prev).TotalSeconds < 4)
        {
            _dup++;
            _lastEvent = Loc.T($"{name} -> ซ้ำกับที่เพิ่งโชว์", $"{name} -> duplicate of one just shown");
            Trace($"toast row={t.Order} app={key} ซ้ำ");
            return;
        }
        _recent[sig] = now;
        if (_recent.Count > 50)
            foreach (var k in _recent.Where(kv => (now - kv.Value).TotalSeconds > 30).Select(kv => kv.Key).ToList()) _recent.Remove(k);

        _shown++;
        _lastEvent = Loc.T($"{name} -> ส่งให้ notch โชว์ป้าย (ถ้า notch ขยายอยู่หรือซ่อนอยู่ ป้ายจะไม่โผล่)", $"{name} -> sent to the notch (no badge if the notch is expanded or hidden)");
        Trace($"toast row={t.Order} app={key} ส่งให้ notch โชว์");
        Notify?.Invoke(new NotifyMessage(key, name, t.Title, t.Body, t.ImageSrc));
    }

    /// <summary>ส่งป้ายทดสอบ (ไม่แตะฐานข้อมูล) ไว้เช็กว่าส่วนแสดงผลทำงาน</summary>
    public void SendTest() =>
        Notify?.Invoke(new NotifyMessage("test", "NotchLite", Loc.T("ทดสอบแจ้งเตือน", "Test notification"), Loc.T("ถ้าเห็นป้ายนี้แปลว่าส่วนแสดงผลทำงานปกติ", "If you see this badge, the display works"), null));

    /// <summary>ข้อมูลไว้ดูในหน้าตั้งค่า (ไม่มีเนื้อหาแจ้งเตือน)</summary>
    public string Diagnostics(bool detail = false)
    {
        if (!detail)
        {
            if (!_reader.DatabaseExists) return Loc.T("ยังไม่มีข้อมูลแจ้งเตือนของ Windows ให้อ่าน", "Windows has no notification data to read yet");
            if (_reader.LastError != null) return Loc.T("อ่านแจ้งเตือนไม่ได้ในตอนนี้ ลองกดรีเฟรช", "Cannot read notifications right now; try Refresh");
            return Loc.T($"ทำงานปกติ · โชว์ป้ายไปแล้ว {_shown} ครั้ง", $"Working normally · {_shown} badges shown");
        }
        var sb = new StringBuilder();
        sb.AppendLine(Loc.T("ไฟล์ฐานข้อมูล: ", "Database file: ") + (_reader.DatabaseExists ? Loc.T("พบ", "found") : Loc.T("ไม่พบ", "not found")));
        sb.AppendLine(Loc.T("สถานะ: ", "Status: ") + _status);
        if (_dbInfo.Length > 0) sb.AppendLine(Loc.T("ฐานข้อมูล: ", "Database: ") + _dbInfo);
        sb.AppendLine(Loc.T($"ตัวนับ: อ่านเจอ {_read} · เก่าเกิน(ทิ้ง) {_stale} · สวิตช์แอปปิด {_off} · ซ้ำ {_dup} · อ่านข้อความไม่ได้ {_reader.ParseFailed}", $"Counters: read {_read} · too old (dropped) {_stale} · app off {_off} · duplicate {_dup} · unreadable {_reader.ParseFailed}"));
        sb.AppendLine(Loc.T("ล่าสุด: ", "Latest: ") + _lastEvent);
        if (_reader.SchemaInfo.Length > 0) sb.AppendLine(Loc.T("โครงสร้าง: ", "Structure: ") + _reader.SchemaInfo);
        return sb.ToString().TrimEnd();
    }

    // ---------- log (ไม่มีเนื้อหาแจ้งเตือน) ----------

    private void Log(string line)
    {
        if (line == _lastLogged) return;   // ไม่บันทึกข้อความเดิมซ้ำ ๆ
        _lastLogged = line;
        try
        {
            Directory.CreateDirectory(AppSettings.DataDir);
            var fi = new FileInfo(LogPath);
            if (fi.Exists && fi.Length > 100_000) File.Delete(LogPath);
            string stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);   // ไม่ใช้ปฏิทินพุทธ
            File.AppendAllText(LogPath, $"{stamp}  {line}{Environment.NewLine}", Encoding.UTF8);
        }
        catch { }
    }

    /// <summary>log รายละเอียดแบบไม่มีเนื้อหา (รหัสแอป เลขแถว ผลลัพธ์) เฉพาะตอนผู้ใช้เปิดโหมดตรวจปัญหา</summary>
    private void Trace(string line)
    {
        if (S.NotifyDebug) Log("· " + line);
    }

    public void Dispose()
    {
        try { _cts.Cancel(); } catch { }
    }
}

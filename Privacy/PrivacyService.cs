using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Threading;
using Microsoft.Win32;

namespace NotchLite;

internal interface IConsentSource
{
    List<ConsentEntry> Read(string capability);   // "webcam" | "microphone"
}

/// <summary>อ่านจาก HKCU\Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore (อ่านอย่างเดียว ไม่ต้องใช้สิทธิ์ผู้ดูแล)</summary>
internal sealed class CompositeConsentSource : IConsentSource
{
    private readonly IConsentSource[] _parts;
    public CompositeConsentSource(params IConsentSource[] parts) => _parts = parts;

    public List<ConsentEntry> Read(string capability)
    {
        var all = new List<ConsentEntry>();
        foreach (var p in _parts)
        {
            try { all.AddRange(p.Read(capability)); }
            catch { /* แหล่งใดแหล่งหนึ่งเสียก็ใช้อีกแหล่งต่อ */ }
        }
        return all;
    }
}

internal sealed class RegistryConsentSource : IConsentSource
{
    /// <summary>แถวที่ใหม่สุดในบันทึกของ Windows (ไว้ให้ปุ่ม "ตรวจสอบ" บอกว่า Windows ยังจดอยู่ไหม) คืน null ถ้าไม่มีเลย</summary>
    public ConsentEntry? Newest(string capability)
    {
        ConsentEntry? best = null;
        foreach (var e in Read(capability))
            if (best == null || e.Start > best.Start) best = e;
        return best;
    }

    private const string Base = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\";

    public List<ConsentEntry> Read(string capability)
    {
        var list = new List<ConsentEntry>();
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(Base + capability);
            if (root == null) return list;
            foreach (string name in root.GetSubKeyNames())
            {
                if (name.Equals("NonPackaged", StringComparison.OrdinalIgnoreCase))
                {
                    using var np = root.OpenSubKey(name);
                    if (np == null) continue;
                    foreach (string sub in np.GetSubKeyNames()) Add(list, np, sub, true);
                }
                else Add(list, root, name, false);
            }
        }
        catch { /* อ่านไม่ได้ = ถือว่าไม่มีใครใช้ ไม่ให้ notch ล่ม */ }
        return list;
    }

    private static void Add(List<ConsentEntry> list, RegistryKey parent, string name, bool nonPackaged)
    {
        try
        {
            using var k = parent.OpenSubKey(name);
            if (k == null) return;
            long start = ToLong(k.GetValue("LastUsedTimeStart"));
            long stop = ToLong(k.GetValue("LastUsedTimeStop"));
            if (start > 0) list.Add(new ConsentEntry(name, nonPackaged, start, stop));
        }
        catch { }
    }

    private static long ToLong(object? v)
    {
        try { return v == null ? 0 : Convert.ToInt64(v); }
        catch { return 0; }
    }
}

/// <summary>
/// เฝ้าดูว่าแอปไหนกำลังใช้กล้อง/ไมค์ (อ่านทะเบียนทุก ~1.5 วินาทีในเธรดเบื้องหลัง) อ่านอย่างเดียว ไม่ได้เปิดกล้อง/ไมค์เอง
/// ไม่เก็บอะไรลงดิสก์ ไม่ส่งออกไปไหน
/// </summary>
internal sealed class PrivacyService : IDisposable
{
    private static AppSettings S => AppSettings.Current;

    private readonly Dispatcher _ui;
    private readonly IConsentSource _src;
    private readonly RegistryConsentSource? _reg;
    private readonly AudioCaptureSource? _audio;
    private readonly Func<bool>? _cameraProbe;
    private readonly PrivacyTracker _tracker = new();
    private readonly Timer _timer;
    private int _busy;
    private volatile bool _disposed;

    /// <summary>รายการที่ใช้อยู่ตอนนี้ (ทั้งกล้องและไมค์) ยิงบน UI thread เฉพาะตอนเปลี่ยน</summary>
    public event Action<IReadOnlyList<PrivacyUse>>? Changed;
    /// <summary>มีแอปเพิ่งเริ่มใช้ (ยิงบน UI thread)</summary>
    public event Action<PrivacyUse>? Started;

    public IReadOnlyList<PrivacyUse> Active { get; private set; } = Array.Empty<PrivacyUse>();

    public PrivacyService(Dispatcher ui, IConsentSource? src = null, Func<bool>? cameraProbe = null)
    {
        _ui = ui;
        _cameraProbe = cameraProbe;
        if (src != null) _src = src;
        else
        {
            // ไมค์อ่านสองทาง: บันทึกของ Windows + เซสชันเสียง (ทางหลังไม่พึ่งบันทึก) กล้องมีแต่บันทึกของ Windows
            _reg = new RegistryConsentSource();
            _audio = new AudioCaptureSource();
            _src = new CompositeConsentSource(_reg, _audio);
            _cameraProbe ??= CameraServiceProbe.IsRunning;
        }
        _timer = new Timer(_ => Poll(), null, 1000, 1500);
    }

    private static long BootFileTime()
    {
        try { return DateTime.UtcNow.ToFileTimeUtc() - Environment.TickCount64 * 10_000L; }
        catch { return 0; }
    }

    private void Poll()
    {
        if (_disposed || Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            if (!S.PrivacyEnabled)
            {
                // ปิดฟีเจอร์: ไม่อ่านทะเบียนเลย ถ้ายังมีจุดค้างอยู่ให้ล้างออก
                _tracker.Reset();
                if (Active.Count == 0 || _disposed) return;
                _ui.BeginInvoke(new Action(() =>
                {
                    if (_disposed) return;
                    Active = Array.Empty<PrivacyUse>();
                    Changed?.Invoke(Active);
                }));
                return;
            }

            var raw = new List<PrivacyUse>();
            long boot = BootFileTime();
            raw.AddRange(PrivacyModel.ActiveUses(PrivacyKind.Camera, _src.Read("webcam"), boot));
            raw.AddRange(PrivacyModel.ActiveUses(PrivacyKind.Mic, _src.Read("microphone"), boot));
            if (S.PrivacyCameraGuess && _cameraProbe != null)
            {
                bool fs;
                try { fs = _cameraProbe(); } catch { fs = false; }
                raw = PrivacyModel.WithCameraFallback(raw, fs);
            }
            var all = PrivacyModel.Merge(raw);

            var r = _tracker.Update(all);
            if (!r.Changed && r.Started.Count == 0) return;
            if (_disposed) return;

            _ui.BeginInvoke(new Action(() =>
            {
                if (_disposed) return;
                Active = r.Active;
                Changed?.Invoke(r.Active);
                foreach (var u in r.Started) Started?.Invoke(u);
            }));
        }
        catch { }
        finally { Interlocked.Exchange(ref _busy, 0); }
    }

    /// <summary>ข้อความสรุปว่าตอนนี้โปรแกรมเห็นอะไร (ปุ่ม "ตรวจสอบ" ในตั้งค่า) ไม่มีชื่อข้อความหรือเนื้อหาใด ๆ มีแค่ชื่อแอปที่ใช้กล้อง/ไมค์</summary>
    public string Diagnose(bool detail = false)
    {
        if (!detail)
        {
            var now = Active;
            if (now.Count == 0) return Loc.T("ตอนนี้ไม่มีแอปใช้กล้องหรือไมค์", "No app is using the camera or mic right now");
            var lines = new List<string>();
            foreach (var kind in new[] { PrivacyKind.Camera, PrivacyKind.Mic })
            {
                var names = now.Where(u => u.Kind == kind).Select(u => u.Name).Distinct().ToList();
                if (names.Count > 0) lines.Add(PrivacyModel.Label(kind) + ": " + string.Join(", ", names));
            }
            return string.Join("\n", lines);
        }
        var sb = new System.Text.StringBuilder();
        var th = System.Globalization.CultureInfo.GetCultureInfo(Loc.IsThai ? "th-TH" : "en-US");
        string Ago(long ft)
        {
            var t = DateTime.FromFileTimeUtc(ft).ToLocalTime();
            int days = (int)(DateTime.Now - t).TotalDays;
            return t.ToString("d MMM yyyy HH:mm", th) + Loc.T((days >= 1 ? " (" + days + " วันก่อน)" : ""), (days >= 1 ? Loc.T(" (" + days + " วันก่อน)", " (" + days + " days ago)") : ""));
        }
        try
        {
            long boot = BootFileTime();
            foreach (var (cap, kind, title) in new[] { ("webcam", PrivacyKind.Camera, Loc.T("กล้อง", "Camera")), ("microphone", PrivacyKind.Mic, Loc.T("ไมค์", "Mic")) })
            {
                sb.Append(title).Append('\n');
                if (_reg != null)
                {
                    var newest = _reg.Newest(cap);
                    var now = PrivacyModel.ActiveUses(kind, _reg.Read(cap), boot);
                    sb.Append(Loc.T("  บันทึกของ Windows: ", "  Windows records: "));
                    sb.Append(newest == null ? Loc.T("ไม่มีรายการเลย", "no entries at all") : Loc.T("รายการล่าสุด ", "latest entry ") + Ago(newest.Start) + " (" + PrivacyModel.FriendlyName(newest.Key, newest.NonPackaged) + ")");
                    sb.Append(now.Count > 0 ? Loc.T(" · ใช้อยู่ตอนนี้: ", " · in use now: ") + PrivacyModel.Names(now) : Loc.T(" · ตอนนี้ไม่มีแอปใช้", " · no app using it now"));
                    if (newest != null && (DateTime.Now - DateTime.FromFileTimeUtc(newest.Start).ToLocalTime()).TotalDays > 14)
                        sb.Append(Loc.T("\n  (เก่ากว่า 14 วัน: ถ้าคุณเพิ่งใช้ ก็แปลว่า Windows เครื่องนี้ไม่ได้จดการใช้ไว้ จุดที่อาศัยบันทึกนี้จึงไม่ขึ้น)", "\n  (older than 14 days: if you used it recently, Windows is not recording usage on this PC, so dots that rely on these records will not appear)"));
                    sb.Append('\n');
                }
                if (kind == PrivacyKind.Camera)
                {
                    var fs = CameraServiceProbe.Query();
                    sb.Append(Loc.T("  บริการกล้องของ Windows (Frame Server): ", "  Windows camera service (Frame Server): ")).Append(CameraServiceProbe.Describe(fs));
                    if (!S.PrivacyCameraGuess) sb.Append(Loc.T(" · ตัวเลือก \"เดาจากบริการกล้อง\" ปิดอยู่ จึงไม่ถูกนำไปใช้", " · the \"guess from the camera service\" option is off, so it is not used"));
                    else if (fs == CameraServiceProbe.State.Running) sb.Append(Loc.T(" · ถ้าบันทึกของ Windows ไม่เห็นแอป จะขึ้นจุดกล้องแบบไม่ทราบชื่อแอป", " · if the Windows records show no app, a camera dot without an app name appears"));
                    sb.Append('\n');
                }
                if (kind == PrivacyKind.Mic && _audio != null)
                {
                    var au = PrivacyModel.ActiveUses(kind, _audio.Read(cap), 0);
                    sb.Append(Loc.T("  เซสชันเสียง: ", "  Audio sessions: ")).Append(_audio.LastNote);
                    sb.Append(au.Count > 0 ? Loc.T(" · ใช้อยู่ตอนนี้: ", " · in use now: ") + PrivacyModel.Names(au) : Loc.T(" · ตอนนี้ไม่มีแอปอัดเสียง", " · no app recording now")).Append('\n');
                }
            }
        }
        catch (Exception ex) { sb.Append(Loc.T("ตรวจไม่สำเร็จ: ", "Check failed: ")).Append(ex.Message); }
        return sb.ToString().TrimEnd();
    }

    public void Dispose()
    {
        _disposed = true;
        try { _timer.Dispose(); } catch { }
    }
}

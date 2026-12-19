using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace NotchLite;

internal sealed record SystemSnapshot(
    double Cpu, bool CpuReady,
    double RamPct, double RamUsedBytes, double RamTotalBytes,
    double? AcpiTempC, string TempNote,
    GpuInfo? Gpu, string GpuNote,
    double NetDownBps = 0, double NetUpBps = 0, bool NetReady = false);

/// <summary>
/// อ่านค่าเครื่อง (CPU / RAM / อุณหภูมิ / GPU) เฉพาะตอนหน้า "ระบบ" เปิดอยู่เท่านั้น (SetActive)
/// ไม่ใช้สิทธิ์ผู้ดูแล ไม่ติดตั้งไดรเวอร์เพิ่ม ค่าไหนอ่านไม่ได้จะบอกเหตุผลใน Note แทนการเดา
/// </summary>
internal sealed class SystemStatsService : IDisposable
{
    private readonly Dispatcher _ui;
    private Timer? _timer;
    private int _busy;
    private int _tick;
    private volatile bool _disposed;

    // CPU
    private ulong _i0, _k0, _u0;
    private bool _haveCpuBase;
    private double _cpu;
    private bool _cpuReady;

    // GPU (nvidia-smi)
    private int _gpuBusy;
    private GpuInfo? _gpu;
    private string _gpuNote = Loc.T("กำลังอ่าน…", "Reading…");

    // อุณหภูมิ (โซนความร้อน ACPI ผ่าน WMI)
    private int _tempBusy;
    private double? _acpi;
    private string _tempNote = Loc.T("กำลังอ่าน…", "Reading…");

    // เครือข่าย
    private long _rx0, _tx0;
    private long _netT0;
    private bool _haveNetBase, _netReady;
    private double _down, _up;

    public event Action<SystemSnapshot>? Updated;   // ยิงบน UI thread

    public SystemStatsService(Dispatcher ui) => _ui = ui;

    public void SetActive(bool active)
    {
        if (_disposed) return;
        if (active)
        {
            if (_timer != null) return;
            _haveCpuBase = false;
            _cpuReady = false;
            _haveNetBase = false;
            _netReady = false;
            _tick = 0;
            _timer = new Timer(_ => Tick(), null, 0, 1000);
        }
        else
        {
            var t = _timer;
            _timer = null;
            try { t?.Dispose(); } catch { }
        }
    }

    private void Tick()
    {
        if (_disposed || Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            ReadCpu();
            ReadNet();
            var (ramPct, used, total) = SystemProbe.ReadRam();

            if (_tick % 2 == 0) _ = Task.Run(ReadGpuAsync);
            if (_tick % 4 == 0) _ = Task.Run(ReadTempAsync);
            _tick++;

            var snap = new SystemSnapshot(_cpu, _cpuReady, ramPct, used, total, _acpi, _tempNote, _gpu, _gpuNote, _down, _up, _netReady);
            if (_disposed) return;
            _ui.BeginInvoke(new Action(() => { if (!_disposed) Updated?.Invoke(snap); }));
        }
        catch { }
        finally { Interlocked.Exchange(ref _busy, 0); }
    }

    // ---------- CPU ----------
    [DllImport("kernel32.dll")]
    private static extern bool GetSystemTimes(out System.Runtime.InteropServices.ComTypes.FILETIME idle,
        out System.Runtime.InteropServices.ComTypes.FILETIME kernel, out System.Runtime.InteropServices.ComTypes.FILETIME user);

    private static ulong Ft(System.Runtime.InteropServices.ComTypes.FILETIME f) => ((ulong)(uint)f.dwHighDateTime << 32) | (uint)f.dwLowDateTime;

    private void ReadCpu()
    {
        try
        {
            if (!GetSystemTimes(out var i, out var k, out var u)) return;
            ulong i1 = Ft(i), k1 = Ft(k), u1 = Ft(u);
            if (_haveCpuBase)
            {
                _cpu = SystemStatsModel.CpuPercent(_i0, _k0, _u0, i1, k1, u1);
                _cpuReady = true;
            }
            _i0 = i1; _k0 = k1; _u0 = u1;
            _haveCpuBase = true;
        }
        catch { }
    }

    // ---------- เครือข่าย ----------
    private void ReadNet()
    {
        try
        {
            if (!SystemProbe.ReadNetTotals(out long rx, out long tx)) return;
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            if (_haveNetBase)
            {
                double sec = (now - _netT0) / (double)System.Diagnostics.Stopwatch.Frequency;
                _down = SystemStatsModel.NetRate(_rx0, rx, sec);
                _up = SystemStatsModel.NetRate(_tx0, tx, sec);
                _netReady = true;
            }
            _rx0 = rx; _tx0 = tx; _netT0 = now;
            _haveNetBase = true;
        }
        catch { }
    }

    private void ReadGpuAsync()
    {
        if (_disposed || Interlocked.Exchange(ref _gpuBusy, 1) == 1) return;
        try
        {
            _gpu = SystemProbe.QueryGpu(out string note);
            _gpuNote = note;
        }
        finally { Interlocked.Exchange(ref _gpuBusy, 0); }
    }

    private void ReadTempAsync()
    {
        if (_disposed || Interlocked.Exchange(ref _tempBusy, 1) == 1) return;
        try
        {
            _acpi = SystemProbe.QueryAcpiTemp(out string note);
            _tempNote = note;
        }
        finally { Interlocked.Exchange(ref _tempBusy, 0); }
    }

    public void Dispose()
    {
        _disposed = true;
        SetActiveFalse();
    }

    private void SetActiveFalse()
    {
        var t = _timer;
        _timer = null;
        try { t?.Dispose(); } catch { }
    }
}

using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace NotchLite;

// ตัวเตือนเบื้องหลัง: แรมเกือบเต็ม / เครื่องหรือการ์ดจอร้อนจัด (แบตต่ำมีอยู่แล้วใน SystemOverlays)
// ตรวจนาน ๆ ครั้ง (แรมทุก 20 วินาที, ความร้อนทุก 40 วินาที) ทำงานแม้ไม่ได้เปิดหน้าระบบ
// เตือนครั้งเดียวต่อ "ช่วงที่ค่าสูง" ต้องสูงติดกันสองรอบก่อน ไม่ส่งข้อมูลออกไปไหน
public partial class MainWindow
{
    private const double RamWarnPct = 92, RamRearmPct = 85;
    private const double HeatWarnC = 90, HeatRearmC = 80;

    private DispatcherTimer? _warnTimer;
    private int _warnTick;
    private int _heatBusy;
    private readonly WarnGate _ramGate = new(RamWarnPct, RamRearmPct, TimeSpan.FromMinutes(10), consecutive: 2);
    private readonly WarnGate _heatGate = new(HeatWarnC, HeatRearmC, TimeSpan.FromMinutes(10), consecutive: 2);

    private void StartWarnWatch()
    {
        try
        {
            _warnTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(20) };
            _warnTimer.Tick += (_, _) => WarnTick();
            _warnTimer.Start();
        }
        catch { }
    }

    private void WarnTick()
    {
        _warnTick++;
        try
        {
            if (S.WarnRam)
            {
                var (pct, used, total) = SystemProbe.ReadRam();
                if (total > 0 && _ramGate.Update(pct, DateTime.UtcNow))
                    ShowWarn(Loc.T("แรมเกือบเต็ม", "Memory almost full"),
                        $"{SystemStatsModel.Pct(pct)} · {SystemStatsModel.Gb(used)} / {SystemStatsModel.Gb(total)} GB", "#FF9F0A");
            }
            else _ramGate.Update(null, DateTime.UtcNow);

            // ความร้อนอ่านช้ากว่า (WMI + nvidia-smi) ตรวจทุกสองรอบ = ทุก 40 วินาที
            if (S.WarnHeat) { if (_warnTick % 2 == 0) CheckHeat(); }
            else _heatGate.Update(null, DateTime.UtcNow);
        }
        catch { }
    }

    private void CheckHeat()
    {
        if (Interlocked.Exchange(ref _heatBusy, 1) == 1) return;
        _ = Task.Run(() =>
        {
            try
            {
                double? acpi = SystemProbe.QueryAcpiTemp(out _);
                double? gpu = SystemProbe.QueryGpu(out _)?.TempC;
                double? hottest = acpi == null ? gpu : gpu == null ? acpi : Math.Max(acpi.Value, gpu.Value);
                string src = hottest == null ? "" : (gpu != null && (acpi == null || gpu >= acpi) ? "GPU" : Loc.T("เครื่อง", "System"));
                _ = Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        if (S.WarnHeat && hottest is double t && _heatGate.Update(t, DateTime.UtcNow))
                            ShowWarn(Loc.T("เครื่องร้อนจัด", "Running hot"), src + " " + SystemStatsModel.Temp(t), "#FF453A");
                    }
                    catch { }
                }));
            }
            catch { }
            finally { Interlocked.Exchange(ref _heatBusy, 0); }
        });
    }

    /// <summary>เด้งป้ายเตือน ถ้า notch ถูกซ่อนเพราะเต็มจอ/เกมและตั้งไว้ให้โผล่ทับ ก็ให้โผล่ชั่วครู่</summary>
    private void ShowWarn(string title, string detail, string colorHex)
    {
        if (Visibility != System.Windows.Visibility.Visible)
        {
            if (!S.WarnInFullscreen) return;
            _alertForceUntil = DateTime.UtcNow.AddSeconds(6);
            Visibility = System.Windows.Visibility.Visible;
        }
        ShowHudWhenCollapsed(new HudMessage("\uE7BA", title, detail, colorHex, null, 4500));
    }
}

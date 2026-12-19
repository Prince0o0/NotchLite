using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NotchLite;

// หน้าระบบ: CPU / RAM / อุณหภูมิ / GPU อ่านค่าเฉพาะตอนหน้านี้เปิดอยู่จริง ๆ (notch ขยาย + อยู่หน้านี้)
// ค่าไหนอ่านไม่ได้จะบอกเหตุผลในช่องนั้นตรง ๆ ไม่เดา ไม่ใช้สิทธิ์ผู้ดูแล ไม่ส่งข้อมูลออกไปไหน
public partial class MainWindow
{
    private SystemStatsService? _sys;
    private bool _sysBuilt;
    private TextBlock _sysCpuV = null!, _sysCpuS = null!, _sysRamV = null!, _sysRamS = null!;
    private TextBlock _sysTmpV = null!, _sysTmpS = null!, _sysGpuV = null!, _sysGpuS = null!;
    private TextBlock _sysNetV = null!, _sysNetS = null!;

    private static readonly Brush SysOk = Frozen(new SolidColorBrush(Colors.White));
    private static readonly Brush SysWarm = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0xD6, 0x0A)));
    private static readonly Brush SysHot = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x5E)));

    private void StartSys()
    {
        try
        {
            _sys = new SystemStatsService(Dispatcher);
            _sys.Updated += RenderSys;
        }
        catch { /* หน้าระบบเสียก็ไม่ควรทำให้ notch ล่ม */ }
        BuildSysPage();
    }

    private void DisposeSys()
    {
        try { _sys?.SetActive(false); _sys?.Dispose(); } catch { }
    }

    /// <summary>อ่านค่าเครื่องเฉพาะตอนหน้านี้เปิดให้เห็นอยู่จริง</summary>
    private void UpdateSysPolling()
    {
        bool on = S.SysEnabled && _tab == Tab.Sys && (_expanded || _previewExpanded) && Visibility == Visibility.Visible;
        SysActiveChanged(on);
        try { _sys?.SetActive(on); } catch { }
    }

    private static Brush SysLevelBrush(int level) => level >= 2 ? SysHot : level == 1 ? SysWarm : SysOk;

    private (Border tile, TextBlock value, TextBlock sub) SysTile(string title)
    {
        var titleTb = new TextBlock { Text = title, FontSize = 11, Foreground = Brushes.White, Opacity = 0.55 };
        var value = new TextBlock { Text = "–", FontSize = 24, FontWeight = FontWeights.SemiBold, Foreground = SysOk, Margin = new Thickness(0, 2, 0, 0) };
        var sub = new TextBlock
        {
            Text = "", FontSize = 10.5, Foreground = Brushes.White, Opacity = 0.6,
            TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap,
            Margin = new Thickness(0, 1, 0, 0),
        };
        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        panel.Children.Add(titleTb);
        panel.Children.Add(value);
        panel.Children.Add(sub);
        var tile = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF)),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(11, 6, 8, 6),
            Child = panel,
        };
        return (tile, value, sub);
    }

    private void BuildSysPage()
    {
        if (_sysBuilt) return;
        _sysBuilt = true;

        SysHost.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        SysHost.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        SysHost.RowDefinitions.Add(new RowDefinition { Height = new GridLength(30) });   // สวิตช์ Wi-Fi/Bluetooth + แบตบลูทูธ
        for (int i = 0; i < 3; i++)
            SysHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // 3 คอลัมน์: แถวบน CPU | RAM | GPU  แถวกลาง อุณหภูมิ | เครือข่าย | แบตบลูทูธ  แถวล่าง สวิตช์ Wi-Fi/Bluetooth
        void Put(Border t, int r, int c, int span = 1)
        {
            Grid.SetRow(t, r);
            Grid.SetColumn(t, c);
            Grid.SetColumnSpan(t, span);
            bool last = c + span >= 3;
            t.Margin = new Thickness(c == 0 ? 0 : 3, r == 0 ? 0 : 4, last ? 0 : 3, 0);
            SysHost.Children.Add(t);
        }

        var cpu = SysTile("CPU"); _sysCpuV = cpu.value; _sysCpuS = cpu.sub; Put(cpu.tile, 0, 0);
        var ram = SysTile("RAM"); _sysRamV = ram.value; _sysRamS = ram.sub; Put(ram.tile, 0, 1);
        var gpu = SysTile("GPU"); _sysGpuV = gpu.value; _sysGpuS = gpu.sub; Put(gpu.tile, 0, 2);
        var tmp = SysTile(Loc.T("อุณหภูมิ", "Temperature")); _sysTmpV = tmp.value; _sysTmpS = tmp.sub; Put(tmp.tile, 1, 0);
        var net = SysTile(Loc.T("เครือข่าย", "Network")); _sysNetV = net.value; _sysNetS = net.sub; Put(net.tile, 1, 1);
        _sysNetV.FontSize = 18;
        Put(BuildBtTile(), 1, 2);
        _sysCpuS.Text = Loc.T("กำลังอ่าน…", "Reading…");
        _sysRamS.Text = Loc.T("กำลังอ่าน…", "Reading…");
        _sysTmpS.Text = Loc.T("กำลังอ่าน…", "Reading…");
        _sysGpuS.Text = Loc.T("กำลังอ่าน…", "Reading…");
        _sysNetS.Text = Loc.T("กำลังอ่าน…", "Reading…");
        BuildSysBottomRow();
    }

    private void RenderSys(SystemSnapshot s)
    {
        SysDevicesTick();
        // CPU
        if (s.CpuReady)
        {
            _sysCpuV.Text = SystemStatsModel.Pct(s.Cpu);
            _sysCpuV.Foreground = SysLevelBrush(SystemStatsModel.LoadLevel(s.Cpu));
            _sysCpuS.Text = Environment.ProcessorCount + Loc.T(" เธรด", " threads");
        }

        // RAM
        _sysRamV.Text = SystemStatsModel.Pct(s.RamPct);
        _sysRamV.Foreground = SysLevelBrush(SystemStatsModel.LoadLevel(s.RamPct));
        _sysRamS.Text = s.RamTotalBytes > 0
            ? SystemStatsModel.Gb(s.RamUsedBytes) + " / " + SystemStatsModel.Gb(s.RamTotalBytes) + " GB"
            : "";

        // อุณหภูมิ: โซนความร้อนของเครื่อง (ไม่ใช่ค่าจากเซนเซอร์ CPU โดยตรง) + GPU ถ้ามี
        if (s.AcpiTempC is double t)
        {
            _sysTmpV.Text = SystemStatsModel.Temp(t);
            _sysTmpV.Foreground = SysLevelBrush(SystemStatsModel.TempLevel(t));
            _sysTmpS.Text = s.Gpu?.TempC is double gt ? Loc.T("โซนความร้อนเครื่อง · GPU ", "System thermal zone · GPU ") + SystemStatsModel.Temp(gt) : Loc.T("โซนความร้อนของเครื่อง", "System thermal zone");
        }
        else if (s.Gpu?.TempC is double gt2)
        {
            _sysTmpV.Text = SystemStatsModel.Temp(gt2);
            _sysTmpV.Foreground = SysLevelBrush(SystemStatsModel.TempLevel(gt2));
            _sysTmpS.Text = "GPU · CPU: " + s.TempNote;
        }
        else
        {
            _sysTmpV.Text = "–";
            _sysTmpV.Foreground = SysOk;
            _sysTmpS.Text = s.TempNote;
        }
        _sysTmpS.ToolTip = _sysTmpS.Text;

        // เครือข่าย: ความเร็วรวมของการ์ดเครือข่ายจริง (ไม่นับ VPN/เครื่องเสมือน)
        if (s.NetReady)
        {
            _sysNetV.Text = "↓ " + SystemStatsModel.FormatRate(s.NetDownBps);
            _sysNetS.Text = "↑ " + SystemStatsModel.FormatRate(s.NetUpBps);
        }

        // GPU
        if (s.Gpu is { } g)
        {
            if (g.UtilPct is double u)
            {
                _sysGpuV.Text = SystemStatsModel.Pct(u);
                _sysGpuV.Foreground = SysLevelBrush(SystemStatsModel.LoadLevel(u));
            }
            else { _sysGpuV.Text = "–"; _sysGpuV.Foreground = SysOk; }

            string mem = g.MemUsedMb is double mu && g.MemTotalMb is double mt
                ? "VRAM " + SystemStatsModel.GbFromMb(mu) + " / " + SystemStatsModel.GbFromMb(mt) + " GB"
                : g.Name;
            _sysGpuS.Text = mem;
            _sysGpuS.ToolTip = g.Name;
        }
        else
        {
            _sysGpuV.Text = "–";
            _sysGpuV.Foreground = SysOk;
            _sysGpuS.Text = s.GpuNote;
            _sysGpuS.ToolTip = s.GpuNote;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Windows.Devices.Radios;

namespace NotchLite;

// รอบ B ของ v0.20.3: ป้ายดาวน์โหลดเสร็จ, ป้ายเสียบ/ถอดไดรฟ์ USB, แบตบลูทูธและสวิตช์ Wi-Fi/Bluetooth บนหน้าระบบ
public partial class MainWindow
{
    private DownloadWatcher? _dlWatch;
    private UsbWatcher? _usbWatch;

    private void StartDevices()
    {
        try
        {
            _dlWatch = new DownloadWatcher(Dispatcher);
            _dlWatch.Completed += OnDownloadDone;
            _usbWatch = new UsbWatcher(Dispatcher);
            _usbWatch.Changed += OnUsbChanged;
            _usbWatch.DeviceChanged += OnUsbDevice;
        }
        catch { }
        ApplyDevices();
    }

    private void ApplyDevices()
    {
        try { _dlWatch?.SetEnabled(S.PopupDownload); } catch { }
        try { _usbWatch?.SetEnabled(S.PopupUsb); } catch { }
    }

    private void DisposeDevices()
    {
        try { _warnTimer?.Stop(); } catch { }
        try { _dlWatch?.Dispose(); } catch { }
        try { _usbWatch?.Dispose(); } catch { }
    }

    // ---------- ป้ายแจ้ง (ไม่มีปุ่ม ไม่ทำอะไรกับไฟล์) ----------
    private void OnDownloadDone(string name, long size)
    {
        if (!S.PopupDownload) return;
        string detail = DownloadLogic.ShortName(name);
        string sz = UsbLogic.FormatSize(size);
        if (sz.Length > 0) detail += " · " + sz;
        ShowHudWhenCollapsed(new HudMessage("\uE896", Loc.T("ดาวน์โหลดเสร็จ", "Download finished"), detail, "#34C759", null, 3500));
    }

    private void OnUsbChanged(bool arrived, char letter, string label, long size)
    {
        if (!S.PopupUsb) return;
        if (arrived)
            ShowHudWhenCollapsed(new HudMessage("\uE88E", Loc.T("เสียบไดรฟ์แล้ว", "Drive connected"), UsbLogic.Describe(letter, label, size), "#34C759", null, 3000));
        else
            ShowHudWhenCollapsed(new HudMessage("\uE88E", Loc.T("ถอดไดรฟ์แล้ว", "Drive removed"), letter + ":", "#FF9F0A", null, 2500));
    }

    private void OnUsbDevice(bool arrived, string name, string? kind)
    {
        if (!S.PopupUsb) return;
        ShowHudWhenCollapsed(new HudMessage("\uE88E", UsbLogic.KindTitle(kind, arrived, Loc.IsThai),
            DownloadLogic.ShortName(name, 34), arrived ? "#34C759" : "#FF9F0A", null, 2500));
    }

    // ---------- แถวล่างของหน้าระบบ: สวิตช์ Wi-Fi / Bluetooth + แบตบลูทูธ ----------
    private sealed class RadioChipUi
    {
        public Border Box = null!;
        public TextBlock Text = null!;
        public Ellipse Dot = null!;
        public bool Found, On, Busy;
    }

    private RadioChipUi _chipWifi = null!, _chipBt = null!;
    private TextBlock _sysBtBat = null!;
    private int _sysRound;
    private bool _sysWasActive;
    private int _btBusy, _radioBusy;
    private bool _radioDenied;
    private static readonly Brush RadioOn = Frozen(new SolidColorBrush(Color.FromRgb(0x34, 0xC7, 0x59)));
    private static readonly Brush RadioOff = Frozen(new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93)));

    private RadioChipUi MakeRadioChip(string title, RadioKind kind)
    {
        var ui = new RadioChipUi();
        ui.Dot = new Ellipse { Width = 7, Height = 7, Fill = RadioOff, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        ui.Text = new TextBlock { Text = title, FontSize = 11.5, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(ui.Dot);
        row.Children.Add(ui.Text);
        ui.Box = new Border
        {
            Child = row, CornerRadius = new CornerRadius(9), Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(0, 0, 6, 0),
            Cursor = Cursors.Hand, Background = new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF)), Opacity = 0.6,
        };
        ui.Box.MouseEnter += (_, _) => { if (ui.Found) ui.Box.Background = new SolidColorBrush(Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF)); };
        ui.Box.MouseLeave += (_, _) => ui.Box.Background = new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF));
        ui.Box.MouseLeftButtonUp += async (_, e) =>
        {
            e.Handled = true;
            if (!ui.Found || ui.Busy) return;
            ui.Busy = true;
            ui.Box.Opacity = 0.5;
            bool ok = await RadioSwitch.SetAsync(kind, !ui.On);
            ui.Busy = false;
            if (!ok) _sysBtBat.Text = Loc.T("สลับไม่สำเร็จ (Windows ไม่อนุญาตหรือตัวอุปกรณ์ไม่ตอบ)", "Could not switch (Windows refused or the device did not respond)");
            await RefreshRadios();
        };
        return ui;
    }

    private void BuildSysBottomRow()
    {
        var bar = new DockPanel { LastChildFill = true, VerticalAlignment = VerticalAlignment.Stretch, Margin = new Thickness(0, 4, 0, 0) };
        _chipWifi = MakeRadioChip("Wi-Fi", RadioKind.WiFi);
        _chipBt = MakeRadioChip("Bluetooth", RadioKind.Bluetooth);
        _chipWifi.Box.ToolTip = Loc.T("กดเพื่อเปิด/ปิดวิทยุ Wi-Fi ของเครื่อง (ปิดแล้วจะหลุดเน็ต)", "Click to switch the Wi-Fi radio (turning it off disconnects you)");
        _chipBt.Box.ToolTip = Loc.T("กดเพื่อเปิด/ปิดวิทยุ Bluetooth ของเครื่อง", "Click to switch the Bluetooth radio");
        DockPanel.SetDock(_chipWifi.Box, Dock.Left);
        DockPanel.SetDock(_chipBt.Box, Dock.Left);
        _sysBtBat = new TextBlock
        {
            Text = "", FontSize = 10.5, Foreground = Brushes.White, Opacity = 0.65, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap, Margin = new Thickness(4, 0, 0, 0),   // ข้อความสถานะ (เช่น สลับสวิตช์ไม่สำเร็จ)
        };
        bar.Children.Add(_chipWifi.Box);
        bar.Children.Add(_chipBt.Box);
        bar.Children.Add(_sysBtBat);
        Grid.SetRow(bar, 2);
        Grid.SetColumn(bar, 0);
        Grid.SetColumnSpan(bar, 3);
        SysHost.Children.Add(bar);
    }

    /// <summary>เรียกทุกครั้งที่หน้าระบบวาดใหม่ (ประมาณวินาทีละครั้งตอนเปิดหน้านี้) เพื่อคุมจังหวะอ่านของที่ช้า</summary>
    private void SysDevicesTick()
    {
        _sysRound++;
        if (_sysRound % 10 == 1) _ = RefreshRadios();
        if (_sysRound % 45 == 1) _ = RefreshBtBattery();
    }

    private void SysActiveChanged(bool on)
    {
        if (on && !_sysWasActive) _sysRound = 0;
        _sysWasActive = on;
    }

    private async Task RefreshRadios()
    {
        if (System.Threading.Interlocked.Exchange(ref _radioBusy, 1) == 1) return;
        try
        {
            var (wifi, bt, denied) = await RadioSwitch.ReadAsync();
            _radioDenied = denied;
            ApplyChip(_chipWifi, "Wi-Fi", wifi, denied);
            ApplyChip(_chipBt, "Bluetooth", bt, denied);
        }
        catch { }
        finally { _radioBusy = 0; }
    }

    private void ApplyChip(RadioChipUi ui, string name, RadioSwitch.State st, bool denied)
    {
        if (ui == null) return;
        ui.Found = st.Found && !denied;
        ui.On = st.On;
        ui.Dot.Fill = ui.Found && st.On ? RadioOn : RadioOff;
        ui.Box.Opacity = ui.Found ? 1 : 0.55;
        ui.Text.Text = denied ? name + " · " + Loc.T("ไม่ได้รับสิทธิ์", "no access")
            : !st.Found ? name + " · " + Loc.T("ไม่พบ", "not found")
            : name + " · " + (st.On ? Loc.T("เปิด", "on") : Loc.T("ปิด", "off"));
    }

    // ---------- ช่องแบตบลูทูธ (แสดงทุกอุปกรณ์ที่รายงานแบต) ----------
    private StackPanel _sysBtList = null!;

    private Border BuildBtTile()
    {
        var title = new TextBlock { Text = Loc.T("แบตบลูทูธ", "Bluetooth battery"), FontSize = 11, Foreground = Brushes.White, Opacity = 0.55, Margin = new Thickness(0, 0, 0, 2) };
        _sysBtList = new StackPanel();
        _sysBtList.Children.Add(BtNote(Loc.T("กำลังอ่าน…", "Reading…")));
        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        panel.Children.Add(title);
        panel.Children.Add(_sysBtList);
        return new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF)),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(11, 6, 8, 4),
            ClipToBounds = true,
            Child = panel,
        };
    }

    private static TextBlock BtNote(string text) => new()
    {
        Text = text, FontSize = 10.5, Foreground = Brushes.White, Opacity = 0.6, TextWrapping = TextWrapping.Wrap,
    };

    private const int BtMaxLines = 4;

    private void RenderBtBattery(List<BtBatteryItem> items, string note)
    {
        _sysBtList.Children.Clear();
        _sysBtList.ToolTip = null;
        if (items.Count == 0)
        {
            _sysBtList.Children.Add(BtNote(Loc.T("ไม่มีอุปกรณ์ที่ต่ออยู่และรายงานแบต", "No connected device reports a battery")));
            _sysBtList.ToolTip = note.StartsWith("error") ? note
                : Loc.T("ต้องเป็นอุปกรณ์ที่จับคู่ไว้ ต่ออยู่ และรายงานแบตให้ Windows", "The device must be paired, connected and report its battery to Windows");
            return;
        }

        // เกินจำนวนบรรทัดที่พอดีช่อง: บรรทัดสุดท้ายเป็น "+N" รายชื่อเต็มอยู่ใน tooltip
        bool more = items.Count > BtMaxLines;
        int shown = more ? BtMaxLines - 1 : items.Count;
        for (int i = 0; i < shown; i++) _sysBtList.Children.Add(BtRow(items[i]));
        if (more)
        {
            var t = BtNote("+" + (items.Count - shown) + " " + Loc.T("อุปกรณ์", "more"));
            t.FontSize = 10;
            _sysBtList.Children.Add(t);
        }
        _sysBtList.ToolTip = string.Join("\n", items.Select(x => x.Name + "  " + x.Pct + "%"));
    }

    private static UIElement BtRow(BtBatteryItem it)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 1) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var name = new TextBlock
        {
            Text = it.Name, FontSize = 10.5, Foreground = Brushes.White, Opacity = 0.9,
            TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap, VerticalAlignment = VerticalAlignment.Center,
        };
        var pct = new TextBlock
        {
            Text = it.Pct + "%", FontSize = 11, FontWeight = FontWeights.SemiBold, Margin = new Thickness(6, 0, 0, 0),
            Foreground = it.Pct <= 15 ? SysHot : it.Pct <= 30 ? SysWarm : SysOk, VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(pct, 1);
        g.Children.Add(name);
        g.Children.Add(pct);
        return g;
    }

    private async Task RefreshBtBattery()
    {
        if (System.Threading.Interlocked.Exchange(ref _btBusy, 1) == 1) return;
        try
        {
            var (items, note) = await Task.Run(BtBatteryReader.ReadAsync);
            RenderBtBattery(items, note);
        }
        catch { }
        finally { _btBusy = 0; }
    }
}

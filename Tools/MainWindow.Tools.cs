using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Media;
using System.Windows;
using System.Windows.Media;

namespace NotchLite;

// แท็บเครื่องมือ: การเชื่อมตัวคุมเวลา (ToolsHub) + คีย์ลัดทั่วระบบ + ป้ายแจ้งเตือน + ตัวจับเวลาในแคปซูลตอนย่อ
// หน้าตาของหน้าเครื่องมืออยู่ใน MainWindow.ToolsUi.cs
public partial class MainWindow
{
    private ToolsHub? _hub;
    private HotkeyService? _hotkeys;
    private bool _fullscreenNow;
    private DateTime _alertForceUntil = DateTime.MinValue;   // ป้ายจากตัวจับเวลา/เตือน: notch ยอมโผล่ทับตอนเต็มจอถึงเวลานี้
    private bool _toolsBadge;

    // เปิดด้วยคีย์ลัด: ถ้าเมาส์ยังไม่เคยเข้ามา ให้ค้างไว้ได้ 15 วินาทีก่อนหุบเอง
    private bool _hotkeyOpen, _hotkeyMouseSeen;
    private DateTime _hotkeyOpenedAt = DateTime.MinValue;

    private static readonly Color FocusRed = Color.FromRgb(0xFF, 0x6B, 0x5E);
    private static readonly Color BreakGreen = Color.FromRgb(0x34, 0xC7, 0x59);
    private static readonly Color CountBlue = Color.FromRgb(0x0A, 0x84, 0xFF);

    private void StartTools()
    {
        try
        {
            _hub = new ToolsHub(Dispatcher, AppSettings.DataDir);
            _hub.Alert += OnToolAlert;
            _hub.Ticked += OnToolsTicked;
        }
        catch { _hub = null; }   // เครื่องมือเสียก็ไม่ควรทำให้ notch ล่ม

        try
        {
            _hotkeys = new HotkeyService();
            _hotkeys.Pressed += OnHotkey;
        }
        catch { _hotkeys = null; }

        TabTools.ToolTip = Loc.T("เครื่องมือ", "Tools");
        ApplyToolsSettings();
    }

    private void DisposeTools()
    {
        try { _toolsUiTimer?.Stop(); } catch { }
        try { _hotkeys?.Dispose(); } catch { }
        try { _hub?.Dispose(); } catch { }
    }

    /// <summary>ตั้งค่าเปลี่ยน: อ่านค่า Pomodoro ใหม่, ลงทะเบียนคีย์ลัดใหม่, ป้ายตอนย่อ, หน้าเครื่องมือ</summary>
    private void ApplyToolsSettings()
    {
        try { _hub?.Reconfigure(); } catch { }
        ApplyHotkeys();
        UpdateToolsBadge();
        TabTools.ToolTip = Loc.T("เครื่องมือ", "Tools");
        if (TimerMini != null) UpdateWeatherMini(resize: true);
        if (_tab == Tab.Tools && (_expanded || _previewExpanded)) RenderTools();
    }

    // ---------------------------------------------------------------- ตัวจับเวลาในแคปซูลตอนย่อ

    private readonly record struct TimerChip(string Text, Color Dot);

    /// <summary>อะไรที่กำลังนับอยู่และควรโชว์ในแคปซูล: Pomodoro ก่อน แล้วนับถอยหลัง แล้วนาฬิกาจับเวลา (ไม่มี = null)</summary>
    private TimerChip? TimerChipState()
    {
        var h = _hub;
        if (h == null) return null;
        var now = DateTime.UtcNow;
        if (h.Pomo.Running)
            return new TimerChip(TimeFmt.Countdown(h.Pomo.Left(now)), h.Pomo.Phase == FocusPhase.Focus ? FocusRed : BreakGreen);
        if (h.Countdown.Running)
            return new TimerChip(TimeFmt.Countdown(h.Countdown.Left(now)), CountBlue);
        if (h.Stopwatch.Running)
            return new TimerChip(TimeFmt.Elapsed(h.Stopwatch.Elapsed(now)), Colors.White);
        return null;
    }

    private bool TimerMiniWanted =>
        S.ToolsEnabled && S.TimerInCollapsed && !S.MinimalNotch && _hub != null && TimerChipState() != null;

    private string _timerMiniKey = "";

    private void FillTimerMini()
    {
        if (TimerChipState() is not { } c) return;
        string key = c.Text + "|" + c.Dot;
        if (key == _timerMiniKey) return;
        _timerMiniKey = key;
        TimerMiniText.Text = c.Text;
        TimerMiniDot.Fill = new SolidColorBrush(c.Dot);
    }

    private void OnToolsTicked()
    {
        bool wanted = TimerMiniWanted;
        bool shown = TimerMini.Visibility == Visibility.Visible;
        if (wanted != shown) UpdateWeatherMini(resize: true);   // โผล่/หายไปจากแคปซูล (ความกว้างปรับตาม)
        else if (wanted) FillTimerMini();
        if (S.MinimalNotch) UpdateClock();
        if (_tab == Tab.Tools && (_expanded || _previewExpanded)) UpdateToolsLive();
    }

    // ---------------------------------------------------------------- เด้งเตือน (ตัวจับเวลาครบ / เตือนความจำ)

    private void OnToolAlert(ToolAlert a)
    {
        if (!S.ToolsEnabled) return;

        if (S.TimerSound)
        {
            try { SystemSounds.Asterisk.Play(); } catch { }
        }

        // กำลังขยายอยู่: ไม่เด้งป้ายทับ (กำลังดู notch อยู่แล้ว) ถ้าไม่ได้อยู่หน้าเครื่องมือก็ติดจุดแดงที่แท็บ
        if (_expanded || _previewExpanded)
        {
            if (_tab != Tab.Tools) { _toolsBadge = true; UpdateToolsBadge(); }
            else UpdateToolsLive();
            return;
        }

        bool hidden = Visibility != Visibility.Visible;   // ถูกซ่อนเพราะเต็มจอ
        if (hidden)
        {
            if (!S.TimerAlertInFullscreen) { _toolsBadge = true; UpdateToolsBadge(); return; }
            _alertForceUntil = DateTime.UtcNow.AddSeconds(Math.Clamp(S.NotifySeconds, 3, 10) + 1.5);
            Visibility = Visibility.Visible;
        }

        var msg = new NotifyMessage(a.Kind == ToolAlertKind.Reminder ? "remind" : "timer",
            Loc.T("เครื่องมือ", "Tools"), a.Title, a.Body, null, AlwaysShowText: true);
        ShowNotifyCore(msg, force: true);

        _toolsBadge = true;
        UpdateToolsBadge();
    }

    private void UpdateToolsBadge()
    {
        TabToolsBadge.Visibility = _toolsBadge && _tab != Tab.Tools && S.ToolsEnabled ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>เปิดหน้าเครื่องมือแล้ว: ถือว่าเห็นแล้ว เอาจุดแดงออก</summary>
    private void OnToolsTabShown()
    {
        _toolsBadge = false;
        UpdateToolsBadge();
        RenderTools();
    }

    // ---------------------------------------------------------------- คีย์ลัดทั่วระบบ

    private void ApplyHotkeys()
    {
        try { _hotkeys?.Apply(S.HotkeysPauseInFullscreen && _fullscreenNow); } catch { }
    }

    /// <summary>ผลการลงทะเบียนคีย์ลัด (ให้หน้าตั้งค่าบอกว่าอันไหนใช้ไม่ได้เพราะชนกับโปรแกรมอื่น) ว่าง = ยังไม่เริ่ม</summary>
    internal IReadOnlyDictionary<string, bool> HotkeyStatus => (IReadOnlyDictionary<string, bool>?)_hotkeys?.Status ?? new Dictionary<string, bool>();

    private void OnHotkey(string action)
    {
        try
        {
            if (Visibility != Visibility.Visible || ScreenOcr.Selecting) return;

            switch (action)
            {
                case HotkeyService.Toggle:
                    if (_expanded && !_previewExpanded) SetExpanded(false);
                    else if (!_expanded) OpenByHotkey(null);
                    break;

                case HotkeyService.Pomodoro:
                    if (!S.ToolsEnabled || _hub == null) return;
                    _hub.Pomo.Toggle(DateTime.UtcNow);
                    _hub.Touch();
                    HotkeyPomodoroHud();
                    break;

                default:
                    if (action.StartsWith("tab", StringComparison.Ordinal) && int.TryParse(action.AsSpan(3), out int n))
                    {
                        var tabs = ActiveTabs();
                        if (n >= 1 && n <= tabs.Count) OpenByHotkey(tabs[n - 1]);
                    }
                    break;
            }
        }
        catch { /* คีย์ลัดพลาดครั้งเดียวไม่ควรทำให้ notch ล่ม */ }
    }

    private void OpenByHotkey(Tab? tab)
    {
        if (!_expanded)
        {
            if (tab == null) SetExpanded(true);
            else SetExpanded(true, keepTab: true);
        }
        if (tab != null) SetTab(tab.Value);
        _hotkeyOpen = true;
        _hotkeyMouseSeen = false;
        _hotkeyOpenedAt = DateTime.UtcNow;
    }

    private void HotkeyPomodoroHud()
    {
        if (_hub == null || _expanded) return;
        var p = _hub.Pomo;
        string phase = p.Phase switch
        {
            FocusPhase.Focus => Loc.T("โฟกัส", "Focus"),
            FocusPhase.ShortBreak => Loc.T("พักสั้น", "Short break"),
            _ => Loc.T("พักยาว", "Long break"),
        };
        ShowHud(new HudMessage("\uE916", phase,
            p.Running ? Loc.T("เริ่ม", "Started") + " " + TimeFmt.Countdown(p.Left(DateTime.UtcNow)) : Loc.T("หยุดชั่วคราว", "Paused"),
            p.Running ? "#34C759" : "#98989D", null, 1500));
    }

    // ---------------------------------------------------------------- เปิดแอป/เว็บ/โฟลเดอร์จากปุ่มลัด

    private static bool OpenLauncherTarget(LauncherItem it)
    {
        try
        {
            if (it.Kind == "url" && !LauncherModel.IsWebUrl(it.Target)) return false;   // เฉพาะ http/https
            Process.Start(new ProcessStartInfo(it.Target) { UseShellExecute = true });
            return true;
        }
        catch { return false; }
    }

    /// <summary>ลากไฟล์/โฟลเดอร์/ลิงก์มาวางตอนเปิดหน้า "ลัด" อยู่ = ปักเป็นปุ่มลัด (ไม่เข้าที่พักไฟล์)</summary>
    private bool LauncherDropAccepts(IDataObject data)
    {
        if (_draggingOut || !_expanded || _tab != Tab.Tools || _toolsSub != ToolsSub.Launch || !S.ToolsEnabled || _hub?.Launcher == null) return false;
        return data.GetDataPresent(DataFormats.FileDrop) || data.GetDataPresent(DataFormats.UnicodeText) || data.GetDataPresent(DataFormats.Text);
    }

    private void HandleLauncherDrop(IDataObject data)
    {
        var store = _hub?.Launcher;
        if (store == null) return;
        var targets = new List<string>();
        try
        {
            if (data.GetData(DataFormats.FileDrop) is string[] files) targets.AddRange(files);
            else if (data.GetData(DataFormats.UnicodeText) is string text) targets.Add(text);
            else if (data.GetData(DataFormats.Text) is string text2) targets.Add(text2);
        }
        catch { }
        AddLauncherTargets(targets);
    }
}

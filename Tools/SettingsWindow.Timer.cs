using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace NotchLite;

// หน้าตั้งค่า "เวลาและทางลัด": แท็บเครื่องมือ (Pomodoro / เตือน / to-do / นาฬิกาโลก / ปุ่มลัด) และคีย์ลัดทั่วระบบ
public partial class SettingsWindow
{
    private void BuildTimer()
    {
        Heading(Loc.T("เวลาและทางลัด", "Time & shortcuts"));

        Group(Loc.T("แท็บเครื่องมือ", "Tools tab"));
        Row(Loc.T("เปิดใช้", "Enabled"), Loc.T("Pomodoro จับเวลา เตือนความจำ งานที่ต้องทำ นาฬิกาโลก ปุ่มลัดเปิดแอป", "Pomodoro, timers, reminders, to-do, world clock and app launcher"),
            Toggle(() => S.ToolsEnabled, v => S.ToolsEnabled = v), expanded: true);
        Row(Loc.T("เวลาที่กำลังนับในแคปซูล", "Running timer on the notch"), Loc.T("ตอนย่ออยู่ โชว์เวลาที่เหลือด้านขวาของ notch", "Shows the time left on the right of the collapsed notch"),
            Toggle(() => S.TimerInCollapsed, v => S.TimerInCollapsed = v));
        Row(Loc.T("เสียงตอนครบเวลา", "Sound when time is up"), null,
            Toggle(() => S.TimerSound, v => S.TimerSound = v));
        Row(Loc.T("เด้งป้ายแม้เต็มจออยู่", "Alert over fullscreen apps"), Loc.T("ให้ป้ายขึ้นชั่วครู่แม้เล่นเกมหรือดูวิดีโอเต็มจอ", "Show a brief badge even over full-screen games or video"),
            Toggle(() => S.TimerAlertInFullscreen, v => S.TimerAlertInFullscreen = v));

        Group("Pomodoro");
        Row(Loc.T("โฟกัส", "Focus"), null,
            Slider(5, 90, 5, () => S.PomoFocusMin, v => S.PomoFocusMin = (int)v, v => Loc.F("{0} นาที", "{0} min", (int)v)), expanded: true);
        Row(Loc.T("พักสั้น", "Short break"), null,
            Slider(1, 30, 1, () => S.PomoShortMin, v => S.PomoShortMin = (int)v, v => Loc.F("{0} นาที", "{0} min", (int)v)), expanded: true);
        Row(Loc.T("พักยาว", "Long break"), null,
            Slider(5, 60, 5, () => S.PomoLongMin, v => S.PomoLongMin = (int)v, v => Loc.F("{0} นาที", "{0} min", (int)v)), expanded: true);
        Row(Loc.T("โฟกัสกี่รอบก่อนพักยาว", "Focus rounds before a long break"), null,
            Slider(2, 8, 1, () => S.PomoRounds, v => S.PomoRounds = (int)v, v => Loc.F("{0} รอบ", "{0} rounds", (int)v)), expanded: true);
        Row(Loc.T("เริ่มช่วงถัดไปเอง", "Start the next phase automatically"), Loc.T("ปิด = หยุดรอให้กดเริ่มเอง", "Off = wait for you to press start"),
            Toggle(() => S.PomoAutoNext, v => S.PomoAutoNext = v), expanded: true);

        Group(Loc.T("นาฬิกาโลก", "World clock"));
        RowFull(Loc.T("เมืองที่โชว์ (เลือกได้สูงสุด 4)", "Cities to show (up to 4)"), Loc.T("คลิกเมืองเพื่อเพิ่มหรือเอาออก", "Click a city to add or remove it"),
            CityPicker(), expanded: true);

        Group(Loc.T("คีย์ลัดทั่วระบบ", "Global hotkeys"));
        Row(Loc.T("เปิดใช้คีย์ลัด", "Enable hotkeys"), null,
            Toggle(() => S.HotkeysEnabled, v => S.HotkeysEnabled = v));
        Row(Loc.T("พักคีย์ลัดตอนเต็มจอ", "Pause hotkeys in fullscreen"), null,
            Toggle(() => S.HotkeysPauseInFullscreen, v => S.HotkeysPauseInFullscreen = v));
        Row(Loc.T("เปิด/ปิด notch", "Show / hide the notch"), HotkeyStatusText(HotkeyService.Toggle),
            HotkeyBox(() => S.HkToggle, v => S.HkToggle = v, HotkeyService.DefaultToggle));
        Row(Loc.T("เริ่ม/หยุด Pomodoro", "Start / pause Pomodoro"), HotkeyStatusText(HotkeyService.Pomodoro),
            HotkeyBox(() => S.HkPomodoro, v => S.HkPomodoro = v, HotkeyService.DefaultPomodoro));
        Row(Loc.T("ไปแท็บที่ 1–9", "Jump to tab 1–9"), Loc.T("ปุ่มตัวปรับแต่งนี้ + เลข 1–9 = แท็บที่ n", "This modifier + a digit 1–9 = the nth tab"),
            Segmented(new[] { "Ctrl+Alt", "Ctrl+Shift", Loc.T("ปิด", "Off") },
                () => S.HkTabMods == "Ctrl+Alt" ? 0 : S.HkTabMods == "Ctrl+Shift" ? 1 : 2,
                i => { S.HkTabMods = i == 0 ? "Ctrl+Alt" : i == 1 ? "Ctrl+Shift" : ""; RefreshSoon(); }, width: 260));
        GroupLabel(Loc.T("ต้องมี Ctrl, Alt หรือ Win อย่างน้อยหนึ่งปุ่ม", "Needs at least one of Ctrl, Alt or Win"));
    }

    /// <summary>ให้หน้านี้วาดใหม่หลังจากตั้งค่าถูกนำไปใช้แล้ว (เพื่อให้สถานะการลงทะเบียนคีย์ล่าสุดตรง)</summary>
    private void RefreshSoon() => Dispatcher.BeginInvoke(new Action(Refresh), DispatcherPriority.Background);

    private string HotkeyStatusText(string action)
    {
        if (!S.HotkeysEnabled) return Loc.T("ปิดคีย์ลัดอยู่", "Hotkeys are off");
        var st = _main.HotkeyStatus;
        if (st.TryGetValue(action, out bool ok) && !ok)
            return Loc.T("ใช้ไม่ได้: คีย์นี้ถูกโปรแกรมอื่นใช้อยู่ หรือตั้งซ้ำกับอีกอัน ลองเปลี่ยนคีย์", "Not available: another program already uses this key (or it duplicates another). Try a different one");
        return "";
    }

    private string TabHotkeyIssue()
    {
        if (!S.HotkeysEnabled || S.HkTabMods.Length == 0) return "";
        var st = _main.HotkeyStatus;
        int bad = Enumerable.Range(1, 8).Count(i => st.TryGetValue(HotkeyService.Tab(i), out bool ok) && !ok);
        return bad == 0 ? "" : "\n" + Loc.F("ใช้ไม่ได้ {0} คีย์ (ชนกับโปรแกรมอื่น)", "{0} keys unavailable (used by another program)", bad);
    }

    /// <summary>ปุ่มตั้งคีย์ลัด: กดแล้วกดคีย์ที่ต้องการจริง ๆ (Esc ยกเลิก) ปุ่ม "ล้าง" = ไม่ใช้คีย์นี้</summary>
    private FrameworkElement HotkeyBox(Func<string> get, Action<string> set, string defaultValue)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        bool listening = false;
        string Shown() => string.IsNullOrEmpty(get()) ? Loc.T("ไม่ใช้", "None") : get();

        var btn = Button(Shown(), () => { });
        btn.MinWidth = 150;
        btn.Margin = new Thickness(0, 0, 8, 0);


        btn.Click += (_, _) =>
        {
            if (listening) return;
            listening = true;
            btn.Content = Loc.T("กดคีย์… (Esc ยกเลิก)", "Press keys… (Esc cancels)");
            btn.Focus();
        };
        btn.PreviewKeyDown += (_, e) =>
        {
            if (!listening) return;
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Escape) { listening = false; btn.Content = Shown(); return; }
            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift
                or Key.LWin or Key.RWin or Key.System or Key.None) return;   // รอปุ่มหลักก่อน

            uint vk = (uint)KeyInterop.VirtualKeyFromKey(key);
            if (HotkeySpec.KeyName(vk) == null)
            {
                btn.Content = Loc.T("คีย์นี้ใช้ไม่ได้ ลองใหม่", "That key can't be used. Try again");
                return;
            }
            uint mods = 0;
            var m = Keyboard.Modifiers;
            if ((m & ModifierKeys.Control) != 0) mods |= HotkeySpec.Ctrl;
            if ((m & ModifierKeys.Alt) != 0) mods |= HotkeySpec.Alt;
            if ((m & ModifierKeys.Shift) != 0) mods |= HotkeySpec.Shift;
            if ((m & ModifierKeys.Windows) != 0) mods |= HotkeySpec.Win;
            var spec = new HotkeySpec(mods, vk);
            if (!spec.IsValid)
            {
                btn.Content = Loc.T("ต้องกด Ctrl, Alt หรือ Win ด้วย", "Hold Ctrl, Alt or Win too");
                return;
            }
            listening = false;
            set(spec.ToString());
            AppSettings.Save();
            RefreshSoon();
        };
        btn.LostKeyboardFocus += (_, _) =>
        {
            if (!listening) return;
            listening = false;
            btn.Content = Shown();
        };
        panel.Children.Add(btn);

        var reset = Button(Loc.T("ค่าเริ่มต้น", "Default"), () =>
        {
            set(defaultValue);
            AppSettings.Save();
            RefreshSoon();
        });
        reset.Margin = new Thickness(0, 0, 6, 0);
        panel.Children.Add(reset);
        panel.Children.Add(Button(Loc.T("ล้าง", "Clear"), () =>
        {
            set("");
            AppSettings.Save();
            RefreshSoon();
        }));
        return panel;
    }

    /// <summary>เลือกเมืองนาฬิกาโลกเป็นชิป (กดเพื่อเพิ่ม/เอาออก สูงสุด 4)</summary>
    private FrameworkElement CityPicker()
    {
        var chosen = WorldClockModel.Parse(S.WorldClocks).Select(c => c.Key).ToList();
        var wrap = new WrapPanel();
        var note = new TextBlock { FontSize = 11.5, Foreground = SubtleText, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };

        foreach (var c in WorldClockModel.Cities)
        {
            var city = c;
            bool sel = chosen.Contains(city.Key);
            var chip = new Border
            {
                CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 6, 6),
                Cursor = Cursors.Hand, Background = sel ? AccentBlue : SegBg,
                Child = new TextBlock
                {
                    Text = Loc.IsThai ? city.Th : city.En, FontSize = 12.5,
                    Foreground = sel ? Brushes.White : ThemeManager.Text,
                },
            };
            chip.MouseLeftButtonUp += (_, _) =>
            {
                var list = WorldClockModel.Parse(S.WorldClocks).Select(x => x.Key).ToList();
                if (list.Contains(city.Key)) list.Remove(city.Key);
                else if (list.Count >= WorldClockModel.MaxSlots)
                {
                    note.Text = Loc.F("เลือกได้สูงสุด {0} เมือง เอาอันอื่นออกก่อน", "Up to {0} cities. Remove one first", WorldClockModel.MaxSlots);
                    note.Visibility = Visibility.Visible;
                    return;
                }
                else list.Add(city.Key);
                S.WorldClocks = string.Join(",", list);
                AppSettings.Save();
                Refresh();
            };
            wrap.Children.Add(chip);
        }

        var stack = new StackPanel();
        stack.Children.Add(wrap);
        stack.Children.Add(note);
        return stack;
    }
}

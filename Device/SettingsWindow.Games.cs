using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace NotchLite;

// ตั้งค่า: รายชื่อเกมที่ซ่อน notch (ดูหน้าสุดแล้วตรงชื่อโปรเซสในรายการ)
public partial class SettingsWindow
{
    private static readonly string[] NotGames =
    {
        "explorer", "notchlite", "applicationframehost", "textinputhost", "systemsettings", "shellexperiencehost",
        "searchhost", "startmenuexperiencehost", "widgets", "lockapp", "claude",
    };

    private void AddGameSettings()
    {
        Row(Loc.T("ซ่อนเมื่อเปิดเกมที่เลือกไว้", "Hide when a chosen game is open"), Loc.T("notch หายไปเมื่อเกมในรายการอยู่หน้าสุด (ใช้กับเกมแบบ borderless) อ่านแค่ชื่อโปรแกรม", "The notch hides while a game in the list is in front (for borderless games). Only the program name is read."),
            Toggle(() => S.HideForGames, v => S.HideForGames = v));

        var games = GameList.Parse(S.GameExes);
        foreach (var g in games)
        {
            string name = g;
            Row(name + ".exe", null, Button(Loc.T("เอาออก", "Remove"), () =>
            {
                S.GameExes = GameList.Join(GameList.Parse(S.GameExes).Where(x => x != name));
                AppSettings.Save();
                Refresh();
            }));
        }
        if (games.Count == 0)
            Row(Loc.T("รายการเกม", "Game list"), Loc.T("ยังไม่มีเกม เพิ่มได้ด้านล่าง", "No games yet; add some below"), Label(Loc.T("ว่าง", "Empty")));

        // เพิ่มเกม: พิมพ์ชื่อ .exe เอง หรือเลือกจากโปรแกรมที่เปิดอยู่ตอนนี้
        var box = new TextBox
        {
            MinWidth = 220, FontSize = 13, Padding = new Thickness(9, 6, 9, 6), Foreground = ThemeManager.Text, CaretBrush = ThemeManager.Text,
            Background = SegBg, BorderThickness = new Thickness(1), BorderBrush = DividerBrush,
            VerticalContentAlignment = VerticalAlignment.Center, ToolTip = Loc.T("เช่น valorant-win64-shipping หรือ eldenring.exe", "e.g. valorant-win64-shipping or eldenring.exe"),
        };
        var note = new TextBlock { FontSize = 11.5, Foreground = SubtleText, Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap };
        var running = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };

        void Add(string raw)
        {
            string n = GameList.Normalize(raw);
            if (n.Length == 0) { note.Text = Loc.T("ชื่อไม่ถูกต้อง พิมพ์ชื่อไฟล์ .exe ของเกม เช่น eldenring.exe", "Invalid name. Type the game's .exe file name, e.g. eldenring.exe"); return; }
            var list = GameList.Parse(S.GameExes);
            if (list.Contains(n)) { note.Text = n + Loc.T(".exe อยู่ในรายการแล้ว", ".exe is already in the list"); return; }
            if (list.Count >= 40) { note.Text = Loc.T("ใส่ได้สูงสุด 40 เกม", "At most 40 games"); return; }
            list.Add(n);
            S.GameExes = GameList.Join(list);
            AppSettings.Save();
            Refresh();
        }

        var addBtn = Button(Loc.T("เพิ่ม", "Add"), () => Add(box.Text));
        addBtn.Margin = new Thickness(8, 0, 0, 0);
        box.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) { e.Handled = true; Add(box.Text); } };

        var pickBtn = Button(Loc.T("เลือกจากโปรแกรมที่เปิดอยู่", "Pick from running programs"), () =>
        {
            running.Children.Clear();
            var have = new HashSet<string>(GameList.Parse(S.GameExes));
            var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var p in Process.GetProcesses())
                {
                    try
                    {
                        if (p.MainWindowHandle == IntPtr.Zero || string.IsNullOrEmpty(p.MainWindowTitle)) continue;
                        string n = GameList.Normalize(p.ProcessName);
                        if (n.Length == 0 || have.Contains(n) || NotGames.Contains(n)) continue;
                        names.Add(n);
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
            }
            catch { }
            note.Text = names.Count == 0 ? Loc.T("ไม่พบโปรแกรมที่มีหน้าต่างเปิดอยู่ (เปิดเกมก่อนแล้วกดอีกครั้ง)", "No programs with open windows found (start the game first, then press again)") : Loc.T("เลือกเกมที่เปิดอยู่ตอนนี้ (ถ้าไม่เห็น พิมพ์ชื่อเองได้)", "Pick a game that is open now (if you do not see it, type the name)");
            foreach (var n in names)
            {
                var name = n;
                var b = Button(name, () => Add(name));
                b.Margin = new Thickness(0, 0, 6, 6);
                running.Children.Add(b);
            }
        });
        pickBtn.HorizontalAlignment = HorizontalAlignment.Left;
        pickBtn.Margin = new Thickness(0, 8, 0, 0);

        var line = new StackPanel { Orientation = Orientation.Horizontal };
        line.Children.Add(box);
        line.Children.Add(addBtn);
        var col = new StackPanel();
        col.Children.Add(line);
        col.Children.Add(pickBtn);
        col.Children.Add(running);
        col.Children.Add(note);
        RowFull(Loc.T("เพิ่มเกม", "Add a game"), Loc.T("พิมพ์ชื่อไฟล์ .exe หรือเลือกจากโปรแกรมที่เปิดอยู่", "Type the .exe name, or pick from running programs"), col);
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using Path = System.Windows.Shapes.Path;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace NotchLite;

// หน้าเครื่องมือส่วนที่เป็นรายการ: เตือนความจำ / งานที่ต้องทำ / นาฬิกาโลก / ปุ่มลัดเปิดแอป-เว็บ-โฟลเดอร์
// ทุกอย่างเก็บเป็นไฟล์ในเครื่อง (%LocalAppData%\NotchLite) ข้อความที่พิมพ์ไม่ถูกส่งออกไปไหนและไม่ถูกบันทึกลง log
public partial class MainWindow
{
    private static readonly Brush ToolsWarn = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x0A)));

    private static string FmtDue(DateTime due, DateTime now)
    {
        string hm = due.ToString("HH:mm", InvC);
        int dd = (due.Date - now.Date).Days;
        if (dd == 0) return hm;
        if (dd == 1) return Loc.T("พรุ่งนี้ ", "Tomorrow ") + hm;
        return due.ToString("d MMM ", Loc.IsThai ? DateCulture : InvC) + hm;
    }

    /// <summary>เวลาที่เหลือแบบสั้น (เฉพาะใกล้ ๆ ภายใน 90 นาที ไม่งั้นว่าง)</summary>
    private static string RelLeft(DateTime due, DateTime now)
    {
        var left = due - now;
        if (left > TimeSpan.FromMinutes(90)) return "";
        if (left <= TimeSpan.FromSeconds(45)) return Loc.T("อีกไม่นาน", "soon");
        int m = (int)Math.Round(left.TotalMinutes);
        return Loc.F("อีก {0} นาที", "in {0} min", Math.Max(1, m));
    }

    private static void ScrollRestore(ScrollViewer? sv, double offset)
    {
        if (sv == null || offset <= 0) return;
        sv.Dispatcher.BeginInvoke(new Action(() => sv.ScrollToVerticalOffset(Math.Min(offset, sv.ScrollableHeight))),
            System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private TextBlock RemoveMark(Action onClick)
    {
        var x = new TextBlock
        {
            Text = "×", FontSize = 15, Foreground = Brushes.White, Opacity = 0.35, Cursor = Cursors.Hand,
            Padding = new Thickness(6, 0, 2, 1), VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent,
        };
        x.MouseEnter += (_, _) => x.Opacity = 0.95;
        x.MouseLeave += (_, _) => x.Opacity = 0.35;
        x.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            try { onClick(); } catch { }
        };
        return x;
    }

    private ScrollViewer NewToolsScroll(UIElement content)
    {
        var sv = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = content, Focusable = false,
        };
        _toolsScroll = sv;
        return sv;
    }

    // ---------------------------------------------------------------- เตือนความจำ

    private StackPanel? _remindBanner, _remindList;
    private TextBlock? _remindHint;
    private string _remindBannerKey = "";
    private string _remindListKey = "";
    private DateTime _remindHintFlashUntil = DateTime.MinValue;
    private readonly List<(TextBlock Tb, DateTime Due)> _remindRel = new();

    private static string RemindDefaultHint() => Loc.T(
        "15:30 ส่งงาน · +10 ดื่มน้ำ · พรุ่งนี้ 9:00 ประชุม · 8:00 กินยา ทุกวัน",
        "15:30 report · +10 water · tomorrow 9:00 meeting · 8:00 pills daily");

    private void SetRemindHint(string text, bool warn, bool flash = false)
    {
        if (_remindHint == null) return;
        _remindHint.Text = text;
        _remindHint.Foreground = warn ? ToolsWarn : Brushes.White;
        _remindHint.Opacity = warn ? 1 : 0.5;
        if (flash) _remindHintFlashUntil = DateTime.UtcNow.AddSeconds(3);
    }

    private void UpdateRemindPreview(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            if (DateTime.UtcNow < _remindHintFlashUntil) return;   // กำลังโชว์ "ตั้งเตือนแล้ว" อยู่
            SetRemindHint(RemindDefaultHint(), false);
            return;
        }
        var now = DateTime.Now;
        var pr = ReminderParser.Parse(text, now);
        if (pr == null) { SetRemindHint(RemindDefaultHint(), false); return; }
        string rep = pr.Repeat == "daily" ? Loc.T(" · ทุกวัน", " · daily") : pr.Repeat == "weekdays" ? Loc.T(" · จันทร์-ศุกร์", " · weekdays") : "";
        SetRemindHint("→ " + FmtDue(pr.Due, now) + rep + (pr.Text.Length > 0 ? " · " + pr.Text : ""), false);
    }

    private bool AddReminderFromText(string text)
    {
        var store = _hub?.Reminders;
        if (store == null || string.IsNullOrWhiteSpace(text)) return false;
        var now = DateTime.Now;
        var pr = ReminderParser.Parse(text, now);
        if (pr == null)
        {
            SetRemindHint(Loc.T("อ่านเวลาไม่ออก ลอง 15:30 ชื่องาน หรือ +10 ชื่องาน", "Couldn't read the time. Try 15:30 title or +10 title"), true);
            return false;
        }
        string title = pr.Text.Length > 0 ? pr.Text : Loc.T("เตือนความจำ", "Reminder");
        if (store.Add(pr.Due, title, pr.Repeat) == null)
        {
            SetRemindHint(Loc.F("ครบ {0} รายการแล้ว ลบอันเก่าก่อน", "Limit of {0} reached. Remove one first", ReminderStore.MaxItems), true);
            return false;
        }
        _hub!.Touch();
        RebuildRemindList();
        RenderToolsNav();
        SetRemindHint(Loc.T("ตั้งเตือนแล้ว · ", "Set · ") + FmtDue(pr.Due, now), false, flash: true);
        return true;
    }

    private void BuildRemindPage(Grid host)
    {
        var hub = _hub;
        if (hub?.Reminders == null) { host.Children.Add(ToolsUnavailable()); return; }

        var root = new Grid { Margin = new Thickness(2, 0, 2, 0) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // ป้ายเตือนที่เพิ่งเด้ง
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // ช่องพิมพ์
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // บรรทัดบอกใบ้
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        _remindBanner = new StackPanel();
        Grid.SetRow(_remindBanner, 0);
        root.Children.Add(_remindBanner);

        var input = BuildToolsInput(Loc.T("ตั้งเตือน เช่น 15:30 ส่งงาน หรือ +10 ดื่มน้ำ", "New reminder, e.g. 15:30 report or +10 water"),
            AddReminderFromText, UpdateRemindPreview, out _);
        Grid.SetRow(input, 1);
        root.Children.Add(input);

        _remindHint = TT("", 10.5, 0.5);
        _remindHint.Margin = new Thickness(2, 3, 2, 4);
        _remindHint.TextTrimming = TextTrimming.CharacterEllipsis;
        Grid.SetRow(_remindHint, 2);
        root.Children.Add(_remindHint);
        SetRemindHint(RemindDefaultHint(), false);

        _remindList = new StackPanel();
        var sv = NewToolsScroll(_remindList);
        Grid.SetRow(sv, 3);
        root.Children.Add(sv);
        host.Children.Add(root);

        _remindBannerKey = "\0";
        _remindListKey = "\0";
        _toolsLive = () =>
        {
            RebuildRemindBanner();
            var store = hub.Reminders!;
            string key = string.Join("|", store.Items.Select(i => i.Id + i.Due));
            if (key != _remindListKey)
            {
                RebuildRemindList();
                RenderToolsNav();
            }
            var now = DateTime.Now;
            foreach (var (tb, due) in _remindRel)
            {
                string t = RelLeft(due, now);
                if (tb.Text != t) tb.Text = t;
            }
        };
    }

    private void RebuildRemindBanner()
    {
        if (_remindBanner == null) return;
        var hub = _hub;
        var f = hub?.LastFired;
        bool show = f != null && hub != null && DateTime.Now - hub.LastFiredAt <= TimeSpan.FromMinutes(30);
        string key = show ? f!.Id + "|" + hub!.LastFiredAt.Ticks : "";
        if (key == _remindBannerKey) return;
        _remindBannerKey = key;
        _remindBanner.Children.Clear();
        if (!show) return;

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = TT(f!.Text.Length > 0 ? f.Text : Loc.T("ถึงเวลาแล้ว", "It's time"), 12.5, 1, true);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        texts.Children.Add(title);
        texts.Children.Add(TT(Loc.T("ถึงเวลา ", "Due ") + f.Due.ToString("HH:mm", InvC), 10.5, 0.6));
        row.Children.Add(texts);

        var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(btns, 1);
        btns.Children.Add(TBtn(Loc.T("เลื่อน 5 นาที", "Snooze 5 min"), () =>
        {
            hub!.SnoozeLast(5);
            _remindBannerKey = "\0";
            UpdateToolsLive();
        }, primary: true));
        btns.Children.Add(TBtn(Loc.T("ปิด", "Dismiss"), () =>
        {
            hub!.DismissLast();
            _remindBannerKey = "\0";
            UpdateToolsLive();
        }));
        row.Children.Add(btns);

        _remindBanner.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xB0, 0x00)), CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 4, 4, 4), Margin = new Thickness(0, 0, 0, 5), Child = row,
        });
    }

    private void RebuildRemindList()
    {
        var host = _remindList;
        var store = _hub?.Reminders;
        if (host == null || store == null) return;
        double off = _toolsScroll?.VerticalOffset ?? 0;
        host.Children.Clear();
        _remindRel.Clear();
        _remindListKey = string.Join("|", store.Items.Select(i => i.Id + i.Due));

        var items = store.Sorted();
        if (items.Count == 0)
        {
            var empty = TT(Loc.T("ยังไม่มีเตือน", "No reminders yet"), 11.5, 0.4);
            empty.Margin = new Thickness(2, 10, 0, 0);
            host.Children.Add(empty);
            return;
        }

        var now = DateTime.Now;
        foreach (var it in items)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 3), MinHeight = 22 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var due = it.DueTime;
            var when = TT(FmtDue(due, now) + (it.Repeat == "none" ? "" : " ↻"), 11.5, 0.95, true);
            when.MinWidth = 92;
            when.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(when);

            var text = TT(it.Text, 12, 0.85);
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            text.VerticalAlignment = VerticalAlignment.Center;
            text.ToolTip = it.Text;
            Grid.SetColumn(text, 1);
            row.Children.Add(text);

            var rel = TT(RelLeft(due, now), 10.5, 0.5);
            rel.Margin = new Thickness(6, 0, 0, 0);
            rel.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(rel, 2);
            row.Children.Add(rel);
            _remindRel.Add((rel, due));

            string id = it.Id;
            var x = RemoveMark(() =>
            {
                store.Remove(id);
                _hub!.Touch();
                RebuildRemindList();
                RenderToolsNav();
            });
            Grid.SetColumn(x, 3);
            row.Children.Add(x);
            host.Children.Add(row);
        }
        ScrollRestore(_toolsScroll, off);
    }

    // ---------------------------------------------------------------- งานที่ต้องทำ

    private StackPanel? _todoList;
    private TextBlock? _todoCount, _todoClear;

    private void BuildTodoPage(Grid host)
    {
        var hub = _hub;
        var store = hub?.Todos;
        if (hub == null || store == null) { host.Children.Add(ToolsUnavailable()); return; }

        var root = new Grid { Margin = new Thickness(2, 0, 2, 0) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var input = BuildToolsInput(Loc.T("เพิ่มงาน แล้วกด Enter", "Add a task, then press Enter"), text =>
        {
            if (store.Add(text) == null) return false;
            RebuildTodoList();
            RenderToolsNav();
            return true;
        }, null, out _, TodoStore.MaxText);
        input.Margin = new Thickness(0, 0, 0, 5);
        root.Children.Add(input);

        _todoList = new StackPanel();
        var sv = NewToolsScroll(_todoList);
        Grid.SetRow(sv, 1);
        root.Children.Add(sv);

        var foot = new Grid { Margin = new Thickness(2, 4, 2, 0) };
        _todoCount = TT("", 10.5, 0.5);
        _todoClear = TT("", 10.5, 0.7);
        _todoClear.Cursor = Cursors.Hand;
        _todoClear.HorizontalAlignment = HorizontalAlignment.Right;
        _todoClear.MouseEnter += (_, _) => _todoClear.Opacity = 1;
        _todoClear.MouseLeave += (_, _) => _todoClear.Opacity = 0.7;
        _todoClear.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (store.ClearDone() > 0) { RebuildTodoList(); RenderToolsNav(); }
        };
        foot.Children.Add(_todoCount);
        foot.Children.Add(_todoClear);
        Grid.SetRow(foot, 2);
        root.Children.Add(foot);
        host.Children.Add(root);

        RebuildTodoList();
    }

    private void RebuildTodoList()
    {
        var host = _todoList;
        var store = _hub?.Todos;
        if (host == null || store == null) return;
        double off = _toolsScroll?.VerticalOffset ?? 0;
        host.Children.Clear();

        var items = store.Ordered();
        if (items.Count == 0)
        {
            var empty = TT(Loc.T("ยังไม่มีงาน เพิ่มได้เลยด้านบน", "Nothing to do yet. Add a task above"), 11.5, 0.4);
            empty.Margin = new Thickness(2, 10, 0, 0);
            host.Children.Add(empty);
        }

        foreach (var it in items)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 2), MinHeight = 24, Background = Brushes.Transparent };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var box = new Border
            {
                Width = 15, Height = 15, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1.4),
                BorderBrush = Brushes.White, Margin = new Thickness(1, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand, Background = it.Done ? Brushes.White : Brushes.Transparent, Opacity = it.Done ? 0.9 : 0.6,
            };
            if (it.Done)
            {
                box.Child = new Path
                {
                    Data = Geometry.Parse("M4,8.2 L6.8,11 L12,5"), Stroke = BrushFromHex("#111111"), StrokeThickness = 1.7,
                    StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
                    Stretch = Stretch.None, Width = 15, Height = 15,
                };
            }
            string id = it.Id;
            box.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                store.Toggle(id);
                RebuildTodoList();
                RenderToolsNav();
            };
            row.Children.Add(box);

            var text = TT(it.Text, 12.5, it.Done ? 0.4 : 0.92);
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            text.VerticalAlignment = VerticalAlignment.Center;
            text.ToolTip = it.Text;
            if (it.Done) text.TextDecorations = TextDecorations.Strikethrough;
            Grid.SetColumn(text, 1);
            row.Children.Add(text);

            var x = RemoveMark(() =>
            {
                store.Remove(id);
                RebuildTodoList();
                RenderToolsNav();
            });
            Grid.SetColumn(x, 2);
            row.Children.Add(x);
            host.Children.Add(row);
        }

        int open = store.OpenCount, done = store.Items.Count - open;
        if (_todoCount != null)
            _todoCount.Text = store.Items.Count == 0 ? "" : Loc.F("เหลือ {0} จาก {1}", "{0} left of {1}", open, store.Items.Count);
        if (_todoClear != null)
        {
            _todoClear.Text = done > 0 ? Loc.F("ล้างที่เสร็จแล้ว ({0})", "Clear done ({0})", done) : "";
            _todoClear.Visibility = done > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        ScrollRestore(_toolsScroll, off);
    }

    // ---------------------------------------------------------------- นาฬิกาโลก

    private void BuildWorldPage(Grid host)
    {
        var cities = WorldClockModel.Parse(S.WorldClocks);

        var root = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        if (cities.Count == 0)
        {
            var none = TT(Loc.T("ยังไม่ได้เลือกเมือง", "No cities selected"), 12.5, 0.6);
            none.HorizontalAlignment = HorizontalAlignment.Center;
            root.Children.Add(none);
        }

        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        var tiles = new List<(WorldCity City, TextBlock Time, TextBlock Sub)>();
        foreach (var c in cities)
        {
            var name = TT(Loc.IsThai ? c.Th : c.En, 11, 0.7);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            var time = TT("--:--", 24, 1, true);
            time.Margin = new Thickness(0, 2, 0, 1);
            var sub = TT("", 10, 0.5);
            sub.TextTrimming = TextTrimming.CharacterEllipsis;
            var inner = new StackPanel();
            inner.Children.Add(name);
            inner.Children.Add(time);
            inner.Children.Add(sub);
            row.Children.Add(new Border
            {
                Width = 92, Margin = new Thickness(3, 0, 3, 0), Padding = new Thickness(9, 7, 7, 7),
                Background = ToolsFieldBg, CornerRadius = new CornerRadius(11), Child = inner,
            });
            tiles.Add((c, time, sub));
        }
        root.Children.Add(row);

        var cap = TT(Loc.T("เปลี่ยนเมืองที่ ตั้งค่า > เวลาและทางลัด", "Change cities in Settings > Time & shortcuts"), 10, 0.35);
        cap.HorizontalAlignment = HorizontalAlignment.Center;
        cap.Margin = new Thickness(0, 10, 0, 0);
        root.Children.Add(cap);
        host.Children.Add(root);

        _toolsLive = () =>
        {
            var utc = DateTime.UtcNow;
            var here = DateTime.Now;
            string fmt = S.Clock24h ? "HH:mm" : "h:mm tt";
            foreach (var (city, time, sub) in tiles)
            {
                var t = WorldClockModel.LocalTime(city, utc);
                if (t == null)
                {
                    time.Text = "--:--";
                    sub.Text = Loc.T("ไม่มีข้อมูลเขตเวลา", "no time zone data");
                    continue;
                }
                string tt = t.Value.ToString(fmt, InvC);
                if (time.Text != tt) time.Text = tt;

                var parts = new List<string>();
                int dd = WorldClockModel.DayDelta(t.Value, here);
                if (dd > 0) parts.Add(Loc.T("พรุ่งนี้", "tomorrow"));
                else if (dd < 0) parts.Add(Loc.T("เมื่อวาน", "yesterday"));
                var z = WorldClockModel.Zone(city);
                if (z != null)
                {
                    double diff = (z.GetUtcOffset(utc) - TimeZoneInfo.Local.GetUtcOffset(utc)).TotalHours;
                    parts.Add(Math.Abs(diff) < 0.01
                        ? Loc.T("เวลาเดียวกัน", "same time")
                        : Loc.F("{0} ชม.", "{0} h", (diff > 0 ? "+" : "") + diff.ToString("0.#", InvC)));
                }
                string st = string.Join(" · ", parts);
                if (sub.Text != st) sub.Text = st;
            }
        };
    }

    // ---------------------------------------------------------------- ปุ่มลัด

    private Panel? _launchGridHost;
    private TextBlock? _launchNote;

    private void SetLaunchNote(string text, bool warn = false)
    {
        if (_launchNote == null) return;
        _launchNote.Text = text;
        _launchNote.Foreground = warn ? ToolsWarn : Brushes.White;
        _launchNote.Opacity = warn ? 1 : 0.5;
    }

    private static string LaunchDefaultNote() =>
        Loc.T("ลากแอป ไฟล์ โฟลเดอร์ หรือลิงก์มาวางที่นี่ได้เลย", "Drop an app, file, folder or link here");

    private void BuildLaunchPage(Grid host)
    {
        var hub = _hub;
        if (hub?.Launcher == null) { host.Children.Add(ToolsUnavailable()); return; }

        var root = new Grid { Margin = new Thickness(2, 0, 2, 0) };
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var wrap = new WrapPanel { Orientation = Orientation.Horizontal };
        _launchGridHost = wrap;
        var sv = NewToolsScroll(wrap);
        root.Children.Add(sv);

        _launchNote = TT("", 10.5, 0.5);
        _launchNote.Margin = new Thickness(2, 3, 2, 4);
        _launchNote.TextTrimming = TextTrimming.CharacterEllipsis;
        Grid.SetRow(_launchNote, 1);
        root.Children.Add(_launchNote);
        SetLaunchNote(LaunchDefaultNote());

        var input = BuildToolsInput(Loc.T("วางลิงก์หรือที่อยู่ไฟล์/โฟลเดอร์ แล้วกด Enter", "Paste a link or file/folder path, then Enter"),
            text => AddLauncherTargets(new[] { text }), null, out _, 400);
        Grid.SetRow(input, 2);
        root.Children.Add(input);
        host.Children.Add(root);

        RebuildLaunchGrid();
    }

    private UIElement LauncherIcon(LauncherItem it)
    {
        if (it.Kind == "url")
        {
            return new Viewbox
            {
                Width = 22, Height = 22,
                Child = new Path
                {
                    Width = 24, Height = 24, Stroke = Brushes.White, StrokeThickness = 1.6, Opacity = 0.9,
                    StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                    Data = Geometry.Parse("M12,3 A9,9 0 1 1 12,21 A9,9 0 1 1 12,3 Z M3,12 H21 M12,3 C8,7 8,17 12,21 C16,17 16,7 12,3"),
                },
            };
        }

        bool exists = false;
        try { exists = File.Exists(it.Target) || Directory.Exists(it.Target); } catch { }
        if (!_iconCache.TryGetValue(it.Target, out var img))
        {
            img = FileIcons.Icon(it.Target, exists);
            _iconCache[it.Target] = img;
        }
        if (img != null)
        {
            var im = new Image { Source = img, Width = 24, Height = 24, Opacity = exists ? 1 : 0.4 };
            RenderOptions.SetBitmapScalingMode(im, BitmapScalingMode.HighQuality);
            return im;
        }
        var letter = TT((it.Title.Length > 0 ? char.ToUpperInvariant(it.Title[0]).ToString() : "?"), 13, 0.9, true);
        letter.HorizontalAlignment = HorizontalAlignment.Center;
        letter.VerticalAlignment = VerticalAlignment.Center;
        return new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(7), Background = ToolsBtnBg, Child = letter };
    }

    private void RebuildLaunchGrid()
    {
        var host = _launchGridHost;
        var store = _hub?.Launcher;
        if (host == null || store == null) return;
        double off = _toolsScroll?.VerticalOffset ?? 0;
        host.Children.Clear();

        if (store.Items.Count == 0)
        {
            var empty = TT(Loc.T("ยังไม่มีปุ่มลัด", "No shortcuts yet"), 12, 0.45);
            empty.Margin = new Thickness(3, 12, 0, 0);
            host.Children.Add(empty);
            return;
        }

        foreach (var it in store.Items.ToList())
        {
            var item = it;
            var name = TT(item.Title, 10, 0.8);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.TextAlignment = TextAlignment.Center;
            name.MaxWidth = 58;
            name.Margin = new Thickness(0, 4, 0, 0);
            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var icon = LauncherIcon(item);
            if (icon is FrameworkElement fe) fe.HorizontalAlignment = HorizontalAlignment.Center;
            stack.Children.Add(icon);
            stack.Children.Add(name);

            var cell = new Grid();
            cell.Children.Add(stack);
            var x = RemoveMark(() =>
            {
                store.Remove(item.Id);
                RebuildLaunchGrid();
            });
            x.HorizontalAlignment = HorizontalAlignment.Right;
            x.VerticalAlignment = VerticalAlignment.Top;
            x.Visibility = Visibility.Collapsed;
            cell.Children.Add(x);

            var tile = new Border
            {
                Width = 64, Height = 56, Margin = new Thickness(1), CornerRadius = new CornerRadius(10),
                Background = Brushes.Transparent, Cursor = Cursors.Hand, Child = cell, ToolTip = item.Target,
            };
            tile.MouseEnter += (_, _) => { tile.Background = TileHoverBrush; x.Visibility = Visibility.Visible; };
            tile.MouseLeave += (_, _) => { tile.Background = Brushes.Transparent; x.Visibility = Visibility.Collapsed; };
            tile.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                bool ok = OpenLauncherTarget(item);
                SetLaunchNote(ok ? Loc.T("เปิด ", "Opened ") + item.Title : Loc.T("เปิดไม่ได้: ", "Couldn't open: ") + item.Title, !ok);
            };
            host.Children.Add(tile);
        }
        ScrollRestore(_toolsScroll, off);
    }

    /// <summary>ปักปุ่มลัดจากข้อความ/ไฟล์ที่ลากมาวางหรือพิมพ์ คืน true ถ้าเพิ่มได้อย่างน้อยหนึ่งอัน (ข้อความหลายบรรทัด = หนึ่งบรรทัดต่อหนึ่งเป้าหมาย)</summary>
    private bool AddLauncherTargets(IEnumerable<string> targets)
    {
        var store = _hub?.Launcher;
        if (store == null) return false;
        int added = 0;
        string? problem = null;
        foreach (var raw in targets.Take(24))
        {
            foreach (var line in (raw ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(24))
            {
                switch (store.Add(line))
                {
                    case LauncherStore.AddResult.Added: added++; break;
                    case LauncherStore.AddResult.Full:
                        problem = Loc.F("เต็มแล้ว (สูงสุด {0} อัน)", "Full (max {0})", LauncherStore.MaxItems);
                        break;
                    case LauncherStore.AddResult.Duplicate:
                        problem ??= Loc.T("มีอยู่แล้ว", "Already added");
                        break;
                    default:
                        problem ??= Loc.T("ใช้ได้เฉพาะแอป ไฟล์ โฟลเดอร์ และลิงก์ http/https", "Only apps, files, folders and http/https links");
                        break;
                }
            }
        }

        if (_tab == Tab.Tools && _toolsSub == ToolsSub.Launch)
        {
            RebuildLaunchGrid();
            if (added > 0 && problem == null) SetLaunchNote(Loc.F("เพิ่มแล้ว {0} อัน", "Added {0}", added));
            else if (problem != null) SetLaunchNote(added > 0 ? Loc.F("เพิ่มแล้ว {0} อัน · ", "Added {0} · ", added) + problem : problem, true);
        }
        return added > 0;
    }
}

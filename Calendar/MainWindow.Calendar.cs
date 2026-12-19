using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace NotchLite;

internal enum CalView { Month, Sources }

// แท็บ "ปฏิทิน": ตารางเดือน (ซ้าย) + นัดของวันที่เลือก (ขวา)  นำเข้าไฟล์ .ics (วางพาธ/ลากมาวาง) หรือติดตามลิงก์ .ics
// ข้อมูลอยู่ในเครื่อง (calendar.json + สำเนา .ics)  ลิงก์เข้ารหัสด้วย Windows DPAPI  ตรรกะอ่าน/ขยายนัดอยู่ใน CalendarModels.cs / CalendarStore.cs
public partial class MainWindow
{
    private const double CalCellW = 25, CalCellH = 27;
    private static readonly TimeSpan CalStale = TimeSpan.FromHours(6);

    private CalendarStore? _cal;
    private CalView _calView = CalView.Month;
    private DateTime _calMonth = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private DateTime _calSel = DateTime.Today;
    private TextBlock? _calStatusTb;
    private string _calStatusText = "";
    private DispatcherTimer? _calStatusTimer, _calRefreshTimer, _calArmTimer;
    private StackPanel? _calList;
    private ScrollViewer? _calScroll;
    private string? _calArmedId;
    private bool _calRefreshing;

    private static readonly string[] ThMonths = { "ม.ค.", "ก.พ.", "มี.ค.", "เม.ย.", "พ.ค.", "มิ.ย.", "ก.ค.", "ส.ค.", "ก.ย.", "ต.ค.", "พ.ย.", "ธ.ค." };
    private static readonly string[] EnMonths = { "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" };
    private static readonly string[] ThDays = { "อา", "จ", "อ", "พ", "พฤ", "ศ", "ส" };
    private static readonly string[] EnDays = { "Su", "Mo", "Tu", "We", "Th", "Fr", "Sa" };

    // ---------------------------------------------------------------- เริ่มต้น / เลิกใช้

    private void InitCalendar()
    {
        try { _cal = new CalendarStore(AppSettings.DataDir); } catch { _cal = null; }
        TabCal.ToolTip = Loc.T("ปฏิทิน", "Calendar");
        if (_cal == null) return;

        // ดึงลิงก์ที่ติดตามไว้ใหม่เป็นระยะ (เฉพาะที่ผู้ใช้เพิ่มเอง) ครั้งแรกหลังเปิดโปรแกรมไม่กี่วินาที
        _calRefreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(25) };
        _calRefreshTimer.Tick += (_, _) =>
        {
            _calRefreshTimer!.Interval = TimeSpan.FromMinutes(30);
            _ = RefreshCalendarsAsync(force: false);
        };
        _calRefreshTimer.Start();
    }

    private void DisposeCalendar()
    {
        _calRefreshTimer?.Stop();
        _calStatusTimer?.Stop();
        _calArmTimer?.Stop();
    }

    // ---------------------------------------------------------------- ตัวช่วย

    private static string CalMonthTitle(DateTime m) =>
        Loc.IsThai ? $"{ThMonths[m.Month - 1]} {m.Year + 543}" : $"{EnMonths[m.Month - 1]} {m.Year}";

    private static string CalDayTitle(DateTime d)
    {
        int w = (int)d.DayOfWeek;
        return Loc.IsThai ? $"{ThDays[w]}. {d.Day} {ThMonths[d.Month - 1]}" : $"{EnDays[w]}, {EnMonths[d.Month - 1]} {d.Day}";
    }

    private Brush CalSourceBrush(string id)
    {
        var s = _cal?.Find(id);
        int i = s?.ColorIdx ?? 0;
        return BrushFromHex(CalendarStore.Palette[Math.Abs(i) % CalendarStore.Palette.Length]);
    }

    private void SetCalStatus(string text)
    {
        _calStatusText = text;
        if (_calStatusTb != null) _calStatusTb.Text = text;
        _calStatusTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(4.5) };
        _calStatusTimer.Tick -= CalStatusTick;
        _calStatusTimer.Tick += CalStatusTick;
        _calStatusTimer.Stop();
        if (text.Length > 0) _calStatusTimer.Start();
    }

    private void CalStatusTick(object? s, EventArgs e)
    {
        _calStatusTimer?.Stop();
        _calStatusText = "";
        if (_calStatusTb != null) _calStatusTb.Text = "";
    }

    private ScrollViewer NewCalScroll(UIElement content)
    {
        var sv = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = content, Background = Brushes.Transparent,
        };
        _calScroll = sv;
        return sv;
    }

    private Border CalIconBtn(string glyph, Action click, string? tip = null)
    {
        var tb = new TextBlock
        {
            Text = glyph, FontSize = 13, Foreground = Brushes.White, FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -1, 0, 0),
        };
        var b = new Border
        {
            Child = tb, Width = 24, Height = 22, CornerRadius = new CornerRadius(8), Background = ToolsBtnBg,
            Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 4, 0),
        };
        if (tip != null) b.ToolTip = tip;
        b.MouseEnter += (_, _) => b.Background = ToolsBtnHover;
        b.MouseLeave += (_, _) => b.Background = ToolsBtnBg;
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; try { click(); } catch { } };
        return b;
    }

    // ---------------------------------------------------------------- วาดหน้า

    private void OnCalTabShown()
    {
        _calView = CalView.Month;
        var t = DateTime.Today;
        _calSel = t;
        _calMonth = new DateTime(t.Year, t.Month, 1);
        RenderCal();
    }

    private void RenderCal()
    {
        try
        {
            if (_typing) EndTyping(restoreFocus: true);
            CalHost.Children.Clear();
            CalHost.RowDefinitions.Clear();
            CalHost.ColumnDefinitions.Clear();
            _calScroll = null;
            _calList = null;
            _calStatusTb = null;

            if (_cal == null)
            {
                CalHost.Children.Add(new TextBlock
                {
                    Text = Loc.T("เปิดปฏิทินไม่ได้", "Calendar unavailable"), Foreground = Brushes.White, Opacity = 0.6, FontSize = 12,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                });
                return;
            }

            CalHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            CalHost.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var top = _calView == CalView.Month ? BuildCalTopMonth() : BuildCalTopSources();
            Grid.SetRow(top, 0);
            CalHost.Children.Add(top);

            var body = _calView == CalView.Month ? BuildCalMonthBody() : BuildCalSourcesBody();
            Grid.SetRow(body, 1);
            CalHost.Children.Add(body);
        }
        catch (Exception ex)
        {
            try
            {
                CalHost.Children.Clear();
                CalHost.Children.Add(new TextBlock
                {
                    Text = Loc.T("หน้านี้เปิดไม่ได้: ", "This page failed: ") + ex.GetType().Name,
                    Foreground = Brushes.White, Opacity = 0.6, FontSize = 12,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                });
            }
            catch { }
        }
    }

    /// <summary>หลังงานเบื้องหลัง (ดึงลิงก์/นำเข้า) เสร็จ: วาดใหม่เฉพาะส่วนที่ไม่ขัดจังหวะการพิมพ์</summary>
    private void RefreshCalUi()
    {
        if (_tab != Tab.Cal) return;
        if (_calView == CalView.Month) RenderCal();
        else RebuildCalList();
    }

    private Grid CalTopGrid()
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });   // ‹
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });   // ชื่อเดือน
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });   // ›
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });   // วันนี้
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        return g;
    }

    private UIElement BuildCalTopMonth()
    {
        var g = CalTopGrid();
        void Put(UIElement el, int col) { Grid.SetColumn(el, col); g.Children.Add(el); }

        Put(CalIconBtn("‹", () => CalShiftMonth(-1), Loc.T("เดือนก่อน", "Previous month")), 0);

        var title = new TextBlock
        {
            Text = CalMonthTitle(_calMonth), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 8, 0), MinWidth = 62, Cursor = Cursors.Hand,
            ToolTip = Loc.T("กลับมาวันนี้", "Back to today"),
        };
        title.MouseLeftButtonUp += (_, e) => { e.Handled = true; CalGoToday(); };
        Put(title, 1);

        Put(CalIconBtn("›", () => CalShiftMonth(1), Loc.T("เดือนถัดไป", "Next month")), 2);
        Put(CalcChipTop(Loc.T("วันนี้", "Today"), CalGoToday), 3);

        _calStatusTb = new TextBlock
        {
            Text = _calStatusText, FontSize = 11, Foreground = Brushes.White, Opacity = 0.7, Margin = new Thickness(8, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Put(_calStatusTb, 4);

        bool none = _cal != null && !_cal.HasAny;
        var manage = TBtn(none ? Loc.T("+ เพิ่มปฏิทิน", "+ Add calendar") : Loc.T("ปฏิทิน", "Calendars"), () => { _calView = CalView.Sources; RenderCal(); }, primary: none);
        manage.Margin = new Thickness(0);
        manage.Padding = new Thickness(9, 3, 9, 3);
        Put(manage, 5);
        return g;
    }

    private Border CalcChipTop(string text, Action click)
    {
        var b = CalcChip(text, false, click, null, 11);
        b.Margin = new Thickness(0);
        b.Padding = new Thickness(8, 3, 8, 3);
        return b;
    }

    private void CalShiftMonth(int d)
    {
        _calMonth = _calMonth.AddMonths(d);
        RenderCal();
    }

    private void CalGoToday()
    {
        var t = DateTime.Today;
        _calSel = t;
        _calMonth = new DateTime(t.Year, t.Month, 1);
        RenderCal();
    }

    private UIElement BuildCalMonthBody()
    {
        bool mon = S.CalMondayFirst;
        var cells = CalGrid.MonthCells(_calMonth.Year, _calMonth.Month, mon);
        var occ = _cal!.Occurrences(cells[0], cells[41].AddDays(1));
        var today = DateTime.Today;
        var accent = TabColor(Tab.Cal);

        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(CalCellW * 7) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // ----- ตารางเดือน
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        var wk = new UniformGrid { Columns = 7, Rows = 1, Height = 15 };
        var names = Loc.IsThai ? ThDays : EnDays;
        for (int i = 0; i < 7; i++)
            wk.Children.Add(new TextBlock
            {
                Text = names[(i + (mon ? 1 : 0)) % 7], FontSize = 10, Foreground = Brushes.White, Opacity = 0.45,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            });
        left.Children.Add(wk);

        var grid = new UniformGrid { Columns = 7, Rows = 6, Height = CalCellH * 6 };
        var onBg = S.AccentOnNotch ? _tabOnAccent : TabOnBrush;
        foreach (var day in cells)
        {
            bool inMonth = day.Month == _calMonth.Month, isToday = day.Date == today, sel = day.Date == _calSel.Date;
            var list = CalGrid.ForDay(occ, day);

            var num = new TextBlock
            {
                Text = day.Day.ToString(CultureInfo.InvariantCulture), FontSize = 11.5, Foreground = Brushes.White,
                FontWeight = isToday ? FontWeights.Bold : FontWeights.Normal,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 3, 0, 0),
            };
            var dots = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 3) };
            foreach (var id in list.Select(o => o.SourceId).Distinct().Take(3))
                dots.Children.Add(new Ellipse { Width = 4, Height = 4, Fill = CalSourceBrush(id), Margin = new Thickness(0.7, 0, 0.7, 0) });

            var cell = new Border
            {
                Margin = new Thickness(1), CornerRadius = new CornerRadius(7), Cursor = Cursors.Hand,
                Background = sel ? onBg : Brushes.Transparent,
                BorderBrush = isToday ? accent : Brushes.Transparent, BorderThickness = new Thickness(isToday ? 1.3 : 0),
                Opacity = inMonth ? 1 : 0.32,
                Child = new Grid { Children = { num, dots } },
            };
            if (list.Count > 0 && !sel) cell.Background = ToolsFieldBg;
            var d = day;
            cell.MouseEnter += (_, _) => { if (!sel) cell.Background = ToolsBtnBg; };
            cell.MouseLeave += (_, _) => { if (!sel) cell.Background = list.Count > 0 ? ToolsFieldBg : Brushes.Transparent; };
            cell.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                _calSel = d;
                if (d.Month != _calMonth.Month) _calMonth = new DateTime(d.Year, d.Month, 1);
                RenderCal();
            };
            grid.Children.Add(cell);
        }
        left.Children.Add(grid);
        Grid.SetColumn(left, 0);
        body.Children.Add(left);

        // ----- นัดของวันที่เลือก
        var right = new Grid();
        right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var dayList = CalGrid.ForDay(occ, _calSel);
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
        head.Children.Add(new TextBlock
        {
            Text = _calSel.Date == today ? Loc.T("วันนี้", "Today") + " · " + CalDayTitle(_calSel) : CalDayTitle(_calSel),
            FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center,
        });
        if (dayList.Count > 0)
            head.Children.Add(new TextBlock
            {
                Text = "  " + dayList.Count, FontSize = 11, Foreground = Brushes.White, Opacity = 0.5, VerticalAlignment = VerticalAlignment.Center,
            });
        right.Children.Add(head);

        var items = new StackPanel();
        if (!_cal.HasAny)
            items.Children.Add(CalcHint(Loc.T("ยังไม่มีปฏิทิน กด “+ เพิ่มปฏิทิน” แล้ววางลิงก์ .ics หรือพาธไฟล์ หรือลากไฟล์ .ics มาวางที่ notch",
                "No calendars yet. Press “+ Add calendar” and paste an .ics link or file path, or drop an .ics file on the notch")));
        else if (dayList.Count == 0)
            items.Children.Add(CalcHint(Loc.T("ไม่มีนัดในวันนี้", "Nothing scheduled")));
        else
            foreach (var o in dayList) items.Children.Add(CalEventRow(o, _calSel));

        var sv = NewCalScroll(items);
        Grid.SetRow(sv, 1);
        right.Children.Add(sv);
        Grid.SetColumn(right, 2);
        body.Children.Add(right);
        return body;
    }

    private UIElement CalEventRow(CalOccurrence o, DateTime day)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.Children.Add(new Border
        {
            Width = 3, CornerRadius = new CornerRadius(2), Background = CalSourceBrush(o.SourceId), Margin = new Thickness(0, 1, 7, 1),
        });
        var col = new StackPanel();
        col.Children.Add(new TextBlock
        {
            Text = CalGrid.TimeText(o, day, Loc.IsThai, S.Clock24h), FontSize = 10.5, Foreground = Brushes.White, Opacity = 0.6,
        });
        col.Children.Add(new TextBlock
        {
            Text = o.Title.Length > 0 ? o.Title : Loc.T("(ไม่มีชื่อ)", "(untitled)"), FontSize = 12, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, MaxHeight = 34, TextTrimming = TextTrimming.CharacterEllipsis,
            ToolTip = o.Location.Length > 0 ? (o.Title.Length > 0 ? o.Title : Loc.T("(ไม่มีชื่อ)", "(untitled)")) + "\n" + o.Location : (o.Title.Length > 0 ? o.Title : Loc.T("(ไม่มีชื่อ)", "(untitled)")),
        });
        if (o.Location.Length > 0)
            col.Children.Add(new TextBlock
            {
                Text = o.Location, FontSize = 10.5, Foreground = Brushes.White, Opacity = 0.45, TextTrimming = TextTrimming.CharacterEllipsis,
            });
        Grid.SetColumn(col, 1);
        g.Children.Add(col);
        return g;
    }

    // ---------------------------------------------------------------- หน้าจัดการปฏิทิน

    private UIElement BuildCalTopSources()
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var back = TBtn("‹ " + Loc.T("กลับ", "Back"), () => { _calView = CalView.Month; RenderCal(); });
        Grid.SetColumn(back, 0);
        g.Children.Add(back);

        _calStatusTb = new TextBlock
        {
            Text = _calStatusText, FontSize = 11, Foreground = Brushes.White, Opacity = 0.7, Margin = new Thickness(4, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetColumn(_calStatusTb, 1);
        g.Children.Add(_calStatusTb);

        var refresh = TBtn(Loc.T("รีเฟรช", "Refresh"), () => _ = RefreshCalendarsAsync(force: true, announce: true));
        refresh.Margin = new Thickness(0);
        Grid.SetColumn(refresh, 2);
        g.Children.Add(refresh);
        return g;
    }

    private UIElement BuildCalSourcesBody()
    {
        var body = new Grid();
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var input = BuildToolsInput(Loc.T("วางลิงก์ .ics (https / webcal) หรือพาธไฟล์ .ics แล้วกด Enter", "Paste an .ics link (https / webcal) or a .ics file path, then Enter"),
            AddCalFromText, null, out _, 2000);
        input.Margin = new Thickness(0, 0, 0, 6);
        Grid.SetRow(input, 0);
        body.Children.Add(input);

        _calList = new StackPanel();
        var sv = NewCalScroll(_calList);
        Grid.SetRow(sv, 1);
        body.Children.Add(sv);

        var bottom = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        bottom.Children.Add(CalcChip(Loc.T("สัปดาห์เริ่มวันจันทร์", "Week starts Monday"), S.CalMondayFirst, () =>
        {
            S.CalMondayFirst = !S.CalMondayFirst;
            AppSettings.Save();
            RenderCal();
        }, null, 11));
        Grid.SetRow(bottom, 2);
        body.Children.Add(bottom);

        RebuildCalList();
        return body;
    }

    private void RebuildCalList()
    {
        if (_calList == null || _cal == null) return;
        _calList.Children.Clear();
        if (!_cal.HasAny)
        {
            _calList.Children.Add(CalcHint(Loc.T(
                "ยังไม่มีปฏิทิน  ไฟล์ .ics ได้จาก Google Calendar / Outlook / Apple Calendar (ส่งออก) หรือใช้ “ที่อยู่ลับในรูปแบบ iCal” ของ Google Calendar เพื่อติดตามต่อเนื่อง  ข้อมูลเก็บในเครื่องนี้เท่านั้น ลิงก์ถูกเข้ารหัสด้วย Windows",
                "No calendars yet. Export an .ics from Google / Outlook / Apple Calendar, or use Google Calendar’s “secret address in iCal format” to follow it. Data stays on this PC; links are encrypted with Windows.")));
            return;
        }
        foreach (var s in _cal.Sources) _calList.Children.Add(CalSourceRow(s));
    }

    private UIElement CalSourceRow(CalSource s)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 5) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var dot = new Border
        {
            Width = 14, Height = 14, CornerRadius = new CornerRadius(7), Background = BrushFromHex(CalendarStore.Palette[Math.Abs(s.ColorIdx) % CalendarStore.Palette.Length]),
            Margin = new Thickness(2, 0, 9, 0), Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center,
            ToolTip = Loc.T("กดเพื่อเปลี่ยนสี", "Click to change colour"), Opacity = s.Enabled ? 1 : 0.35,
        };
        string id = s.Id;
        dot.MouseLeftButtonUp += (_, e) => { e.Handled = true; _cal?.CycleColor(id); RebuildCalList(); };
        Grid.SetColumn(dot, 0);
        g.Children.Add(dot);

        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(new TextBlock
        {
            Text = s.Name, FontSize = 12, Foreground = Brushes.White, Opacity = s.Enabled ? 1 : 0.5, TextTrimming = TextTrimming.CharacterEllipsis,
        });
        string sub = (s.Kind == "url" ? Loc.T("ลิงก์ · ", "Link · ") + s.Host : Loc.T("ไฟล์", "File"))
                     + Loc.T($" · {s.EventCount} นัด", $" · {s.EventCount} events");
        if (s.LastFetchUtc is DateTime t && s.LastError == null)
            sub += " · " + t.ToLocalTime().ToString(S.Clock24h ? "d MMM HH:mm" : "d MMM h:mm tt", CultureInfo.InvariantCulture);
        if (s.LastError != null) sub += " · " + Loc.T("อัปเดตไม่ได้: ", "update failed: ") + CalErrorText(s.LastError);
        texts.Children.Add(new TextBlock
        {
            Text = sub, FontSize = 10.5, Foreground = s.LastError != null ? BrushFromHex("#FF9F0A") : Brushes.White,
            Opacity = s.LastError != null ? 1 : 0.5, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = sub,
        });
        Grid.SetColumn(texts, 1);
        g.Children.Add(texts);

        var chips = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        chips.Children.Add(CalcChip(s.Enabled ? Loc.T("เปิด", "On") : Loc.T("ปิด", "Off"), s.Enabled, () =>
        {
            _cal?.SetEnabled(id, !s.Enabled);
            RebuildCalList();
        }, Loc.T("เปิด/ปิดการแสดงปฏิทินนี้", "Show or hide this calendar"), 11));
        bool armed = _calArmedId == id;
        var del = CalcChip(armed ? Loc.T("ลบ?", "Delete?") : Loc.T("ลบ", "Delete"), armed, () =>
        {
            if (_calArmedId == id)
            {
                _calArmedId = null;
                _cal?.Remove(id);
                RebuildCalList();
                return;
            }
            _calArmedId = id;
            RebuildCalList();
            _calArmTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2500) };
            _calArmTimer.Tick -= CalArmTick;
            _calArmTimer.Tick += CalArmTick;
            _calArmTimer.Stop();
            _calArmTimer.Start();
        }, Loc.T("กดซ้ำเพื่อลบ (ไม่ลบไฟล์ต้นฉบับ)", "Click again to remove (the original file is not deleted)"), 11);
        del.Margin = new Thickness(0, 0, 0, 4);
        chips.Children.Add(del);
        Grid.SetColumn(chips, 2);
        g.Children.Add(chips);
        return g;
    }

    private void CalArmTick(object? s, EventArgs e)
    {
        _calArmTimer?.Stop();
        if (_calArmedId == null) return;
        _calArmedId = null;
        if (_tab == Tab.Cal && _calView == CalView.Sources) RebuildCalList();
    }

    private static string CalErrorText(string e) => e switch
    {
        "timeout" => Loc.T("หมดเวลา", "timed out"),
        "network" => Loc.T("เชื่อมต่อไม่ได้", "no connection"),
        "file missing" => Loc.T("ไม่พบไฟล์", "file missing"),
        "empty" => Loc.T("ไม่มีนัดในไฟล์", "no events found"),
        "big" => Loc.T("ไฟล์ใหญ่เกิน 6 MB", "larger than 6 MB"),
        "decrypt" => Loc.T("ถอดรหัสลิงก์ไม่ได้ (เครื่อง/บัญชีอื่น?)", "can't decrypt the link (other PC/account?)"),
        _ => e,
    };

    // ---------------------------------------------------------------- เพิ่ม / รีเฟรช

    /// <summary>ผู้ใช้วางลิงก์หรือพาธไฟล์ในช่อง</summary>
    private bool AddCalFromText(string text)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0 || _cal == null) return false;
        if (CalendarStore.LooksLikeUrl(text))
        {
            SetCalStatus(Loc.T("กำลังดึงปฏิทิน…", "Fetching calendar…"));
            var store = _cal;
            _ = Task.Run(async () =>
            {
                string? err = null; CalSource? src = null;
                try { src = await store.AddUrlAsync(text).ConfigureAwait(false); }
                catch (Exception ex) { err = CalendarStore.Describe(ex); }
                await Dispatcher.InvokeAsync(() => OnCalAdded(src, err));
            });
            return true;
        }
        string path = text.Trim('"');
        if (path.StartsWith("file:///", StringComparison.OrdinalIgnoreCase))
            try { path = new Uri(path).LocalPath; } catch { }
        if (!File.Exists(path))
        {
            SetCalStatus(Loc.T("ไม่พบไฟล์นี้ และไม่ใช่ลิงก์", "No such file, and not a link"));
            return false;
        }
        return ImportCalFiles(new[] { path });
    }

    private bool ImportCalFiles(IEnumerable<string> files)
    {
        if (_cal == null) return false;
        CalSource? last = null; string? err = null; int ok = 0;
        foreach (var f in files)
        {
            try { last = _cal.AddFile(f); ok++; }
            catch (Exception ex) { err = CalendarStore.Describe(ex); }
        }
        OnCalAdded(last, ok > 0 ? null : err ?? "empty", ok);
        return ok > 0;
    }

    private void OnCalAdded(CalSource? src, string? err, int count = 1)
    {
        if (src != null && err == null)
        {
            SetCalStatus(count > 1 ? Loc.T($"นำเข้า {count} ไฟล์แล้ว", $"Imported {count} files") : Loc.T($"เพิ่ม “{src.Name}” แล้ว ({src.EventCount} นัด)", $"Added “{src.Name}” ({src.EventCount} events)"));
            ShowHudWhenCollapsed(new HudMessage("\uE787", Loc.T("เพิ่มปฏิทินแล้ว", "Calendar added"), src.Name, "#34C759", null, 1800));
        }
        else
        {
            string m = err switch
            {
                "url" => Loc.T("ลิงก์ไม่ถูกต้อง", "Invalid link"),
                "protect" => Loc.T("เข้ารหัสลิงก์ไม่ได้ เลยไม่เก็บ", "Couldn't encrypt the link, so it wasn't saved"),
                null => "",
                _ => CalErrorText(err),
            };
            SetCalStatus(Loc.T("เพิ่มไม่สำเร็จ: ", "Couldn't add: ") + m);
        }
        RefreshCalUi();
    }

    /// <summary>ดึงลิงก์/อ่านไฟล์ที่ติดตามไว้ใหม่ (force = ทุกอัน, ไม่ใช่ = เฉพาะที่เก่ากว่า 6 ชม. หรือไฟล์ที่ถูกแก้)</summary>
    private async Task RefreshCalendarsAsync(bool force, bool announce = false)
    {
        var store = _cal;
        if (store == null || _calRefreshing) return;
        _calRefreshing = true;
        try
        {
            var due = store.Sources.Where(s => s.Enabled && (force || IsCalStale(s))).ToList();
            if (due.Count == 0) { if (announce) SetCalStatus(Loc.T("ไม่มีอะไรต้องอัปเดต", "Nothing to update")); return; }
            if (announce) SetCalStatus(Loc.T("กำลังอัปเดต…", "Updating…"));
            int fail = 0;
            await Task.Run(async () =>
            {
                foreach (var s in due)
                    if (await store.RefreshAsync(s).ConfigureAwait(false) != null) fail++;
            }).ConfigureAwait(true);
            if (announce) SetCalStatus(fail == 0 ? Loc.T("อัปเดตแล้ว", "Updated") : Loc.T($"อัปเดตไม่ได้ {fail} รายการ", $"{fail} failed"));
            RefreshCalUi();
        }
        catch { }
        finally { _calRefreshing = false; }
    }

    private static bool IsCalStale(CalSource s)
    {
        if (s.LastFetchUtc is not DateTime t) return true;
        if (s.Kind == "url") return DateTime.UtcNow - t > CalStale;
        try { return s.Path != null && File.Exists(s.Path) && File.GetLastWriteTimeUtc(s.Path) > t; } catch { return false; }
    }

    // ---------------------------------------------------------------- ลากไฟล์ .ics มาวาง

    private bool CalDropAccepts(IDataObject d)
    {
        try
        {
            if (_cal == null || _draggingOut || !ActiveTabs().Contains(Tab.Cal)) return false;
            if (!d.GetDataPresent(DataFormats.FileDrop) || d.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0) return false;
            return files.All(f => f.EndsWith(".ics", StringComparison.OrdinalIgnoreCase));
        }
        catch { return false; }
    }

    private void HandleCalDrop(IDataObject d)
    {
        if (d.GetData(DataFormats.FileDrop) is not string[] files) return;
        if (_tab != Tab.Cal) SetTab(Tab.Cal);
        ImportCalFiles(files);
    }
}

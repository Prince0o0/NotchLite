using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace NotchLite;

/// <summary>
/// หน้าต่างใหญ่สำหรับถาม AI (แชตเดียวกับแท็บใน notch) เขียนด้วยโค้ดล้วน รับโฟกัสและพิมพ์ได้ตามปกติ
/// Enter = ส่ง, Shift+Enter = ขึ้นบรรทัดใหม่
/// </summary>
internal sealed class AskWindow : Window
{
    private static readonly Brush Bg = Frozen("#1C1C1E");
    private static readonly Brush Card = Frozen("#2C2C2E");
    private static readonly Brush Dim = Frozen("#98989D");
    private static readonly Brush Err = Frozen("#FF8A80");
    private static readonly Brush Accent = Frozen("#D97757");

    private static Brush Frozen(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    private sealed record Row(AskTurn Turn, TextBlock Q, TextBox A);

    private readonly AskChat _chat;
    private readonly ScrollViewer _scroll = new();
    private readonly StackPanel _list = new();
    private readonly TextBox _input = new();
    private readonly TextBlock _hint = new();
    private readonly TextBlock _empty = new();
    private readonly TextBlock _copyBtn = new();
    private readonly Border _sendBtn = new();
    private readonly TextBlock _sendIcon = new();
    private readonly List<Row> _rows = new();

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    public AskWindow(AskChat chat)
    {
        _chat = chat;
        Title = Loc.T("NotchLite · ถาม AI", "NotchLite · Ask AI");
        Width = 620; Height = 560;
        MinWidth = 380; MinHeight = 320;
        Background = Bg;
        Foreground = Brushes.White;
        FontSize = 13.5;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        UseLayoutRounding = true;
        SetResourceReference(FontFamilyProperty, "AppFont");
        AppIcon.Apply(this);

        var root = new Grid { Margin = new Thickness(14, 10, 14, 14) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // ----- หัว -----
        var head = new DockPanel { Margin = new Thickness(2, 0, 2, 8) };
        var btns = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(btns, Dock.Right);
        _copyBtn.Text = Loc.T("คัดลอกคำตอบล่าสุด", "Copy last answer");
        StyleLink(_copyBtn);
        _copyBtn.MouseLeftButtonUp += (_, _) => CopyLast();
        var newBtn = new TextBlock { Text = Loc.T("แชตใหม่", "New chat"), Margin = new Thickness(14, 0, 0, 0) };
        StyleLink(newBtn);
        newBtn.MouseLeftButtonUp += (_, _) => { _chat.NewChat(); _input.Focus(); };
        btns.Children.Add(_copyBtn);
        btns.Children.Add(newBtn);
        head.Children.Add(btns);
        head.Children.Add(new TextBlock
        {
            Text = Loc.T("ถาม AI · ตอบเป็นภาษาไทย", "Ask AI"),
            Foreground = Dim, FontSize = 12, VerticalAlignment = VerticalAlignment.Center,
        });
        Grid.SetRow(head, 0);
        root.Children.Add(head);

        // ----- บทสนทนา -----
        _scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        _scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        _scroll.Content = _list;
        _empty.Text = Loc.T("พิมพ์คำถามด้านล่างแล้วกด Enter\n(Shift+Enter = ขึ้นบรรทัดใหม่)\n\nส่งเฉพาะข้อความที่คุณพิมพ์ ไม่ส่งคลิปบอร์ดหรือหน้าจอ", "Type a question below and press Enter\n(Shift+Enter = new line)\n\nOnly the text you type is sent; never your clipboard or screen");
        _empty.Foreground = Dim;
        _empty.TextAlignment = TextAlignment.Center;
        _empty.TextWrapping = TextWrapping.Wrap;
        _empty.HorizontalAlignment = HorizontalAlignment.Center;
        _empty.VerticalAlignment = VerticalAlignment.Center;
        _empty.IsHitTestVisible = false;
        var mid = new Grid();
        mid.Children.Add(_empty);
        mid.Children.Add(_scroll);
        Grid.SetRow(mid, 1);
        root.Children.Add(mid);

        // ----- ช่องพิมพ์ -----
        var box = new Border { Background = Card, CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 10, 0, 0), Padding = new Thickness(12, 8, 6, 8) };
        var bg = new Grid();
        bg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _input.Background = Brushes.Transparent;
        _input.BorderThickness = new Thickness(0);
        _input.Foreground = Brushes.White;
        _input.CaretBrush = Brushes.White;
        _input.AcceptsReturn = true;
        _input.TextWrapping = TextWrapping.Wrap;
        _input.MaxLength = 4000;
        _input.MinHeight = 22;
        _input.MaxHeight = 120;
        _input.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        _input.VerticalAlignment = VerticalAlignment.Center;
        _input.SetResourceReference(FontFamilyProperty, "AppFont");
        _input.PreviewKeyDown += Input_PreviewKeyDown;
        _input.TextChanged += (_, _) => _hint.Visibility = _input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _hint.Text = Loc.T("ถามอะไรก็ได้", "Ask anything");
        _hint.Foreground = Dim;
        _hint.IsHitTestVisible = false;
        _hint.VerticalAlignment = VerticalAlignment.Center;
        _hint.Margin = new Thickness(2, 0, 0, 0);

        _sendBtn.Width = 32; _sendBtn.Height = 32;
        _sendBtn.CornerRadius = new CornerRadius(10);
        _sendBtn.Background = Accent;
        _sendBtn.Cursor = Cursors.Hand;
        _sendBtn.VerticalAlignment = VerticalAlignment.Bottom;
        _sendBtn.Margin = new Thickness(8, 0, 0, 0);
        _sendIcon.Foreground = Brushes.White;
        _sendIcon.FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        _sendIcon.FontSize = 14;
        _sendIcon.HorizontalAlignment = HorizontalAlignment.Center;
        _sendIcon.VerticalAlignment = VerticalAlignment.Center;
        _sendBtn.Child = _sendIcon;
        _sendBtn.MouseLeftButtonUp += (_, _) => { if (_chat.Busy) _chat.Cancel(); else Submit(); };

        var inputHost = new Grid();
        inputHost.Children.Add(_hint);
        inputHost.Children.Add(_input);
        Grid.SetColumn(inputHost, 0);
        Grid.SetColumn(_sendBtn, 1);
        bg.Children.Add(inputHost);
        bg.Children.Add(_sendBtn);
        box.Child = bg;
        Grid.SetRow(box, 2);
        root.Children.Add(box);

        Content = root;

        _chat.Changed += Render;
        Closed += (_, _) => _chat.Changed -= Render;
        Loaded += (_, _) => { _input.Focus(); Render(); };
        SourceInitialized += (_, _) => DarkTitleBar();
    }

    private void DarkTitleBar()
    {
        try
        {
            var h = new WindowInteropHelper(this).Handle;
            int on = 1;
            if (DwmSetWindowAttribute(h, 20, ref on, sizeof(int)) != 0) DwmSetWindowAttribute(h, 19, ref on, sizeof(int));
        }
        catch { }
    }

    private static void StyleLink(TextBlock t)
    {
        t.Foreground = Dim;
        t.FontSize = 12;
        t.Cursor = Cursors.Hand;
        t.VerticalAlignment = VerticalAlignment.Center;
        t.MouseEnter += (_, _) => t.Foreground = Brushes.White;
        t.MouseLeave += (_, _) => t.Foreground = Dim;
    }

    private void Input_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
        {
            e.Handled = true;
            Submit();
        }
    }

    private void Submit()
    {
        string q = _input.Text.Trim();
        if (q.Length == 0 || _chat.Busy) return;
        if (_chat.Ask(q)) _input.Clear();
    }

    private void CopyLast()
    {
        string text = _chat.LastAnswer();
        if (text.Length == 0) return;
        try { System.Windows.Clipboard.SetDataObject(text, true); }
        catch { return; }
        _copyBtn.Text = Loc.T("คัดลอกแล้ว", "Copied");
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1300) };
        t.Tick += (_, _) => { t.Stop(); _copyBtn.Text = Loc.T("คัดลอกคำตอบล่าสุด", "Copy last answer"); };
        t.Start();
    }

    // ---------- วาดบทสนทนา ----------
    private void Render()
    {
        bool busy = _chat.Busy;
        // เส้นสี่เหลี่ยม (หยุด) / ลูกศรขึ้น (ส่ง) ของฟอนต์ไอคอน Segoe
        _sendIcon.Text = busy ? "\uE71A" : "\uE74A";
        _sendBtn.ToolTip = busy ? Loc.T("หยุด", "Stop") : Loc.T("ส่ง (Enter)", "Send (Enter)");

        var turns = _chat.Turns;
        _empty.Visibility = turns.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _scroll.Visibility = turns.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        _copyBtn.Visibility = turns.Any(t => t.Done) ? Visibility.Visible : Visibility.Collapsed;

        bool same = _rows.Count == turns.Count && _rows.Select(r => r.Turn).SequenceEqual(turns);
        bool nearBottom = _scroll.ScrollableHeight - _scroll.VerticalOffset < 48;
        if (!same)
        {
            _rows.Clear();
            _list.Children.Clear();
            foreach (var t in turns) AddRow(t);
            nearBottom = true;
        }

        for (int i = 0; i < _rows.Count; i++) UpdateRow(_rows[i], isLast: i == _rows.Count - 1);

        if (nearBottom && (busy || !same)) _scroll.ScrollToEnd();
    }

    private void AddRow(AskTurn turn)
    {
        var q = new TextBlock
        {
            Foreground = Dim, FontSize = 12.5, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(2, 12, 2, 4),
        };
        var a = new TextBox
        {
            IsReadOnly = true, IsTabStop = false,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap,
            Padding = new Thickness(0), Margin = new Thickness(2, 0, 2, 4),
            Cursor = Cursors.IBeam, FontSize = 14,
            SelectionBrush = new SolidColorBrush(Color.FromArgb(0x66, 0xD9, 0x77, 0x57)),
        };
        a.SetResourceReference(FontFamilyProperty, "AppFont");
        // กล่องข้อความกินลูกกลิ้งเมาส์ ส่งต่อให้ตัวเลื่อนของหน้าต่าง
        a.PreviewMouseWheel += (_, e) =>
        {
            e.Handled = true;
            _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset - e.Delta);
        };
        _list.Children.Add(q);
        _list.Children.Add(a);
        _rows.Add(new Row(turn, q, a));
    }

    private void UpdateRow(Row r, bool isLast)
    {
        var t = r.Turn;
        string question = Loc.T("คุณ: ", "You: ") + t.Question;
        if (r.Q.Text != question) r.Q.Text = question;

        string ans;
        Brush brush = Brushes.White;
        if (t.Error != null) { ans = t.Error; brush = Err; }
        else
        {
            ans = t.AnswerText;
            if (t.Cancelled) ans = ans.Length > 0 ? ans + Loc.T("\n(หยุดแล้ว)", "\n(stopped)") : Loc.T("(หยุดแล้ว)", "(stopped)");
            else if (ans.Length == 0 && !t.Done)
                ans = isLast && _chat.Status.Length > 0 ? _chat.Status : Loc.T("กำลังคิด…", "Thinking…");
        }
        if (r.A.Text != ans) r.A.Text = ans;
        r.A.Foreground = brush;
        r.A.Opacity = t.Answer.Length == 0 && t.Error == null && !t.Cancelled && !t.Done ? 0.55 : 1;
    }
}

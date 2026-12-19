using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace NotchLite;

internal enum CalcSub { Calc, Unit, Color }

// แท็บ "คำนวณ" (สร้างในโค้ดทั้งหมด): เครื่องคิดเลขจากข้อความ / แปลงหน่วย / สีที่จิ้มไว้
// + ปุ่มจิ้มสี (Ctrl+Alt+C) และแคปจอ (ลากเลือกพื้นที่ -> คลิปบอร์ด + ที่พักไฟล์)
// ตรรกะอยู่ใน CalcModels.cs (ทดสอบแยกได้) ส่วนจับหน้าจออยู่ใน ScreenTools.cs
public partial class MainWindow
{
    private const int CalcHistoryMax = 8;

    private ScreenTools? _screenTools;
    private ColorHistoryStore? _colors;

    private CalcSub _calcSub = CalcSub.Calc;
    private bool _calcBuilt;
    private StackPanel? _calcNav;
    private Grid? _calcBody;
    private ScrollViewer? _calcScroll;
    private TextBlock? _calcStatus;
    private DispatcherTimer? _calcStatusTimer;

    // เครื่องคิดเลข
    private readonly List<(string Expr, string Result)> _calcHist = new();   // Result = ตัวเลขดิบ (คิดต่อได้)
    private string _calcText = "";
    private TextBox? _calcBox;
    private TextBlock? _calcResultTb;
    private WrapPanel? _calcHistPanel;
    private string _calcRaw = "";

    // แปลงหน่วย
    private int _unitCat;
    private int _unitFrom = -1;
    private string _unitText = "1";
    private TextBox? _unitBox;
    private WrapPanel? _unitFromPanel, _unitResults;

    // สี
    private string? _colorCurrent;

    private static readonly string[] UnitDefaultFrom = { "m", "kg", "m²", "L", "°C", "km/h", "MB", "min" };

    // ---------------------------------------------------------------- เริ่มต้น / เลิกใช้

    private void InitCalc()
    {
        try
        {
            _colors = new ColorHistoryStore(AppSettings.DataDir);
            _colorCurrent = _colors.Items.FirstOrDefault();
        }
        catch { }
        try
        {
            _screenTools = new ScreenTools(Dispatcher, this);
            _screenTools.ColorPicked += OnColorPicked;
            _screenTools.ShotTaken += OnShotTaken;
            _screenTools.Failed += msg => { ShowHud(new HudMessage("\uE783", msg, "", "#FF453A", null, 2200)); SetCalcStatus(msg); };
        }
        catch { /* จับหน้าจอเสียก็ไม่ควรทำให้ notch ล่ม */ }
        TabCalc.ToolTip = Loc.T("คำนวณ", "Calc");
    }

    internal bool ColorPickHotkeyBlocked => _screenTools?.HotkeyBlocked ?? false;

    // ---------------------------------------------------------------- โครงหน้า

    private void BuildCalcFrame()
    {
        if (_calcBuilt) return;
        _calcBuilt = true;
        CalcHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        CalcHost.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var top = new Grid { Margin = new Thickness(0, 0, 0, 5) };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _calcNav = new StackPanel { Orientation = Orientation.Horizontal };
        Grid.SetColumn(_calcNav, 0);
        top.Children.Add(_calcNav);

        _calcStatus = new TextBlock
        {
            FontSize = 11, Foreground = Brushes.White, Opacity = 0.7, Margin = new Thickness(10, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetColumn(_calcStatus, 1);
        top.Children.Add(_calcStatus);

        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        var pick = TBtn(Loc.T("จิ้มสี", "Pick colour"), () => _ = _screenTools?.PickColorAsync());
        pick.ToolTip = Loc.T("จิ้มสีจากหน้าจอ (Ctrl + Alt + C)", "Pick a colour from the screen (Ctrl + Alt + C)");
        var shot = TBtn(Loc.T("แคปจอ", "Capture"), () => _ = _screenTools?.ScreenshotAsync());
        shot.ToolTip = Loc.T("ลากเลือกพื้นที่ -> คัดลอกเข้าคลิปบอร์ด + วางที่ที่พักไฟล์", "Drag an area -> copied to the clipboard and added to the shelf");
        shot.Margin = new Thickness(0);
        actions.Children.Add(pick);
        actions.Children.Add(shot);
        Grid.SetColumn(actions, 2);
        top.Children.Add(actions);

        Grid.SetRow(top, 0);
        CalcHost.Children.Add(top);

        _calcBody = new Grid { ClipToBounds = true };
        Grid.SetRow(_calcBody, 1);
        CalcHost.Children.Add(_calcBody);
    }

    private static string CalcSubLabel(CalcSub s) => s switch
    {
        CalcSub.Calc => Loc.T("คิดเลข", "Calculator"),
        CalcSub.Unit => Loc.T("แปลงหน่วย", "Units"),
        _ => Loc.T("สี", "Colour"),
    };

    private void RenderCalcNav()
    {
        if (_calcNav == null) return;
        _calcNav.Children.Clear();
        foreach (CalcSub s in Enum.GetValues(typeof(CalcSub)))
        {
            bool on = s == _calcSub;
            var tb = new TextBlock
            {
                FontSize = 11, Foreground = Brushes.White, Opacity = on ? 1 : 0.6,
                FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal, Text = CalcSubLabel(s),
            };
            var chip = new Border
            {
                Child = tb, CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 2, 0),
                Cursor = Cursors.Hand,
                Background = on ? (S.AccentOnNotch ? _tabOnAccent : TabOnBrush) : Brushes.Transparent,
            };
            if (!on)
            {
                chip.MouseEnter += (_, _) => chip.Background = TabHoverBrush;
                chip.MouseLeave += (_, _) => chip.Background = Brushes.Transparent;
            }
            var sub = s;
            chip.MouseLeftButtonUp += (_, e) => { e.Handled = true; SwitchCalcSub(sub); };
            _calcNav.Children.Add(chip);
        }
    }

    private void SwitchCalcSub(CalcSub s)
    {
        if (s == _calcSub) return;
        if (_typing) EndTyping(restoreFocus: true);
        _calcSub = s;
        RenderCalc();
        _calcBody?.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150 * Spd)));
    }

    private void OnCalcTabShown() => RenderCalc();

    private void RenderCalc()
    {
        try
        {
            BuildCalcFrame();
            RenderCalcNav();
            _calcBody!.Children.Clear();
            _calcScroll = null;
            _calcBox = null;
            _calcResultTb = null;
            _calcHistPanel = null;
            _unitBox = null;
            _unitFromPanel = null;
            _unitResults = null;

            switch (_calcSub)
            {
                case CalcSub.Calc: BuildCalcPage(_calcBody); break;
                case CalcSub.Unit: BuildUnitPage(_calcBody); break;
                default: BuildColorPage(_calcBody); break;
            }
        }
        catch (Exception ex)
        {
            try
            {
                _calcBody?.Children.Clear();
                _calcBody?.Children.Add(new TextBlock
                {
                    Text = Loc.T("หน้านี้เปิดไม่ได้: ", "This page failed: ") + ex.GetType().Name,
                    Foreground = Brushes.White, Opacity = 0.6, FontSize = 12,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                });
            }
            catch { }
        }
    }

    // ---------------------------------------------------------------- ตัวช่วย

    private ScrollViewer NewCalcScroll(UIElement content)
    {
        var sv = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = content, Background = Brushes.Transparent,
        };
        _calcScroll = sv;
        return sv;
    }

    private Border CalcChip(string text, bool on, Action click, string? tip = null, double size = 11.5, Action? rightClick = null)
    {
        var tb = new TextBlock
        {
            Text = text, FontSize = size, Foreground = Brushes.White, Opacity = on ? 1 : 0.85,
            FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal,
        };
        var onBg = S.AccentOnNotch ? _tabOnAccent : TabOnBrush;
        var chip = new Border
        {
            Child = tb, CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 2.5, 8, 2.5), Margin = new Thickness(0, 0, 4, 4),
            Cursor = Cursors.Hand, Background = on ? onBg : ToolsBtnBg,
        };
        if (tip != null) chip.ToolTip = tip;
        chip.MouseEnter += (_, _) => chip.Background = on ? onBg : ToolsBtnHover;
        chip.MouseLeave += (_, _) => chip.Background = on ? onBg : ToolsBtnBg;
        chip.MouseLeftButtonUp += (_, e) => { e.Handled = true; try { click(); } catch { } };
        if (rightClick != null)
            chip.MouseRightButtonUp += (_, e) => { e.Handled = true; try { rightClick(); } catch { } };
        return chip;
    }

    private void SetCalcStatus(string text)
    {
        if (_calcStatus == null) return;
        _calcStatus.Text = text;
        _calcStatusTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.2) };
        _calcStatusTimer.Tick -= CalcStatusTick;
        _calcStatusTimer.Tick += CalcStatusTick;
        _calcStatusTimer.Stop();
        _calcStatusTimer.Start();
    }

    private void CalcStatusTick(object? s, EventArgs e)
    {
        _calcStatusTimer?.Stop();
        if (_calcStatus != null) _calcStatus.Text = "";
    }

    private bool CalcCopy(string text, string label)
    {
        bool ok = false;
        for (int i = 0; i < 3 && !ok; i++)
        {
            try { Clipboard.SetDataObject(text, true); ok = true; }
            catch { System.Threading.Thread.Sleep(60); }
        }
        SetCalcStatus(ok ? Loc.T($"คัดลอก {label} แล้ว", $"Copied {label}") : Loc.T("คัดลอกไม่สำเร็จ", "Copy failed"));
        return ok;
    }

    private static TextBlock CalcHint(string text) => new()
    {
        Text = text, FontSize = 11.5, Foreground = Brushes.White, Opacity = 0.5, TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(2, 4, 2, 0),
    };

    // ---------------------------------------------------------------- เครื่องคิดเลข

    private void BuildCalcPage(Grid host)
    {
        var col = new StackPanel();

        var resultRow = new Grid { Margin = new Thickness(0, 6, 0, 4), MinHeight = 34 };
        resultRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        resultRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _calcResultTb = new TextBlock
        {
            FontSize = 26, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 8, 0),
        };
        Grid.SetColumn(_calcResultTb, 0);
        resultRow.Children.Add(_calcResultTb);

        var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        btns.Children.Add(TBtn(Loc.T("คัดลอก", "Copy"), () =>
        {
            if (_calcRaw.Length > 0) CalcCopy(_calcRaw, _calcRaw);
        }));
        var clear = TBtn(Loc.T("ล้าง", "Clear"), () =>
        {
            if (_calcBox != null) { _calcBox.Clear(); BeginTyping(_calcBox); }
        });
        clear.Margin = new Thickness(0);
        btns.Children.Add(clear);
        Grid.SetColumn(btns, 1);
        resultRow.Children.Add(btns);

        _calcHistPanel = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };

        var input = BuildToolsInput(
            Loc.T("พิมพ์สมการ เช่น 120*7% + sqrt(81)   (sin/cos ใช้องศา)", "Type e.g. 120*7% + sqrt(81)   (sin/cos in degrees)"),
            CalcCommit, _ => UpdateCalcLive(), out var box, ExprEval.MaxLength);
        _calcBox = box;

        col.Children.Add(input);
        col.Children.Add(resultRow);
        col.Children.Add(_calcHistPanel);
        host.Children.Add(NewCalcScroll(col));

        RefreshCalcHistory();
        box.Text = _calcText;
        UpdateCalcLive();
    }

    private void UpdateCalcLive()
    {
        if (_calcBox == null || _calcResultTb == null) return;
        _calcText = _calcBox.Text;
        if (ExprEval.TryEval(_calcText, out double v, out _))
        {
            _calcRaw = ExprEval.Format(v);
            ShowCalcResult("= " + ExprEval.Format(v, group: true), false);
        }
        else
        {
            _calcRaw = "";
            ShowCalcResult("", false);
        }
    }

    private void ShowCalcResult(string text, bool error)
    {
        if (_calcResultTb == null) return;
        _calcResultTb.Text = text;
        _calcResultTb.FontSize = error ? 13 : 26;
        _calcResultTb.Foreground = error ? BrushFromHex("#FF9F0A") : Brushes.White;
    }

    /// <summary>Enter: บันทึกลงประวัติ แล้วเอาผลมาเป็นนิพจน์ต่อ (คิดต่อได้เลย)</summary>
    private bool CalcCommit(string text)
    {
        if (!ExprEval.TryEval(text, out double v, out string err))
        {
            ShowCalcResult(err, true);
            return false;
        }
        string raw = ExprEval.Format(v);
        string expr = text.Trim();
        if (_calcHist.Count == 0 || _calcHist[0].Expr != expr || _calcHist[0].Result != raw)
        {
            _calcHist.Insert(0, (expr, raw));
            if (_calcHist.Count > CalcHistoryMax) _calcHist.RemoveRange(CalcHistoryMax, _calcHist.Count - CalcHistoryMax);
        }
        RefreshCalcHistory();
        if (_calcBox != null)
        {
            _calcBox.Text = raw;
            _calcBox.CaretIndex = _calcBox.Text.Length;
        }
        return false;
    }

    private void RefreshCalcHistory()
    {
        if (_calcHistPanel == null) return;
        _calcHistPanel.Children.Clear();
        if (_calcHist.Count == 0)
        {
            _calcHistPanel.Children.Add(CalcHint(Loc.T(
                "กด Enter เพื่อเก็บเข้าประวัติ แล้วคิดต่อจากผลเดิมได้เลย  •  + - * / ^ % วงเล็บ  •  sqrt abs sin cos tan ln log round  •  pi e",
                "Press Enter to keep it in history and carry on from the result  •  + - * / ^ % ( )  •  sqrt abs sin cos tan ln log round  •  pi e")));
            return;
        }
        foreach (var (expr, res) in _calcHist)
        {
            string shown = expr.Length > 26 ? expr.Substring(0, 25) + "…" : expr;
            string r = res, e = expr;
            var chip = CalcChip($"{shown} = {r}", false,
                () =>
                {
                    if (_calcBox == null) return;
                    _calcBox.Text = r;
                    _calcBox.CaretIndex = _calcBox.Text.Length;
                    BeginTyping(_calcBox);
                },
                Loc.T("คลิก = เอาผลไปคิดต่อ  คลิกขวา = คัดลอกผล\n", "Click = continue from the result  Right-click = copy\n") + e,
                11, () => CalcCopy(r, r));
            _calcHistPanel.Children.Add(chip);
        }
        _calcHistPanel.Children.Add(CalcChip(Loc.T("ล้างประวัติ", "Clear history"), false, () => { _calcHist.Clear(); RefreshCalcHistory(); }, null, 10.5));
    }

    // ---------------------------------------------------------------- แปลงหน่วย

    private void BuildUnitPage(Grid host)
    {
        var cats = UnitConv.Categories;
        _unitCat = Math.Clamp(_unitCat, 0, cats.Length - 1);
        if (_unitFrom < 0 || _unitFrom >= cats[_unitCat].Units.Length) _unitFrom = DefaultUnitIndex(_unitCat);

        var col = new StackPanel();

        var catPanel = new WrapPanel();
        for (int i = 0; i < cats.Length; i++)
        {
            int idx = i;
            catPanel.Children.Add(CalcChip(cats[i].Name(Loc.IsThai), i == _unitCat, () =>
            {
                if (idx == _unitCat) return;
                if (_typing) EndTyping(restoreFocus: true);
                _unitCat = idx;
                _unitFrom = DefaultUnitIndex(idx);
                RenderCalc();
            }, null, 11));
        }
        col.Children.Add(catPanel);

        var row = new Grid { Margin = new Thickness(0, 0, 0, 4) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(112) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var input = BuildToolsInput(Loc.T("ค่า", "Value"), _ => false, _ => UpdateUnitResults(), out var box, 40);
        _unitBox = box;
        input.VerticalAlignment = VerticalAlignment.Top;
        Grid.SetColumn(input, 0);
        row.Children.Add(input);

        _unitFromPanel = new WrapPanel { Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(_unitFromPanel, 1);
        row.Children.Add(_unitFromPanel);
        col.Children.Add(row);

        _unitResults = new WrapPanel();
        col.Children.Add(_unitResults);

        host.Children.Add(NewCalcScroll(col));

        RebuildUnitFromChips();
        box.Text = _unitText;
        UpdateUnitResults();
    }

    private static int DefaultUnitIndex(int cat)
    {
        var units = UnitConv.Categories[cat].Units;
        string want = cat < UnitDefaultFrom.Length ? UnitDefaultFrom[cat] : "";
        int i = Array.FindIndex(units, u => u.Sym == want);
        return i >= 0 ? i : 0;
    }

    private void RebuildUnitFromChips()
    {
        if (_unitFromPanel == null) return;
        _unitFromPanel.Children.Clear();
        var cat = UnitConv.Categories[_unitCat];
        for (int i = 0; i < cat.Units.Length; i++)
        {
            int idx = i;
            var u = cat.Units[i];
            _unitFromPanel.Children.Add(CalcChip(u.Sym, i == _unitFrom, () =>
            {
                _unitFrom = idx;
                RebuildUnitFromChips();
                UpdateUnitResults();
            }, Loc.IsThai ? u.Th : u.En, 11));
        }
    }

    private void UpdateUnitResults()
    {
        if (_unitBox == null || _unitResults == null) return;
        _unitText = _unitBox.Text;
        _unitResults.Children.Clear();

        var cat = UnitConv.Categories[_unitCat];
        if (!ExprEval.TryEval(_unitText, out double v, out _))
        {
            _unitResults.Children.Add(CalcHint(Loc.T("ใส่ตัวเลข (หรือสมการสั้น ๆ) แล้วเลือกหน่วยต้นทางด้านบน ผลจะขึ้นทุกหน่วยให้เลย  คลิกที่ผล = คัดลอก",
                "Type a number (or a short expression) and pick the source unit above - every unit shows up  Click a result = copy")));
            return;
        }
        for (int j = 0; j < cat.Units.Length; j++)
        {
            if (j == _unitFrom) continue;
            var u = cat.Units[j];
            double r = UnitConv.Convert(cat, _unitFrom, j, v);
            string raw = ExprEval.Format(r), shown = ExprEval.Format(r, group: true);

            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new TextBlock { Text = shown, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White });
            sp.Children.Add(new TextBlock { Text = u.Sym, FontSize = 10.5, Foreground = Brushes.White, Opacity = 0.6, Margin = new Thickness(4, 1.5, 0, 0) });
            var chip = new Border
            {
                Child = sp, CornerRadius = new CornerRadius(8), Padding = new Thickness(9, 3.5, 9, 3.5), Margin = new Thickness(0, 0, 4, 4),
                MinWidth = 92, Cursor = Cursors.Hand, Background = ToolsBtnBg,
                ToolTip = (Loc.IsThai ? u.Th : u.En) + Loc.T("  (คลิก = คัดลอก)", "  (click = copy)"),
            };
            chip.MouseEnter += (_, _) => chip.Background = ToolsBtnHover;
            chip.MouseLeave += (_, _) => chip.Background = ToolsBtnBg;
            string sym = u.Sym;
            chip.MouseLeftButtonUp += (_, e) => { e.Handled = true; CalcCopy(raw, raw + " " + sym); };
            _unitResults.Children.Add(chip);
        }
    }

    // ---------------------------------------------------------------- สี

    private void BuildColorPage(Grid host)
    {
        var items = _colors?.Items ?? new List<string>();
        if (_colorCurrent == null || !items.Contains(_colorCurrent)) _colorCurrent = items.FirstOrDefault();

        if (_colorCurrent == null)
        {
            host.Children.Add(new TextBlock
            {
                Text = Loc.T(
                    "ยังไม่มีสีที่จิ้มไว้\nกดปุ่ม \"จิ้มสี\" ด้านบน (หรือ Ctrl + Alt + C จากที่ไหนก็ได้) แล้วคลิกสีบนหน้าจอ\nระบบจะคัดลอกรหัส HEX ให้ทันที และเก็บไว้ในประวัติ 10 สีล่าสุด",
                    "No colours yet\nPress \"Pick colour\" above (or Ctrl + Alt + C from anywhere) and click a colour on screen\nIts HEX code is copied right away and kept in your last 10 colours"),
                FontSize = 12, Foreground = Brushes.White, Opacity = 0.55, TextAlignment = TextAlignment.Center, LineHeight = 20,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(20, 0, 20, 0),
            });
            return;
        }

        ColorMath.TryParseHex(_colorCurrent, out byte r, out byte g, out byte b);
        var g1 = new Grid { Margin = new Thickness(2, 6, 0, 0) };
        g1.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        var sw = new Border
        {
            Width = 76, Height = 76, CornerRadius = new CornerRadius(16), Background = new SolidColorBrush(Color.FromRgb(r, g, b)),
            BorderBrush = BrushFromHex("#55FFFFFF"), BorderThickness = new Thickness(1), Cursor = Cursors.Hand,
            ToolTip = Loc.T("คลิก = คัดลอก HEX", "Click = copy HEX"),
        };
        string hex = _colorCurrent;
        sw.MouseLeftButtonUp += (_, e) => { e.Handled = true; CalcCopy(hex, hex); };
        left.Children.Add(sw);

        var texts = new StackPanel { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(ColorTextRow(hex, 16, true));
        texts.Children.Add(ColorTextRow(ColorText.Rgb(r, g, b), 12, false));
        texts.Children.Add(ColorTextRow(ColorText.Hsl(r, g, b), 12, false));
        left.Children.Add(texts);
        Grid.SetColumn(left, 0);
        g1.Children.Add(left);

        var right = new StackPanel { Margin = new Thickness(18, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        var wrap = new WrapPanel { Width = 5 * 34 };
        foreach (var h in items)
        {
            string hh = h;
            ColorMath.TryParseHex(h, out byte hr, out byte hg, out byte hb);
            bool sel = h == _colorCurrent;
            var dot = new Border
            {
                Width = 28, Height = 28, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 6, 6), Cursor = Cursors.Hand,
                Background = new SolidColorBrush(Color.FromRgb(hr, hg, hb)),
                BorderBrush = sel ? Brushes.White : BrushFromHex("#44FFFFFF"), BorderThickness = new Thickness(sel ? 2 : 1),
                ToolTip = h + Loc.T("\nคลิก = เลือก+คัดลอก  คลิกขวา = เอาออก", "\nClick = select + copy  Right-click = remove"),
            };
            dot.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                _colorCurrent = hh;
                CalcCopy(hh, hh);
                RenderCalc();
            };
            dot.MouseRightButtonUp += (_, e) =>
            {
                e.Handled = true;
                _colors?.Remove(hh);
                if (_colorCurrent == hh) _colorCurrent = _colors?.Items.FirstOrDefault();
                RenderCalc();
            };
            wrap.Children.Add(dot);
        }
        right.Children.Add(new TextBlock
        {
            Text = Loc.T($"ประวัติ {items.Count}/{ColorHistoryStore.Max}", $"History {items.Count}/{ColorHistoryStore.Max}"),
            FontSize = 10.5, Foreground = Brushes.White, Opacity = 0.5, Margin = new Thickness(0, 0, 0, 5),
        });
        right.Children.Add(wrap);
        right.Children.Add(CalcChip(Loc.T("ล้างประวัติ", "Clear history"), false, () =>
        {
            _colors?.Clear();
            _colorCurrent = null;
            RenderCalc();
        }, null, 10.5));
        Grid.SetColumn(right, 1);
        g1.Children.Add(right);

        host.Children.Add(g1);
    }

    private Border ColorTextRow(string text, double size, bool bold)
    {
        var tb = new TextBlock
        {
            Text = text, FontSize = size, Foreground = Brushes.White, Opacity = bold ? 1 : 0.8,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        };
        var row = new Border
        {
            Child = tb, CornerRadius = new CornerRadius(6), Padding = new Thickness(6, 1.5, 8, 1.5), Cursor = Cursors.Hand,
            Background = Brushes.Transparent, ToolTip = Loc.T("คลิก = คัดลอก", "Click = copy"),
        };
        row.MouseEnter += (_, _) => row.Background = TabHoverBrush;
        row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
        row.MouseLeftButtonUp += (_, e) => { e.Handled = true; CalcCopy(text, text); };
        return row;
    }

    // ---------------------------------------------------------------- ผลจากจิ้มสี / แคปจอ

    private void OnColorPicked(string hex)
    {
        try
        {
            var h = _colors?.Add(hex) ?? ColorText.NormalizeHex(hex);
            if (h == null) return;
            _colorCurrent = h;

            // หน้าสีต้องอัปเดตเสมอ (ไม่ว่า notch จะขยายหรือหุบอยู่ตอนจิ้มเสร็จ) ไม่งั้นต้องสลับหน้าไปมาถึงจะเห็นสีใหม่
            bool calcOn = ActiveTabs().Contains(Tab.Calc);
            if (calcOn)
            {
                if (_typing) EndTyping(restoreFocus: false);
                _calcSub = CalcSub.Color;
                if (_tab == Tab.Calc) RenderCalc();
                else if (_expanded) SetTab(Tab.Calc);   // ขยายอยู่ที่หน้าอื่น (HUD ไม่โผล่ตอนขยาย): พาไปดูสีเลย
            }

            // คัดลอกเข้าคลิปบอร์ดช้าได้ (ตัวจัดการคลิปบอร์ดอื่นอาจล็อกอยู่) เลยทำหลังจอวาดเสร็จ ไม่ให้ค้างตอนคลิก
            Dispatcher.BeginInvoke(new Action(() =>
            {
                bool copied = CalcCopySilent(h);
                ShowHudWhenCollapsed(new HudMessage("\uE790", Loc.T("คัดลอกสีแล้ว", "Colour copied"), h, null, null, 2400, h));
                if (calcOn) SetCalcStatus(copied ? Loc.T($"คัดลอก {h} แล้ว", $"Copied {h}") : Loc.T("คัดลอกไม่สำเร็จ", "Copy failed"));
            }), DispatcherPriority.Background);
        }
        catch { }
    }

    private DispatcherTimer? _hudWaitTimer;

    /// <summary>HUD ไม่โผล่ตอน notch ขยายอยู่หรือถูกซ่อน ถ้ากดจากปุ่มในแท็บ (notch ยังขยาย) ให้รอจนย่อ/กลับมาโชว์แล้วค่อยโชว์ (รอไม่เกิน 4 วินาที)</summary>
    private void ShowHudWhenCollapsed(HudMessage m)
    {
        if (!_expanded && Visibility == Visibility.Visible) { ShowHud(m); return; }
        _hudWaitTimer?.Stop();
        int tries = 0;
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        t.Tick += (_, _) =>
        {
            tries++;
            if (!_expanded && Visibility == Visibility.Visible) { t.Stop(); ShowHud(m); }
            else if (tries > 11) t.Stop();
        };
        _hudWaitTimer = t;
        t.Start();
    }

    private static bool CalcCopySilent(string text)
    {
        for (int i = 0; i < 3; i++)
        {
            try { Clipboard.SetDataObject(text, true); return true; }
            catch { System.Threading.Thread.Sleep(60); }
        }
        return false;
    }

    private void OnShotTaken(string path)
    {
        try
        {
            _shelf.Add(new[] { path });
            if (_tab == Tab.Files) RebuildShelf(); else UpdateShelfHeader();
            ShowHudWhenCollapsed(new HudMessage("\uE722", Loc.T("แคปจอแล้ว", "Captured"), Loc.T("คลิปบอร์ด + ที่พัก", "Clipboard + shelf"), "#34C759", null, 2400));
            if (_tab == Tab.Calc) SetCalcStatus(Loc.T("แคปแล้ว: คลิปบอร์ด + ที่พักไฟล์", "Captured: clipboard + shelf"));
        }
        catch { }
    }
}

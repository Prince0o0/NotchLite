using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace NotchLite;

/// <summary>
/// หน้าต่างเต็มจอหนึ่งจอ แสดงภาพหน้าจอที่จับไว้ให้ผู้ใช้ลากกรอบเลือกพื้นที่
/// ผลลัพธ์เป็นสี่เหลี่ยมในหน่วยพิกเซลของภาพที่จับ (null = ยกเลิก)
/// โหมดจิ้มสี (pickColor): ไม่ต้องลาก มีแว่นขยายตามเมาส์ คลิกครั้งเดียวได้สี่เหลี่ยม 1x1 พิกเซลตรงจุดที่คลิก
/// </summary>
internal sealed class OcrOverlayWindow : Window
{
    private readonly TaskCompletionSource<System.Drawing.Rectangle?> _tcs =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly System.Drawing.Rectangle _bounds;
    private readonly int _pxW, _pxH;
    private readonly Image _img;
    private readonly Path _dim;
    private readonly Rectangle _frame;
    private readonly Border _tag;
    private readonly TextBlock _tagText;
    private readonly Border _hint;
    private readonly DispatcherTimer _timeout;
    private readonly BitmapSource _shot;
    private readonly bool _pick;
    private readonly Canvas _canvas;
    private Border? _loupe;
    private Image? _loupeImg;
    private Rectangle? _loupeCell;
    private Rectangle? _loupeSwatch;
    private TextBlock? _loupeText;

    private Point _a;
    private bool _drag, _finished, _pickDown;

    public Task<System.Drawing.Rectangle?> Result => _tcs.Task;

    public OcrOverlayWindow(BitmapSource shot, System.Drawing.Rectangle bounds, bool pickColor = false, string? hint = null)
    {
        _shot = shot;
        _pick = pickColor;
        _bounds = bounds;
        _pxW = shot.PixelWidth;
        _pxH = shot.PixelHeight;

        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Brushes.Black;
        Cursor = Cursors.Cross;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = bounds.Left; Top = bounds.Top; Width = bounds.Width; Height = bounds.Height;

        var root = new Grid();
        _img = new Image { Source = shot, Stretch = Stretch.Fill, SnapsToDevicePixels = true };
        root.Children.Add(_img);

        var canvas = new Canvas { IsHitTestVisible = false };
        _dim = new Path { Fill = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)), IsHitTestVisible = false };
        _frame = new Rectangle
        {
            Stroke = Brushes.White, StrokeThickness = 1.5, Fill = Brushes.Transparent,
            Visibility = Visibility.Collapsed, IsHitTestVisible = false,
        };
        _tagText = new TextBlock { Foreground = Brushes.White, FontSize = 12 };
        _tag = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xCC, 0, 0, 0)), CornerRadius = new CornerRadius(6),
            Padding = new Thickness(7, 2, 7, 2), Child = _tagText, Visibility = Visibility.Collapsed,
        };
        canvas.Children.Add(_dim);
        canvas.Children.Add(_frame);
        canvas.Children.Add(_tag);
        _canvas = canvas;
        if (_pick) { _dim.Visibility = Visibility.Collapsed; BuildLoupe(); }
        root.Children.Add(canvas);

        _hint = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xD0, 0, 0, 0)), CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16, 8, 16, 8), Margin = new Thickness(0, 28, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false,
            Child = new TextBlock
            {
                Text = hint ?? (_pick
                    ? Loc.T("คลิกที่สีที่ต้องการ    Esc หรือคลิกขวา = ยกเลิก", "Click the colour you want    Esc or right-click = cancel")
                    : "ลากเลือกพื้นที่ที่จะอ่านข้อความ    Esc หรือคลิกขวา = ยกเลิก"),
                Foreground = Brushes.White, FontSize = 14,
            },
        };
        root.Children.Add(_hint);
        Content = root;

        SizeChanged += (_, _) => UpdateSelection(null);
        Loaded += (_, _) => { PlaceExactly(); Activate(); Focus(); };

        _timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(90) };
        _timeout.Tick += (_, _) => Finish(null);
        _timeout.Start();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        PlaceExactly();
    }

    /// <summary>วางหน้าต่างทับจอที่เลือกพอดีเป๊ะเป็นพิกเซล (ไม่ผ่านการแปลง DPI ของ WPF)</summary>
    private void PlaceExactly()
    {
        var h = new WindowInteropHelper(this).Handle;
        if (h == IntPtr.Zero) return;
        SetWindowPos(h, new IntPtr(-1), _bounds.X, _bounds.Y, _bounds.Width, _bounds.Height, 0x0040 /* SHOWWINDOW */);
    }

    // ---------- เมาส์ / คีย์บอร์ด ----------

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (_pick)
        {
            _pickDown = true;
            CaptureMouse();
            UpdateLoupe(e.GetPosition(this));
            return;
        }
        _a = e.GetPosition(this);
        _drag = true;
        _hint.Visibility = Visibility.Collapsed;
        CaptureMouse();
        UpdateSelection(_a);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_pick) { UpdateLoupe(e.GetPosition(this)); return; }
        if (_drag) UpdateSelection(e.GetPosition(this));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_pick)
        {
            if (!_pickDown) return;
            _pickDown = false;
            ReleaseMouseCapture();
            var (cx, cy) = ToPixel(e.GetPosition(this));
            Finish(new System.Drawing.Rectangle(cx, cy, 1, 1));
            return;
        }
        if (!_drag) return;
        _drag = false;
        ReleaseMouseCapture();

        var r = Normalize(_a, e.GetPosition(this));
        double sx = _pxW / Math.Max(1.0, _img.ActualWidth);
        double sy = _pxH / Math.Max(1.0, _img.ActualHeight);
        var px = new System.Drawing.Rectangle(
            (int)Math.Round(r.X * sx), (int)Math.Round(r.Y * sy),
            (int)Math.Round(r.Width * sx), (int)Math.Round(r.Height * sy));
        px.Intersect(new System.Drawing.Rectangle(0, 0, _pxW, _pxH));

        // เล็กเกินไป (คลิกเฉย ๆ) = ให้ลากใหม่
        if (px.Width < 8 || px.Height < 8)
        {
            _hint.Visibility = Visibility.Visible;
            _frame.Visibility = Visibility.Collapsed;
            _tag.Visibility = Visibility.Collapsed;
            UpdateSelection(null);
            return;
        }
        Finish(px);
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonUp(e);
        Finish(null);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape) Finish(null);
    }

    protected override void OnClosed(EventArgs e)
    {
        _timeout.Stop();
        _tcs.TrySetResult(null);
        base.OnClosed(e);
    }

    private void Finish(System.Drawing.Rectangle? r)
    {
        if (_finished) return;
        _finished = true;
        _timeout.Stop();
        try { Visibility = Visibility.Hidden; } catch { }   // หายจากจอทันที (การปิดหน้าต่างจริงรอทีหลัง ไม่ให้รู้สึกค้าง)
        _tcs.TrySetResult(r);
        Dispatcher.BeginInvoke(new Action(() => { try { Close(); } catch { } }), DispatcherPriority.Background);
    }

    // ---------- โหมดจิ้มสี: แว่นขยาย ----------

    private const int LoupeCells = 11, LoupeZoom = 10;

    private (int X, int Y) ToPixel(Point p)
    {
        double sx = _pxW / Math.Max(1.0, _img.ActualWidth);
        double sy = _pxH / Math.Max(1.0, _img.ActualHeight);
        return (Math.Clamp((int)Math.Floor(p.X * sx), 0, _pxW - 1), Math.Clamp((int)Math.Floor(p.Y * sy), 0, _pxH - 1));
    }

    private void BuildLoupe()
    {
        _loupeImg = new Image { Width = LoupeCells * LoupeZoom, Height = LoupeCells * LoupeZoom, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(_loupeImg, BitmapScalingMode.NearestNeighbor);
        _loupeCell = new Rectangle
        {
            Width = LoupeZoom, Height = LoupeZoom, Stroke = Brushes.White, StrokeThickness = 1.5, Fill = Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        };
        var glass = new Grid { Width = LoupeCells * LoupeZoom, Height = LoupeCells * LoupeZoom, ClipToBounds = true };
        glass.Children.Add(_loupeImg);
        glass.Children.Add(_loupeCell);

        _loupeSwatch = new Rectangle { Width = 14, Height = 14, RadiusX = 4, RadiusY = 4, Stroke = Brushes.White, StrokeThickness = 1, Fill = Brushes.Black };
        _loupeText = new TextBlock { Foreground = Brushes.White, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
        row.Children.Add(_loupeSwatch);
        row.Children.Add(_loupeText);

        var col = new StackPanel();
        col.Children.Add(new Border { Child = glass, CornerRadius = new CornerRadius(6), ClipToBounds = true, BorderBrush = Brushes.White, BorderThickness = new Thickness(1) });
        col.Children.Add(row);

        _loupe = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xE6, 0, 0, 0)), CornerRadius = new CornerRadius(10),
            Padding = new Thickness(7), Child = col, Visibility = Visibility.Collapsed, IsHitTestVisible = false,
        };
        _canvas.Children.Add(_loupe);
    }

    private void UpdateLoupe(Point p)
    {
        if (_loupe == null || _loupeImg == null || _loupeCell == null || _loupeSwatch == null || _loupeText == null) return;
        _hint.Visibility = Visibility.Collapsed;

        var (px, py) = ToPixel(p);
        int x0 = Math.Clamp(px - LoupeCells / 2, 0, Math.Max(0, _pxW - LoupeCells));
        int y0 = Math.Clamp(py - LoupeCells / 2, 0, Math.Max(0, _pxH - LoupeCells));
        int w = Math.Min(LoupeCells, _pxW), h = Math.Min(LoupeCells, _pxH);
        try { _loupeImg.Source = new CroppedBitmap(_shot, new Int32Rect(x0, y0, w, h)); } catch { }
        _loupeCell.Margin = new Thickness((px - x0) * LoupeZoom, (py - y0) * LoupeZoom, 0, 0);

        var buf = new byte[4];
        try { _shot.CopyPixels(new Int32Rect(px, py, 1, 1), buf, 4, 0); } catch { }
        byte b = buf[0], g = buf[1], r = buf[2];   // Bgr32
        _loupeSwatch.Fill = new SolidColorBrush(Color.FromRgb(r, g, b));
        _loupeText.Text = ColorMath.ToHex(r, g, b);

        _loupe.Visibility = Visibility.Visible;
        _loupe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double lw = _loupe.DesiredSize.Width, lh = _loupe.DesiredSize.Height;
        double lx = p.X + 22, ly = p.Y + 22;
        if (lx + lw > ActualWidth) lx = p.X - 22 - lw;
        if (ly + lh > ActualHeight) ly = p.Y - 22 - lh;
        Canvas.SetLeft(_loupe, Math.Max(0, lx));
        Canvas.SetTop(_loupe, Math.Max(0, ly));
    }

    // ---------- วาด ----------

    private static Rect Normalize(Point a, Point b) =>
        new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    private void UpdateSelection(Point? current)
    {
        var full = new Rect(0, 0, Math.Max(1, ActualWidth), Math.Max(1, ActualHeight));

        if (current == null && !_drag)
        {
            _dim.Data = new RectangleGeometry(full);
            return;
        }

        var r = Normalize(_a, current ?? _a);
        r.Intersect(full);
        if (r.IsEmpty) r = new Rect(0, 0, 0, 0);

        _dim.Data = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(full), new RectangleGeometry(r));

        _frame.Visibility = Visibility.Visible;
        _frame.Width = r.Width;
        _frame.Height = r.Height;
        Canvas.SetLeft(_frame, r.X);
        Canvas.SetTop(_frame, r.Y);

        double sx = _pxW / Math.Max(1.0, _img.ActualWidth);
        double sy = _pxH / Math.Max(1.0, _img.ActualHeight);
        _tagText.Text = $"{Math.Round(r.Width * sx)} × {Math.Round(r.Height * sy)}";
        _tag.Visibility = Visibility.Visible;
        _tag.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double ty = r.Bottom + 6;
        if (ty + _tag.DesiredSize.Height > full.Height) ty = Math.Max(0, r.Top - _tag.DesiredSize.Height - 6);
        Canvas.SetLeft(_tag, Math.Clamp(r.X, 0, Math.Max(0, full.Width - _tag.DesiredSize.Width)));
        Canvas.SetTop(_tag, ty);
    }

    // ---------- จับภาพหน้าจอ ----------

    /// <summary>จับภาพหนึ่งจอ (พิกัดพิกเซลของระบบ)</summary>
    public static System.Drawing.Bitmap Capture(System.Drawing.Rectangle bounds)
    {
        var bmp = new System.Drawing.Bitmap(bounds.Width, bounds.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        using var g = System.Drawing.Graphics.FromImage(bmp);
        g.CopyFromScreen(bounds.Location, System.Drawing.Point.Empty, bounds.Size, System.Drawing.CopyPixelOperation.SourceCopy);
        return bmp;
    }

    public static BitmapSource ToBitmapSource(System.Drawing.Bitmap bmp)
    {
        var rect = new System.Drawing.Rectangle(0, 0, bmp.Width, bmp.Height);
        var data = bmp.LockBits(rect, System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        try
        {
            var src = BitmapSource.Create(bmp.Width, bmp.Height, 96, 96, PixelFormats.Bgr32, null,
                data.Scan0, data.Stride * bmp.Height, data.Stride);
            src.Freeze();
            return src;
        }
        finally { bmp.UnlockBits(data); }
    }

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);
}

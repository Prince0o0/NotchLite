using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace NotchLite;

/// <summary>ไอคอนสภาพอากาศวาดเองด้วยเส้นและรูปทรง (วิวบ็อกซ์ 32×32) ไม่พึ่งฟอนต์หรือไฟล์ภาพ</summary>
internal static class WeatherIcons
{
    // (path, fill, stroke, strokeWidth)
    private static readonly (string d, string? fill, string? stroke, double w)[] Sun =
    {
        ("M16 9.5a6.5 6.5 0 1 0 0.001 0Z", "#FFD60A", null, 0),
        ("M16 2.8V6M16 26V29.2M2.8 16H6M26 16H29.2M6.7 6.7L8.9 8.9M23.1 23.1L25.3 25.3M25.3 6.7L23.1 8.9M8.9 23.1L6.7 25.3", null, "#FFD60A", 2.2),
    };
    private static readonly (string d, string? fill, string? stroke, double w)[] Moon =
    {
        ("M22.5 21.2A10 10 0 0 1 11 5.6a10 10 0 1 0 13 14.2 8.3 8.3 0 0 1-1.5 1.4Z", "#E5E5EA", null, 0),
    };
    private static readonly (string d, string? fill, string? stroke, double w)[] PartSun =
    {
        ("M11.5 6.5a4.6 4.6 0 1 0 0.001 0Z", "#FFD60A", null, 0),
        ("M11.5 0.8V2.4M3.4 7.2H1.8M5.5 1.5L6.6 2.6M17.5 1.5L16.4 2.6M5.5 12.9L6.6 11.8", null, "#FFD60A", 1.8),
        ("M12 26a5.4 5.4 0 0 1-.6-10.76A7.2 7.2 0 0 1 25.2 15.6 5.7 5.7 0 0 1 24 26Z", "#E5E5EA", null, 0),
    };
    private static readonly (string d, string? fill, string? stroke, double w)[] PartMoon =
    {
        ("M13.5 5.2A5.6 5.6 0 0 0 6.2 12.6a5.6 5.6 0 0 0 8.4-1.4 4.3 4.3 0 0 1-1.1-5.9Z", "#E5E5EA", null, 0),
        ("M12 26a5.4 5.4 0 0 1-.6-10.76A7.2 7.2 0 0 1 25.2 15.6 5.7 5.7 0 0 1 24 26Z", "#C7C7CC", null, 0),
    };
    private static readonly (string d, string? fill, string? stroke, double w)[] Cloud =
    {
        ("M9.5 25.5a6.2 6.2 0 0 1-.7-12.35A8.2 8.2 0 0 1 24.3 12.2 6.65 6.65 0 0 1 23 25.5Z", "#E5E5EA", null, 0),
    };
    private static readonly (string d, string? fill, string? stroke, double w)[] Fog =
    {
        ("M11 22.5a5 5 0 0 1-.5-9.97A6.6 6.6 0 0 1 23 11.9a5.3 5.3 0 0 1-.9 10.6Z", "#C7C7CC", null, 0),
        ("M5 25.5H27M9 29.2H23", null, "#C7C7CC", 2),
    };
    private static readonly (string d, string? fill, string? stroke, double w)[] Rain =
    {
        ("M9.5 20.5a6.2 6.2 0 0 1-.7-12.35A8.2 8.2 0 0 1 24.3 7.2 6.65 6.65 0 0 1 23 20.5Z", "#E5E5EA", null, 0),
        ("M10.5 24L8.8 29M16.5 24L14.8 29M22.5 24L20.8 29", null, "#64B5FF", 2.2),
    };
    private static readonly (string d, string? fill, string? stroke, double w)[] Storm =
    {
        ("M9.5 19.5a6.2 6.2 0 0 1-.7-12.35A8.2 8.2 0 0 1 24.3 6.2 6.65 6.65 0 0 1 23 19.5Z", "#AEAEB2", null, 0),
        ("M17.2 17.5L12.6 24.6H16.4L14.8 31 21 22.6H17.2L19 17.5Z", "#FFD60A", null, 0),
    };
    private static readonly (string d, string? fill, string? stroke, double w)[] Snow =
    {
        ("M9.5 20.5a6.2 6.2 0 0 1-.7-12.35A8.2 8.2 0 0 1 24.3 7.2 6.65 6.65 0 0 1 23 20.5Z", "#E5E5EA", null, 0),
        ("M10 25.5v.01M16 28v.01M22 25.5v.01", null, "#FFFFFF", 3.2),
    };

    private static (string d, string? fill, string? stroke, double w)[] Spec(WxKind k) => k switch
    {
        WxKind.Sun => Sun,
        WxKind.Moon => Moon,
        WxKind.PartSun => PartSun,
        WxKind.PartMoon => PartMoon,
        WxKind.Fog => Fog,
        WxKind.Rain => Rain,
        WxKind.Storm => Storm,
        WxKind.Snow => Snow,
        _ => Cloud,
    };

    private static readonly System.Collections.Generic.Dictionary<string, Brush> Brushes_ = new();

    private static Brush B(string hex)
    {
        if (Brushes_.TryGetValue(hex, out var b)) return b;
        var sb = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        sb.Freeze();
        Brushes_[hex] = sb;
        return sb;
    }

    /// <summary>สร้างไอคอนขนาด size×size (DIP)</summary>
    public static FrameworkElement Create(WxKind kind, double size)
    {
        var canvas = new Canvas { Width = 32, Height = 32, IsHitTestVisible = false };
        foreach (var (d, fill, stroke, w) in Spec(kind))
        {
            var p = new Path { Data = Geometry.Parse(d) };
            if (fill != null) p.Fill = B(fill);
            if (stroke != null)
            {
                p.Stroke = B(stroke);
                p.StrokeThickness = w;
                p.StrokeStartLineCap = PenLineCap.Round;
                p.StrokeEndLineCap = PenLineCap.Round;
                p.StrokeLineJoin = PenLineJoin.Round;
            }
            canvas.Children.Add(p);
        }
        return new Viewbox { Width = size, Height = size, Child = canvas, IsHitTestVisible = false };
    }
}

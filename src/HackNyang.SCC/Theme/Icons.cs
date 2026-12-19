using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace HackNyang.SCC.Theme;

/// <summary>
/// 24×24 격자 선 아이콘(SCC 전용으로 그린 독립 벡터). 이모지·글꼴 문자를 아이콘으로 쓰지 않는다.
/// </summary>
public static class Icons
{
    public static readonly IReadOnlyDictionary<string, string> Paths = new Dictionary<string, string>
    {
        ["select"] = "M6 3.5 L6 18.5 L10 14.8 L12.8 20.5 L15.3 19.3 L12.6 13.7 L18 13.4 Z",
        ["pen"] = "M4.5 19.5 L5.4 15.6 L15.8 5.2 Q17.2 3.8 18.6 5.2 Q20 6.6 18.6 8 L8.2 18.4 Z M13.8 7.2 L16.6 10",
        ["highlighter"] = "M8.6 14.2 L16.5 4.8 L20.5 8.6 L11.5 16.8 Z M8.6 14.2 L6.2 17.8 L7.6 19.2 L11.5 16.8 M3.5 20.5 L7 20.5",
        ["line"] = "M5 19 L19 5",
        ["arrow"] = "M5 19 L18 6 M9.5 5.5 L18.5 5.5 L18.5 14.5",
        ["rect"] = "M4.5 6.5 L19.5 6.5 L19.5 17.5 L4.5 17.5 Z",
        ["ellipse"] = "M3.8 12 A8.2 6.6 0 1 0 20.2 12 A8.2 6.6 0 1 0 3.8 12 Z",
        ["number"] = "M3.5 12 A8.5 8.5 0 1 0 20.5 12 A8.5 8.5 0 1 0 3.5 12 Z M10.2 9.4 L12.6 7.8 L12.6 16.4 M10.2 16.4 L15 16.4",
        ["text"] = "M5 7 L5 4.5 L19 4.5 L19 7 M12 4.5 L12 19.5 M9 19.5 L15 19.5",
        ["eraser"] = "M9 19.5 L20 19.5 M4.6 14.4 L13.4 5.6 Q14.4 4.6 15.4 5.6 L19.4 9.6 Q20.4 10.6 19.4 11.6 L12.2 18.8 L8.4 18.8 L4.6 15 Z M9.2 9.8 L15.2 15.8",
        ["redact"] = "M4 6.5 L20 6.5 L20 17.5 L4 17.5 Z M7.5 10 L16.5 10 M7.5 14 L13.5 14",
        ["mosaic"] = "M4.5 4.5 L19.5 4.5 L19.5 19.5 L4.5 19.5 Z M4.5 9.5 L19.5 9.5 M4.5 14.5 L19.5 14.5 M9.5 4.5 L9.5 19.5 M14.5 4.5 L14.5 19.5",
        ["crop"] = "M7 3 L7 17 L21 17 M3 7 L17 7 L17 21",
        ["spotlight"] = "M12 2.8 L12 5 M12 19 L12 21.2 M2.8 12 L5 12 M19 12 L21.2 12 M5.5 5.5 L7 7 M17 17 L18.5 18.5 M18.5 5.5 L17 7 M7 17 L5.5 18.5 M8 12 A4 4 0 1 0 16 12 A4 4 0 1 0 8 12 Z",
        ["focusline"] = "M3 4.5 L21 4.5 M3 19.5 L21 19.5 M3 9.5 L21 9.5 L21 14.5 L3 14.5 Z",
        ["regionCopy"] = "M4 8.5 L4 4 L8.5 4 M15.5 4 L20 4 L20 8.5 M20 15.5 L20 20 L15.5 20 M8.5 20 L4 20 L4 15.5 M9 9 L15 9 L15 15 L9 15 Z",
        ["copy"] = "M8.5 8.5 L19.5 8.5 L19.5 19.5 L8.5 19.5 Z M5 15.5 L4.5 15.5 L4.5 4.5 L15.5 4.5 L15.5 5",
        ["save"] = "M5 4.5 L16 4.5 L19.5 8 L19.5 19.5 L4.5 19.5 L4.5 4.5 Z M8 4.5 L8 9 L15 9 L15 4.5 M8 19.5 L8 14 L16 14 L16 19.5",
        ["undo"] = "M9 5 L4.5 9.5 L9 14 M4.5 9.5 L14.5 9.5 Q19.5 9.5 19.5 14.5 Q19.5 19.5 14.5 19.5 L10 19.5",
        ["redo"] = "M15 5 L19.5 9.5 L15 14 M19.5 9.5 L9.5 9.5 Q4.5 9.5 4.5 14.5 Q4.5 19.5 9.5 19.5 L14 19.5",
        ["clear"] = "M4 6.5 L20 6.5 M9 6.5 L9 4 L15 4 L15 6.5 M6 6.5 L7 20 L17 20 L18 6.5 M10 10.5 L10 16 M14 10.5 L14 16",
        ["zoomReset"] = "M10.5 4 A6.5 6.5 0 1 0 10.5 17 A6.5 6.5 0 1 0 10.5 4 Z M15.3 15.3 L20.5 20.5 M8.5 8.5 L10.5 7.3 L10.5 13.7",
        ["recall"] = "M4.2 12 A7.8 7.8 0 1 0 6.5 6.5 M4 3.8 L4 7.8 L8 7.8 M12 8 L12 12.2 L15 14",
        ["prev"] = "M14.5 5.5 L8 12 L14.5 18.5",
        ["next"] = "M9.5 5.5 L16 12 L9.5 18.5",
        ["keep"] = "M9 3.5 L15 3.5 L14 9.5 L17.5 13 L6.5 13 L10 9.5 Z M12 13 L12 20.5",
        ["bookmark"] = "M7 3.5 L17 3.5 L17 20.5 L12 16.5 L7 20.5 Z",
        ["plus"] = "M12 5.5 L12 18.5 M5.5 12 L18.5 12",
        ["compare"] = "M3.5 5 L10.5 5 L10.5 19 L3.5 19 Z M13.5 5 L20.5 5 L20.5 19 L13.5 19 Z M12 2.5 L12 21.5",
        ["close"] = "M6.5 6.5 L17.5 17.5 M17.5 6.5 L6.5 17.5",
        ["settings"] = "M4 7 L13 7 M17 7 L20 7 M15 5 L15 9 M4 17 L7 17 M11 17 L20 17 M9 15 L9 19",
        ["laser"] = "M9 12 A3 3 0 1 0 15 12 A3 3 0 1 0 9 12 Z M12 3 L12 6 M12 18 L12 21 M3 12 L6 12 M18 12 L21 12",
        ["fade"] = "M4.5 19.5 L5.4 15.6 L13.8 7.2 M16.6 4.4 Q17.4 3.8 18.6 5 Q19.8 6.2 19.2 7.4 M15.5 9.5 L14.5 10.5 M12 13 L11 14",
        ["click"] = "M12 12 L12 12 M8 12 A4 4 0 1 0 16 12 A4 4 0 1 0 8 12 Z M3.8 12 A8.2 8.2 0 1 0 20.2 12 A8.2 8.2 0 1 0 3.8 12 Z",
        ["mouse"] = "M12 3.5 Q7 3.5 7 8.5 L7 15 Q7 20.5 12 20.5 Q17 20.5 17 15 L17 8.5 Q17 3.5 12 3.5 Z M12 3.5 L12 9.5",
        ["draw"] = "M4.5 19.5 L5.4 15.6 L15.8 5.2 Q17.2 3.8 18.6 5.2 Q20 6.6 18.6 8 L8.2 18.4 Z",
        ["assist"] = "M4 18 Q8 4 12 12 Q16 20 20 6 M17 3 L17.8 5 L20 5.6 L17.8 6.4 L17 8.4 L16.2 6.4 L14 5.6 L16.2 5 Z",
        ["outline"] = "M7 17 L17 7 M9 19 L19 9 M5 15 L15 5",
        ["numberReset"] = "M4 12 A8 8 0 1 0 6.3 6.3 M3.8 3.8 L3.8 7.8 L7.8 7.8 M10.5 10 L12.5 8.8 L12.5 15.5",
        ["grip"] = "M9 7 L9 7.01 M15 7 L15 7.01 M9 12 L9 12.01 M15 12 L15 12.01 M9 17 L9 17.01 M15 17 L15 17.01",
        ["camera"] = "M4 8 L8 8 L9.5 5.5 L14.5 5.5 L16 8 L20 8 L20 18.5 L4 18.5 Z M9 13 A3 3 0 1 0 15 13 A3 3 0 1 0 9 13 Z",
        ["window"] = "M4 5 L20 5 L20 19 L4 19 Z M4 9 L20 9",
        ["monitor"] = "M3.5 5 L20.5 5 L20.5 16 L3.5 16 Z M9 20 L15 20 M12 16 L12 20",
        ["screens"] = "M2.5 6 L11 6 L11 14 L2.5 14 Z M13 6 L21.5 6 L21.5 14 L13 14 Z M6.8 18 L17.2 18",
        ["session"] = "M5 4.5 L19 4.5 L19 19.5 L5 19.5 Z M8.5 9 L15.5 9 M8.5 12.5 L15.5 12.5 M8.5 16 L12.5 16",
        ["export"] = "M12 15 L12 3.5 M7.5 8 L12 3.5 L16.5 8 M4.5 13 L4.5 20 L19.5 20 L19.5 13",
        ["folder"] = "M3.5 6 L9.5 6 L11.5 8 L20.5 8 L20.5 18.5 L3.5 18.5 Z",
        ["info"] = "M3.5 12 A8.5 8.5 0 1 0 20.5 12 A8.5 8.5 0 1 0 3.5 12 Z M12 11 L12 16.5 M12 7.5 L12 7.6",
        ["power"] = "M12 3.5 L12 11 M7.2 6.5 A7.5 7.5 0 1 0 16.8 6.5",
        ["check"] = "M5 12.5 L10 17.5 L19 7",
        ["swap"] = "M7 4.5 L3.5 8 L7 11.5 M3.5 8 L20 8 M17 12.5 L20.5 16 L17 19.5 M20.5 16 L4 16",
        ["trash"] = "M4 6.5 L20 6.5 M9 6.5 L9 4 L15 4 L15 6.5 M6 6.5 L7 20 L17 20 L18 6.5",
        ["up"] = "M5.5 14.5 L12 8 L18.5 14.5",
        ["down"] = "M5.5 9.5 L12 16 L18.5 9.5",
        ["eyeOff"] = "M3 12 Q7.5 5.5 12 5.5 Q16.5 5.5 21 12 Q16.5 18.5 12 18.5 Q7.5 18.5 3 12 Z M4 4 L20 20",
    };

    public static Geometry Geometry(string key)
    {
        var g = System.Windows.Media.Geometry.Parse(Paths.TryGetValue(key, out var p) ? p : Paths["info"]);
        g.Freeze();
        return g;
    }

    /// <summary>선 아이콘. Stroke 는 부모 컨트롤의 Foreground 를 따른다.</summary>
    public static FrameworkElement Make(string key, double size, double stroke = 1.75)
    {
        var path = new Path
        {
            Data = Geometry(key),
            StrokeThickness = stroke,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Stretch = Stretch.None,
            SnapsToDevicePixels = false,
        };
        path.SetBinding(Shape.StrokeProperty, new Binding("Foreground")
        {
            RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Control), 1),
        });
        var vb = new Viewbox { Width = size, Height = size, Child = new Canvas { Width = 24, Height = 24, Children = { path } } };
        return vb;
    }

    /// <summary>Snap(스냅) 마스코트 — 셔터 렌즈 눈을 가진 캡처냥(SCC 전용 독립 그림).</summary>
    public static DrawingImage Mascot()
    {
        var coral = new SolidColorBrush(Color.FromRgb(0xFF, 0x74, 0x48));
        var deep = new SolidColorBrush(Color.FromRgb(0xD9, 0x4F, 0x27));
        var ink = new SolidColorBrush(Color.FromRgb(0x1B, 0x1D, 0x23));
        var white = Brushes.White;
        var cream = new SolidColorBrush(Color.FromRgb(0xFF, 0xE9, 0xDF));
        var g = new DrawingGroup();
        // 머리와 귀
        g.Children.Add(new GeometryDrawing(coral, null, System.Windows.Media.Geometry.Parse(
            "M13 27 L10 6.5 Q10 4.5 12 5.5 L26 15 Q32 13.6 38 15 L52 5.5 Q54 4.5 54 6.5 L51 27 Q57 34 55.5 43 Q52.5 58 32 58.5 Q11.5 58 8.5 43 Q7 34 13 27 Z")));
        g.Children.Add(new GeometryDrawing(deep, null, System.Windows.Media.Geometry.Parse("M15.5 21 L14 11 L22 16.6 Z M48.5 21 L50 11 L42 16.6 Z")));
        // 볼·주둥이
        g.Children.Add(new GeometryDrawing(cream, null, System.Windows.Media.Geometry.Parse("M20 46 Q20 39 32 39 Q44 39 44 46 Q44 53 32 53 Q20 53 20 46 Z")));
        // 셔터 렌즈 눈(왼쪽) + 윙크 대신 동그란 눈(오른쪽)
        g.Children.Add(new GeometryDrawing(ink, null, new EllipseGeometry(new Point(23, 33), 6.2, 6.2)));
        g.Children.Add(new GeometryDrawing(null, new Pen(white, 1.6), new EllipseGeometry(new Point(23, 33), 3.6, 3.6)));
        g.Children.Add(new GeometryDrawing(white, null, new EllipseGeometry(new Point(21.2, 31.2), 1.3, 1.3)));
        g.Children.Add(new GeometryDrawing(ink, null, new EllipseGeometry(new Point(41, 33), 4.2, 5)));
        g.Children.Add(new GeometryDrawing(white, null, new EllipseGeometry(new Point(39.8, 31.4), 1.3, 1.3)));
        // 코와 입
        g.Children.Add(new GeometryDrawing(deep, null, System.Windows.Media.Geometry.Parse("M29.6 42 L34.4 42 L32 44.8 Z")));
        g.Children.Add(new GeometryDrawing(null, new Pen(ink, 1.4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round },
            System.Windows.Media.Geometry.Parse("M32 44.8 Q32 47.6 29 47.6 M32 44.8 Q32 47.6 35 47.6")));
        // 플래시 반짝임
        g.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(0xFF, 0xD4, 0x3B)), null,
            System.Windows.Media.Geometry.Parse("M57 3 L58.3 7 L62.3 8.3 L58.3 9.6 L57 13.6 L55.7 9.6 L51.7 8.3 L55.7 7 Z")));
        g.Freeze();
        var img = new DrawingImage(g);
        img.Freeze();
        return img;
    }

    /// <summary>트레이용 래스터(정사각, 투명 배경).</summary>
    public static BitmapSource MascotBitmap(int px)
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawImage(Mascot(), new Rect(0, 0, px, px));
        }
        var rtb = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }
}

using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HackNyang.SCC.Theme;

/// <summary>
/// 공식 캐릭터 Snap(스냅). SCC 제품 카드의 그림을 좌표 그대로 옮긴 벡터 원본이다.
/// 은색 고양이 얼굴, 검은 바이저, 코랄 눈·귀, 캡처 모서리+펜 배지로만 이루어진다.
/// 비율과 요소를 바꾸거나 손·발을 더하지 않는다. 작은 크기는 같은 요소를 두껍게만 만든다.
/// 좌표 단위: 카드 원본 1px = 3.
/// </summary>
public static class SnapArt
{
    /// <summary>얼굴과 배지를 모두 담는 정사각 영역.</summary>
    public static readonly Rect Frame = new(42, -44, 1068, 1068);

    private const string Ears =
        "M80,430 L80,345 C90,240 105,150 124,83 C130,58 145,47 162,52 C178,56 200,68 240,95 C290,130 335,172 378,212 " +
        "C440,203 510,203 575,213 C620,170 680,118 720,89 C745,72 768,60 786,53 C802,47 818,58 824,78 C842,140 860,250 866,345 L867,430 Z";
    private const string Face =
        "M53,521 C53,360 240,224 475,224 C708,224 898,360 898,521 C898,700 760,803 475,803 C190,803 53,700 53,521 Z";
    private const string InnerLeft = "M137,352 C138,270 150,190 164,136 C168,121 180,118 190,126 C240,160 290,200 336,246 L300,300 L137,352 Z";
    private const string InnerRight = "M818,352 C816,270 805,190 791,136 C787,121 776,118 766,126 C715,160 665,200 620,246 L660,300 Z";
    private const string Visor =
        "M157,505 C157,400 250,359 477,359 C704,359 797,400 797,505 C797,610 704,653 477,653 C250,653 157,610 157,505 Z";
    private const string Corners =
        "M748,649 L748,601 Q748,583 766,583 L811,583 M949,583 L994,583 Q1012,583 1012,601 L1012,649 " +
        "M1012,766 L1012,813 Q1012,831 994,831 L949,831 M811,831 L766,831 Q748,831 748,813 L748,766";
    private const string Pencil = "M845,808 C842,806 842,803 843,800 L858,768 L944,679 Q957,665 971,676 L981,686 Q992,698 981,711 L894,799 L860,808 Z";

    private static readonly Color Coral = Color.FromRgb(0xFE, 0x75, 0x57);
    private static readonly Color Navy = Color.FromRgb(0x08, 0x11, 0x21);

    /// <summary>크기별 그림. px 는 실제로 그려질 픽셀 크기다.</summary>
    public static DrawingGroup Drawing(double px)
    {
        bool tiny = px <= 20, small = px <= 40;
        var g = new DrawingGroup();
        // 아이콘 틀을 고정해 크기가 달라도 위치가 흔들리지 않게 한다.
        Add(g, Brushes.Transparent, null, new RectangleGeometry(Frame));

        var silverBack = Gradient(new Point(100, 60), new Point(860, 420), "#FFD3D5DB", "#FFC6C8D0", "#FFACAFB8");
        var silver = Gradient(new Point(200, 240), new Point(760, 790), "#FFDEE0E4", "#FFC6C8D0", "#FFAAADB7");
        var rim = Gradient(new Point(60, 240), new Point(880, 780), "#FFF4F5F7", "#FFD9DBE0", "#FFB9BCC4");
        var coral = Solid(Coral);

        var ears = Geo(Ears); var face = Geo(Face);
        if (small)
        {
            // 밝은 작업 표시줄에서도 은색 얼굴이 묻히지 않게 바깥에 얇은 남색 테두리를 둔다.
            var edge = RoundPen(Solid(Navy), tiny ? 58 : 44);
            Add(g, null, edge, ears); Add(g, null, edge, face);
        }
        Add(g, silverBack, small ? null : RoundPen(rim, 6), ears);
        Add(g, coral, null, Geo(InnerLeft));
        Add(g, coral, null, Geo(InnerRight));
        Add(g, silver, small ? null : RoundPen(rim, 7), face);
        Add(g, Solid(Color.FromRgb(0x09, 0x0A, 0x0A)), null, Geo(Visor));
        double ex = tiny ? 66 : small ? 60 : 54, ey = tiny ? 84 : small ? 78 : 74;
        Add(g, coral, null, new EllipseGeometry(new Point(tiny ? 300 : 308, 504), ex, ey));
        Add(g, coral, null, new EllipseGeometry(new Point(tiny ? 566 : small ? 606 : 626, 504), ex, ey));

        // 캡처·판서 배지
        var badge = new DrawingGroup();
        Add(badge, Solid(Color.FromRgb(0xFC, 0xFC, 0xFD)), null, new RectangleGeometry(new Rect(657, 496, 440, 432), 104, 104));
        double b = small ? 34 : 26;
        Add(badge, Solid(Navy), null, new RectangleGeometry(new Rect(657 + b, 496 + b, 440 - 2 * b, 432 - 2 * b), 78, 78));
        if (tiny)
        {
            // 16~20px: 모서리 4개는 뭉개지므로 마주 보는 두 모서리와 굵은 펜으로 같은 뜻을 남긴다.
            var p = RoundPen(coral, 58);
            Add(badge, null, p, Geo("M766,680 L766,602 L850,602"));
            Add(badge, null, RoundPen(coral, 88), Geo("M830,778 L962,650"));
        }
        else
        {
            Add(badge, null, RoundPen(coral, small ? 42 : 33), Geo(Corners));
            Add(badge, coral, small ? RoundPen(coral, 16) : null, Geo(Pencil));
        }
        if (small)
        {
            // 두 눈이 모두 보이도록 배지를 빈 아래쪽으로 조금 내린다.
            double s = tiny ? 1.06 : 1.04;
            badge.Transform = new MatrixTransform(s, 0, 0, s, 1100 - 1097 * s, (tiny ? 1020 : 990) - 928 * s);
        }
        g.Children.Add(badge);
        g.Freeze();
        return g;
    }

    public static DrawingImage Image(double px)
    {
        var img = new DrawingImage(Drawing(px));
        img.Freeze();
        return img;
    }

    /// <summary>정사각 투명 배경 래스터(트레이·ICO·문서용).</summary>
    public static BitmapSource Bitmap(int px)
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.PushTransform(new MatrixTransform(px / Frame.Width, 0, 0, px / Frame.Height, -Frame.X * px / Frame.Width, -Frame.Y * px / Frame.Height));
            dc.DrawDrawing(Drawing(px));
            dc.Pop();
        }
        var rtb = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }

    private static Geometry Geo(string d) => Geometry.Parse(d);
    private static SolidColorBrush Solid(Color c) => new(c);
    private static Pen RoundPen(Brush b, double w) => new(b, w) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
    private static void Add(DrawingGroup g, Brush? fill, Pen? pen, Geometry geo) => g.Children.Add(new GeometryDrawing(fill, pen, geo));

    private static LinearGradientBrush Gradient(Point a, Point b, params string[] stops)
    {
        var br = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = a, EndPoint = b };
        for (int i = 0; i < stops.Length; i++)
            br.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(stops[i]), i / (double)(stops.Length - 1)));
        return br;
    }
}

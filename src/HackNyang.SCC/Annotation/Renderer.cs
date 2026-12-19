using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HackNyang.SCC.Core;

namespace HackNyang.SCC.Annotation;

/// <summary>
/// 장면 렌더러. 화면 표시와 파일 출력이 같은 코드를 쓴다(보이는 것 = 복사되는 것).
/// 모든 좌표는 원본 이미지 픽셀 단위.
/// </summary>
public static class Renderer
{
    private static readonly Dictionary<string, SolidColorBrush> Brushes = new();
    private static readonly Dictionary<(BitmapSource, RectD, double), BitmapSource> MosaicCache = new();
    private static readonly CultureInfo Ko = new("ko-KR");

    public static SolidColorBrush Brush(string hex, double opacity = 1)
    {
        var key = hex + "|" + opacity.ToString("0.###", CultureInfo.InvariantCulture);
        if (Brushes.TryGetValue(key, out var b)) return b;
        b = new SolidColorBrush(ColorUtil.ToColor(hex)) { Opacity = opacity };
        b.Freeze();
        if (Brushes.Count > 256) Brushes.Clear();
        Brushes[key] = b;
        return b;
    }

    private static Pen MakePen(string hex, double width, double opacity = 1, PenLineCap cap = PenLineCap.Round)
    {
        var p = new Pen(Brush(hex, opacity), Math.Max(0.5, width))
        {
            StartLineCap = cap, EndLineCap = cap, LineJoin = PenLineJoin.Round,
        };
        p.Freeze();
        return p;
    }

    /// <summary>장면 전체: 원본 → 가리기(픽셀 확정) → 판서 → 시선 유도 그림자.</summary>
    public static void RenderScene(DrawingContext dc, BitmapSource image, SceneState state, int maxVisibleAnnots = int.MaxValue, Func<Annot, bool>? skip = null)
    {
        var full = new Rect(0, 0, image.PixelWidth, image.PixelHeight);
        dc.DrawImage(image, full);
        foreach (var m in state.Objects.Where(o => o.IsMask)) DrawMask(dc, image, m);
        int n = 0;
        foreach (var a in state.Objects)
        {
            if (a.IsMask || a.IsShade) continue;
            if (skip != null && skip(a)) continue;
            if (n++ >= maxVisibleAnnots) break;
            DrawAnnot(dc, a);
        }
        DrawShades(dc, full, state.Objects.Where(o => o.IsShade).ToList());
    }

    public static void DrawMask(DrawingContext dc, BitmapSource image, Annot m)
    {
        switch (m)
        {
            case RedactAnnot r:
                dc.DrawRectangle(Brush(r.Color), null, Clip(r.Rect, image).ToRect());
                break;
            case MosaicAnnot mo:
                var rect = Clip(mo.Rect, image);
                if (rect.IsEmpty) break;
                var pix = Mosaic(image, rect, mo.Block);
                dc.DrawImage(pix, new Rect(Math.Floor(rect.X), Math.Floor(rect.Y), pix.PixelWidth, pix.PixelHeight));
                break;
        }
    }

    public static RectD Clip(RectD r, BitmapSource image) => r.Intersect(new RectD(0, 0, image.PixelWidth, image.PixelHeight));

    /// <summary>블록 평균 모자이크. 결과 픽셀은 원본과 다르지만 완전한 정보 제거를 보장하지 않는다.</summary>
    public static BitmapSource Mosaic(BitmapSource image, RectD r, double block)
    {
        var key = (image, r, block);
        if (MosaicCache.TryGetValue(key, out var cached)) return cached;
        int x0 = (int)Math.Floor(r.X), y0 = (int)Math.Floor(r.Y);
        int w = Math.Min(image.PixelWidth - x0, (int)Math.Ceiling(r.W)), h = Math.Min(image.PixelHeight - y0, (int)Math.Ceiling(r.H));
        w = Math.Max(1, w); h = Math.Max(1, h);
        int stride = w * 4;
        var buf = new byte[stride * h];
        var src = image.Format == PixelFormats.Bgra32 || image.Format == PixelFormats.Pbgra32 || image.Format == PixelFormats.Bgr32
            ? image : new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        src.CopyPixels(new Int32Rect(x0, y0, w, h), buf, stride, 0);
        int b = Math.Max(2, (int)Math.Round(block));
        for (int by = 0; by < h; by += b)
            for (int bx = 0; bx < w; bx += b)
            {
                int bw = Math.Min(b, w - bx), bh = Math.Min(b, h - by);
                long sb = 0, sg = 0, sr = 0; int cnt = bw * bh;
                for (int y = by; y < by + bh; y++)
                    for (int x = bx; x < bx + bw; x++)
                    { int i = y * stride + x * 4; sb += buf[i]; sg += buf[i + 1]; sr += buf[i + 2]; }
                byte ab = (byte)(sb / cnt), ag = (byte)(sg / cnt), ar = (byte)(sr / cnt);
                for (int y = by; y < by + bh; y++)
                    for (int x = bx; x < bx + bw; x++)
                    { int i = y * stride + x * 4; buf[i] = ab; buf[i + 1] = ag; buf[i + 2] = ar; buf[i + 3] = 255; }
            }
        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, buf, stride);
        bmp.Freeze();
        if (MosaicCache.Count > 48) MosaicCache.Clear();
        MosaicCache[key] = bmp;
        return bmp;
    }

    public static void DrawShades(DrawingContext dc, Rect full, IList<Annot> shades)
    {
        if (shades.Count == 0) return;
        Geometry holes = Geometry.Empty;
        var group = new GeometryGroup { FillRule = FillRule.Nonzero };
        double shade = 0;
        foreach (var s in shades)
        {
            switch (s)
            {
                case SpotlightAnnot sp:
                    var r = sp.Rect.ToRect();
                    group.Children.Add(sp.Ellipse ? new EllipseGeometry(r) : new RectangleGeometry(r, 6, 6));
                    shade = Math.Max(shade, sp.Shade);
                    break;
                case FocusLineAnnot fl:
                    group.Children.Add(new RectangleGeometry(new Rect(full.X, fl.Top, full.Width, Math.Max(1, fl.Height))));
                    shade = Math.Max(shade, fl.Shade);
                    break;
            }
        }
        var outside = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(full), group);
        dc.DrawGeometry(Brush("#000000", shade), null, outside);
    }

    public static void DrawAnnot(DrawingContext dc, Annot a)
    {
        switch (a)
        {
            case StrokeAnnot s: DrawStroke(dc, s); break;
            case ArrowAnnot ar: DrawArrow(dc, ar); break;
            case LineAnnot l:
                var lg = new LineGeometry(l.P1.ToPoint(), l.P2.ToPoint());
                if (l.Outline) dc.DrawGeometry(null, MakePen(l.OutlineColor, l.Width + 2 * l.OutlineWidth), lg);
                dc.DrawGeometry(null, MakePen(l.Color, l.Width), lg);
                break;
            case RectAnnot r:
                var rg = new RectangleGeometry(r.Rect.ToRect(), 2, 2);
                if (r.Outline)
                {
                    dc.DrawGeometry(null, MakePen(r.OutlineColor, r.Width + 2 * r.OutlineWidth), rg);
                }
                dc.DrawGeometry(null, MakePen(r.Color, r.Width), rg);
                break;
            case EllipseAnnot e:
                var eg = new EllipseGeometry(e.Rect.ToRect());
                if (e.Outline) dc.DrawGeometry(null, MakePen(e.OutlineColor, e.Width + 2 * e.OutlineWidth), eg);
                dc.DrawGeometry(null, MakePen(e.Color, e.Width), eg);
                break;
            case NumberAnnot n: DrawNumber(dc, n); break;
            case TextAnnot t: DrawText(dc, t); break;
            case RedactAnnot or MosaicAnnot:
                break; // 마스크는 배경 단계에서 처리
        }
    }

    public static Geometry StrokeGeometry(IReadOnlyList<Pt> pts)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            if (pts.Count == 0) { g.Freeze(); return g; }
            ctx.BeginFigure(pts[0].ToPoint(), false, false);
            if (pts.Count == 1)
            {
                ctx.LineTo(new Point(pts[0].X + 0.01, pts[0].Y + 0.01), true, true);
            }
            else if (pts.Count == 2)
            {
                ctx.LineTo(pts[1].ToPoint(), true, true);
            }
            else
            {
                // 중점 기반 2차 곡선 — 빠르게 그려도 끊기지 않고 매끄럽다.
                for (int i = 1; i < pts.Count - 1; i++)
                {
                    var mid = new Point((pts[i].X + pts[i + 1].X) / 2, (pts[i].Y + pts[i + 1].Y) / 2);
                    ctx.QuadraticBezierTo(pts[i].ToPoint(), mid, true, true);
                }
                ctx.LineTo(pts[^1].ToPoint(), true, true);
            }
        }
        g.Freeze();
        return g;
    }

    private static void DrawStroke(DrawingContext dc, StrokeAnnot s)
    {
        var g = StrokeGeometry(s.Points);
        if (s.Highlighter)
        {
            dc.PushOpacity(s.Opacity);
            dc.DrawGeometry(null, MakePen(s.Color, s.Width, 1, PenLineCap.Round), g);
            dc.Pop();
            return;
        }
        if (s.Outline) dc.DrawGeometry(null, MakePen(s.OutlineColor, s.Width + 2 * s.OutlineWidth, s.Opacity), g);
        dc.DrawGeometry(null, MakePen(s.Color, s.Width, s.Opacity), g);
    }

    public static Geometry ArrowHead(Pt p1, Pt p2, double head, out Point shaftEnd)
    {
        var d = p2 - p1;
        double len = Math.Max(0.001, d.Length);
        double ux = d.X / len, uy = d.Y / len;
        double h = Math.Min(head, len * 0.6 + 4);
        double half = h * 0.55;
        var tip = p2.ToPoint();
        var bx = p2.X - ux * h; var by = p2.Y - uy * h;
        var left = new Point(bx - uy * half, by + ux * half);
        var right = new Point(bx + uy * half, by - ux * half);
        shaftEnd = new Point(p2.X - ux * h * 0.7, p2.Y - uy * h * 0.7);
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(tip, true, true);
            ctx.LineTo(left, true, true);
            ctx.LineTo(right, true, true);
        }
        g.Freeze();
        return g;
    }

    private static void DrawArrow(DrawingContext dc, ArrowAnnot a)
    {
        var head = ArrowHead(a.P1, a.P2, a.Head, out var shaftEnd);
        var shaft = new LineGeometry(a.P1.ToPoint(), shaftEnd);
        if (a.Outline)
        {
            var op = MakePen(a.OutlineColor, a.Width + 2 * a.OutlineWidth);
            dc.DrawGeometry(null, op, shaft);
            dc.DrawGeometry(Brush(a.OutlineColor), MakePen(a.OutlineColor, 2 * a.OutlineWidth, 1, PenLineCap.Round), head);
        }
        dc.DrawGeometry(null, MakePen(a.Color, a.Width, 1, PenLineCap.Round), shaft);
        dc.DrawGeometry(Brush(a.Color), MakePen(a.Color, 1, 1, PenLineCap.Round), head);
    }

    private static void DrawNumber(DrawingContext dc, NumberAnnot n)
    {
        double r = n.Diameter / 2;
        var c = n.Center.ToPoint();
        if (n.Outline) dc.DrawEllipse(Brush(n.OutlineColor), null, c, r + n.OutlineWidth, r + n.OutlineWidth);
        dc.DrawEllipse(Brush(n.Color), null, c, r, r);
        var text = n.Value.ToString(CultureInfo.InvariantCulture);
        double size = n.Diameter * (text.Length >= 3 ? 0.42 : text.Length == 2 ? 0.5 : 0.58);
        var ft = new FormattedText(text, Ko, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
            size, Brush(n.TextColor), 1.0);
        dc.DrawText(ft, new Point(c.X - ft.Width / 2, c.Y - ft.Height / 2));
    }

    public static FormattedText MakeText(TextAnnot t)
    {
        var typeface = new Typeface(new FontFamily(t.Font + ", Malgun Gothic"), FontStyles.Normal,
            t.Bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
        return new FormattedText(t.Text.Length == 0 ? " " : t.Text, Ko, FlowDirection.LeftToRight, typeface, t.FontSize, Brush(t.Color), 1.0);
    }

    private static void DrawText(DrawingContext dc, TextAnnot t)
    {
        var ft = MakeText(t);
        var origin = t.Position.ToPoint();
        double pad = t.FontSize * 0.18;
        t.Measured = new RectD(origin.X - pad, origin.Y - pad * 0.5, ft.WidthIncludingTrailingWhitespace + 2 * pad, ft.Height + pad);
        if (!string.IsNullOrEmpty(t.BackColor))
            dc.DrawRoundedRectangle(Brush(t.BackColor), null, t.Measured.ToRect(), pad, pad);
        if (t.Outline)
        {
            var geo = ft.BuildGeometry(origin);
            dc.DrawGeometry(null, MakePen(t.OutlineColor, 2 * t.OutlineWidth + t.FontSize * 0.04), geo);
            dc.DrawGeometry(Brush(t.Color), null, geo);
        }
        else dc.DrawText(ft, origin);
    }

    /// <summary>
    /// 출력용 합성 이미지. 가리기는 픽셀로 확정되고 자르기가 적용된다.
    /// maxVisibleAnnots 로 순차 재생 프레임을 만든다(가리기는 항상 첫 프레임부터 적용).
    /// </summary>
    public static BitmapSource Flatten(BitmapSource image, SceneState state, bool applyCrop = true, int maxVisibleAnnots = int.MaxValue)
    {
        int w = image.PixelWidth, h = image.PixelHeight;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) RenderScene(dc, image, state, maxVisibleAnnots);
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();
        BitmapSource result = rtb;
        if (applyCrop && state.Crop is { } crop)
        {
            var c = Clip(crop, image);
            var ir = new Int32Rect((int)Math.Round(c.X), (int)Math.Round(c.Y), Math.Max(1, (int)Math.Round(c.W)), Math.Max(1, (int)Math.Round(c.H)));
            ir.Width = Math.Min(ir.Width, w - ir.X); ir.Height = Math.Min(ir.Height, h - ir.Y);
            result = new CroppedBitmap(rtb, ir);
        }
        // 불투명 Bgra32 로 정규화(클립보드·PNG 호환).
        var conv = new FormatConvertedBitmap(result, PixelFormats.Bgr32, null, 0);
        var stride = conv.PixelWidth * 4;
        var buf = new byte[stride * conv.PixelHeight];
        conv.CopyPixels(buf, stride, 0);
        for (int i = 3; i < buf.Length; i += 4) buf[i] = 255;
        var final = BitmapSource.Create(conv.PixelWidth, conv.PixelHeight, 96, 96, PixelFormats.Bgra32, null, buf, stride);
        final.Freeze();
        return final;
    }

    public static BitmapSource Crop(BitmapSource src, RectD r)
    {
        var c = Clip(r, src);
        var ir = new Int32Rect((int)Math.Floor(c.X), (int)Math.Floor(c.Y), Math.Max(1, (int)Math.Round(c.W)), Math.Max(1, (int)Math.Round(c.H)));
        ir.Width = Math.Min(ir.Width, src.PixelWidth - ir.X); ir.Height = Math.Min(ir.Height, src.PixelHeight - ir.Y);
        var cb = new CroppedBitmap(src, ir);
        var stride = ir.Width * 4;
        var buf = new byte[stride * ir.Height];
        new FormatConvertedBitmap(cb, PixelFormats.Bgra32, null, 0).CopyPixels(buf, stride, 0);
        var bmp = BitmapSource.Create(ir.Width, ir.Height, 96, 96, PixelFormats.Bgra32, null, buf, stride);
        bmp.Freeze();
        return bmp;
    }
}

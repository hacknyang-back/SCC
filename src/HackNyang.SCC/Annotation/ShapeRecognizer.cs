using System;
using System.Collections.Generic;
using System.Linq;

namespace HackNyang.SCC.Annotation;

/// <summary>자유 필기를 직선·사각형·타원으로 보정한다. 확신이 없으면 null(원래 필기 유지).</summary>
public static class ShapeRecognizer
{
    public static Annot? Recognize(StrokeAnnot s)
    {
        var pts = s.Points;
        if (pts.Count < 4) return null;
        var first = pts[0]; var last = pts[^1];
        double pathLen = 0;
        for (int i = 1; i < pts.Count; i++) pathLen += (pts[i] - pts[i - 1]).Length;
        if (pathLen < 24) return null;

        // 직선: 모든 점이 시작-끝 선분에 가깝고 경로가 거의 직선 거리와 같다.
        double chord = (last - first).Length;
        if (chord > 20 && pathLen < chord * 1.12)
        {
            double maxDev = pts.Max(p => DistToSegment(p, first, last));
            if (maxDev < Math.Max(4, chord * 0.06))
                return Copy(s, new LineAnnot { P1 = first, P2 = last });
        }

        // 닫힌 도형: 시작과 끝이 가깝다.
        var b = RectD.FromPoints(new Pt(pts.Min(p => p.X), pts.Min(p => p.Y)), new Pt(pts.Max(p => p.X), pts.Max(p => p.Y)));
        double diag = Math.Sqrt(b.W * b.W + b.H * b.H);
        if (b.W < 16 || b.H < 16 || chord > diag * 0.3) return null;

        double rectErr = pts.Average(p => RectBorderDistance(p, b)) / Math.Min(b.W, b.H);
        double ellErr = pts.Average(p => EllipseError(p, b));
        // 모서리가 뚜렷하면 사각형, 고르게 둥글면 타원.
        if (rectErr < 0.07 && rectErr < ellErr * 0.8) return Copy(s, new RectAnnot { Rect = b });
        if (ellErr < 0.09) return Copy(s, new EllipseAnnot { Rect = b });
        if (rectErr < 0.07) return Copy(s, new RectAnnot { Rect = b });
        return null;
    }

    private static T Copy<T>(StrokeAnnot s, T a) where T : Annot
    {
        a.Id = s.Id; a.Color = s.Color; a.Width = s.Width; a.Outline = s.Outline;
        a.OutlineColor = s.OutlineColor; a.OutlineWidth = s.OutlineWidth; a.CreatedAt = s.CreatedAt;
        return a;
    }

    public static double DistToSegment(Pt p, Pt a, Pt b)
    {
        var ab = b - a; var ap = p - a;
        double len2 = ab.X * ab.X + ab.Y * ab.Y;
        if (len2 < 1e-9) return ap.Length;
        double t = Math.Clamp((ap.X * ab.X + ap.Y * ab.Y) / len2, 0, 1);
        var proj = new Pt(a.X + ab.X * t, a.Y + ab.Y * t);
        return (p - proj).Length;
    }

    private static double RectBorderDistance(Pt p, RectD r)
    {
        double dx = Math.Min(Math.Abs(p.X - r.X), Math.Abs(p.X - r.Right));
        double dy = Math.Min(Math.Abs(p.Y - r.Y), Math.Abs(p.Y - r.Bottom));
        return Math.Min(dx, dy);
    }

    private static double EllipseError(Pt p, RectD r)
    {
        double rx = r.W / 2, ry = r.H / 2, cx = r.X + rx, cy = r.Y + ry;
        double v = Math.Sqrt(Math.Pow((p.X - cx) / rx, 2) + Math.Pow((p.Y - cy) / ry, 2));
        return Math.Abs(v - 1);
    }

    /// <summary>객체 히트 테스트(이미지 좌표, 허용 오차 tol 픽셀).</summary>
    public static bool Hit(Annot a, Pt p, double tol)
    {
        switch (a)
        {
            case StrokeAnnot s:
                double t = tol + s.Width / 2;
                for (int i = 1; i < s.Points.Count; i++)
                    if (DistToSegment(p, s.Points[i - 1], s.Points[i]) <= t) return true;
                return s.Points.Count == 1 && (p - s.Points[0]).Length <= t;
            case LineAnnot l:
                return DistToSegment(p, l.P1, l.P2) <= tol + l.Width / 2 + (l is ArrowAnnot ar ? ar.Head * 0.3 : 0);
            case RectAnnot r:
                return r.Rect.Inflate(tol + r.Width / 2).Contains(p) && !r.Rect.Inflate(-(tol + r.Width / 2)).Contains(p)
                       || (r.Rect.W < 3 * tol || r.Rect.H < 3 * tol) && r.Rect.Inflate(tol).Contains(p);
            case EllipseAnnot e:
                {
                    var rr = e.Rect;
                    if (rr.W < 2 || rr.H < 2) return rr.Inflate(tol).Contains(p);
                    double rx = rr.W / 2, ry = rr.H / 2, cx = rr.X + rx, cy = rr.Y + ry;
                    double v = Math.Sqrt(Math.Pow((p.X - cx) / rx, 2) + Math.Pow((p.Y - cy) / ry, 2));
                    return Math.Abs(v - 1) * Math.Min(rx, ry) <= tol + e.Width / 2;
                }
            case FocusLineAnnot f:
                return p.Y >= f.Top - tol && p.Y <= f.Top + f.Height + tol;
            default:
                return a.Bounds().Inflate(tol).Contains(p);
        }
    }

    /// <summary>위에 그려진 객체부터 찾는다.</summary>
    public static Annot? HitTop(IReadOnlyList<Annot> objects, Pt p, double tol)
    {
        for (int i = objects.Count - 1; i >= 0; i--)
            if (!objects[i].IsShade && Hit(objects[i], p, tol)) return objects[i];
        for (int i = objects.Count - 1; i >= 0; i--)
            if (objects[i].IsShade && Hit(objects[i], p, tol)) return objects[i];
        return null;
    }
}

using System;
using System.Collections.Generic;
using System.Linq;

namespace HackNyang.SCC.Annotation;

/// <summary>지우개 판정. 화면에 보이는 원에 닿은 판서를 객체 단위로 고른다.</summary>
public static class Eraser
{
    /// <summary>
    /// 원에 닿은 판서. 가리기·스포트라이트 같은 바탕 효과는 넓어서 실수로 지워지기 쉬우므로,
    /// 원 안에 다른 판서가 없고 allowBackdrop 일 때만 가운데 점 아래의 맨 위 하나를 고른다.
    /// </summary>
    public static List<Annot> Targets(IReadOnlyList<Annot> objects, Pt center, double radius, bool allowBackdrop = true)
    {
        var hits = objects.Where(o => !IsBackdrop(o) && ShapeRecognizer.Hit(o, center, radius)).ToList();
        if (hits.Count > 0 || !allowBackdrop) return hits;
        var back = ShapeRecognizer.HitTop(objects.Where(IsBackdrop).ToList(), center, 0);
        if (back != null) hits.Add(back);
        return hits;
    }

    public static bool IsBackdrop(Annot a) => a.IsMask || a.IsShade;

    /// <summary>빠르게 움직여 마우스 이벤트가 띄엄띄엄 와도 지나간 길을 빠짐없이 훑는다.</summary>
    public static IEnumerable<Pt> Path(Pt from, Pt to, double radius)
    {
        double len = (to - from).Length;
        int n = Math.Clamp((int)Math.Ceiling(len / Math.Max(1, radius * 0.6)), 1, 200);
        for (int i = 1; i <= n; i++) yield return new Pt(from.X + (to.X - from.X) * i / n, from.Y + (to.Y - from.Y) * i / n);
    }
}

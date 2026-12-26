using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace HackNyang.SCC.Annotation;

/// <summary>원본 이미지 픽셀 좌표의 점.</summary>
public readonly record struct Pt(double X, double Y)
{
    public static Pt operator +(Pt a, Pt b) => new(a.X + b.X, a.Y + b.Y);
    public static Pt operator -(Pt a, Pt b) => new(a.X - b.X, a.Y - b.Y);
    public double Length => Math.Sqrt(X * X + Y * Y);
    public System.Windows.Point ToPoint() => new(X, Y);
    public static Pt From(System.Windows.Point p) => new(p.X, p.Y);
}

/// <summary>원본 이미지 픽셀 좌표의 사각형(W,H ≥ 0).</summary>
public readonly record struct RectD(double X, double Y, double W, double H)
{
    public double Right => X + W;
    public double Bottom => Y + H;
    public bool IsEmpty => W < 1 || H < 1;
    public static RectD FromPoints(Pt a, Pt b) =>
        new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
    public System.Windows.Rect ToRect() => new(X, Y, Math.Max(0, W), Math.Max(0, H));
    public RectD Offset(double dx, double dy) => this with { X = X + dx, Y = Y + dy };
    public RectD Inflate(double d) => new(X - d, Y - d, W + 2 * d, H + 2 * d);
    public bool Contains(Pt p) => p.X >= X && p.X <= Right && p.Y >= Y && p.Y <= Bottom;
    public RectD Intersect(RectD o)
    {
        double l = Math.Max(X, o.X), t = Math.Max(Y, o.Y), r = Math.Min(Right, o.Right), b = Math.Min(Bottom, o.Bottom);
        return r <= l || b <= t ? new RectD(l, t, 0, 0) : new RectD(l, t, r - l, b - t);
    }
}

public enum ToolKind
{
    Select, Pen, Highlighter, Line, Arrow, Rect, Ellipse, Number, Text, Eraser,
    Redact, Mosaic, Crop, Spotlight, FocusLine, RegionCopy, Pan,
}

/// <summary>
/// 판서 객체. 좌표와 두께는 모두 원본 이미지 픽셀 단위로 기록한다 —
/// 확대·축소·저장·복원 후에도 같은 픽셀을 가리킨다.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(StrokeAnnot), "stroke")]
[JsonDerivedType(typeof(LineAnnot), "line")]
[JsonDerivedType(typeof(ArrowAnnot), "arrow")]
[JsonDerivedType(typeof(RectAnnot), "rect")]
[JsonDerivedType(typeof(EllipseAnnot), "ellipse")]
[JsonDerivedType(typeof(NumberAnnot), "number")]
[JsonDerivedType(typeof(TextAnnot), "text")]
[JsonDerivedType(typeof(RedactAnnot), "redact")]
[JsonDerivedType(typeof(MosaicAnnot), "mosaic")]
[JsonDerivedType(typeof(SpotlightAnnot), "spotlight")]
[JsonDerivedType(typeof(FocusLineAnnot), "focusLine")]
public abstract class Annot
{
    public int Id { get; set; }
    public string Color { get; set; } = "#FF4040";
    public double Width { get; set; } = 3;
    public bool Outline { get; set; }
    public string OutlineColor { get; set; } = "#FFFFFF";
    public double OutlineWidth { get; set; } = 1.5;
    public DateTime CreatedAt { get; set; } = DateTime.Now;

    public abstract Annot Clone();
    public abstract RectD Bounds();
    public abstract void Move(double dx, double dy);
    /// <summary>픽셀 가리기 계열 — 출력 시 배경에 먼저 확정된다.</summary>
    [JsonIgnore] public virtual bool IsMask => false;
    /// <summary>시선 유도 계열 — 마지막에 그림자 레이어로 합성된다.</summary>
    [JsonIgnore] public virtual bool IsShade => false;
    [JsonIgnore] public abstract string KindLabel { get; }

    protected T CopyBase<T>(T c) where T : Annot
    {
        c.Id = Id; c.Color = Color; c.Width = Width; c.Outline = Outline;
        c.OutlineColor = OutlineColor; c.OutlineWidth = OutlineWidth; c.CreatedAt = CreatedAt;
        return c;
    }
}

public sealed class StrokeAnnot : Annot
{
    /// <summary>다 그은 획의 점은 바꾸지 않고 통째로 갈아 끼운다. 그래서 실행 취소 기록의 사본들이 한 벌을 함께 쓴다.</summary>
    public List<Pt> Points { get; set; } = new();
    public bool Highlighter { get; set; }
    public double Opacity { get; set; } = 1;
    public override string KindLabel => Highlighter ? "형광펜" : "펜";
    public override Annot Clone() => CopyBase(new StrokeAnnot { Points = Points, Highlighter = Highlighter, Opacity = Opacity });
    public override RectD Bounds()
    {
        if (Points.Count == 0) return default;
        double l = Points.Min(p => p.X), t = Points.Min(p => p.Y), r = Points.Max(p => p.X), b = Points.Max(p => p.Y);
        return new RectD(l, t, r - l, b - t).Inflate(Width / 2);
    }
    public override void Move(double dx, double dy)
    {
        Points = Points.ConvertAll(p => new Pt(p.X + dx, p.Y + dy));
    }
}

public class LineAnnot : Annot
{
    public Pt P1 { get; set; }
    public Pt P2 { get; set; }
    public override string KindLabel => "직선";
    public override Annot Clone() => CopyBase(new LineAnnot { P1 = P1, P2 = P2 });
    public override RectD Bounds() => RectD.FromPoints(P1, P2).Inflate(Width / 2 + 2);
    public override void Move(double dx, double dy) { P1 = new Pt(P1.X + dx, P1.Y + dy); P2 = new Pt(P2.X + dx, P2.Y + dy); }
}

public sealed class ArrowAnnot : LineAnnot
{
    public double Head { get; set; } = 15;
    public override string KindLabel => "화살표";
    public override Annot Clone() => CopyBase(new ArrowAnnot { P1 = P1, P2 = P2, Head = Head });
    public override RectD Bounds() => RectD.FromPoints(P1, P2).Inflate(Head + Width);
}

public abstract class BoxAnnot : Annot
{
    public RectD Rect { get; set; }
    public override RectD Bounds() => Rect.Inflate(Width / 2 + 1);
    public override void Move(double dx, double dy) => Rect = Rect.Offset(dx, dy);
}

public sealed class RectAnnot : BoxAnnot
{
    public override string KindLabel => "사각형";
    public override Annot Clone() => CopyBase(new RectAnnot { Rect = Rect });
}

public sealed class EllipseAnnot : BoxAnnot
{
    public override string KindLabel => "타원";
    public override Annot Clone() => CopyBase(new EllipseAnnot { Rect = Rect });
}

/// <summary>불투명 가리기. 출력에서 해당 픽셀을 단색으로 확정한다(정보 제거).</summary>
public sealed class RedactAnnot : BoxAnnot
{
    public override bool IsMask => true;
    public override string KindLabel => "불투명 가리기";
    public override Annot Clone() => CopyBase(new RedactAnnot { Rect = Rect });
    public override RectD Bounds() => Rect;
}

/// <summary>모자이크. 블록 평균으로 픽셀을 바꾸지만 정보를 완전히 제거한다고 보장하지 않는다.</summary>
public sealed class MosaicAnnot : BoxAnnot
{
    public double Block { get; set; } = 12;
    public override bool IsMask => true;
    public override string KindLabel => "모자이크";
    public override Annot Clone() => CopyBase(new MosaicAnnot { Rect = Rect, Block = Block });
    public override RectD Bounds() => Rect;
}

public sealed class SpotlightAnnot : BoxAnnot
{
    public double Shade { get; set; } = 0.62;
    public bool Ellipse { get; set; }
    public override bool IsShade => true;
    public override string KindLabel => "스포트라이트";
    public override Annot Clone() => CopyBase(new SpotlightAnnot { Rect = Rect, Shade = Shade, Ellipse = Ellipse });
    public override RectD Bounds() => Rect;
}

/// <summary>터미널 한 줄 강조 — 가로 전체 띠를 밝게 남기고 나머지를 어둡게.</summary>
public sealed class FocusLineAnnot : Annot
{
    public double Top { get; set; }
    public double Height { get; set; } = 30;
    public double Shade { get; set; } = 0.62;
    public override bool IsShade => true;
    public override string KindLabel => "한 줄 강조";
    public override Annot Clone() => CopyBase(new FocusLineAnnot { Top = Top, Height = Height, Shade = Shade });
    public override RectD Bounds() => new(0, Top, 1e6, Height);
    public override void Move(double dx, double dy) => Top += dy;
}

public sealed class NumberAnnot : Annot
{
    public Pt Center { get; set; }
    public int Value { get; set; }
    public double Diameter { get; set; } = 36;
    public string TextColor { get; set; } = "#FFFFFF";
    public override string KindLabel => "번호";
    public override Annot Clone() => CopyBase(new NumberAnnot { Center = Center, Value = Value, Diameter = Diameter, TextColor = TextColor });
    public override RectD Bounds() => new(Center.X - Diameter / 2, Center.Y - Diameter / 2, Diameter, Diameter);
    public override void Move(double dx, double dy) => Center = new Pt(Center.X + dx, Center.Y + dy);
}

public sealed class TextAnnot : Annot
{
    public Pt Position { get; set; }
    public string Text { get; set; } = "";
    public double FontSize { get; set; } = 26;
    public string Font { get; set; } = "Malgun Gothic";
    public bool Bold { get; set; } = true;
    public string? BackColor { get; set; }
    /// <summary>렌더러가 계산해 둔 크기(히트 테스트용). 저장하지 않는다.</summary>
    [JsonIgnore] public RectD Measured { get; set; }
    public override string KindLabel => "텍스트";
    public override Annot Clone() => CopyBase(new TextAnnot
    { Position = Position, Text = Text, FontSize = FontSize, Font = Font, Bold = Bold, BackColor = BackColor, Measured = Measured });
    public override RectD Bounds() => Measured.W > 0
        ? Measured
        : new RectD(Position.X, Position.Y, Math.Max(FontSize, Text.Length * FontSize * 0.8), FontSize * 1.4 * Math.Max(1, Text.Split('\n').Length));
    public override void Move(double dx, double dy)
    {
        Position = new Pt(Position.X + dx, Position.Y + dy);
        Measured = Measured.Offset(dx, dy);
    }
}

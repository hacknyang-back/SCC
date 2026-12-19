using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Native;
using HackNyang.SCC.Theme;

namespace HackNyang.SCC.Overlay;

/// <summary>
/// 도구별 마우스 커서. Windows 가 직접 움직이는 진짜 커서라서 화면을 다시 그리지 않고 지연도 없다.
/// 모든 커서는 흰 선과 어두운 테두리를 함께 써서 밝은 화면과 어두운 화면 모두에서 보인다.
/// </summary>
public static class ToolCursors
{
    private const double MaxDip = 220;
    private static readonly Dictionary<string, Cursor> Cache = new();
    private static readonly Brush Dark = Frozen(Color.FromArgb(0xE6, 0x12, 0x14, 0x1A));
    private static readonly Brush Halo = Frozen(Color.FromArgb(0x99, 0, 0, 0));
    private static readonly Brush Coral = Frozen(Color.FromRgb(0xFF, 0x7A, 0x4D));

    /// <summary>펜·형광펜: 실제 굵기의 점과 도구 그림.</summary>
    public static Cursor Brush(string icon, Color color, double diameter, double dpi)
    {
        double d = Math.Clamp(diameter, 4, MaxDip - 60);
        return Get($"b|{icon}|{color}|{d:0.0}|{dpi}", d / 2 + 34, dpi, dc =>
        {
            var c = new Point();
            dc.DrawEllipse(null, new Pen(Halo, 1.2), c, d / 2 + 2.1, d / 2 + 2.1);
            dc.DrawEllipse(new SolidColorBrush(color), new Pen(Brushes.White, 1.5), c, d / 2 + 0.75, d / 2 + 0.75);
            Badge(dc, icon, d / 2 * 0.71 + 5);
        });
    }

    /// <summary>지우개: 원이 곧 지워지는 범위다.</summary>
    public static Cursor Eraser(double diameter, double dpi)
    {
        double r = Math.Clamp(diameter, 6, MaxDip) / 2;
        return Get($"e|{r:0.0}|{dpi}", r + 34, dpi, dc =>
        {
            var c = new Point();
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(46, 255, 255, 255)), new Pen(Dark, 4.2), c, r, r);
            dc.DrawEllipse(null, new Pen(Brushes.White, 1.8), c, r, r);
            dc.DrawEllipse(Dark, null, c, 2.4, 2.4);
            dc.DrawEllipse(Brushes.White, null, c, 1.3, 1.3);
            Badge(dc, "eraser", r * 0.71 + 5);
        });
    }

    /// <summary>끌어서 그리는 도구: 가운데가 비어 정확한 지점이 보이는 십자.</summary>
    public static Cursor Cross(string icon, Color? color, double dpi) => Get($"c|{icon}|{color}|{dpi}", 42, dpi, dc =>
    {
        foreach (var pen in new[] { Round(Dark, 4), Round(Brushes.White, 1.7) })
            foreach (var (x, y) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                dc.DrawLine(pen, new Point(x * 5, y * 5), new Point(x * 13, y * 13));
        if (color is { } c)
        {
            dc.DrawEllipse(Dark, null, new Point(), 3, 3);
            dc.DrawEllipse(new SolidColorBrush(c), null, new Point(), 2, 2);
        }
        Badge(dc, icon, 10);
    });

    /// <summary>텍스트: 실제로 써질 글자 높이의 세로 막대.</summary>
    public static Cursor Text(Color color, double height, double dpi)
    {
        double h = Math.Clamp(height, 16, MaxDip - 20);
        // 누른 곳이 글자의 왼쪽 위가 된다.
        return Get($"t|{color}|{h:0}|{dpi}", h + 34, dpi, dc =>
        {
            foreach (var pen in new[] { Round(Dark, 4.4), Round(Brushes.White, 2) })
            {
                dc.DrawLine(pen, new Point(0, 0), new Point(0, h));
                dc.DrawLine(pen, new Point(-4, 0), new Point(4, 0));
                dc.DrawLine(pen, new Point(-4, h), new Point(4, h));
            }
            Badge(dc, "text", 8);
        });
    }

    /// <summary>번호: 다음에 찍힐 번호를 같은 크기로 미리 보여 준다.</summary>
    public static Cursor Number(int value, Color fill, Color text, double diameter, double dpi)
    {
        double r = Math.Clamp(diameter, 12, MaxDip) / 2;
        return Get($"n|{value}|{fill}|{text}|{r:0.0}|{dpi}", r + 4, dpi, dc =>
        {
            var c = new Point();
            dc.DrawEllipse(null, new Pen(Halo, 1.2), c, r + 2.2, r + 2.2);
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(0xB8, fill.R, fill.G, fill.B)), new Pen(Brushes.White, 1.6), c, r + 0.8, r + 0.8);
            var s = value.ToString(CultureInfo.InvariantCulture);
            var ft = new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                r * 2 * (s.Length >= 3 ? 0.42 : s.Length == 2 ? 0.5 : 0.58), new SolidColorBrush(text), 1);
            dc.DrawText(ft, new Point(-ft.Width / 2, -ft.Height / 2));
        });
    }

    /// <summary>커서 오른쪽 아래의 작은 도구 그림. 지금 무엇을 들고 있는지 보여 준다.</summary>
    private static void Badge(DrawingContext dc, string icon, double at)
    {
        const double size = 22;
        dc.PushTransform(new TranslateTransform(at, at));
        dc.DrawRoundedRectangle(Dark, new Pen(new SolidColorBrush(Color.FromArgb(0xCC, 255, 255, 255)), 1), new Rect(0, 0, size, size), 6, 6);
        dc.PushTransform(new MatrixTransform(15 / 24.0, 0, 0, 15 / 24.0, 3.5, 3.5));
        dc.DrawGeometry(null, Round(icon == "eraser" ? Coral : Brushes.White, 2.2), Icons.Geometry(icon));
        dc.Pop();
        dc.Pop();
    }

    private static Cursor Get(string key, double half, double dpi, Action<DrawingContext> draw)
    {
        if (Cache.TryGetValue(key, out var cached)) return cached;
        int hot = (int)Math.Ceiling(half * dpi), px = hot * 2 + 1;
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.PushTransform(new MatrixTransform(dpi, 0, 0, dpi, hot + 0.5, hot + 0.5));
            draw(dc);
            dc.Pop();
        }
        var rtb = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        Cursor cursor;
        var handle = NativeMethods.CreateIconOrCursor(rtb, hot);
        if (handle == IntPtr.Zero) cursor = Cursors.Cross;
        else cursor = CursorInteropHelper.Create(new IconHandle(handle));
        if (Cache.Count >= 32) Cache.Clear();
        Cache[key] = cursor;
        return cursor;
    }

    private static Pen Round(Brush b, double w) => new(b, w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
    private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    private sealed class IconHandle : SafeHandle
    {
        public IconHandle(IntPtr h) : base(IntPtr.Zero, true) => SetHandle(h);
        public override bool IsInvalid => handle == IntPtr.Zero;
        protected override bool ReleaseHandle() => NativeMethods.DestroyIcon(handle);
    }
}

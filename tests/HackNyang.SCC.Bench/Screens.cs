using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HackNyang.SCC.Annotation;

namespace HackNyang.SCC.Bench;

/// <summary>진짜 화면을 찍지 않고 만든 강의 화면: 글자가 많은 창, 단색 바탕, 사진처럼 잔무늬가 있는 칸.</summary>
internal static class Screens
{
    public static BitmapSource Make(int w, int h, int seed)
    {
        var rnd = new Random(seed);
        var photo = new byte[640 * 360 * 4];
        for (int y = 0, i = 0; y < 360; y++)
            for (int x = 0; x < 640; x++, i += 4)
            {
                photo[i] = (byte)(x / 4 + rnd.Next(24)); photo[i + 1] = (byte)(y / 3 + rnd.Next(24)); photo[i + 2] = (byte)((x + y) / 6 + rnd.Next(24)); photo[i + 3] = 255;
            }
        var picture = BitmapSource.Create(640, 360, 96, 96, PixelFormats.Bgra32, null, photo, 640 * 4);
        var face = new Typeface("Consolas");
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x12, 0x14, 0x1A)), null, new Rect(0, 0, w, h));
            dc.DrawRectangle(Brushes.White, null, new Rect(w * 0.55, 40, w * 0.42, h - 120));
            for (int y = 30, n = 0; y < h - 60; y += 20, n++)
            {
                var text = $"{seed:000}:{n:000} student@lab:~$ systemctl status service-{rnd.Next(10000)} --no-pager  0x{rnd.Next():x8}";
                dc.DrawText(new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, 14, Brushes.LightGreen, 1.0) { MaxTextWidth = w * 0.52, MaxLineCount = 1 }, new Point(20, y));
                if (n % 2 == 0) dc.DrawText(new FormattedText("설정 " + text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, 13, Brushes.Black, 1.0) { MaxTextWidth = w * 0.4, MaxLineCount = 1 }, new Point(w * 0.56, y + 30));
            }
            dc.DrawImage(picture, new Rect(w * 0.6, h * 0.5, 640, 360));
        }
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(v);
        return PixelTools.Copy(rtb);
    }

    /// <summary>사진이나 영상이 화면을 채운 경우: 부드럽게 바뀌는 색에 약한 잔무늬.</summary>
    public static BitmapSource Photo(int w, int h)
    {
        var rnd = new Random(5);
        var px = new byte[w * h * 4];
        for (int y = 0, i = 0; y < h; y++)
            for (int x = 0; x < w; x++, i += 4)
            {
                double a = Math.Sin(x / 310.0) + Math.Cos(y / 170.0) + Math.Sin((x + y) / 97.0) * 0.4;
                int n = rnd.Next(4);
                px[i] = (byte)(120 + a * 40 + n); px[i + 1] = (byte)(110 + a * 45 + n); px[i + 2] = (byte)(130 - a * 38 + n); px[i + 3] = 255;
            }
        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
        bmp.Freeze();
        return bmp;
    }

    /// <summary>손으로 그은 것 같은 획.</summary>
    public static StrokeAnnot Stroke(int seed, int points, int w, int h)
    {
        var rnd = new Random(seed);
        double x = rnd.Next(100, w - 100), y = rnd.Next(100, h - 100), a = rnd.NextDouble() * 6;
        var s = new StrokeAnnot { Width = 4 };
        for (int i = 0; i < points; i++)
        {
            a += (rnd.NextDouble() - 0.5) * 0.5;
            x = Math.Clamp(x + Math.Cos(a) * 3, 0, w); y = Math.Clamp(y + Math.Sin(a) * 3, 0, h);
            s.Points.Add(new Pt(x, y));
        }
        return s;
    }
}

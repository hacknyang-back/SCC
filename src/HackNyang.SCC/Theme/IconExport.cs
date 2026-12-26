using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HackNyang.SCC.Theme;

/// <summary>Snap 마스코트를 다중 크기 .ico 로 저장한다(개발용: HackNyang.SCC.exe --export-icon 경로).</summary>
public static class IconExport
{
    /// <summary>README·소개용 PNG(개발용: --export-art 폴더).</summary>
    public static void WriteArt(string folder)
    {
        Directory.CreateDirectory(folder);
        foreach (var px in new[] { 128, 512 }) Save(SnapArt.Bitmap(px), Path.Combine(folder, $"snap-{px}.png"));
        Save(Hero(), Path.Combine(folder, "hero.png"));
    }

    /// <summary>마스코트 그림은 바탕이 투명해서 화면 저장과 따로 쓴다.</summary>
    private static void Save(BitmapSource bmp, string path)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    /// <summary>README 머리 그림. 제품 카드와 같은 남색·코랄 바탕.</summary>
    private static BitmapSource Hero()
    {
        const int w = 1280, h = 480;
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            var coral = new SolidColorBrush(Color.FromRgb(0xFE, 0x75, 0x57));
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x0B, 0x17, 0x2C), Color.FromRgb(0x06, 0x0D, 0x1B), 90), null, new Rect(0, 0, w, h));
            dc.DrawRectangle(coral, null, new Rect(0, h - 8, w, 8));
            dc.DrawImage(SnapArt.Bitmap(380), new Rect(84, 48, 380, 380));
            void T(string s, double size, FontWeight weight, Brush b, double y)
            {
                var ft = new FormattedText(s, CultureInfo.GetCultureInfo("ko-KR"), FlowDirection.LeftToRight,
                    new Typeface(new FontFamily("Segoe UI, Malgun Gothic"), FontStyles.Normal, weight, FontStretches.Normal), size, b, 1);
                dc.DrawText(ft, new Point(530, y));
            }
            T("HackNyang SCC", 72, FontWeights.Bold, Brushes.White, 112);
            T("Screen Capture Center", 32, FontWeights.SemiBold, coral, 208);
            T("멈추고, 표시하고, Esc 한 번에 원래 화면으로", 28, FontWeights.Normal, new SolidColorBrush(Color.FromRgb(0xC9, 0xCF, 0xDA)), 282);
        }
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        return rtb;
    }

    public static void Write(string path)
    {
        int[] sizes = { 16, 20, 24, 32, 40, 48, 60, 64, 128, 256 };
        var pngs = new byte[sizes.Length][];
        for (int i = 0; i < sizes.Length; i++)
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(SnapArt.Bitmap(sizes[i])));
            using var ms = new MemoryStream();
            enc.Save(ms);
            pngs[i] = ms.ToArray();
        }
        using var fs = File.Create(path);
        using var w = new BinaryWriter(fs);
        w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
        int offset = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++)
        {
            w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            w.Write((byte)0); w.Write((byte)0);
            w.Write((short)1); w.Write((short)32);
            w.Write(pngs[i].Length);
            w.Write(offset);
            offset += pngs[i].Length;
        }
        foreach (var p in pngs) w.Write(p);
    }
}

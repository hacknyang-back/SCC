using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HackNyang.SCC.Theme;

/// <summary>
/// 공식 캐릭터 Snap(스냅). HackNyang 홈페이지의 Snap 카드 그림이다.
/// Assets\snap.png(카드 전체)와 Assets\snap-face.png(얼굴을 가까이 잡은 것)는 tools\brand_crop.py 가 만든다.
/// 그림을 코드로 고치거나 바탕·테두리·그림자를 덧두르지 않는다. 출처는 docs\brand\PROVENANCE.md.
/// </summary>
public static class SnapArt
{
    /// <summary>이 크기까지는 얼굴, 그보다 크면 카드 전체.</summary>
    public const int FaceUpTo = 48;

    private static readonly BitmapSource Card = Load("snap.png");
    private static readonly BitmapSource Face = Load("snap-face.png");

    /// <summary>화면에 놓을 그림. size 는 놓일 크기다.</summary>
    public static BitmapSource Image(double size) => size <= FaceUpTo ? Face : Card;

    /// <summary>정사각 투명 배경 래스터(트레이·ICO·문서용).</summary>
    public static BitmapSource Bitmap(int px)
    {
        var picture = new DrawingGroup();
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
        picture.Children.Add(new ImageDrawing(Image(px), new Rect(0, 0, px, px)));
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen()) dc.DrawDrawing(picture);
        var rtb = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }

    private static BitmapSource Load(string name)
    {
        using var stream = typeof(SnapArt).Assembly.GetManifestResourceStream(name)!;
        var frame = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        frame.Freeze();
        return frame;
    }
}

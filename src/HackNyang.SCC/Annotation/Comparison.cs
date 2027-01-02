using System;
using System.Linq;
using System.Windows.Media.Imaging;

namespace HackNyang.SCC.Annotation;

internal static class Comparison
{
    public static bool Aligned(Scene a, Scene b) =>
        a.PixelWidth == b.PixelWidth && a.PixelHeight == b.PixelHeight &&
        a.ScreenRect == b.ScreenRect && a.Source == b.Source && a.State.Crop == b.State.Crop;

    public static BitmapSource Render(Scene side, Scene other)
    {
        if ((side.Protected || other.Protected) && !Aligned(side, other))
            throw new InvalidOperationException("보호 위치를 대조할 수 없습니다.");
        var state = side.State.Clone();
        foreach (var mask in other.State.Objects.OfType<BoxAnnot>().Where(o => o.IsMask))
            state.Objects.Add(new RedactAnnot { Rect = mask.Rect, Color = "#141414" });
        return Renderer.Flatten(side.Image, state);
    }
}

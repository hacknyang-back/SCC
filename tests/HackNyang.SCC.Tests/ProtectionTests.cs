using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Session;

namespace HackNyang.SCC.Tests;

public class ProtectionTests
{
    internal static Scene Private(Color secret)
    {
        var scene = new Scene { Image = Img.Solid(120, 80, Colors.Bisque, new Int32Rect(30, 20, 21, 17), secret) };
        scene.Apply(s => s.Objects.Add(new MosaicAnnot { Rect = new(23, 15, 29, 26), Block = 8 }));
        scene.Apply(s => s.Objects.Add(new RedactAnnot { Rect = new(30.01, 20, 20.04, 17), Color = "#121212" }));
        scene.Apply(s => s.Crop = new(5, 5, 108, 68));
        scene.Apply(s => s.Objects.Add(new LineAnnot { P1 = new(10, 50), P2 = new(90, 50) }));
        return scene;
    }

    [Fact]
    public void Clear_undo_region_and_scaled_views_respect_protection() => Sta.Run(() =>
    {
        var a = Private(Colors.Magenta);
        var b = Private(Colors.Lime);
        static BitmapSource Scaled(Scene s)
        {
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.PushTransform(new MatrixTransform(.78, 0, 0, .78, -2.4, 3.1));
                Renderer.RenderScene(dc, s.Image, s.State);
            }
            var bitmap = new RenderTargetBitmap(100, 80, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(dv);
            return bitmap;
        }
        Assert.True(Scene.SamePixels(Scaled(a), Scaled(b)));
        Assert.True(Scene.SamePixels(UI.SessionWindow.MakeThumbnail(a, 36), UI.SessionWindow.MakeThumbnail(b, 36)));
        foreach (var s in new[] { a, b })
        {
            s.ClearInk(1);
            Assert.All(s.State.Objects, m => Assert.True(m.IsMask));
            while (s.StepInk(false)) Assert.Equal(2, s.State.Objects.Count(o => o.IsMask));
            while (s.StepInk(true)) Assert.NotNull(s.State.Crop);
            var part = Renderer.Flatten(s.Image, s.DisplayState(true), region: new(0, 0, 120, 80));
            Assert.Equal((108, 68), (part.PixelWidth, part.PixelHeight));
            Assert.Equal(Colors.Bisque, Img.At(part, 1, 1));
            Assert.Equal(Color.FromRgb(18, 18, 18), Img.At(part, 25, 15));
            Assert.Equal(Colors.Black, Img.At(Renderer.Flatten(s.Image, s.State, region: new(0,0,2,2)), 0, 0));
        }
    });

    [Fact]
    public void Mosaic_does_not_sample_outside_crop() => Sta.Run(() =>
    {
        var state = new SceneState { Crop = new(20, 0, 40, 40), Objects =
            { new MosaicAnnot { Rect = new(10, 5, 20, 30), Block = 20 } } };
        var image = Img.Solid(60, 40, Colors.White, new Int32Rect(0, 0, 20, 40), Colors.Magenta);
        Assert.True(Scene.SamePixels(Img.Solid(40, 40, Colors.White), Renderer.Flatten(image, state)));
    });

    [Fact]
    public void Every_reopened_review_frame_is_independent_of_secret_pixels() => Sta.Run(() =>
    {
        using var temp = new TempDir();
        BitmapSource[] Frames(Color c)
        {
            var p = LectureSession.Create(temp.Path);
            p.Track(Private(c));
            var result = Exporter.ExportStudent("A", LectureSession.Open(p.Folder).Scenes,
                Path.Combine(temp.Path, "student"), true, true);
            return result.Files.Where(f => f.EndsWith(".png")).Select(f => SceneSerializer.LoadPng(Path.Combine(result.Folder, f))).ToArray();
        }
        var a = Frames(Colors.Magenta);
        var b = Frames(Colors.Blue);
        Assert.Equal(2, a.Length);
        Assert.Equal(a.Length, b.Length);
        foreach (var (x, y) in a.Zip(b))
        {
            Assert.True(Scene.SamePixels(x, y));
            Assert.Equal(Colors.Bisque, Img.At(x, 1, 1));
            Assert.Equal(Color.FromRgb(18, 18, 18), Img.At(x, 45, 31));
        }
    });
}

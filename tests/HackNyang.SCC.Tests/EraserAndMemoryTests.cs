using HackNyang.SCC.Annotation;
using HackNyang.SCC.Capture;
using HackNyang.SCC.Core;

namespace HackNyang.SCC.Tests;

public class EraserTests
{
    private static StrokeAnnot Stroke(int id, double y) => new() { Id = id, Width = 4, Points = { new Pt(0, y), new Pt(100, y) } };

    [Fact]
    public void Circle_radius_is_the_exact_erase_range()
    {
        var objs = new List<Annot> { Stroke(1, 50) };
        // 획 두께 4 의 가장자리는 y=52. 반지름 10 인 원은 y=62 까지 닿는다.
        Assert.Single(Eraser.Targets(objs, new Pt(50, 61.9), 10));
        Assert.Empty(Eraser.Targets(objs, new Pt(50, 62.1), 10));
    }

    [Fact]
    public void Erases_everything_touched_by_circle()
    {
        var objs = new List<Annot> { Stroke(1, 50), Stroke(2, 58), Stroke(3, 200) };
        Assert.Equal(new[] { 1, 2 }, Eraser.Targets(objs, new Pt(50, 54), 10).Select(o => o.Id));
    }

    [Fact]
    public void Redaction_under_a_stroke_is_not_erased_with_it()
    {
        var mask = new RedactAnnot { Id = 9, Rect = new RectD(0, 0, 100, 100) };
        var objs = new List<Annot> { mask, Stroke(1, 50) };
        Assert.Equal(new[] { 1 }, Eraser.Targets(objs, new Pt(50, 50), 10).Select(o => o.Id));
        Assert.Empty(Eraser.Targets(objs, new Pt(50, 90), 10, allowBackdrop: false));
        Assert.Equal(new[] { 9 }, Eraser.Targets(objs, new Pt(50, 90), 10).Select(o => o.Id));
    }

    [Fact]
    public void Fast_drag_leaves_no_gap()
    {
        var pts = Eraser.Path(new Pt(0, 0), new Pt(300, 0), 10).ToList();
        Assert.Equal(new Pt(300, 0), pts[^1]);
        double prev = 0;
        foreach (var p in pts) { Assert.True(p.X - prev <= 10); prev = p.X; }
    }

    [Fact]
    public void Eraser_size_is_clamped_and_old_settings_get_defaults()
    {
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, "settings.json"), "{\"schemaVersion\":1,\"pen\":{\"widthDip\":7}}");
        var s = new SettingsStore(dir.Path).Load();
        Assert.Equal(28, s.Eraser.SizeDip);
        Assert.Equal(7, s.Pen.WidthDip);
        Assert.Equal("[", s.Hotkeys.Annotation["sizeDown"]);
        s.Eraser.SizeDip = 9999;
        Assert.Equal(EraserSettings.Max, s.Normalize().Eraser.SizeDip);
        Assert.True(HotkeyGesture.TryParse("]", out var g));
        Assert.Equal("]", g.ToString());
    }
}

public class SceneMemoryTests
{
    [Fact]
    public void Settled_scene_restores_identical_pixels_and_uses_less_memory() => Sta.Run(() =>
    {
        var img = Img.Gradient(640, 400);
        var s = new Scene { Image = img };
        long raw = s.EstimatedBytes;
        s.Pixels.Settle();
        Assert.True(s.Pixels.IsSettled);
        Assert.True(s.EstimatedBytes < raw / 2, $"{s.EstimatedBytes} / {raw}");
        Assert.True(Scene.SamePixels(img, s.Image));
        Assert.Equal(640, s.PixelWidth);
    });

    [Fact]
    public void Compressed_bytes_alone_restore_the_picture() => Sta.Run(() =>
    {
        var img = Img.Gradient(320, 200);
        using var ms = new MemoryStream(PixelTools.EncodePng(img));
        Assert.True(Scene.SamePixels(img, PixelTools.Decode(ms)));
    });

    [Fact]
    public void Recall_keeps_more_scenes_once_they_are_settled() => Sta.Run(() =>
    {
        var store = new RecallStore { MaxScenes = 50, CacheBytes = 3L * 400 * 300 * 4 };
        for (int i = 0; i < 12; i++)
        {
            var s = new Scene { Image = Img.Gradient(400, 300 + i), Kept = true };
            store.Offer(s);
            s.Pixels.Settle();
        }
        Assert.Equal(12, store.Scenes.Count);
    });

    [Fact]
    public void Opening_a_project_does_not_load_pictures_until_needed() => Sta.Run(() =>
    {
        using var dir = new TempDir();
        var img = Img.Gradient(300, 200);
        SceneSerializer.SaveToFolder(new Scene { Image = img, Title = "t" }, dir.Path);
        var s = SceneSerializer.LoadFromFolder(dir.Path);
        Assert.Equal(0, s.EstimatedBytes);
        Assert.Equal((300, 200), (s.PixelWidth, s.PixelHeight));
        Assert.True(Scene.SamePixels(img, s.Image));
    });

    [Fact]
    public void Region_output_matches_cropped_full_output() => Sta.Run(() =>
    {
        var img = Img.Gradient(400, 300);
        var st = new SceneState { Objects = { new StrokeAnnot { Color = "#FF4040", Width = 6, Points = { new Pt(10, 10), new Pt(350, 250) } },
            new RedactAnnot { Rect = new RectD(100, 80, 60, 40), Color = "#111111" } } };
        var r = new RectD(90, 70, 120, 90);
        Assert.True(Scene.SamePixels(Renderer.Crop(Renderer.Flatten(img, st), r), Renderer.Flatten(img, st, region: r)));
    });
}

using System.Windows;
using System.Windows.Media;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Capture;
using HackNyang.SCC.Core;
using HackNyang.SCC.Session;

namespace HackNyang.SCC.Tests;

public class RedactionTests
{
    private static readonly Color Secret = Colors.Magenta;

    [Fact]
    public void Redaction_is_opaque_even_if_the_color_has_alpha() => Sta.Run(() =>
    {
        var img = Img.Solid(60, 40, Secret);
        var st = new SceneState { Objects = { new RedactAnnot { Rect = new RectD(0, 0, 60, 40), Color = "#40111111" } } };
        Assert.Equal(Color.FromRgb(0x11, 0x11, 0x11), Img.At(Renderer.Flatten(img, st), 30, 20));
    });

    [Fact]
    public void Redaction_covers_partly_touched_edge_pixels_completely() => Sta.Run(() =>
    {
        var img = Img.Solid(60, 40, Secret);
        var st = new SceneState { Objects = { new RedactAnnot { Rect = new RectD(10.4, 10.4, 20.3, 10.3), Color = "#111111" } } };
        var o = Renderer.Flatten(img, st);
        foreach (var (x, y) in new[] { (10, 15), (30, 15), (20, 10), (20, 20) })
            Assert.Equal(Color.FromRgb(0x11, 0x11, 0x11), Img.At(o, x, y));
    });

    [Fact]
    public void Mosaic_covers_partly_touched_edge_pixels() => Sta.Run(() =>
    {
        // x = 30 만 색이 다르다. 모자이크가 30.2 까지 덮으면 그 칸도 섞여야 한다.
        var img = Img.Solid(60, 40, Colors.White, new Int32Rect(30, 0, 1, 40), Secret);
        var st = new SceneState { Objects = { new MosaicAnnot { Rect = new RectD(10.7, 5, 19.5, 20), Block = 12 } } };
        Assert.NotEqual(Secret, Img.At(Renderer.Flatten(img, st), 30, 10));
    });
}

public class RecallKeepTests
{
    [Fact]
    public void Kept_scene_survives_newer_scenes() => Sta.Run(() =>
    {
        var store = new RecallStore { MaxScenes = 3 };
        var kept = new Scene { Image = Img.Solid(4, 4, Colors.White), Kept = true };
        store.Offer(kept);
        for (int i = 0; i < 6; i++) store.Offer(new Scene { Image = Img.Solid(4, 4, Colors.White), EverAnnotated = true });
        Assert.True(store.Contains(kept));
        Assert.Equal(3, store.Scenes.Count);
    });

    [Fact]
    public void Kept_scene_is_accepted_even_when_automatic_history_is_off() => Sta.Run(() =>
    {
        var store = new RecallStore { Enabled = false };
        store.Offer(new Scene { Image = Img.Solid(4, 4, Colors.White), EverAnnotated = true });
        Assert.Empty(store.Scenes);
        store.Offer(new Scene { Image = Img.Solid(4, 4, Colors.White), Kept = true });
        Assert.Single(store.Scenes);
    });
}

public class BlackScreenTests
{
    [Fact]
    public void Black_console_with_a_short_prompt_is_not_reported_as_blocked()
    {
        int w = 1920, h = 1080;
        var px = new byte[w * h * 4];
        Assert.True(ScreenCapturer.LooksBlack(px, w, h));
        for (int x = 9; x < 90; x++) { int i = (5 * w + x) * 4; px[i] = px[i + 1] = px[i + 2] = 170; } // 왼쪽 위의 프롬프트 한 줄
        Assert.False(ScreenCapturer.LooksBlack(px, w, h));
    }
}

public class DamagedInputTests
{
    [Theory]
    [InlineData("1.5")]
    [InlineData("99999999999")]
    [InlineData("\"x\"")]
    public void Odd_schema_version_does_not_stop_the_app_from_starting(string version)
    {
        using var d = new TempDir();
        var store = new SettingsStore(d.Path);
        File.WriteAllText(store.FilePath, "{ \"schemaVersion\": " + version + ", \"pen\": { \"widthDip\": 7 } }");
        Assert.NotNull(store.Load());
        Assert.NotEmpty(Directory.GetFiles(d.Path, "settings.*-*.json")); // 원본 사본이 남는다
    }

    [Fact]
    public void Wrong_date_format_in_the_file_name_rule_falls_back()
    {
        var name = FileNaming.Expand("{date:q}_{seq:000}", new DateTime(2026, 12, 23), 1);
        Assert.Equal("20261223_001", name);
    }

    [Fact]
    public void Number_format_that_never_changes_does_not_stall_saving()
    {
        using var d = new TempDir();
        File.WriteAllText(Path.Combine(d.Path, "abc.png"), "");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var path = FileNaming.NextPath(d.Path, "{seq:abc}", ".png", DateTime.Now);
        Assert.Equal("abc_2.png", Path.GetFileName(path));
        Assert.True(sw.ElapsedMilliseconds < 500, $"{sw.ElapsedMilliseconds}ms");
    }

    [Fact]
    public void Redaction_color_in_settings_is_always_opaque()
    {
        var s = new AppSettings();
        s.Mask.RedactColor = "#80112233";
        Assert.Equal("#112233", s.Normalize().Mask.RedactColor);
    }

    [Fact]
    public void Project_file_cannot_point_outside_its_own_folder() => Sta.Run(() =>
    {
        using var d = new TempDir();
        var a = LectureSession.Create(d.Path, "A");
        var scene = new Scene { Image = Img.Solid(8, 8, Colors.White) };
        a.Track(scene); a.End();
        var b = LectureSession.Create(d.Path, "B");
        b.Doc.Scenes.Add(Path.Combine("..", "..", "A", "scenes", a.Doc.Scenes[0]));
        b.End();
        Assert.Empty(LectureSession.Open(b.Folder).Scenes);
    });

    [Fact]
    public void Reordering_keeps_scenes_that_could_not_be_opened() => Sta.Run(() =>
    {
        using var d = new TempDir();
        var s = LectureSession.Create(d.Path, "강의");
        for (int i = 0; i < 3; i++)
        {
            var scene = new Scene { Image = Img.Solid(8, 8, Colors.White) };
            scene.Apply(st => st.Objects.Add(new RectAnnot { Id = 1, Rect = new RectD(1, 1, 4, 4) }));
            s.Track(scene);
        }
        s.End();
        var broken = s.Doc.Scenes[1];
        File.WriteAllText(Path.Combine(s.Folder, "scenes", broken, "scene.json"), "{");
        var open = LectureSession.Open(s.Folder);
        Assert.Equal(2, open.Scenes.Count);
        open.Reorder(open.Scenes.AsEnumerable().Reverse().ToList());
        Assert.Contains(broken, LectureSession.Open(s.Folder).Doc.Scenes);
    });
}

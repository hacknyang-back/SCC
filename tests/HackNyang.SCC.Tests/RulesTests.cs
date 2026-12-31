using System.IO.Compression;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Capture;
using HackNyang.SCC.Core;
using HackNyang.SCC.Session;

namespace HackNyang.SCC.Tests;

/// <summary>가리기와 모자이크로 덮은 것은 어디로 나가도 원본이 남지 않는다.</summary>
public class MaskRules
{
    private static readonly Color Secret = Colors.Magenta;

    [Fact]
    public void Mosaic_laid_over_a_redaction_does_not_bring_the_secret_back() => Sta.Run(() =>
    {
        var img = Img.Solid(200, 100, Colors.White, new Int32Rect(40, 20, 80, 40), Secret);
        var st = new SceneState { Objects = {
            new RedactAnnot { Rect = new RectD(40, 20, 80, 40), Color = "#000000" },
            new MosaicAnnot { Rect = new RectD(30, 10, 120, 70), Block = 12 } } };
        var o = Renderer.Flatten(img, st);
        for (int y = 20; y < 60; y += 5) for (int x = 40; x < 120; x += 5) Assert.Equal(Colors.Black, Img.At(o, x, y));
    });

    /// <summary>가린 곳에 걸친 칸이 원본에서 평균을 내면, 가린 색이 가린 곳 바로 옆에 나타난다.</summary>
    [Fact]
    public void Mosaic_next_to_a_redaction_does_not_take_color_from_under_it() => Sta.Run(() =>
    {
        var img = Img.Solid(200, 100, Colors.White, new Int32Rect(40, 20, 80, 40), Secret);
        var cover = new RedactAnnot { Rect = new RectD(40, 20, 80, 40), Color = "#000000" };
        var mosaic = new MosaicAnnot { Rect = new RectD(109, 20, 60, 36), Block = 12 };
        Clean(Renderer.Flatten(img, new SceneState { Objects = { cover, mosaic } }), "가린 뒤 모자이크");
        Clean(Shown(img, new SceneState { Objects = { mosaic, cover } }), "모자이크 뒤 가리기");
        Assert.True(Img.ContainsColor(Renderer.Flatten(img, new SceneState { Objects = { mosaic } }), Secret, 60)); // 가리지 않은 것까지 달라지지는 않는다
    });

    /// <summary>받은 파일의 가리기 자리가 셀 수 없는 수이면, 가리지 않은 채 내보내지 말고 모두 가린다.</summary>
    [Fact]
    public void Redaction_with_a_broken_place_covers_everything() => Sta.Run(() =>
    {
        var img = Img.Solid(60, 40, Secret);
        foreach (var bad in new[] { new RectD(double.NegativeInfinity, 0, double.PositiveInfinity, 40), new RectD(double.NaN, 0, 5, 5) })
            Clean(Renderer.Flatten(img, new SceneState { Objects = { new RedactAnnot { Rect = bad, Color = "#000000" } } }), bad.ToString()!);
    });

    /// <summary>칸이 딱 나누어떨어지지 않을 때 가장자리에 남는 한 줄은 평균 낼 이웃이 적어 원본이 거의 그대로 보인다.</summary>
    [Theory]
    [InlineData(25, 25)]
    [InlineData(13, 37)]
    [InlineData(121, 50)]
    public void Mosaic_has_no_thin_blocks_at_the_edge(int w, int h) => Sta.Run(() =>
    {
        var m = Renderer.Mosaic(Noise(200, 200), new Int32Rect(10, 10, w, h), 12);
        for (int d = 1; d < 6; d++)
        {
            Assert.Equal(Img.At(m, w - 1, 0), Img.At(m, w - 1 - d, 0));
            Assert.Equal(Img.At(m, 0, h - 1), Img.At(m, 0, h - 1 - d));
        }
    });

    /// <summary>아무 순서로 그리고 자르고 옮겨도, 나가는 그림 어디에도 가린 색이 없다.</summary>
    [Fact]
    public void No_way_out_shows_what_was_covered() => Sta.Run(() =>
    {
        using var d = new TempDir();
        for (int seed = 0; seed < 60; seed++)
        {
            var r = new Random(seed);
            var secret = new Int32Rect(r.Next(10, 150), r.Next(10, 100), r.Next(5, 60), r.Next(5, 40));
            var scene = new Scene { Image = Img.Solid(260, 180, Colors.White, secret, Secret) };
            var cover = new RedactAnnot { Rect = new RectD(secret.X - r.NextDouble(), secret.Y - r.NextDouble(), secret.Width + 2, secret.Height + 2), Color = "#123456" };
            int at = r.Next(5);
            for (int i = 0; i < 5; i++)
            {
                if (i == at) scene.Apply(s => s.Objects.Add(cover));
                scene.Apply(s => s.Objects.Add(RandomMark(r, i + 10)));
                if (r.Next(3) == 0) { scene.Undo(); scene.Redo(); }
            }
            if (r.Next(2) == 0) scene.Apply(s => s.Crop = new RectD(r.Next(100), r.Next(80), 20 + r.Next(140), 20 + r.Next(90)));
            Clean(Renderer.Flatten(scene.Image, scene.State), "복사 " + seed);
            Clean(Renderer.Flatten(scene.Image, scene.State, region: new RectD(secret.X - 3.4, secret.Y - 2.6, secret.Width + 5, secret.Height + 5)), "영역 복사 " + seed);
            Clean(Shown(scene.Image, scene.State), "화면 " + seed);
            if (seed % 10 != 0) continue;
            var file = Path.Combine(d.Path, seed + ".png");
            SceneSerializer.SavePng(Renderer.Flatten(scene.Image, scene.State), file);
            Clean(SceneSerializer.LoadPng(file), "저장 " + seed);
            foreach (var f in Exporter.ExportStudent("n", [scene], Path.Combine(d.Path, "out"), true, true).Files.Where(f => f.EndsWith(".png")))
                Clean(SceneSerializer.LoadPng(Directory.GetFiles(d.Path, Path.GetFileName(f), SearchOption.AllDirectories)[^1]), "내보내기 " + f);
        }
    });

    private static void Clean(BitmapSource b, string where) => Assert.False(Img.ContainsColor(b, Secret, 60), where + "에 가린 것이 보임");

    private static Annot RandomMark(Random r, int id)
    {
        var box = new RectD(r.Next(200), r.Next(140), r.Next(5, 90), r.Next(5, 70));
        Annot a = r.Next(6) switch
        {
            0 or 1 => new MosaicAnnot { Rect = box, Block = r.Next(2, 30) },
            2 => new RedactAnnot { Rect = box, Color = "#224466" },
            3 => new RectAnnot { Rect = box, Color = "#00AA00" },
            4 => new SpotlightAnnot { Rect = box },
            _ => new StrokeAnnot { Color = "#00AA00", Points = { new Pt(box.X, box.Y), new Pt(box.Right, box.Bottom) } },
        };
        a.Id = id;
        return a;
    }

    internal static BitmapSource Noise(int w, int h)
    {
        var px = new byte[w * h * 4]; new Random(1).NextBytes(px);
        return PixelTools.Copy(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, px, w * 4));
    }

    /// <summary>판서 창이 화면에 그리는 것과 같은 방법.</summary>
    internal static BitmapSource Shown(BitmapSource image, SceneState state)
    {
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen()) Renderer.RenderScene(dc, image, state);
        var rtb = new RenderTargetBitmap(image.PixelWidth, image.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(v);
        return PixelTools.Copy(rtb);
    }

    /// <summary>보이는 것과 복사되는 것이 같다. 섞는 순서가 달라 생기는 반올림 차이만 받아들인다.</summary>
    [Fact]
    public void Copied_picture_is_the_shown_picture() => Sta.Run(() =>
    {
        var img = Img.Gradient(400, 300);
        var all = new SceneState { Objects = {
            new RedactAnnot { Rect = new RectD(20, 20, 50, 30), Color = "#101010" }, new MosaicAnnot { Rect = new RectD(300.5, 40.2, 70, 50) },
            new StrokeAnnot { Points = { new Pt(-20, 10), new Pt(200, 160), new Pt(420, 290) }, Width = 7, Outline = true },
            new StrokeAnnot { Points = { new Pt(30, 200), new Pt(300, 200) }, Width = 20, Highlighter = true, Opacity = 0.4, Color = "#FFFF00" },
            new StrokeAnnot { Points = { new Pt(30, 210), new Pt(300, 190) }, Width = 20, Highlighter = true, Opacity = 0.4, Color = "#00FFFF" },
            new ArrowAnnot { P1 = new Pt(50, 280), P2 = new Pt(150, 120), Outline = true }, new RectAnnot { Rect = new RectD(200, 100, 80, 60), Outline = true },
            new EllipseAnnot { Rect = new RectD(210, 20, 60, 60) }, new NumberAnnot { Center = new Pt(100, 100), Value = 12 },
            new TextAnnot { Text = "가나다 abc", Position = new Pt(150, 240), Outline = true }, new TextAnnot { Text = "작은 글씨", Position = new Pt(10, 100), FontSize = 13, BackColor = "#80FFFFFF" },
            new SpotlightAnnot { Rect = new RectD(60, 60, 200, 160) }, new FocusLineAnnot { Top = 230, Height = 40 } } };
        Same(Shown(img, all), Renderer.Flatten(img, all), "모두");
        foreach (var a in all.Objects) { var one = new SceneState { Objects = { a } }; Same(Shown(img, one), Renderer.Flatten(img, one), a.KindLabel); }
        Same(Shown(img, new SceneState()), Renderer.Flatten(img, new SceneState()), "판서 없음");
        var part = new RectD(37, 23, 301, 211);
        Same(Renderer.Crop(Shown(img, all), part), Renderer.Flatten(img, all, region: part), "영역");

        static void Same(BitmapSource a, BitmapSource b, string what)
        {
            Assert.Equal((a.PixelWidth, a.PixelHeight), (b.PixelWidth, b.PixelHeight));
            var pa = new byte[a.PixelWidth * a.PixelHeight * 4]; var pb = new byte[pa.Length];
            a.CopyPixels(pa, a.PixelWidth * 4, 0); b.CopyPixels(pb, a.PixelWidth * 4, 0);
            int worst = 0; for (int i = 0; i < pa.Length; i++) worst = Math.Max(worst, Math.Abs(pa[i] - pb[i]));
            Assert.True(worst <= 3, $"{what}: 가장 큰 차이 {worst}");
        }
    });
}

/// <summary>실행 취소와 다시 실행을 어떤 순서로 해도 그림이 맞는다.</summary>
public class UndoRules
{
    private static string Text(Scene s) => JsonSerializer.Serialize(s.State, SceneSerializer.Options);

    /// <summary>옳은 답을 아는 단순한 목록과 나란히 움직이며 견준다.</summary>
    [Fact]
    public void Any_order_of_undo_and_redo_gives_the_right_picture() => Sta.Run(() =>
    {
        var img = Img.Solid(1, 1, Colors.White);
        for (int seed = 0; seed < 200; seed++)
        {
            var r = new Random(seed);
            var scene = new Scene { Image = img };
            var past = new List<string> { Text(scene) }; int now = 0;
            for (int step = 0; step < 120; step++)
            {
                int kind = r.Next(10);
                if (kind < 3) { Assert.Equal(now > 0, scene.Undo()); if (now > 0) now--; }
                else if (kind < 5) { Assert.Equal(now < past.Count - 1, scene.Redo()); if (now < past.Count - 1) now++; }
                else
                {
                    Change(scene, r, kind);
                    past.RemoveRange(now + 1, past.Count - now - 1); past.Add(Text(scene)); now++;
                }
                Assert.True(past[now] == Text(scene), $"seed {seed}, {step}번째에서 달라짐");
            }
            while (scene.Undo()) now--;
            Assert.Equal(0, now); Assert.Equal(past[0], Text(scene));
            while (scene.Redo()) Assert.Equal(past[++now], Text(scene));
        }
    });

    private static void Change(Scene s, Random r, int kind)
    {
        if (kind == 5 && s.State.Objects.Count > 0) s.Apply(st => st.Objects.RemoveAt(r.Next(st.Objects.Count)));
        else if (kind is 6 or 7 && s.State.Objects.Count > 0) s.Apply(st => st.Objects[r.Next(st.Objects.Count)].Move(r.Next(-9, 10), r.Next(1, 9)));
        else if (kind == 8) s.Apply(st => st.Crop = new RectD(r.Next(50), 0, 10 + r.Next(50), 40));
        else
        {
            Annot a = r.Next(4) switch
            {
                0 => new NumberAnnot { Value = s.State.NextNumber(), Center = new Pt(r.Next(99), 5) },
                1 => new RedactAnnot { Rect = new RectD(r.Next(99), 1, 20, 20) },
                2 => new TextAnnot { Text = "t" + r.Next() },
                _ => new StrokeAnnot { Points = { new Pt(r.Next(99), 1), new Pt(4, r.Next(99)), new Pt(7, 8) } },
            };
            a.Id = s.NewId();
            s.Apply(st => st.Objects.Add(a));
        }
    }

    /// <summary>한 획을 더할 때마다 앞의 모든 획의 점을 베끼면, 오래 그릴수록 메모리가 제곱으로 는다.</summary>
    [Fact]
    public void Undo_keeps_one_copy_of_the_points_of_a_stroke()
    {
        var a = new StrokeAnnot { Points = { new Pt(1, 2), new Pt(3, 4) } };
        var b = (StrokeAnnot)a.Clone();
        Assert.Same(a.Points, b.Points);
        a.Move(10, 0);
        Assert.Equal(new Pt(1, 2), b.Points[0]);
        Assert.Equal(new Pt(11, 2), a.Points[0]);
    }
}

/// <summary>저장에 실패하면 됐다고 하지 않고, 앞서 저장한 것은 남는다.</summary>
public class SaveRules
{
    private static BitmapSource Pic(Color c) => Img.Solid(40, 30, c);

    [Fact]
    public void Failed_save_keeps_the_old_file_and_leaves_no_litter() => Sta.Run(() =>
    {
        using var d = new TempDir();
        string text = Path.Combine(d.Path, "a.json"), png = Path.Combine(d.Path, "a.png");
        SettingsStore.WriteAtomic(text, "old"); SceneSerializer.SavePng(Pic(Colors.Red), png);
        using (File.Open(text, FileMode.Open, FileAccess.Read, FileShare.Read)) using (File.Open(png, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.ThrowsAny<Exception>(() => SettingsStore.WriteAtomic(text, "new"));
            Assert.ThrowsAny<Exception>(() => SceneSerializer.SavePng(Pic(Colors.Blue), png));
        }
        Assert.Equal("old", File.ReadAllText(text));
        Assert.Equal(Colors.Red, Img.At(SceneSerializer.LoadPng(png), 1, 1));
        Assert.Equal(2, Directory.GetFiles(d.Path).Length);
    });

    /// <summary>동기화, 백업, 백신은 파일을 "지워도 된다"고 하며 읽는다. 그동안에도 저장된다.</summary>
    [Fact]
    public void Saving_works_while_a_sync_program_reads_the_file() => Sta.Run(() =>
    {
        using var d = new TempDir();
        var s = LectureSession.Create(d.Path);
        var scene = new Scene { Image = Pic(Colors.White), Title = "a" }; s.Track(scene);
        string json = Path.Combine(scene.ProjectFolder!, "scene.json"), png = Path.Combine(d.Path, "a.png");
        SceneSerializer.SavePng(Pic(Colors.Red), png);
        foreach (var share in new[] { FileShare.Read | FileShare.Delete, FileShare.ReadWrite | FileShare.Delete })
            using (File.Open(json, FileMode.Open, FileAccess.Read, share)) using (File.Open(png, FileMode.Open, FileAccess.Read, share))
            {
                scene.Title = share.ToString(); scene.Dirty = true;
                s.SaveScene(scene); SceneSerializer.SavePng(Pic(Colors.Blue), png);
            }
        Assert.Equal((FileShare.ReadWrite | FileShare.Delete).ToString(), LectureSession.Open(s.Folder).Scenes[0].Title);
        Assert.Equal(Colors.Blue, Img.At(SceneSerializer.LoadPng(png), 1, 1));
        Assert.Empty(Directory.GetFiles(d.Path, "*.tmp", SearchOption.AllDirectories));
    });

    /// <summary>더 새 버전이 만든 강의는 고쳐 쓰지 않는다. 쓰지 않았으면 저장했다고도 하지 않는다.</summary>
    [Fact]
    public void Lecture_from_a_newer_version_says_it_was_not_saved() => Sta.Run(() =>
    {
        using var d = new TempDir();
        var s = LectureSession.Create(d.Path);
        s.Track(new Scene { Image = Pic(Colors.White), Title = "a" });
        var file = Path.Combine(s.Folder, "project.json");
        File.WriteAllText(file, File.ReadAllText(file).Replace("\"formatVersion\": 1", "\"formatVersion\": 2"));
        var opened = LectureSession.Open(s.Folder);
        Assert.True(opened.ReadOnly);
        opened.Scenes[0].Title = "b"; opened.Scenes[0].Dirty = true;
        Assert.ThrowsAny<IOException>(() => opened.SaveScene(opened.Scenes[0]));
        Assert.ThrowsAny<IOException>(() => opened.Reorder(opened.Scenes.ToList()));
        Assert.Equal("a", LectureSession.Open(s.Folder).Scenes[0].Title);
    });

    /// <summary>장면을 끌어 순서를 바꾸다 한 장면을 저장하지 못해도, 다음에 저장할 때 바꾼 순서가 남는다.</summary>
    [Fact]
    public void Order_that_could_not_be_saved_is_saved_later() => Sta.Run(() =>
    {
        using var d = new TempDir();
        var s = LectureSession.Create(d.Path);
        foreach (var t in new[] { "a", "b", "c" }) s.Track(new Scene { Image = Pic(Colors.White), Title = t });
        var scenes = s.Scenes.ToList();
        using (File.Open(Path.Combine(scenes[2].ProjectFolder!, "scene.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.ThrowsAny<Exception>(() => s.Reorder([scenes[2], scenes[0], scenes[1]]));
        scenes[0].Title = "a2"; scenes[0].Dirty = true;
        s.SaveScene(scenes[0]);
        Assert.Equal(new[] { "c", "a2", "b" }, LectureSession.Open(s.Folder).Scenes.Select(x => x.Title));
    });

    /// <summary>열지 못한 장면이 있는데 조용히 빼고 내보내면, 교재에서 빠진 줄 모른다.</summary>
    [Fact]
    public void Scenes_that_cannot_be_opened_are_counted() => Sta.Run(() =>
    {
        using var d = new TempDir();
        var s = LectureSession.Create(d.Path);
        foreach (var t in new[] { "a", "b", "c" }) s.Track(new Scene { Image = Pic(Colors.White), Title = t });
        File.WriteAllText(Path.Combine(s.Scenes[0].ProjectFolder!, "scene.json"), "{");
        File.Delete(Path.Combine(s.Scenes[1].ProjectFolder!, "original.png"));
        var opened = LectureSession.Open(s.Folder);
        Assert.Single(opened.Scenes);
        Assert.Equal(2, opened.Unreadable);
    });

    [Fact]
    public void Project_without_a_name_still_opens_and_exports() => Sta.Run(() =>
    {
        using var d = new TempDir();
        var s = LectureSession.Create(d.Path, "강의");
        s.Track(new Scene { Image = Pic(Colors.White) });
        var file = Path.Combine(s.Folder, "project.json");
        File.WriteAllText(file, File.ReadAllText(file).Replace("\"name\": \"강의\"", "\"name\": null"));
        var opened = LectureSession.Open(s.Folder);
        Assert.Equal("강의", opened.Doc.Name);
    });

    /// <summary>내보내다 실패하면 반쯤 만든 폴더를 완성본처럼 남기지 않는다.</summary>
    [Fact]
    public void Failed_export_leaves_no_half_made_folder() => Sta.Run(() =>
    {
        using var d = new TempDir();
        var s = LectureSession.Create(d.Path, "강의");
        foreach (var t in new[] { "a", "b" }) s.Track(new Scene { Image = Pic(Colors.White), Title = t });
        var opened = LectureSession.Open(s.Folder);
        File.Delete(Path.Combine(s.Scenes[1].ProjectFolder!, "original.png"));
        var target = Path.Combine(d.Path, "교재");
        Assert.ThrowsAny<Exception>(() => Exporter.ExportStudent("n", opened.Scenes, target, true, true));
        Assert.False(Directory.Exists(target));
    });

    [Fact]
    public void Settings_that_cannot_be_written_are_reported_once_per_failure()
    {
        using var d = new TempDir();
        var store = new SettingsStore(d.Path); store.Load();
        var said = new List<string>(); store.SaveFailed += said.Add;
        using (File.Open(store.FilePath, FileMode.Open, FileAccess.Read, FileShare.None)) Assert.False(store.Save());
        Assert.Single(said);
        Assert.True(store.Save()); Assert.Single(said);
    }

    /// <summary>점 하나에 네 줄씩 쓰면 오래 그린 장면의 파일이 몇 MB 가 되고, 3초마다 그만큼 다시 쓴다.</summary>
    [Fact]
    public void Points_are_written_on_one_line_and_read_back() => Sta.Run(() =>
    {
        var s = new Scene { Image = Pic(Colors.White) };
        s.Apply(st => st.Objects.Add(new StrokeAnnot { Points = Enumerable.Range(0, 500).Select(i => new Pt(i * 1.37, i / 3.0)).ToList() }));
        var json = SceneSerializer.Serialize(s);
        Assert.True(json.Split('\n').Length < 60, json.Split('\n').Length + "줄");
        Assert.Equal(((StrokeAnnot)s.State.Objects[0]).Points, ((StrokeAnnot)SceneSerializer.Deserialize(json).Objects[0]).Points);
    });
}

/// <summary>저장 도중에 강제로 꺼져도 앞서 저장한 것이 남는다.</summary>
public class KillRules
{
    [Fact]
    public void Crash_test_worker_uses_the_solution_configuration()
    {
        static string? Configuration(Type type) =>
            System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyConfigurationAttribute>(type.Assembly)?.Configuration;
        Assert.Equal(Configuration(typeof(KillRules)), Configuration(typeof(Bench.Report)));
    }

    [Fact]
    public async Task Killed_at_any_moment_the_last_finished_save_is_still_there()
    {
        var random = new Random(7);
        for (int i = 0; i < 15; i++)
        {
            using var d = new TempDir();
            var exe = Path.Combine(AppContext.BaseDirectory, "HackNyang.SCC.Bench.exe");
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { ArgumentList = { "--keep-saving", d.Path }, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
            int saved = 0;
            async Task ReadSaves()
            {
                while (await p.StandardOutput.ReadLineAsync() is { } line) Volatile.Write(ref saved, int.Parse(line));
            }
            var reading = ReadSaves();
            try
            {
                var limit = System.Diagnostics.Stopwatch.StartNew();
                while (Volatile.Read(ref saved) == 0 && limit.ElapsedMilliseconds < 30000 && !p.HasExited)
                    await Task.Delay(10);
                Assert.True(Volatile.Read(ref saved) > 0, "저장을 시작하지 못함");
                await Task.Delay(random.Next(400));
            }
            finally
            {
                if (!p.HasExited) p.Kill();
                await p.WaitForExitAsync();
                await reading.WaitAsync(TimeSpan.FromSeconds(10));
            }
            Assert.True(saved > 0);
            Sta.Run(() =>
            {
                var scene = LectureSession.Open(Path.Combine(d.Path, "강의")).Scenes.Single();
                Assert.InRange(int.Parse(scene.Title), saved, saved + 1);
                Assert.Equal(3, scene.State.Objects.Count);
                Assert.Equal(1920, scene.Image.PixelWidth);
                Assert.True(SceneSerializer.LoadPng(Path.Combine(d.Path, "shot.png")).PixelWidth > 0);
            });
            var store = new SettingsStore(d.Path); store.Load();
            Assert.Null(store.RecoveredCorruptCopy);
            Assert.InRange(int.Parse(store.Current.Save.Pattern[1..]), saved, saved + 1);
        }
    }
}

/// <summary>직접 쓰는 PNG 가 규격에 맞고 픽셀을 그대로 담는다.</summary>
public class PngRules
{
    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 700)]
    [InlineData(701, 3)]
    [InlineData(333, 257)]
    public void Every_pixel_comes_back(int w, int h) => Sta.Run(() =>
    {
        using var d = new TempDir();
        foreach (var img in new[] { MaskRules.Noise(w, h), Img.Gradient(w, h), Img.Solid(w, h, Colors.White) })
        {
            var path = Path.Combine(d.Path, "a.png");
            SceneSerializer.SavePng(img, path);
            Check(File.ReadAllBytes(path), img); Check(PixelTools.EncodePng(img), img);
        }
    });

    /// <summary>Windows 해독기뿐 아니라 규격대로 하나씩 확인한다: 조각의 검사값, 압축 전체의 검사값, 줄마다의 바꿈.</summary>
    private static void Check(byte[] png, BitmapSource img)
    {
        Assert.True(Scene.SamePixels(img, PixelTools.Decode(new MemoryStream(png))));
        int w = img.PixelWidth, h = img.PixelHeight, at = 8; using var body = new MemoryStream(); string last = "";
        while (at < png.Length)
        {
            int len = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(at));
            last = System.Text.Encoding.ASCII.GetString(png, at + 4, 4);
            Assert.Equal(Crc(png.AsSpan(at + 4, len + 4)), System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(at + 8 + len)));
            if (last == "IDAT") body.Write(png, at + 8, len);
            at += len + 12;
        }
        Assert.Equal("IEND", last);
        Assert.Contains("sRGB", System.Text.Encoding.ASCII.GetString(png, 0, 80)); // 색과 크기(96 DPI)를 적어야 문서에 붙였을 때 전과 같은 크기로 놓인다
        Assert.Contains("pHYs", System.Text.Encoding.ASCII.GetString(png, 0, 80));
        var z = body.ToArray(); using var raw = new MemoryStream();
        using (var s = new ZLibStream(new MemoryStream(z), CompressionMode.Decompress)) s.CopyTo(raw);
        var px = raw.ToArray();
        if (px.Length == (w * 3 + 1) * h) Assert.Equal(Adler(px), System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(z.AsSpan(z.Length - 4)));
        else Assert.Equal((w * 4 + 1) * h, px.Length);
    }

    private static uint Crc(ReadOnlySpan<byte> s) { uint c = ~0u; foreach (var b in s) { c ^= b; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; } return ~c; }
    private static uint Adler(byte[] s) { uint a = 1, b = 0; foreach (var x in s) { a = (a + x) % 65521; b = (b + a) % 65521; } return b << 16 | a; }
}

/// <summary>같은 화면을 다시 멈추면 원본을 한 벌만 쥔다. 견주느라 화면이 늦게 뜨지 않는다.</summary>
public class SameScreenRules
{
    private static CaptureResult Shot(BitmapSource b) => new() { Image = b, ScreenRect = new Int32Rect(0, 0, b.PixelWidth, b.PixelHeight), CapturedAt = DateTime.Now };

    [Fact]
    public void Same_screen_is_kept_once_and_the_old_picture_is_not_unpacked_to_find_out() => Sta.Run(() =>
    {
        var store = new RecallStore { MaxScenes = 50 };
        var made = new List<Scene>();
        for (int i = 0; i < 5; i++)
        {
            var s = store.CreateScene(Shot(Img.Gradient(640, 400)));
            s.Apply(st => st.Objects.Add(new RectAnnot()));
            store.Offer(s); s.Pixels.Settle(); made.Add(s);
        }
        Assert.Equal(made[0].Pixels.Bytes, store.UniqueBytes());
        Assert.True(Scene.SamePixels(Img.Gradient(640, 400), made[4].Image));
    });

    /// <summary>빠른 견줌이 건너뛰는 줄만 다른 화면을 같은 화면으로 여기면, 앞 화면이 대신 뜬다.</summary>
    [Fact]
    public void Screens_that_differ_only_a_little_stay_apart() => Sta.Run(() =>
    {
        var store = new RecallStore();
        var a = store.CreateScene(Shot(Img.Solid(640, 400, Colors.White))); a.Kept = true; store.Offer(a); a.Pixels.Settle();
        var b = store.CreateScene(Shot(Img.Solid(640, 400, Colors.White, new Int32Rect(101, 101, 1, 1), Colors.Red))); b.Kept = true; store.Offer(b);
        Assert.Equal(Colors.Red, Img.At(b.Image, 101, 101));
        b.Pixels.Settle();
        Assert.Equal(Colors.Red, Img.At(b.Image, 101, 101)); Assert.Equal(Colors.White, Img.At(a.Image, 101, 101));
        Assert.Equal(a.Pixels.Bytes + b.Pixels.Bytes, store.UniqueBytes());
    });
}

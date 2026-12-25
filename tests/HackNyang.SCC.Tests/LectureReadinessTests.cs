using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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
        Assert.Equal(broken, LectureSession.Open(s.Folder).Doc.Scenes[1]);
    });
}

public class HandoverTests
{
    [Theory]
    [InlineData(@"""C:\old\HackNyang.SCC.exe""", @"D:\new\HackNyang.SCC.exe", true)]
    [InlineData(@"""d:\NEW\HackNyang.SCC.exe""", @"D:\new\HackNyang.SCC.exe", false)]
    [InlineData(@"""C:\old\HackNyang.SCC.exe""", @"C:\Temp\zip1\HackNyang.SCC.exe", false)]
    public void Auto_start_follows_a_new_version_but_not_a_temporary_copy(string registered, string exe, bool update) =>
        Assert.Equal(update, AutoStart.NeedsUpdate(registered, exe, @"C:\Temp\"));

    [Theory]
    [InlineData(@"C:\p\강의", true)]
    [InlineData(@"C:\p\강의\scenes", true)]
    [InlineData(@"C:\p\강의2", false)]
    [InlineData(@"C:\p", false)]
    public void Export_target_check_compares_whole_folder_names(string target, bool inside) =>
        Assert.Equal(inside, HackNyang.SCC.UI.SessionWindow.IsInside(target, @"C:\p\강의"));

    [Fact]
    public void Export_reports_progress_for_each_included_scene() => Sta.Run(() =>
    {
        using var d = new TempDir();
        var scenes = Enumerable.Range(0, 3).Select(i => new Scene { Image = Img.Solid(8, 8, Colors.White), Excluded = i == 1 }).ToList();
        var seen = new List<(int, int)>();
        Exporter.ExportStudent("강의", scenes, Path.Combine(d.Path, "out"), true, false, (n, all) => seen.Add((n, all)));
        Assert.Equal(new[] { (1, 2), (2, 2) }, seen);
    });
}

public class ReviewFindingTests
{
    private static Scene Drawn(int objects = 1)
    {
        var scene = new Scene { Image = Img.Solid(8, 8, Colors.White) };
        for (int i = 0; i < objects; i++) scene.Apply(st => st.Objects.Add(new RectAnnot { Id = scene.NewId(), Rect = new RectD(1, 1, 4, 4) }));
        return scene;
    }

    [Fact]
    public void One_scene_that_cannot_be_saved_does_not_stop_the_others() => Sta.Run(() =>
    {
        using var d = new TempDir();
        var s = LectureSession.Create(d.Path, "강의");
        var scenes = Enumerable.Range(0, 3).Select(_ => Drawn()).ToList();
        foreach (var x in scenes) s.Track(x);
        foreach (var x in scenes) x.Apply(st => st.Objects.Add(new RectAnnot { Id = x.NewId(), Rect = new RectD(2, 2, 4, 4) }));
        using (File.Open(Path.Combine(scenes[0].ProjectFolder!, "scene.json"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Throws<IOException>(s.End);
        var open = LectureSession.Open(s.Folder);
        Assert.Equal(new[] { 1, 2, 2 }, open.Scenes.Select(x => x.State.Objects.Count));
        Assert.NotNull(open.Doc.EndedAt);
        s.End(); // 다시 끝내면 남은 장면이 저장된다
        Assert.Equal(2, LectureSession.Open(s.Folder).Scenes[0].State.Objects.Count);
    });

    [Theory]
    [InlineData("{ \"schemaVersion\": 1, \"pen\": {}, \"pen\": {} }")]
    [InlineData("{ \"recall\": { \"a\": 1, \"a\": 2 } }")]
    public void Settings_with_a_repeated_key_do_not_stop_the_app_from_starting(string json)
    {
        using var d = new TempDir();
        var store = new SettingsStore(d.Path);
        File.WriteAllText(store.FilePath, json);
        Assert.NotNull(store.Load());
        Assert.NotEmpty(Directory.GetFiles(d.Path, "settings.*-*.json"));
        Assert.NotNull(new SettingsStore(d.Path).Load());
    }

    [Fact]
    public void Empty_entry_among_drawings_is_ignored() =>
        Assert.Empty(SceneSerializer.Deserialize("{ \"formatVersion\": 1, \"objects\": [null] }").Objects);

    [Theory]
    [InlineData(@"\\server\share\#Font")]
    [InlineData("file://server/share/#Font")]
    [InlineData("./#Font")]
    public void Font_names_from_files_cannot_point_to_a_location(string font)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(new SceneDocument { Objects = { new TextAnnot { Id = 1, Text = "가", Font = font } } }, SceneSerializer.Options);
        var read = Assert.IsType<TextAnnot>(SceneSerializer.Deserialize(json).Objects.Single()).Font;
        var settings = new AppSettings(); settings.Text.Font = font;
        foreach (var f in new[] { read, settings.Normalize().Text.Font })
        {
            Assert.DoesNotContain("server", f);
            Assert.DoesNotContain("#", f);
        }
    }

    [Fact]
    public void Same_screen_can_be_captured_after_its_project_was_deleted() => Sta.Run(() =>
    {
        using var d = new TempDir();
        var store = new RecallStore();
        CaptureResult Shot() => new() { Image = Img.Solid(800, 30, Colors.SeaGreen), ScreenRect = new Int32Rect(0, 0, 800, 30), CapturedAt = DateTime.Now, Source = "monitor" };
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        Scene KeepOne()
        {
            var x = store.CreateScene(Shot());
            x.Kept = true; store.Offer(x);
            SceneSerializer.SaveToFolder(x, Path.Combine(d.Path, "scene"));
            x.Pixels.Settle();
            return x;
        }
        var first = KeepOne(); // 원본 비트맵 참조가 이 메서드에 남지 않게 따로 만든다
        Directory.Delete(Path.Combine(d.Path, "scene"), true);
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        Assert.Throws<IOException>(() => first.Image); // 원본을 되살릴 수 없는 상황이 맞는지
        Assert.Equal(800, store.CreateScene(Shot()).Image.PixelWidth);
    });

    [Fact]
    public void Leaving_the_freeze_screen_always_has_a_key()
    {
        var s = new AppSettings();
        s.Hotkeys.Annotation["exit"] = null;
        Assert.Equal("Escape", s.Normalize().Hotkeys.Annotation["exit"]);
    }

    [Fact]
    public void Export_copy_is_independent_and_has_no_private_notes() => Sta.Run(() =>
    {
        var scene = Drawn(2);
        scene.Notes = "강사만 보는 메모"; scene.Title = "제목";
        var copy = Exporter.Snapshot(scene);
        scene.State.Objects.Clear();
        Assert.Equal(2, copy.State.Objects.Count);
        Assert.Equal("제목", copy.Title);
        Assert.Equal("", copy.Notes);
    });

    [Fact]
    public void Mosaic_is_correct_when_exporting_and_drawing_at_the_same_time()
    {
        BitmapSource img = null!;
        Sta.Run(() => img = Img.Solid(200, 200, Colors.Magenta));
        var problems = new System.Collections.Concurrent.ConcurrentQueue<string>();
        void Work(int seed) => Sta.Run(() =>
        {
            var rnd = new Random(seed);
            var until = System.Diagnostics.Stopwatch.StartNew();
            while (until.ElapsedMilliseconds < 3000 && problems.IsEmpty)
            {
                var r = new Int32Rect(0, 0, rnd.Next(1, 40), rnd.Next(1, 40));
                try
                {
                    var m = Renderer.Mosaic(img, r, 8);
                    if (m == null || m.PixelWidth != r.Width || m.PixelHeight != r.Height) problems.Enqueue($"{r} → {m?.PixelWidth}x{m?.PixelHeight}");
                }
                catch (Exception ex) { problems.Enqueue(ex.GetType().Name); }
            }
        });
        var threads = Enumerable.Range(1, 4).Select(i => new Thread(() => Work(i))).ToList();
        threads.ForEach(t => t.Start());
        threads.ForEach(t => t.Join());
        Assert.Empty(problems);
    }

    [Theory]
    [InlineData("a ` b\r\n\r\nssh <user>\r\n\r\nc ` d", @"ssh \<user>")]
    [InlineData("결과\r\n---\r\n끝", "결과\r\n\\---\r\n")]
    [InlineData("결과\n===", "결과\n\\===")]
    [InlineData("- 첫째\n- 둘째", "- 첫째\n- 둘째")]
    [InlineData("```\nssh <user>\n\nls <dir>\n```", "ssh <user>\n\nls <dir>\n```")]
    [InlineData("```ssh``` 다음에 <user>\n끝", @"다음에 \<user>")]
    [InlineData("~~~\nssh <user>\n~~~\n그리고 <host>", "ssh <user>\n~~~\n그리고 \\<host>")]
    [InlineData("`ssh <a>` 와 ``ls `<b>` `` 와 <c>", @"`ssh <a>` 와 ``ls `<b>` `` 와 \<c>")]
    public void Markdown_text_does_not_vanish_or_turn_into_headings(string typed, string expected)
    {
        var md = Exporter.BuildMarkdown("수업", new List<Exporter.StudentScene> { new() { Title = "제목", Description = typed, Final = "images/001.png" } });
        Assert.Contains(expected, md);
    }

    [Fact]
    public void Student_markdown_shows_the_text_as_typed()
    {
        var md = Exporter.BuildMarkdown("수업", new List<Exporter.StudentScene>
        {
            new() { Title = @"C:\", Description = "ssh <user>@<host>\n# apt update\n\\\\server\\share\n**중요** `<b>`", Command = "echo '```' '~~~~'\n~~~~", Final = "images/001.png" },
        });
        Assert.Contains(@"ssh \<user>@\<host>", md);
        Assert.Contains("\n\\# apt update", md.Replace("\r", ""));
        Assert.Contains(@"\\\\server\\share", md);
        Assert.Contains("**중요** `<b>`", md);
        Assert.Contains(@"![C:\\](images/001.png)", md);
        Assert.Contains("\n~~~~~", md.Replace("\r", ""));
    }
}

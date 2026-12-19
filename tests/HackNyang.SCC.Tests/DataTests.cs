using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Core;
using HackNyang.SCC.Session;

namespace HackNyang.SCC.Tests;

public class SettingsStoreTests
{
    [Fact]
    public void Missing_file_creates_defaults()
    {
        using var d = new TempDir();
        var store = new SettingsStore(d.Path);
        var s = store.Load();
        Assert.True(File.Exists(store.FilePath));
        Assert.Equal("Ctrl+Shift+F2", s.Hotkeys.Global.Freeze);
        Assert.False(s.General.LaunchAtLogin);
    }

    [Fact]
    public void Corrupt_json_is_preserved_and_defaults_are_used()
    {
        using var d = new TempDir();
        var store = new SettingsStore(d.Path);
        File.WriteAllText(store.FilePath, "{ \"pen\": { \"color\": ");
        var s = store.Load();
        Assert.NotNull(store.RecoveredCorruptCopy);
        Assert.True(File.Exists(store.RecoveredCorruptCopy));
        Assert.Equal("{ \"pen\": { \"color\": ", File.ReadAllText(store.RecoveredCorruptCopy!));
        Assert.Equal(new AppSettings().Pen.Color, s.Pen.Color);
    }

    [Fact]
    public void Newer_schema_is_never_overwritten()
    {
        using var d = new TempDir();
        var store = new SettingsStore(d.Path);
        var json = "{ \"schemaVersion\": 99, \"pen\": { \"color\": \"#00FF00\" }, \"futureThing\": true }";
        File.WriteAllText(store.FilePath, json);
        var s = store.Load();
        Assert.True(store.ReadOnlyNewerSchema);
        Assert.Equal("#00FF00", s.Pen.Color);
        s.Pen.Color = "#123456";
        Assert.False(store.Save());
        Assert.Equal(json, File.ReadAllText(store.FilePath));
    }

    [Fact]
    public void Old_schema_is_backed_up_then_migrated()
    {
        using var d = new TempDir();
        var store = new SettingsStore(d.Path);
        File.WriteAllText(store.FilePath, "{ \"recall\": { \"diskCache\": true, \"maxScenes\": 20 }, \"pen\": { \"color\": \"#ABCDEF\" } }");
        var s = store.Load();
        Assert.NotNull(store.MigrationBackup);
        Assert.Contains("diskCache", File.ReadAllText(store.MigrationBackup!));
        Assert.Equal("#ABCDEF", s.Pen.Color);
        var saved = JsonNode.Parse(File.ReadAllText(store.FilePath))!;
        Assert.Equal(AppSettings.CurrentSchemaVersion, saved["schemaVersion"]!.GetValue<int>());
        Assert.Null(saved["recall"]!["diskCache"]);
    }

    [Fact]
    public void Save_and_reload_round_trips_and_leaves_no_temp_file()
    {
        using var d = new TempDir();
        var store = new SettingsStore(d.Path);
        var s = store.Load();
        s.Pen.Color = "#112233";
        s.Hotkeys.Annotation["pen"] = "Ctrl+Alt+P";
        Assert.True(store.Save());
        Assert.Empty(Directory.GetFiles(d.Path, "*.tmp"));
        var again = new SettingsStore(d.Path).Load();
        Assert.Equal("#112233", again.Pen.Color);
        Assert.Equal("Ctrl+Alt+P", again.Hotkeys.Annotation["pen"]);
    }

    [Fact]
    public void Normalize_clamps_out_of_range_values_and_fills_missing_hotkeys()
    {
        var s = new AppSettings();
        s.Toolbar.Opacity = 7;
        s.Recall.MaxScenes = -3;
        s.Hotkeys.Annotation.Remove("copy");
        s.Normalize();
        Assert.InRange(s.Toolbar.Opacity, 0, 1);
        Assert.True(s.Recall.MaxScenes >= 1);
        Assert.Equal("Ctrl+C", s.Hotkeys.Annotation["copy"]);
    }
}

public class SceneSerializerTests
{
    [Fact]
    public void Scene_round_trips_through_folder_with_all_object_types()
    {
        using var d = new TempDir();
        Sta.Run(() =>
        {
            var scene = new Scene { Image = Img.Solid(64, 48, Colors.White), Title = "1단계", Notes = "강사 메모" };
            scene.Apply(st =>
            {
                st.Objects.Add(new StrokeAnnot { Id = scene.NewId(), Points = { new Pt(1, 1), new Pt(5, 9) }, Color = "#FF4040" });
                st.Objects.Add(new ArrowAnnot { Id = scene.NewId(), P1 = new Pt(2, 2), P2 = new Pt(30, 20) });
                st.Objects.Add(new RectAnnot { Id = scene.NewId(), Rect = new RectD(3, 3, 10, 10) });
                st.Objects.Add(new NumberAnnot { Id = scene.NewId(), Value = 1, Center = new Pt(20, 20) });
                st.Objects.Add(new TextAnnot { Id = scene.NewId(), Text = "한글 <b>", Position = new Pt(5, 30) });
                st.Objects.Add(new RedactAnnot { Id = scene.NewId(), Rect = new RectD(40, 10, 10, 10) });
                st.Crop = new RectD(0, 0, 60, 40);
            });
            SceneSerializer.SaveToFolder(scene, d.Path);
            var loaded = SceneSerializer.LoadFromFolder(d.Path);
            Assert.Equal(64, loaded.PixelWidth);
            Assert.Equal("1단계", loaded.Title);
            Assert.Equal(scene.State.Objects.Select(o => o.GetType()), loaded.State.Objects.Select(o => o.GetType()));
            Assert.Equal("한글 <b>", loaded.State.Objects.OfType<TextAnnot>().Single().Text);
            Assert.Equal(new RectD(0, 0, 60, 40), loaded.State.Crop);
        });
    }

    [Fact]
    public void Newer_format_is_rejected()
    {
        var json = "{ \"formatVersion\": 999, \"objects\": [] }";
        Assert.Throws<InvalidDataException>(() => SceneSerializer.Deserialize(json));
    }
}

public class ShapeRecognizerTests
{
    private static StrokeAnnot Stroke(IEnumerable<Pt> pts) => new() { Points = pts.ToList(), Width = 3, Color = "#FF4040" };

    [Fact]
    public void Nearly_straight_stroke_becomes_a_line()
    {
        var r = ShapeRecognizer.Recognize(Stroke(Enumerable.Range(0, 30).Select(i => new Pt(i * 10, 100 + (i % 2)))));
        Assert.IsType<LineAnnot>(r);
    }

    [Fact]
    public void Closed_box_stroke_becomes_a_rectangle()
    {
        var pts = new List<Pt>();
        for (int i = 0; i <= 20; i++) pts.Add(new Pt(i * 10, 0));
        for (int i = 0; i <= 10; i++) pts.Add(new Pt(200, i * 10));
        for (int i = 20; i >= 0; i--) pts.Add(new Pt(i * 10, 100));
        for (int i = 10; i >= 0; i--) pts.Add(new Pt(0, i * 10));
        Assert.IsType<RectAnnot>(ShapeRecognizer.Recognize(Stroke(pts)));
    }

    [Fact]
    public void Round_stroke_becomes_an_ellipse()
    {
        var pts = Enumerable.Range(0, 64).Select(i => new Pt(100 + 80 * Math.Cos(i * Math.PI * 2 / 63), 100 + 50 * Math.Sin(i * Math.PI * 2 / 63)));
        Assert.IsType<EllipseAnnot>(ShapeRecognizer.Recognize(Stroke(pts)));
    }

    [Fact]
    public void Free_scribble_is_left_alone()
    {
        var pts = Enumerable.Range(0, 60).Select(i => new Pt(i * 6, 50 + 40 * Math.Sin(i / 3.0)));
        Assert.Null(ShapeRecognizer.Recognize(Stroke(pts)));
    }
}

public class ExporterTests
{
    private static readonly Color Secret = Color.FromRgb(0xFF, 0x00, 0xFF);

    private static Scene SceneWithSecret(string title, string notes, string command)
    {
        var scene = new Scene
        {
            Image = Img.Solid(120, 80, Colors.White, new Int32Rect(10, 10, 30, 20), Secret),
            Title = title, Notes = notes, Command = command, Description = "설명",
        };
        scene.Apply(st =>
        {
            st.Objects.Add(new RedactAnnot { Id = scene.NewId(), Rect = new RectD(8, 8, 34, 24), Color = "#111111" });
            st.Objects.Add(new ArrowAnnot { Id = scene.NewId(), P1 = new Pt(60, 60), P2 = new Pt(100, 30), Color = "#FF4040", Width = 3 });
            st.Objects.Add(new NumberAnnot { Id = scene.NewId(), Value = 1, Center = new Pt(90, 60), Diameter = 16, Color = "#D82830", TextColor = "#FFFFFF" });
        });
        return scene;
    }

    [Fact]
    public void Student_export_hides_masked_pixels_notes_and_json_in_every_file()
    {
        using var d = new TempDir();
        Sta.Run(() =>
        {
            var scenes = new List<Scene>
            {
                SceneWithSecret("<script>alert(1)</script>", "강사메모-비밀-XYZ", "ls -al\n```"),
                SceneWithSecret("제외할 장면", "다른메모", ""),
            };
            scenes[1].Excluded = true;
            var target = Path.Combine(d.Path, "out");
            var r = Exporter.ExportStudent("수업 1", scenes, target, markdown: true, html: true);

            Assert.Equal(1, r.Scenes);
            var all = Directory.GetFiles(r.Folder, "*", SearchOption.AllDirectories);
            Assert.DoesNotContain(all, f => f.EndsWith(".json", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(all, f => Path.GetFileName(f).Contains("original", StringComparison.OrdinalIgnoreCase));

            foreach (var f in all.Where(f => f.EndsWith(".png")))
            {
                var bmp = SceneSerializer.LoadPng(f);
                Assert.False(Img.ContainsColor(bmp, Secret, 8), "가린 영역이 보임: " + f);
            }
            foreach (var f in all.Where(f => f.EndsWith(".md") || f.EndsWith(".html")))
            {
                var text = File.ReadAllText(f);
                Assert.DoesNotContain("강사메모", text);
                Assert.DoesNotContain("다른메모", text);
                Assert.DoesNotContain("제외할 장면", text);
                Assert.DoesNotContain(Environment.UserName + "\\", text);
                Assert.DoesNotContain(d.Path, text);
            }
            var html = File.ReadAllText(Path.Combine(r.Folder, "index.html"));
            Assert.DoesNotContain("<script>alert(1)</script>", html);
            var md = File.ReadAllText(Path.Combine(r.Folder, "README.md"));
            Assert.Contains("~~~~", md); // 명령어 안의 ``` 때문에 다른 울타리를 쓴다.
        });
    }

    [Fact]
    public void Export_always_uses_a_new_folder()
    {
        using var d = new TempDir();
        Sta.Run(() =>
        {
            var target = Path.Combine(d.Path, "out");
            var a = Exporter.ExportStudent("p", new List<Scene> { SceneWithSecret("a", "", "") }, target, true, false);
            var b = Exporter.ExportStudent("p", new List<Scene> { SceneWithSecret("b", "", "") }, target, true, false);
            Assert.NotEqual(a.Folder, b.Folder);
        });
    }

    [Theory]
    [InlineData(0, 12, new[] { 0 })]
    [InlineData(3, 12, new[] { 0, 1, 2, 3 })]
    [InlineData(40, 5, new[] { 0, 10, 20, 30, 40 })]
    public void Frame_steps_are_cumulative_and_capped(int visible, int max, int[] expected)
    {
        Assert.Equal(expected, Exporter.FrameSteps(visible, max));
    }
}

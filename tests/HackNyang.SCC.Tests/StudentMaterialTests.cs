using System.Text.Json;
using System.Windows.Media;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Session;

namespace HackNyang.SCC.Tests;

public class StudentMaterialTests
{
    private static Scene Example(Color secret)
    {
        var s = new Scene
        {
            Title = "한글 1장", Description = "내용", Notes = "INSTRUCTOR-ONLY", Command = "echo 준비",
            Image = Img.Solid(360, 180, Colors.White, new(15, 17, 44, 32), secret)
        };
        foreach (var item in new Annot[]
        {
            new ArrowAnnot { P1 = new(100, 100), P2 = new(165, 90) },
            new RectAnnot { Rect = new(180, 30, 50, 60) },
            new EllipseAnnot { Rect = new(240, 50, 50, 50) },
            new TextAnnot { Position = new(100, 110), Text = "판서 예시" },
            new RedactAnnot { Rect = new(14.9, 16.9, 44.2, 32.2), Color = "#00111111" },
            new MosaicAnnot { Rect = new(10, 10, 70, 60), Block = 16 }
        })
        {
            item.Id = s.NewId();
            s.Apply(st => st.Objects.Add(item));
        }
        return s;
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Every_student_file_is_independent_of_masked_pixels_notes_and_skipped_scene(bool md, bool html) => Sta.Run(() =>
    {
        using var dir = new TempDir();
        var target = Path.Combine(dir.Path, new string('경', 110), new string('로', 115), "수업 교재");
        Assert.True(target.Length > 260);
        var skip = new Scene { Excluded = true, Title = "OMITTED", Description = "NEVER", Command = "HIDDEN", Notes = "PRIVATE" };
        var a = Example(Colors.Magenta);
        var b = Example(Colors.Lime);
        b.Notes = "DIFFERENT";
        var first = Exporter.ExportStudent("수업", [skip, a], target, md, html);
        var second = Exporter.ExportStudent("수업", [b], target, md, html);
        Assert.NotEqual(first.Folder, second.Folder);
        Assert.Equal(1, first.Scenes);
        Assert.Equal(html ? 5 : 1, first.Images);
        Assert.Equal(first.Files, second.Files);
        Assert.Equal(first.Files.Count, Directory.GetFiles(first.Folder, "*", SearchOption.AllDirectories).Length);
        foreach (var name in first.Files)
        {
            var file = Path.Combine(first.Folder, name);
            Assert.Equal(File.ReadAllBytes(file), File.ReadAllBytes(Path.Combine(second.Folder, name)));
            if (name.EndsWith(".png"))
            {
                Assert.StartsWith("images/001", name);
                AssertOnlyImageChunks(file);
                Assert.False(Img.ContainsColor(SceneSerializer.LoadPng(file), Colors.Magenta));
                continue;
            }
            var text = File.ReadAllText(file);
            Assert.Contains(name, new[] { "index.html", "README.md" });
            foreach (var marker in new[] { "INSTRUCTOR-ONLY", "OMITTED", "HIDDEN", "NEVER", "PRIVATE", dir.Path })
                Assert.DoesNotContain(marker, text);
            if (name == "index.html")
            {
                var json = text.Split("var DATA = ")[1].Split('\n')[0].TrimEnd('\r', ';');
                using var data = JsonDocument.Parse(json);
                var scene = Assert.Single(data.RootElement.EnumerateArray());
                Assert.Equal(a.Title, scene.GetProperty("title").GetString());
                Assert.Equal(first.Images, scene.GetProperty("frames").GetArrayLength());
            }
        }
    });

    // 디코더가 버릴 수 있는 PNG 텍스트, 경로, EXIF, 끝에 덧붙인 데이터도 확인한다.
    private static void AssertOnlyImageChunks(string path)
    {
        var data = File.ReadAllBytes(path);
        int offset = 8;
        string type;
        do
        {
            int size = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(offset, 4));
            Assert.InRange(size, 0, data.Length - offset - 12);
            type = System.Text.Encoding.ASCII.GetString(data, offset + 4, 4);
            Assert.Contains(type, new[] { "IHDR", "sRGB", "pHYs", "IDAT", "IEND" });
            offset += size + 12;
        }
        while (type != "IEND");
        Assert.Equal(data.Length, offset);
    }

    [Fact]
    public void Export_does_not_mix_with_a_folder_created_during_writing() => Sta.Run(() =>
    {
        using var dir = new TempDir();
        var target = Path.Combine(dir.Path, "동시 저장");
        var note = Path.Combine(target, "README.md");
        var result = Exporter.ExportStudent("수업", [Example(Colors.Magenta)], target, true, false, (_, _) =>
        {
            Directory.CreateDirectory(target);
            File.WriteAllText(note, "기존 자료");
        });
        Assert.Equal("기존 자료", File.ReadAllText(note));
        Assert.NotEqual(target, result.Folder);
        Assert.Single(Directory.EnumerateFileSystemEntries(target));
        Assert.Contains("한글 1장", File.ReadAllText(Path.Combine(result.Folder, "README.md")));
    });

    [Fact]
    public void Failed_export_leaves_no_partial_material_and_retry_works() => Sta.Run(() =>
    {
        using var dir = new TempDir();
        var target = Path.Combine(dir.Path, "학생");
        var s = Example(Colors.Magenta);
        Assert.Throws<IOException>(() => Exporter.ExportStudent("수업", [s, s], target, true, true,
            (n, _) => { if (n == 2) throw new IOException("합성 저장 실패"); }));
        Assert.False(Directory.Exists(target));
        Assert.Equal(2, Exporter.ExportStudent("수업", [s, s], target, true, true).Scenes);
    });

    [Fact]
    public void Empty_or_fully_excluded_session_does_not_publish_empty_material()
    {
        using var dir = new TempDir();
        var target = Path.Combine(dir.Path, "빈 교재");
        foreach (var scenes in new List<Scene>[] { [], [new Scene { Excluded = true }] })
            Assert.Throws<InvalidOperationException>(() => Exporter.ExportStudent("강의", scenes, target, true, true));
        Assert.False(Directory.Exists(target));
    }

    [Fact]
    public void Template_words_are_literal_student_text()
    {
        var html = Exporter.BuildHtml("수업 {{DATA}}", [new() { Command = "{{GENERATOR}}" }]);
        Assert.Contains("<title>수업 {{DATA}}</title>", html);
        Assert.Contains("\"command\":\"{{GENERATOR}}\"", html);
    }

    [Fact]
    public void Erase_undo_redo_and_reopen_preserve_all_tools_and_masks() => Sta.Run(() =>
    {
        using var dir = new TempDir();
        var project = LectureSession.Create(dir.Path);
        var scene = Example(Colors.Magenta);
        var before = Renderer.Flatten(scene.Image, scene.State);
        var erase = Eraser.Targets(scene.State.Objects, new(100, 100), 4);
        Assert.IsType<ArrowAnnot>(Assert.Single(erase));
        scene.Apply(st => st.Objects.RemoveAll(erase.Contains));
        Assert.True(scene.Undo());
        Assert.True(Scene.SamePixels(before, Renderer.Flatten(scene.Image, scene.State)));
        Assert.True(scene.Redo());
        Assert.DoesNotContain(scene.State.Objects, o => o is ArrowAnnot);
        Assert.True(scene.Undo());
        project.Track(scene);
        var restored = Assert.Single(LectureSession.Open(project.Folder).Scenes);
        Assert.Equal(scene.State.Objects.Select(o => o.GetType()), restored.State.Objects.Select(o => o.GetType()));
        Assert.Equal("판서 예시", restored.State.Objects.OfType<TextAnnot>().Single().Text);
        Assert.True(Scene.SamePixels(before, Renderer.Flatten(restored.Image, restored.State)));
    });
}

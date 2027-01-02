using System.IO;
using System.Windows.Media;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Session;

namespace HackNyang.SCC.Tests;

public class ReviewTests
{
    [Theory]
    [InlineData("cancel")]
    [InlineData("order")]
    [InlineData("exclude")]
    [InlineData("redact")]
    public void Late_changes_discard_staging_and_preserve_previous_edition(string change) => Sta.Run(() =>
    {
        using var dir = new TempDir();
        var target = Path.Combine(dir.Path, "수업");
        var scenes = new List<Scene> { ProtectionTests.Private(Colors.Red), ProtectionTests.Private(Colors.Green) };
        var first = Exporter.ExportStudent("수업", scenes, target, true, true, stepsEnabled: false);
        Assert.Equal(2, first.Images);
        Assert.All(first.Files.Where(n => n.EndsWith(".png")), n => Assert.DoesNotContain("_", n));
        var batch = new ReviewBatch(scenes);
        var copies = scenes.Select(Exporter.Snapshot).ToList();
        using var source = new CancellationTokenSource();
        Assert.ThrowsAny<OperationCanceledException>(() => Exporter.ExportStudent("수업", copies, target, true, true,
            (n, _) =>
            {
                if (n != 2) return;
                switch (change)
                {
                    case "cancel": source.Cancel(); break;
                    case "order": scenes.Reverse(); break;
                    case "exclude": scenes[0].Excluded = true; break;
                    case "redact": scenes[0].Apply(s => s.Objects.Add(new RedactAnnot { Rect = new(10, 10, 10, 10) })); break;
                }
            }, true, source.Token, batch.Publish));
        Assert.Equal(target, Assert.Single(Directory.GetDirectories(dir.Path)));
        Assert.True(File.Exists(Path.Combine(first.Folder, "index.html")));
        var retry = Exporter.ExportStudent("수업", scenes, target, true, true);
        Assert.NotEqual(target, retry.Folder);
    });

    [Fact]
    public void Duplicate_titles_follow_the_final_png_by_number_even_with_multiline_fences() => Sta.Run(() =>
    {
        using var dir = new TempDir();
        Scene Make(Color color, string tag)
        {
            var s = new Scene
            {
                Image = Img.Solid(96, 60, color), Title = "적용 확인 & 점검",
                Description = $"한글 {tag} <결과>", Command = $"echo '{tag}'\necho '```' '~~~~'",
                Notes = "PRIVATE-LECTURER", ProjectFolder = Path.Combine(dir.Path, "PRIVATE-FOLDER")
            };
            s.Apply(x => x.Objects.Add(new LineAnnot { P1 = new(10, 10), P2 = new(42, 30) }));
            return s;
        }
        var scenes = new[] { Make(Colors.White, "두 번째"), Make(Colors.Bisque, "첫 번째") };
        var result = Exporter.ExportStudent("실습", scenes, Path.Combine(dir.Path, "out"), true, true);
        var html = File.ReadAllText(Path.Combine(result.Folder, "index.html"));
        var md = File.ReadAllText(Path.Combine(result.Folder, "README.md")).Replace("\r", "");
        Assert.DoesNotContain("PRIVATE-", md + html);
        var json = html.Split("var DATA = ")[1].Split('\n')[0].TrimEnd('\r', ';');
        using var data = System.Text.Json.JsonDocument.Parse(json);
        Assert.Equal(2, data.RootElement.GetArrayLength());
        Assert.Equal(4, result.Images);
        int at = 0;
        for (int i = 0; i < 2; i++)
        {
            var scene = scenes[i];
            var record = data.RootElement[i];
            var name = $"images/{i + 1:000}.png";
            Assert.Equal(scene.Title, record.GetProperty("title").GetString());
            Assert.Equal(scene.Description, record.GetProperty("description").GetString());
            Assert.Equal(scene.Command, record.GetProperty("command").GetString());
            Assert.Equal(name, record.GetProperty("final").GetString());
            Assert.Equal(name, record.GetProperty("frames")[1].GetString());
            foreach (string term in new[] { $"## {i + 1}. {scene.Title}", scene.Description.Replace("<", @"\<"),
                $"~~~~~\n{scene.Command}\n~~~~~", $"![{scene.Title}]({name})" })
            {
                int found = md.IndexOf(term, at, StringComparison.Ordinal);
                Assert.True(found >= at, term);
                at = found + term.Length;
            }
            var image = SceneSerializer.LoadPng(Path.Combine(result.Folder, name));
            Assert.Equal(i == 0 ? Colors.White : Colors.Bisque, Img.At(image, 80, 40));
        }
    });

    [Fact]
    public void No_foreign_images_or_active_links_in_student_data()
    {
        var item = new Exporter.StudentScene { Title = "제목", Description = "![링크](https://example.test/)", Final = "images/001.png" };
        Assert.DoesNotContain("![링크]", Exporter.BuildMarkdown("수업", [item]));
        foreach (var path in new[] { "../x.png", "file:///t.png", "https://example.test/a.png", @"images\..\x.png" })
        {
            item.Final = path;
            Assert.Throws<InvalidDataException>(() => Exporter.BuildHtml("n", [item]));
            Assert.Throws<InvalidDataException>(() => Exporter.BuildMarkdown("n", [item]));
        }
    }
}

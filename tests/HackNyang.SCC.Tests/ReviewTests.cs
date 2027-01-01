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

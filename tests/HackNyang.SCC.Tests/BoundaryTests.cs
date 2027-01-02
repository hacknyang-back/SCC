using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Session;

namespace HackNyang.SCC.Tests;

public class BoundaryTests
{
    [Theory]
    [InlineData("original", 1)]
    [InlineData("scene", 1)]
    [InlineData("index", 2)]
    [InlineData("before", 2)]
    [InlineData("after", 2)]
    public async Task Last_index_and_student_commit_survive_forced_exit(string phase, int count)
    {
        using var dir = new TempDir();
        var exe = Path.Combine(AppContext.BaseDirectory, "HackNyang.SCC.Bench.exe");
        using var child = Process.Start(new ProcessStartInfo(exe)
        {
            ArgumentList = { "--boundary", dir.Path, phase }, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true
        })!;
        try { Assert.Equal(phase, await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(30))); }
        finally
        {
            if (!child.HasExited) child.Kill();
            await child.WaitForExitAsync();
        }
        var p = LectureSession.Open(Path.Combine(dir.Path, "project"));
        Assert.Equal(count, p.Scenes.Count);
        Assert.Equal("committed", p.Scenes[0].Title);
        Assert.Equal(0, p.Unreadable);
        if (count == 2) Assert.True(p.Scenes[1].HasMasks);
        var student = Path.Combine(dir.Path, "student");
        Assert.Equal(phase == "after", Directory.Exists(student));
        if (phase == "after") Assert.Equal(4, Directory.GetFiles(student, "*", SearchOption.AllDirectories).Length);
        if (phase == "before") Assert.Single(Directory.GetDirectories(dir.Path, ".scc-*.tmp"));
    }

    [Fact]
    public void A_replaced_png_cannot_bypass_the_dimensions_checked_on_open() => Sta.Run(() =>
    {
        using var dir = new TempDir();
        var file = Path.Combine(dir.Path, "original.png");
        SceneSerializer.SavePng(Img.Gradient(32, 16), file);
        var source = SceneImage.FromFile(file);
        SceneSerializer.SavePng(Img.Gradient(64, 32), file);
        Assert.Throws<IOException>(() => source.Get());
    });

    [Fact]
    public void Externally_replaced_same_size_picture_cannot_enter_a_reviewed_export() => Sta.Run(() =>
    {
        using var dir = new TempDir();
        var session = LectureSession.Create(dir.Path);
        var scene = ProtectionTests.Private(Colors.Red);
        session.Track(scene);
        var opened = LectureSession.Open(session.Folder);
        var path = Path.Combine(scene.ProjectFolder!, "original.png");
        var target = Path.Combine(dir.Path, "student");
        SceneSerializer.SavePng(Img.Gradient(scene.PixelWidth, scene.PixelHeight), path);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-1));
        Assert.Throws<IOException>(() => Exporter.ExportStudent("edited", opened.Scenes, target, true, true));
        Assert.False(Directory.Exists(target));
        Assert.Empty(Directory.GetDirectories(dir.Path, ".scc-*.tmp"));
        SceneSerializer.SavePng(Img.Gradient(40, 20), path);
        Assert.Equal(1, LectureSession.Open(session.Folder).Unreadable);
        Assert.True(File.Exists(path));
    });

    [Fact]
    public void Duplicate_directories_and_incomplete_copies_do_not_destroy_other_scenes() => Sta.Run(() =>
    {
        using var dir = new TempDir();
        var project = LectureSession.Create(dir.Path);
        project.Track(ProtectionTests.Private(Colors.Blue));
        project.Track(ProtectionTests.Private(Colors.Red));
        project.Doc.Scenes.Add(project.Doc.Scenes[0]);
        project.SaveProject();
        var p = LectureSession.Open(project.Folder);
        Assert.Equal(1, p.Unreadable);
        Assert.Equal(2, p.Scenes.Count);
        p.Reorder(p.Scenes.AsEnumerable().Reverse().ToList());
        var q = LectureSession.Open(p.Folder);
        Assert.Equal(2, q.Scenes.Count);
        Assert.Equal(1, q.Unreadable);
    });
}

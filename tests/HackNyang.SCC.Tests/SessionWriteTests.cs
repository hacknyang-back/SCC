using System.IO;
using System.Windows.Media;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Session;

namespace HackNyang.SCC.Tests;

public class SessionWriteTests
{
    [Fact]
    public async Task Slow_folder_coalesces_updates_and_never_acknowledges_an_old_revision()
    {
        using var dir = new TempDir();
        var project = LectureSession.SelectedOnly(dir.Path);
        var scene = ProtectionTests.Private(Colors.Red);
        project.Collect(scene, false);
        using var first = new ManualResetEventSlim();
        using var resume = new ManualResetEventSlim();
        int writes = 0;
        project.BeforeWrite = () =>
        {
            if (Interlocked.Increment(ref writes) != 1) return;
            first.Set();
            if (!resume.Wait(5000)) throw new TimeoutException();
        };
        var saved = new List<int>();
        var pending = project.FlushAsync(s => saved.Add(s.Revision));
        Assert.True(first.Wait(3000));
        Assert.False(pending.IsCompleted);
        for (int i = 0; i < 100; i++) { scene.Title = $"수업 {i}"; scene.MetadataChanged(); }
        await project.FlushAsync();
        Assert.True(scene.Dirty);
        resume.Set();
        await pending;
        Assert.Equal(2, writes);
        Assert.Equal(scene.Revision, Assert.Single(saved));
        Assert.Equal("수업 99", Assert.Single(LectureSession.Open(project.Folder).Scenes).Title);
        Assert.Equal(0, project.Unsaved);
    }

    [Fact]
    public async Task Import_is_lazy_independent_and_does_not_duplicate_or_take_the_old_notes()
    {
        using var dir = new TempDir();
        var original = LectureSession.Create(dir.Path);
        var s = ProtectionTests.Private(Colors.Blue);
        s.Notes = "private";
        original.Track(s);
        var source = LectureSession.Open(original.Folder).Scenes.Single();
        var target = LectureSession.SelectedOnly(dir.Path);
        var copy = target.Collect(source, false);
        Assert.Same(copy, target.Collect(source, false));
        Assert.True(copy.Pixels.IsSettled);
        Assert.Empty(copy.Notes);
        Assert.NotEqual(source.ProjectFolder, copy.ProjectFolder);
        await target.FlushAsync();
        Assert.Single(LectureSession.Open(target.Folder).Scenes);
        Assert.Equal("private", LectureSession.Open(original.Folder).Scenes.Single().Notes);
    }

    [Fact]
    public async Task One_blocked_scene_does_not_delay_later_strokes()
    {
        using var dir = new TempDir();
        var project = LectureSession.SelectedOnly(dir.Path);
        var stuck = project.Collect(ProtectionTests.Private(Colors.Red), false);
        await project.FlushAsync();
        using (File.Open(Path.Combine(stuck.ProjectFolder!, "scene.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            stuck.Dirty = true;
            var next = project.Collect(ProtectionTests.Private(Colors.Blue), false);
            await project.FlushAsync(respectDelay: true);
            Assert.NotNull(project.SaveError);
            next.Title = "둘째 획";
            next.MetadataChanged();
            await project.FlushAsync(respectDelay: true);
            Assert.Null(project.SaveError);
            Assert.False(next.Dirty);
            Assert.True(stuck.Dirty);
        }
        await project.FlushAsync();
        Assert.Equal(0, project.Unsaved);
        Assert.Equal("둘째 획", LectureSession.Open(project.Folder).Scenes[1].Title);
    }

    [Fact]
    public async Task Only_three_of_twenty_then_an_independent_copy_survive_a_retry()
    {
        using var dir = new TempDir();
        var project = LectureSession.SelectedOnly(dir.Path);
        for (int n = 0; n < 20; n++)
        {
            var s = ProtectionTests.Private(Colors.Gold);
            s.Title = n.ToString();
            s.Kept = true;
            Assert.False(project.ShouldRecord(s, true));
            if (n is 1 or 9 or 15)
                Assert.Same(project.Collect(s, false), project.Collect(s, false));
        }
        Assert.Equal(3, project.Scenes.Count);
        project.BeforeWrite = () => throw new IOException("offline");
        await project.FlushAsync();
        Assert.Equal(3, project.Unsaved);
        Assert.Equal("offline", project.SaveError);
        project.BeforeWrite = null;
        await project.FlushAsync();
        Assert.Equal(new[] { "1", "9", "15" }, LectureSession.Open(project.Folder).Scenes.Select(s => s.Title));
        var copy = project.Collect(project.Scenes[0], true);
        project.Scenes[0].ClearInk(1);
        await project.FlushAsync();
        Assert.NotEqual(copy.Id, project.Scenes[0].Id);
        Assert.Equal(3, copy.State.Objects.Count);
        Assert.Equal(4, LectureSession.Open(project.Folder).Scenes.Count);
        Assert.Null(project.SaveError);
    }
}

using System.Windows.Media;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Session;

namespace HackNyang.SCC.Tests;

public class ClassroomTests
{
    [Fact]
    public void Virtual_list_keeps_selection_and_first_visible_item_on_resize_and_reorder() => Sta.Run(() =>
    {
        var scenes = Enumerable.Range(1, 300).Select(i => new Scene { ProjectFolder = $"s{i}", Order = i - 1 }).ToList();
        var list = new UI.SceneList();
        var host = new System.Windows.Controls.Grid { Children = { list } };
        void Layout()
        {
            host.Measure(new System.Windows.Size(290, 410));
            host.Arrange(new System.Windows.Rect(0, 0, 290, 410));
            host.UpdateLayout();
            host.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
        }
        list.ApplyTemplate();
        list.Bind(scenes, false);
        Layout();
        Assert.Equal(System.Windows.Controls.SelectionMode.Extended, list.SelectionMode);
        Assert.NotNull(list.ItemContainerGenerator.ContainerFromIndex(0));
        Assert.Null(list.ItemContainerGenerator.ContainerFromIndex(100));
        list.UnselectAll();
        list.SelectedItems.Add(scenes[105]);
        list.SelectedItems.Add(scenes[106]);
        list.SelectedItems.Add(scenes[110]);
        var chosen = list.Selection;
        list.Viewport!.ScrollToVerticalOffset(103);
        Layout();
        var viewport = list.Viewport!;
        Assert.True(viewport.VerticalOffset > 0);
        var top = viewport.VerticalOffset;
        list.ResizePreviews(152);
        Layout();
        Assert.Equal(top, viewport.VerticalOffset);
        (scenes[105], scenes[104]) = (scenes[104], scenes[105]);
        list.Bind(scenes, true);
        Layout();
        Assert.Equal(top, viewport.VerticalOffset);
        Assert.True(list.Selection.SetEquals(chosen));
        list.SelectAll();
        Assert.Equal(300, list.Selection.Count);
        list.UnselectAll();
        list.Bind(scenes, true);
        Assert.Empty(list.Selection);
    });

    [Fact]
    public void Student_filter_renumbers_scenes_and_reveals_selection_in_both_modes() => Sta.Run(() =>
    {
        var scenes = Enumerable.Range(0, 300).Select(i => new Scene { ProjectFolder = $"s{i}", Order = i, Title = $"장면 {i}", Excluded = i % 10 == 0 }).ToList();
        var list = new UI.SceneList();
        var host = new System.Windows.Controls.Grid { Children = { list } };
        void Layout()
        {
            host.Measure(new System.Windows.Size(290, 410));
            host.Arrange(new System.Windows.Rect(0, 0, 290, 410));
            host.UpdateLayout();
            host.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
            host.UpdateLayout();
        }
        list.ApplyTemplate();
        list.Bind(scenes, false);
        Layout();
        list.SelectedItem = scenes[155];
        list.ScrollIntoView(scenes[155]);
        Layout();
        foreach (bool student in new[] { true, false })
        {
            list.Bind(scenes.Where(x => !student || !x.Excluded).ToList(), true, student);
            Layout();
            Assert.Same(scenes[155], list.SelectedItem);
            var item = list.ItemContainerGenerator.ContainerFromItem(scenes[155]);
            Assert.NotNull(item);
            Assert.StartsWith(student ? "140. 장면 155" : "156. 장면 155", System.Windows.Automation.AutomationProperties.GetName(item));
        }
    });

    [Fact]
    public void Gdi_padding_is_not_opacity_and_original_is_independent_of_buffer() => Sta.Run(() =>
    {
        using var dir = new TempDir();
        var bytes = new byte[] { 3, 2, 1, 0, 3, 2, 1, 127, 3, 2, 1, 255 };
        var bits = System.Runtime.InteropServices.Marshal.AllocHGlobal(bytes.Length);
        System.Windows.Media.Imaging.BitmapSource image;
        try
        {
            System.Runtime.InteropServices.Marshal.Copy(bytes, 0, bits, bytes.Length);
            image = PixelTools.FromGdi(bits, 3, 1);
        }
        finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(bits); }
        var expected = Img.Solid(3, 1, Color.FromRgb(1, 2, 3));
        Assert.True(image.IsFrozen);
        Assert.Equal(Scene.HashPixels(expected), Scene.HashPixels(image));
        Assert.True(Scene.SamePixels(expected, image));
        Assert.False(Scene.SamePixels(Img.Solid(3, 1, Colors.Black), image));
        var path = Path.Combine(dir.Path, "합성.png");
        SceneSerializer.SavePng(image, path);
        Assert.True(Scene.SamePixels(expected, SceneSerializer.LoadPng(path)));
        Assert.True(Scene.SamePixels(expected, Renderer.Flatten(image, new SceneState())));
        for (int i = 0; i < 3; i++) Assert.Equal(Color.FromRgb(1, 2, 3), Img.At(image, i, 0));
    });

    private static LectureSession Sample(string root)
    {
        var session = LectureSession.Create(root, "강의");
        foreach (var title in new[] { "A", "B", "C", "D", "E", "F" })
            session.Track(new Scene { Title = title, Image = Img.Gradient(120, 90) });
        return session;
    }

    [Fact]
    public void Multiple_blocks_move_in_order_and_bulk_flags_survive_retry() => Sta.Run(() =>
    {
        using var dir = new TempDir();
        var project = Sample(dir.Path);
        var scenes = project.Scenes;
        HashSet<Scene> selected = [scenes[1], scenes[2], scenes[4]];
        project.Reorder(project.MoveSelection(selected, -1));
        Assert.Equal("BCAEDF", string.Concat(scenes.Select(s => s.Title)));
        project.Reorder(project.MoveSelection(selected, 1));
        Assert.Equal("ABCDEF", string.Concat(scenes.Select(s => s.Title)));
        var pending = project.SetExcluded(selected, true);
        Assert.Equal(3, pending.Count);
        using (File.Open(Path.Combine(pending[0].ProjectFolder!, "scene.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.ThrowsAny<IOException>(() => project.SaveScene(pending[0]));
        Assert.True(pending[0].Dirty);
        foreach (var scene in project.SetExcluded(selected, true)) project.SaveScene(scene);
        var reopened = LectureSession.Open(project.Folder);
        Assert.Equal("ADF", string.Concat(reopened.Scenes.Where(s => !s.Excluded).Select(s => s.Title)));
        foreach (var scene in reopened.SetExcluded(reopened.Scenes.ToHashSet(), false)) reopened.SaveScene(scene);
        Assert.Equal("ABCDEF", string.Concat(LectureSession.Open(project.Folder).Scenes.Where(s => !s.Excluded).Select(s => s.Title)));
    });

    [Fact]
    public void Reorder_own_list_never_drops_scenes_and_partial_order_is_rejected() => Sta.Run(() =>
    {
        using var dir = new TempDir();
        var project = Sample(dir.Path);
        project.Reorder(project.Scenes);
        Assert.Equal(6, project.Scenes.Count);
        Assert.Throws<ArgumentException>(() => project.Reorder(project.Scenes.Take(4).ToList()));
        Assert.Equal(6, LectureSession.Open(project.Folder).Scenes.Count);
    });

    [Fact]
    public void Swapping_two_scenes_does_not_require_write_access_to_an_unchanged_scene() => Sta.Run(() =>
    {
        using var dir = new TempDir();
        var project = Sample(dir.Path);
        var list = project.Scenes.ToList();
        using var locked = File.Open(Path.Combine(list[5].ProjectFolder!, "scene.json"), FileMode.Open, FileAccess.Read, FileShare.Read);
        (list[0], list[1]) = (list[1], list[0]);
        project.Reorder(list);
        Assert.Equal("BACDEF", string.Concat(LectureSession.Open(project.Folder).Scenes.Select(s => s.Title)));
    });

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference Release(Scene scene)
    {
        var original = new WeakReference(scene.Image);
        scene.Pixels.Settle();
        return original;
    }

    [Fact]
    public void Settled_disk_scene_does_not_retain_a_full_small_original_for_recall() => Sta.Run(() =>
    {
        using var dir = new TempDir();
        var project = Sample(dir.Path);
        var first = project.Scenes[0];
        var original = Release(first);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(original.IsAlive);
        Assert.True(first.Pixels.IsSettled);
        Assert.Equal(0, first.Pixels.Bytes);
        Assert.True(Scene.SamePixels(first.Image, Img.Gradient(120, 90)));
    });
}

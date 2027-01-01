using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Native;
using HackNyang.SCC.Overlay;
using HackNyang.SCC.Session;
using HackNyang.SCC.UI;
using Xunit;
using Xunit.Abstractions;
using static HackNyang.SCC.GuiTests.AppFixture;

namespace HackNyang.SCC.GuiTests;

[Collection("gui")]
public sealed class GuidedLessonTests
{
    private readonly AppFixture _f;
    private readonly ITestOutputHelper _log;

    public GuidedLessonTests(AppFixture f, ITestOutputHelper log)
    {
        _f = f;
        _log = log;
        _f.Reset();
    }

    [Fact]
    public void Peek_loses_focus_then_region_copy_still_protects_and_does_not_take_focus_back()
    {
        var w = _f.OpenFreeze();
        Input.Drag(210, 310, 480, 310);
        Input.Keys((byte)'B');
        Input.Drag(260, 225, 360, 270);
        var view = _f.Ui(() => Field<SceneView>(w, "_sceneView")!);
        int revision = _f.Ui(() => w.CurrentScene.Revision);
        try
        {
            Input.Hold(0x72);
            Assert.True(Wait(() => _f.Ui(() => view.HideInk)));
            _f.FocusTarget();
            Assert.True(Wait(() => _f.Ui(() => !view.HideInk)));
        }
        finally { Input.Release(0x72); }
        Assert.Equal(revision, _f.Ui(() => w.CurrentScene.Revision));
        _f.Ui(() => { w.Activate(); w.Focus(); });
        Assert.True(Wait(() => _f.Ui(() => w.IsActive)));
        Input.Keys((byte)'C');
        Input.Drag(200, 180, 500, 380);
        Input.Keys(Input.Ctrl, 0x2E);
        Input.Keys(Input.Ctrl, (byte)'Z');
        Input.Keys(Input.Shift, 0x72);
        Input.Keys((byte)'Q');
        Input.Drag(150, 130, 570, 450);
        Assert.True(Wait(() => _f.Ui(() => Clipboard.GetImage() is { PixelWidth: >= 299 and <= 301 })));
        _f.Ui(() =>
        {
            var bmp = Clipboard.GetImage()!;
            Assert.InRange(bmp.PixelHeight, 199, 201);
            Assert.False(Px.Near(Px.At(bmp, 100, 60), Backdrop));
            Assert.True(Px.Near(Px.At(bmp, 100, 130), Backdrop));
            Assert.True(w.CurrentScene.HasMasks);
            Assert.NotNull(w.CurrentScene.State.Crop);
        });
        Input.Keys(Input.Shift, 0x75);
        Input.Keys(Input.Ctrl, (byte)'C');
        Assert.True(Wait(() => _f.Ui(() => Px.Near(Px.At(Clipboard.GetImage()!, 100, 60), Color.FromRgb(250, 249, 243)))));
        Input.Keys(Input.Shift, 0x75);
        _f.FocusTarget();
        _f.Ui(w.Finish);
        Assert.True(Wait(() => _f.Ui(() => NativeMethods.GetForegroundWindow() == _f.TargetHandle)));
        _f.AssertNoErrors();
    }

    [Fact]
    public void Three_hundred_scenes_scroll_and_student_mode_preserve_the_selected_object()
    {
        var p = _f.Ui(() =>
        {
            _f.App.StartSelectedSession();
            var project = _f.App.Session!;
            var image = BitmapSource.Create(320, 180, 96, 96, PixelFormats.Bgr32, null, new byte[320*180*4], 1280);
            image.Freeze();
            for (int n = 0; n < 300; n++)
            {
                var scene = new Scene { Image = image, Title = $"장면 {n}", Notes = "PRIVATE-NOTE", Excluded = n % 10 == 0 };
                scene.Apply(s => s.Objects.Add(new LineAnnot { P1 = new(60, 70), P2 = new(140, 70) }));
                project.Track(scene);
                scene.Pixels.Settle();
            }
            return project;
        });
        var watch = Stopwatch.StartNew();
        var w = _f.Ui(() => { _f.App.OpenSessionManager(); return Field<SessionWindow>(_f.App, "_sessionWindow")!; });
        var list = _f.Ui(() => Field<ListBox>(w, "_scenes")!);
        Assert.True(Wait(() => _f.Ui(() => list.Items.Count == 300 && list.IsLoaded)));
        _f.Ui(() => list.SelectedIndex = 155);
        Assert.Same(p.Scenes[155], _f.Ui(() => list.SelectedItem));
        _log.WriteLine("300 scene manager and first selection {0} ms", watch.ElapsedMilliseconds);
        foreach (int n in new[] { 20, 150, 270, 43, 182, 291, 155 })
        {
            _f.Ui(() => { list.ScrollIntoView(list.Items[n]); list.UpdateLayout(); });
            Thread.Sleep(40);
        }
        _f.Ui(() =>
        {
            Assert.Same(p.Scenes[155], list.SelectedItem);
            var cache = (IDictionary)Value(list, "_cache")!;
            Assert.InRange(cache.Count, 1, 24);
            _log.WriteLine("live cache {0}", cache.Count);
            Call(w, "ToggleStudent");
            Assert.Equal(270, list.Items.Count);
            Assert.Same(p.Scenes[155], list.SelectedItem);
            Call(w, "ToggleSteps");
            var status = Field<TextBlock>(w, "_status")!.Text;
            Assert.Contains("미검토 270", status);
            Assert.Contains("HTML 270", status);
            Assert.DoesNotContain("PRIVATE-NOTE", status);
        });
        Assert.True(Wait(() => _f.Ui(() =>
        {
            if (list.ItemContainerGenerator.ContainerFromItem(p.Scenes[155]) is not ListBoxItem item) return false;
            string name = System.Windows.Automation.AutomationProperties.GetName(item);
            return item.IsVisible && name.StartsWith("140. 장면 155") &&
                ((IDictionary)Value(list, "_cache")!).Contains(p.Scenes[155]);
        })), "필터 후 교재 140번 행과 선택이 보여야 합니다.");
        Thread.Sleep(300);
        _f.Shot("student-review");
        Input.Keys(Input.Esc);
        Assert.True(Wait(() => _f.Ui(() => list.Items.Count == 300 && w.IsVisible)));
        _f.Ui(() => { w.Close(); _f.App.EndSession(); });
        _f.AssertNoErrors();
    }
}

using System.Windows.Media;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Core;
using HackNyang.SCC.Overlay;

namespace HackNyang.SCC.Tests;

public class LessonToolTests
{
    [Fact]
    public void Added_tools_are_opt_in_and_old_shortcuts_win()
    {
        var s = new AppSettings();
        s.Hotkeys.Annotation.Remove("peek");
        s.Hotkeys.Annotation["pen"] = "F3";
        s.Normalize();
        Assert.Equal("F3", s.Hotkeys.Annotation["pen"]);
        Assert.Null(s.Hotkeys.Annotation["peek"]);
        Assert.Empty(HotkeyConflicts.Find(s.Hotkeys.Annotation));
        Assert.Empty(ToolbarLayout.VisibleRows(s.Toolbar.Items).SelectMany(r => r).Intersect(HotkeyActions.Lesson));
    }

    [Fact]
    public void Board_has_no_original_and_hide_is_not_an_edit() => Sta.Run(() =>
    {
        var s = ProtectionTests.Private(Colors.Magenta);
        int version = s.Revision;
        foreach (bool light in new[] { false, true })
        {
            var board = FreezeWindow.BlankBoard(101, 71, light);
            board.Apply(st => st.Objects.Add(new NumberAnnot { Value = 1 }));
            Assert.True(board.StepInk(false));
            var img = Renderer.Flatten(board.Image, board.State);
            var expected = light ? Color.FromRgb(250, 249, 243) : Color.FromRgb(19, 38, 43);
            Assert.True(Scene.SamePixels(img, Img.Solid(101, 71, expected)));
            Assert.All(s.DisplayState(true).Objects, a => Assert.True(a.IsMask));
            Assert.Equal(3, s.DisplayState(false).Objects.Count);
            Assert.Equal(version, s.Revision);
        }
    });

    [Fact]
    public void Comparison_covers_both_sides_or_refuses_uncertain_alignment() => Sta.Run(() =>
    {
        var a = ProtectionTests.Private(Colors.Magenta);
        var b = ProtectionTests.Private(Colors.Red);
        var c = ProtectionTests.Private(Colors.Green);
        b.State.Objects.Clear(); c.State.Objects.Clear();
        Assert.True(Scene.SamePixels(Comparison.Render(b, a), Comparison.Render(c, a)));
        Assert.Equal(Colors.Bisque, Img.At(Comparison.Render(b, a), 1, 1));
        Assert.Empty(b.State.Objects);
        var paired = UI.CompareWindow.Compose(Comparison.Render(a, b), Comparison.Render(b, a));
        Assert.False(Img.ContainsColor(paired, Colors.Magenta));
        c.State.Crop = null;
        Assert.Throws<InvalidOperationException>(() => Comparison.Render(a, c));
    });
}

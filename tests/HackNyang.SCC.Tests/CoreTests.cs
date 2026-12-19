using System.Windows;
using System.Windows.Input;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Core;
using HackNyang.SCC.Overlay;

namespace HackNyang.SCC.Tests;

public class ViewTransformTests
{
    [Fact]
    public void ToImage_is_inverse_of_ToScreen()
    {
        var v = new ViewTransform(0.6667, 12, -30);
        var p = new Pt(1234.5, 678.25);
        var back = v.ToImage(v.ToScreen(p));
        Assert.Equal(p.X, back.X, 6);
        Assert.Equal(p.Y, back.Y, 6);
    }

    [Fact]
    public void ZoomAt_keeps_the_anchor_point_fixed()
    {
        var v = new ViewTransform(1 / 1.5, 0, 0);
        var anchor = new Point(800, 450);
        var before = v.ToImage(anchor);
        var z = v.ZoomAt(anchor, v.Scale * 1.2 * 1.2);
        var after = z.ToImage(anchor);
        Assert.Equal(before.X, after.X, 6);
        Assert.Equal(before.Y, after.Y, 6);
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public void Fit_full_monitor_capture_is_exact_one_to_one(double dpi)
    {
        // 모니터 전체를 캡처해 같은 모니터에 띄우면 물리 픽셀 1:1, 오프셋 0 이어야 한다.
        double w = 3840, h = 2160;
        var v = ViewTransform.Fit(w, h, w / dpi, h / dpi, 1 / dpi);
        Assert.Equal(1 / dpi, v.Scale, 9);
        Assert.Equal(0, v.OffsetX, 9);
        Assert.Equal(0, v.OffsetY, 9);
    }

    [Fact]
    public void Fit_never_upscales_small_images()
    {
        var v = ViewTransform.Fit(400, 300, 2560, 1440, 1 / 1.5);
        Assert.Equal(1 / 1.5, v.Scale, 9);
    }
}

public class NumberAndUndoTests
{
    private static Scene NewScene() => new() { Image = Img.Solid(10, 10, System.Windows.Media.Colors.White) };

    private static void AddNumber(Scene s) => s.Apply(st =>
    {
        int n = st.NextNumber();
        st.Objects.Add(new NumberAnnot { Id = s.NewId(), Value = n, Center = new Pt(n, n) });
    });

    [Fact]
    public void Numbers_continue_and_undo_restores_the_next_number()
    {
        Scene s = null!;
        Sta.Run(() =>
        {
            s = NewScene();
            AddNumber(s); AddNumber(s); AddNumber(s);
        });
        Assert.Equal(new[] { 1, 2, 3 }, s.State.Objects.OfType<NumberAnnot>().Select(n => n.Value));
        Assert.True(s.Undo());
        Assert.Equal(3, s.State.NextNumber());
        Assert.True(s.Redo());
        Assert.Equal(4, s.State.NextNumber());
    }

    [Fact]
    public void Number_reset_starts_again_from_one_and_is_undoable()
    {
        Scene s = null!;
        Sta.Run(() => { s = NewScene(); AddNumber(s); AddNumber(s); });
        int lastId = s.State.Objects.Max(o => o.Id);
        s.Apply(st => { st.NumberStart = 1; st.NumberAfterId = lastId; });
        Assert.Equal(1, s.State.NextNumber());
        AddNumber(s);
        Assert.Equal(2, s.State.NextNumber());
        s.Undo(); s.Undo();
        Assert.Equal(3, s.State.NextNumber());
    }

    [Fact]
    public void New_change_clears_redo()
    {
        Scene s = null!;
        Sta.Run(() => { s = NewScene(); AddNumber(s); AddNumber(s); });
        s.Undo();
        Assert.True(s.History.CanRedo);
        AddNumber(s);
        Assert.False(s.History.CanRedo);
    }

    [Fact]
    public void Undo_history_is_bounded()
    {
        var h = new UndoHistory { Limit = 5 };
        for (int i = 0; i < 20; i++) h.Record(new SceneState());
        int count = 0;
        var cur = new SceneState();
        while (h.Undo(cur) is { } prev) { cur = prev; count++; }
        Assert.Equal(5, count);
    }
}

public class HotkeyTests
{
    [Theory]
    [InlineData("Ctrl+Shift+F2", ModifierKeys.Control | ModifierKeys.Shift, Key.F2)]
    [InlineData("ctrl+c", ModifierKeys.Control, Key.C)]
    [InlineData("1", ModifierKeys.None, Key.D1)]
    [InlineData("Escape", ModifierKeys.None, Key.Escape)]
    [InlineData("Ctrl+0", ModifierKeys.Control, Key.D0)]
    public void Parses_common_gestures(string text, ModifierKeys mods, Key key)
    {
        Assert.True(HotkeyGesture.TryParse(text, out var g));
        Assert.Equal(mods, g.Modifiers);
        Assert.Equal(key, g.Key);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Ctrl+")]
    [InlineData("Ctrl+Shift")]
    [InlineData("Banana+Q")]
    public void Rejects_invalid_gestures(string text) => Assert.False(HotkeyGesture.TryParse(text, out _));

    [Fact]
    public void ToString_round_trips()
    {
        foreach (var t in HotkeyActions.DefaultAnnotation.Values.Where(v => v != null))
        {
            Assert.True(HotkeyGesture.TryParse(t, out var g), t);
            Assert.True(HotkeyGesture.TryParse(g.ToString(), out var g2), g.ToString());
            Assert.Equal(g, g2);
        }
    }

    [Fact]
    public void Default_annotation_hotkeys_have_no_conflicts()
    {
        Assert.Empty(HotkeyConflicts.Find(HotkeyActions.DefaultAnnotation));
    }

    [Fact]
    public void Conflicts_are_detected_case_insensitively()
    {
        var map = new Dictionary<string, string?> { ["pen"] = "P", ["text"] = "p", ["copy"] = "Ctrl+C" };
        var c = HotkeyConflicts.Find(map);
        Assert.Single(c);
        Assert.Equal(2, c[0].Actions.Count);
    }

    [Fact]
    public void Every_action_has_a_korean_label()
    {
        foreach (var a in HotkeyActions.DefaultAnnotation.Keys) Assert.True(HotkeyActions.Labels.ContainsKey(a), a);
    }
}

public class FileNamingTests
{
    [Fact]
    public void Next_path_skips_used_sequence_numbers_and_never_overwrites()
    {
        using var d = new TempDir();
        var now = new DateTime(2026, 12, 20, 9, 30, 0);
        var p1 = FileNaming.NextPath(d.Path, "{date}_{seq:000}", ".png", now);
        Assert.EndsWith("20261220_001.png", p1);
        File.WriteAllText(p1, "x");
        var p2 = FileNaming.NextPath(d.Path, "{date}_{seq:000}", ".png", now);
        Assert.EndsWith("20261220_002.png", p2);
        // 연번이 없는 패턴은 _2 를 붙여 충돌을 피한다.
        var fixedName = Path.Combine(d.Path, "same.png");
        File.WriteAllText(fixedName, "x");
        Assert.EndsWith("same_2.png", FileNaming.Unique(fixedName));
    }

    [Fact]
    public void Sanitize_removes_path_characters()
    {
        var s = FileNaming.Sanitize("a/b\\c:d*e?f\"g<h>i|j");
        Assert.DoesNotContain('/', s);
        Assert.DoesNotContain('\\', s);
        Assert.DoesNotContain(':', s);
    }
}

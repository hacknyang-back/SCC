using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Live;
using HackNyang.SCC.Native;
using HackNyang.SCC.Overlay;
using HackNyang.SCC.Session;
using HackNyang.SCC.UI;
using Xunit;
using static HackNyang.SCC.GuiTests.AppFixture;

namespace HackNyang.SCC.GuiTests;

/// <summary>강의 중 실제로 하는 동작을 진짜 입력으로 따라 한다.</summary>
[Collection("gui")]
public class LectureFlowTests
{
    private readonly AppFixture _f;
    public LectureFlowTests(AppFixture f) { _f = f; _f.Reset(); }

    [Fact]
    public void Global_key_freezes_then_draw_copy_save_and_escape_returns_to_the_lecture_window()
    {
        Input.Move(400, 400);
        Input.Keys(Input.Ctrl, Input.Shift, 0x71 /* F2 */);
        Assert.True(Wait(() => _f.Freeze != null), "단축키로 정지 화면이 뜨지 않음");
        Thread.Sleep(500);
        var scene = _f.Ui(() => _f.Freeze!.CurrentScene);
        Input.Drag(200, 300, 500, 300);
        Assert.Single(scene.State.Objects);
        _f.Shot("freeze-pen");

        Input.Keys(Input.Ctrl, (byte)'C');
        _f.Ui(() =>
        {
            var img = Clipboard.GetImage();
            Assert.NotNull(img);
            Assert.Equal(scene.PixelWidth, img!.PixelWidth);
            Assert.True(Px.Near(Px.At(img, 350, 300), Color.FromRgb(0xFF, 0x40, 0x40), 40), "복사한 그림에 판서가 없음 " + Px.At(img, 350, 300));
            Assert.True(Px.Near(Px.At(img, 350, 500), Backdrop), "복사한 그림의 배경이 다름 " + Px.At(img, 350, 500));
        });

        Input.Keys(Input.Ctrl, (byte)'S');
        Assert.Single(Directory.GetFiles(Path.Combine(_f.Root, "pics"), "*.png"));

        Input.Keys(Input.Esc);
        Assert.True(Wait(() => _f.Freeze == null));
        Assert.True(Wait(() => NativeMethods.GetForegroundWindow() == _f.Ui(() => _f.TargetHandle), 1500), "원래 창으로 포커스가 돌아오지 않음");
        _f.AssertNoErrors();
    }

    [Fact]
    public void Region_drag_and_enter_copies_that_region()
    {
        _f.OpenFreeze(_f.App.Region);
        Input.Drag(200, 200, 500, 400);
        _f.Shot("region");
        Input.Keys(Input.Enter);
        Assert.True(Wait(() => _f.Freeze == null));
        _f.Ui(() =>
        {
            var img = Clipboard.GetImage()!;
            Assert.InRange(img.PixelWidth, 298, 302);
            Assert.InRange(img.PixelHeight, 198, 202);
        });
        _f.AssertNoErrors();
    }

    [Fact]
    public void Number_tool_starts_from_the_number_in_settings()
    {
        _f.Ui(() => _f.App.Settings.Number.Start = 5);
        try
        {
            var w = _f.OpenFreeze();
            Input.Keys((byte)'N');
            Input.Click(300, 300);
            Input.Click(360, 300);
            Assert.Equal(new[] { 5, 6 }, w.CurrentScene.State.Objects.OfType<NumberAnnot>().Select(n => n.Value));
        }
        finally { _f.Ui(() => _f.App.Settings.Number.Start = 1); }
    }

    [Fact]
    public void Stroke_ends_when_another_window_takes_the_mouse()
    {
        var w = _f.OpenFreeze();
        Input.Move(200, 300); Input.Down();
        for (int x = 220; x <= 400; x += 20) Input.Move(x, 300);
        // 알림이나 Win 키처럼 다른 창이 끼어들어 마우스를 뗀 것을 판서 화면이 모르는 상황.
        var other = _f.Ui(() =>
        {
            Mouse.Capture(null);
            var o = new Window { Title = "끼어든 창", Topmost = true, WindowStyle = WindowStyle.None, Left = 300, Top = 200, Width = 300, Height = 200 };
            o.Show(); o.Activate();
            return o;
        });
        Thread.Sleep(200);
        Input.Up();
        _f.Ui(() => other.Close());
        Thread.Sleep(200);
        for (int y = 320; y <= 500; y += 20) Input.Move(400, y);
        var strokes = w.CurrentScene.State.Objects.OfType<StrokeAnnot>().ToList();
        Assert.True(strokes.Count == 1, "그리던 획이 남아야 함: " + strokes.Count);
        Assert.True(strokes[0].Points.Max(p => p.Y) < 330, "버튼을 뗀 뒤에도 선이 마우스를 따라감");
        Assert.Null(_f.Ui(() => Field<Annot>(w, "_preview")));
    }

    [Fact]
    public void Closing_with_alt_f4_keeps_the_text_being_typed()
    {
        var w = _f.OpenFreeze();
        var scene = w.CurrentScene;
        Input.Keys((byte)'T');
        Input.Click(300, 300);
        Thread.Sleep(200);
        Input.Keys((byte)'A'); Input.Keys((byte)'B');
        Input.Keys(Input.Alt, 0x73 /* F4 */);
        Assert.True(Wait(() => _f.Freeze == null));
        Assert.Equal("ab", scene.State.Objects.OfType<TextAnnot>().SingleOrDefault()?.Text);
    }

    [Fact]
    public void Tray_menu_opens_once_and_focus_returns_to_the_lecture_window()
    {
        var tray = _f.Ui(() => Field<TrayIcon>(_f.App, "_tray")!.Handle);
        Input.Move(400, 400);
        // Windows 는 우클릭 한 번에 두 메시지를 보낸다.
        Input.PostMessage(tray, 0x8000 + 77, IntPtr.Zero, (IntPtr)0x0205);
        Input.PostMessage(tray, 0x8000 + 77, IntPtr.Zero, (IntPtr)0x007B);
        Thread.Sleep(900);
        int open = _f.Ui(() => PresentationSource.CurrentSources.OfType<HwndSource>().Count(s => FindMenu(s.RootVisual) is { IsOpen: true }));
        _f.Shot("tray-menu");
        Assert.Equal(1, open);
        Input.Keys(Input.DownKey);
        Input.Keys(Input.Enter);
        Assert.True(Wait(() => _f.Freeze != null), "메뉴로 정지 판서를 열지 못함");
        Thread.Sleep(500);
        Input.Keys(Input.Esc);
        Assert.True(Wait(() => _f.Freeze == null));
        Assert.True(Wait(() => NativeMethods.GetForegroundWindow() == _f.Ui(() => _f.TargetHandle), 1500), "트레이에서 시작하면 원래 창으로 돌아오지 않음");
        _f.AssertNoErrors();
    }

    private static ContextMenu? FindMenu(Visual? v)
    {
        if (v is ContextMenu m) return m;
        if (v == null) return null;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(v); i++)
            if (VisualTreeHelper.GetChild(v, i) is Visual c && FindMenu(c) is { } hit) return hit;
        return null;
    }

    [Fact]
    public void Freezing_during_live_drawing_captures_the_drawing_but_not_the_toolbar()
    {
        Input.Move(400, 400);
        _f.Ui(_f.App.ToggleLive);
        Thread.Sleep(600);
        Input.Drag(200, 400, 500, 400);
        _f.Shot("live");
        var bar = _f.Ui(() => Field<Window>(Field<LiveOverlay>(_f.App, "_live")!, "_bar")!);
        var r = _f.Ui(() => { NativeMethods.GetWindowRect(new WindowInteropHelper(bar).Handle, out var x); return x; });
        var w = _f.OpenFreeze();
        _f.Ui(() =>
        {
            var img = w.CurrentScene.Image;
            for (int x = r.Left + 20; x < r.Right - 20; x += 15)
                Assert.True(Px.Near(Px.At(img, x, (r.Top + r.Bottom) / 2), Backdrop), "실시간 도구 모음이 캡처에 찍힘");
            Assert.True(Px.Near(Px.At(img, 350, 400), Color.FromRgb(0xFF, 0x40, 0x40), 40), "실시간 판서가 캡처에 없음");
        });
        Input.Keys(Input.Esc);
        Assert.True(Wait(() => _f.Freeze == null));
        Assert.True(Wait(() => _f.Ui(() => bar.IsVisible), 1500), "정지 판서가 끝나면 실시간 도구 모음이 돌아와야 함");
        Thread.Sleep(300);
        Input.Keys(Input.Esc); // 다음 Esc 는 강의 앱이 아니라 실시간 판서를 끝내야 한다
        Assert.True(Wait(() => _f.Ui(() => !_f.App.LiveActive), 1500), "실시간 판서로 키보드가 돌아오지 않음");
        _f.AssertNoErrors();
    }

    [Fact]
    public void Live_stroke_ends_when_the_mouse_is_taken_away()
    {
        Input.Move(400, 400);
        _f.Ui(_f.App.ToggleLive);
        Thread.Sleep(600);
        var live = _f.Ui(() => Field<LiveOverlay>(_f.App, "_live")!);
        Input.Move(200, 400); Input.Down();
        for (int x = 220; x <= 300; x += 20) Input.Move(x, 400);
        _f.Ui(() => { Mouse.Capture(null); });
        Thread.Sleep(100);
        var current = _f.Ui(() => Value(live, "_current"));
        Input.Up();
        Assert.Null(current);
        int items = _f.Ui(() => ((System.Collections.ICollection)Value(Value(live, "_canvas")!, "_items")!).Count);
        Assert.Equal(1, items);
        _f.AssertNoErrors();
    }

    [Fact]
    public void Window_mode_can_pick_another_window_after_the_first_click()
    {
        var a = new HackNyang.SCC.Capture.WindowEnumerator.WindowItem((IntPtr)1, "가", new Int32Rect(100, 100, 300, 200));
        var b = new HackNyang.SCC.Capture.WindowEnumerator.WindowItem((IntPtr)2, "나", new Int32Rect(600, 400, 200, 150));
        Input.Move(20, 20);
        var w = _f.Ui(() =>
        {
            var m = Monitors.AtCursor();
            var x = new FreezeWindow(_f.App, m, new Scene { Image = HackNyang.SCC.Capture.ScreenCapturer.CaptureMonitor(m).Image }, FreezeMode.Window, IntPtr.Zero, new() { a, b });
            x.Show();
            return x;
        });
        Thread.Sleep(500);
        Input.Click(200, 200);
        Assert.Equal(300, _f.Ui(() => ((RectD)Value(w, "_regionSel")!).W));
        Input.Click(700, 470);
        var second = _f.Ui(() => (RectD)Value(w, "_regionSel")!);
        _f.Ui(w.Finish);
        Assert.Equal(200, second.W);
    }

    [Fact]
    public void Looking_at_an_old_scene_does_not_write_its_picture_again()
    {
        var dir = Path.Combine(_f.Root, "auto");
        var save = _f.App.Settings.Save;
        var before = save.Folder;
        _f.Ui(() => { save.AutoSave = true; save.Folder = dir; });
        try
        {
            _f.OpenFreeze();
            Input.Drag(200, 300, 400, 300);
            Input.Keys(Input.Esc);
            Assert.True(Wait(() => _f.Freeze == null));
            var file = Directory.GetFiles(dir, "*.png").Single();
            var t = File.GetLastWriteTimeUtc(file);
            Thread.Sleep(200);
            _f.OpenFreeze(_f.App.OpenRecall);
            Input.Keys(Input.Esc);
            Assert.True(Wait(() => _f.Freeze == null));
            Assert.Equal(t, File.GetLastWriteTimeUtc(file));
            // 다시 고치면 같은 파일이 갱신되어야 한다.
            _f.OpenFreeze(_f.App.OpenRecall);
            Input.Drag(200, 400, 400, 400);
            Input.Keys(Input.Esc);
            Assert.True(Wait(() => _f.Freeze == null));
            Assert.NotEqual(t, File.GetLastWriteTimeUtc(Directory.GetFiles(dir, "*.png").Single()));
        }
        finally { _f.Ui(() => { save.AutoSave = false; save.Folder = before; }); }
    }

    [Fact]
    public void Text_being_typed_stays_in_its_own_scene_when_another_scene_is_opened()
    {
        var first = _f.OpenFreeze().CurrentScene;
        Input.Keys((byte)'B');
        Input.Drag(200, 300, 400, 400); // 비밀번호 가리기
        Input.Keys(Input.Esc);
        Wait(() => _f.Freeze == null);
        var w = _f.OpenFreeze();
        var second = w.CurrentScene;
        Input.Keys((byte)'T');
        Input.Click(500, 300);
        Thread.Sleep(200);
        Input.Keys((byte)'A');
        _f.Ui(() => w.SwitchTo(first)); // 최근 장면 띠에서 고르기
        Thread.Sleep(200);
        Input.Keys(Input.Esc);
        Assert.True(Wait(() => _f.Freeze == null));
        Assert.IsType<RedactAnnot>(Assert.Single(first.State.Objects));
        Assert.Equal("a", Assert.IsType<TextAnnot>(Assert.Single(second.State.Objects)).Text);
        _f.AssertNoErrors();
    }

    [Fact]
    public void Arrow_keys_come_back_to_the_screen_that_was_just_frozen()
    {
        _f.OpenFreeze();
        Input.Drag(200, 300, 400, 300);
        Input.Keys(Input.Esc);
        Wait(() => _f.Freeze == null);
        var w = _f.OpenFreeze();
        var now = w.CurrentScene;
        Input.Keys(0x25 /* ← */);
        Assert.NotSame(now, _f.Ui(() => w.CurrentScene));
        Input.Keys(0x27 /* → */);
        Assert.Same(now, _f.Ui(() => w.CurrentScene));
        _f.AssertNoErrors();
    }

    [Fact]
    public void Freeze_screen_closes_when_its_monitor_is_gone()
    {
        var w = _f.OpenFreeze();
        Input.Drag(200, 300, 400, 300);
        void DisplayChanged() => Input.PostMessage((IntPtr)0xFFFF, 0x007E, (IntPtr)32, (IntPtr)((768 << 16) | 1024));
        DisplayChanged();
        Thread.Sleep(700);
        Assert.NotNull(_f.Freeze); // 같은 모니터가 그대로면 판서를 이어 간다
        _f.Ui(() => typeof(FreezeWindow).GetField("_monitor", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(w, Monitors.AtCursor() with { Bounds = new Int32Rect(5000, 0, 1920, 1080) }));
        DisplayChanged();
        Assert.True(Wait(() => _f.Freeze == null, 3000), "사라진 모니터에 정지 화면이 남음");
        Assert.Single(_f.Ui(() => _f.App.Recall.Scenes));
    }

    [Fact]
    public void Freezing_works_while_the_lecture_app_is_not_responding()
    {
        Window? stuck = null;
        var shown = new ManualResetEventSlim();
        var release = new ManualResetEventSlim();
        var t = new Thread(() =>
        {
            stuck = new Window { Title = "멈춘 앱", Left = 100, Top = 100, Width = 500, Height = 400, Topmost = true };
            stuck.Show(); stuck.Activate();
            NativeMethods.ForceForeground(new WindowInteropHelper(stuck).Handle);
            shown.Set();
            release.Wait(20000); // 메시지를 처리하지 않는다
            stuck.Close();
        }) { IsBackground = true };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        shown.Wait();
        Thread.Sleep(6000); // Windows 는 5초 뒤 응답 없음으로 본다
        try
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Input.Move(400, 400);
            _f.Post(_f.App.Freeze);
            Thread.Sleep(300);
            Assert.True(Wait(() => _f.Freeze != null, 4000), "정지 화면이 뜨지 않음");
            _f.Ui(() => { });
            Assert.True(sw.ElapsedMilliseconds < 4000, $"{sw.ElapsedMilliseconds}ms");
        }
        finally { release.Set(); t.Join(5000); }
    }

    [Fact]
    public void Compare_with_a_scene_that_is_already_gone_does_not_break()
    {
        var w = _f.OpenFreeze();
        Input.Drag(200, 300, 400, 300);
        _f.Ui(() =>
        {
            var sel = Field<System.Collections.Generic.HashSet<Scene>>(w, "_compareSel")!;
            sel.Add(w.CurrentScene);
            sel.Add(new Scene { Image = w.CurrentScene.Image });
            Call(w, "OpenCompare");
        });
        Assert.NotNull(_f.Freeze); // 비교할 수 없으면 판서 화면을 닫지 않는다
        _f.AssertNoErrors();
    }

    [Fact]
    public void Different_protected_crops_start_covered_and_cannot_be_flipped_or_copied()
    {
        var w = _f.OpenFreeze();
        var scene = w.CurrentScene;
        var c = _f.Ui(() =>
        {
            Clipboard.SetText("unchanged");
            var before = new Scene { Image = scene.Image };
            before.Apply(s => s.Crop = new(10, 10, 160, 90));
            Call(w, "ComparePair", before, scene);
            return Application.Current.Windows.OfType<CompareWindow>().Single();
        });
        Input.Keys(0x20);
        Input.Keys(Input.Ctrl, (byte)'C');
        _f.Ui(() =>
        {
            Assert.Null(Field<Image>(c, "_imgL")!.Source);
            Assert.Null(Field<Image>(c, "_imgR")!.Source);
            Assert.Equal("unchanged", Clipboard.GetText());
        });
        Input.Keys(Input.Esc);
        Assert.True(Wait(() => _f.Ui(() => !c.IsLoaded)));
        _f.AssertNoErrors();
    }

    [Fact]
    public void Compare_zoom_keeps_the_point_under_the_mouse()
    {
        var w = _f.OpenFreeze();
        var scene = w.CurrentScene;
        Input.Keys(Input.Esc);
        Wait(() => _f.Freeze == null);
        var c = _f.Ui(() =>
        {
            var x = new CompareWindow(_f.App, scene, scene, Monitors.AtCursor(), IntPtr.Zero);
            x.Show();
            return x;
        });
        Thread.Sleep(500);
        var img = _f.Ui(() => Field<Image>(c, "_imgL")!);
        Input.Move(150, 400);
        var before = _f.Ui(() => Mouse.GetPosition(img));
        Input.Wheel(120); Input.Wheel(120);
        var after = _f.Ui(() => Mouse.GetPosition(img));
        _f.Shot("compare");
        _f.Ui(() => c.Close());
        Assert.InRange(after.X, before.X - 1, before.X + 1);
        Assert.InRange(after.Y, before.Y - 1, before.Y + 1);
    }
}

[Collection("gui")]
public class SessionAndSettingsTests
{
    private readonly AppFixture _f;
    public SessionAndSettingsTests(AppFixture f) { _f = f; _f.Reset(); }

    private static System.Collections.Generic.IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t) yield return t;
            foreach (var x in All<T>(c)) yield return x;
        }
    }

    private static string TextOf(DependencyObject o) => string.Join(" ", All<TextBlock>(o).Select(t => t.Text));

    private void Press(Window w, string text) => _f.Ui(() =>
    {
        var b = All<Button>(w).First(x => TextOf(x).Contains(text));
        b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
    });

    [Fact]
    public void Session_button_in_the_manager_can_start_and_then_stop_recording()
    {
        _f.Ui(() => _f.App.OpenSessionManager());
        Thread.Sleep(400);
        var w = _f.Ui(() => Field<SessionWindow>(_f.App, "_sessionWindow")!);
        Press(w, "세션 기록 시작");
        Assert.True(_f.Ui(() => _f.App.SessionActive));
        Thread.Sleep(300);
        _f.Shot("session-manager");
        Press(w, "세션 기록 종료");
        Assert.False(_f.Ui(() => _f.App.SessionActive));
    }

    [Fact]
    public void Scene_list_follows_the_title_and_new_scenes()
    {
        _f.Ui(_f.App.StartSession);
        _f.OpenFreeze();
        Input.Drag(200, 300, 400, 300);
        Input.Keys(Input.Esc);
        Wait(() => _f.Freeze == null);
        _f.Ui(() => _f.App.OpenSessionManager());
        Thread.Sleep(500);
        var w = _f.Ui(() => Field<SessionWindow>(_f.App, "_sessionWindow")!);
        var list = _f.Ui(() => Field<ListBox>(w, "_scenes")!);
        _f.Ui(() => All<TextBox>(w).First().Text = "저장소 마운트");
        Assert.Contains("저장소 마운트", _f.Ui(() => TextOf(list)));
        _f.OpenFreeze();
        Input.Drag(200, 300, 400, 300);
        Input.Keys(Input.Esc);
        Wait(() => _f.Freeze == null);
        Assert.True(Wait(() => _f.Ui(() => list.Items.Count) == 2, 2000), "세션 관리 창으로 돌아와도 새 장면이 보이지 않음");
        _f.AssertNoErrors();
    }

    [Fact]
    public void Editing_an_old_lecture_while_recording_does_not_move_it_into_the_new_lecture()
    {
        var root = Path.Combine(_f.Root, "projects");
        string folder = "";
        _f.Ui(() =>
        {
            var old = LectureSession.Create(root, "지난 강의");
            var s = new Scene { Image = HackNyang.SCC.Capture.ScreenCapturer.CaptureVirtualScreen().Image };
            s.Apply(st => st.Objects.Add(new RectAnnot { Id = s.NewId(), Rect = new RectD(5, 5, 40, 40) }));
            old.Track(s); old.End();
            folder = old.Folder;
            _f.App.StartSession();
            _f.App.OpenSessionManager(folder);
        });
        Thread.Sleep(500);
        var w = _f.Ui(() => Field<SessionWindow>(_f.App, "_sessionWindow")!);
        Input.Move(400, 400);
        Press(w, "판서 다시 편집");
        Thread.Sleep(900);
        Input.Drag(300, 300, 500, 300);
        Input.Keys(Input.Ctrl, (byte)'K');
        Input.Keys(Input.Esc);
        Thread.Sleep(500);
        _f.Ui(() =>
        {
            Assert.Empty(_f.App.Recall.Scenes); // 최근 장면에 들어가면 나중에 새 강의로 옮겨질 수 있다
            Assert.Empty(_f.App.Session!.Scenes);
            Assert.Equal(2, LectureSession.Open(folder).Scenes.Single().State.Objects.Count);
        });
        _f.AssertNoErrors();
    }

    [Fact]
    public void Kept_scene_is_recorded_even_when_automatic_recording_is_off()
    {
        _f.Ui(() => { _f.App.Settings.Session.RecordOnFirstStroke = false; _f.App.StartSession(); });
        try
        {
            _f.OpenFreeze();
            Input.Drag(200, 300, 400, 300);
            Assert.Empty(_f.Ui(() => _f.App.Session!.Scenes));
            Input.Keys(Input.Ctrl, (byte)'K');
            Assert.Single(_f.Ui(() => _f.App.Session!.Scenes));
        }
        finally { _f.Ui(() => _f.App.Settings.Session.RecordOnFirstStroke = true); }
    }

    // 첫 획은 비동기 저장한다. 글과 목록을 디스크에서 확인한 뒤에만 다음 쓰기에 잠금을 건다.
    private FileStream LockFirstSavedScene(Scene scene)
    {
        Assert.True(Wait(() => _f.Ui(() => !scene.Dirty && _f.App.Session is { Writing: false }), 6000),
            "첫 획과 프로젝트 목록 저장을 마치지 못함");
        var saved = _f.Ui(() => LectureSession.Open(_f.App.Session!.Folder).Scenes.Single());
        Assert.Equal(scene.Id, saved.Id);
        Assert.Single(saved.State.Objects);
        return File.Open(Path.Combine(scene.ProjectFolder!, "scene.json"), FileMode.Open, FileAccess.Read, FileShare.None);
    }

    [Fact]
    public void Lecture_that_cannot_be_saved_stays_open_for_another_try()
    {
        _f.Ui(_f.App.StartSession);
        _f.OpenFreeze();
        Input.Drag(200, 300, 400, 300);
        var (folder, scene) = _f.Ui(() => (_f.App.Session!.Folder, _f.App.Session!.Scenes.Single()));
        using (LockFirstSavedScene(scene)) // USB·동기화 폴더가 잠긴 상황
        {
            Input.Drag(200, 400, 400, 400);
            Input.Keys(Input.Esc);
            Wait(() => _f.Freeze == null);
            _f.Post(_f.App.EndSession);
            Answer("계속 기록");
            Assert.True(_f.Ui(() => _f.App.SessionActive), "저장하지 못했는데 강의가 끝남");
        }
        _f.Ui(_f.App.EndSession);
        Assert.False(_f.Ui(() => _f.App.SessionActive));
        Assert.Equal(2, _f.Ui(() => LectureSession.Open(folder).Scenes.Single().State.Objects.Count));
    }

    /// <summary>뜬 확인 창에서 단추를 누른다.</summary>
    private void Answer(string button)
    {
        Window? Dialog() => _f.Ui(() => Application.Current.Windows.OfType<SccDialog>().FirstOrDefault(d => d.IsVisible));
        Assert.True(Wait(() => Dialog() != null, 4000), "확인 창이 뜨지 않음");
        Press(Dialog()!, button);
        Assert.True(Wait(() => Dialog() == null, 2000));
    }

    [Fact]
    public void Lecture_whose_folder_is_gone_can_still_be_ended()
    {
        _f.Ui(_f.App.StartSession);
        _f.OpenFreeze();
        Input.Drag(200, 300, 400, 300);
        Input.Keys(Input.Esc);
        Wait(() => _f.Freeze == null);
        var scene = _f.Ui(() => _f.App.Session!.Scenes.Single());
        using (LockFirstSavedScene(scene))
        {
            _f.Ui(() => scene.Dirty = true);
            _f.Post(_f.App.EndSession);
            Answer("저장하지 않고 끝내기");
            Assert.False(_f.Ui(() => _f.App.SessionActive));
        }
    }

    [Fact]
    public void One_scene_that_cannot_be_saved_does_not_hold_up_the_others()
    {
        string folder = _f.Ui(() => { _f.App.StartSession(); return _f.App.Session!.Folder; });
        _f.OpenFreeze();
        Input.Drag(200, 300, 400, 300);
        Input.Keys(Input.Esc);
        Wait(() => _f.Freeze == null);
        var stuck = _f.Ui(() => _f.App.Session!.Scenes.Single());
        int Failures() => AppFixture.LogLines().Count(l => l.Contains("강의 세션 저장 실패"));
        int before = Failures();
        using (LockFirstSavedScene(stuck))
        {
            _f.Ui(() => stuck.Dirty = true);
            _f.OpenFreeze();
            Input.Drag(200, 300, 400, 300);
            Input.Drag(200, 400, 400, 400);
            var drawing = _f.Freeze!.CurrentScene;
            Assert.True(Wait(() => _f.Ui(() => !drawing.Dirty), 5000), "잠긴 장면 하나 때문에 지금 그리는 장면이 저장되지 않음");
            for (int i = 0; i < 5; i++) { Input.Drag(200, 450 + i * 20, 400, 450 + i * 20); Thread.Sleep(1500); }
            Assert.Equal(1, Failures() - before); // 실패한 뒤에는 한동안 다시 쓰지 않는다
            Input.Keys(Input.Esc);
            Wait(() => _f.Freeze == null);
        }
        _f.Ui(_f.App.EndSession);
        Assert.False(_f.Ui(() => _f.App.SessionActive));
        Assert.Equal(new[] { 1, 7 }, _f.Ui(() => LectureSession.Open(folder).Scenes.Select(s => s.State.Objects.Count).ToArray()));
    }

    [Fact]
    public void Redaction_moved_slowly_is_saved_where_it_was_dropped()
    {
        string folder = _f.Ui(() => { _f.App.StartSession(); return _f.App.Session!.Folder; });
        _f.OpenFreeze();
        Input.Keys((byte)'B');
        Input.Drag(200, 200, 300, 260);
        Input.Keys((byte)'V');
        Input.Move(250, 230); Input.ShiftDownClick();
        for (int i = 1; i <= 45; i++) { Input.Move(250 + i * 6, 230 + i * 4); Thread.Sleep(80); } // 저장 주기(3초)보다 오래 끈다
        Input.Up();
        var shown = _f.Ui(() => ((RedactAnnot)_f.Freeze!.CurrentScene.State.Objects.Single()).Rect);
        Assert.InRange(shown.X, 455, 485);
        Assert.True(Wait(() => SavedRect().X == shown.X, 8000), "옮긴 뒤 화면을 떠나지 않으면 저장되지 않음: " + SavedRect().X);
        Input.Keys(Input.Esc);
        Wait(() => _f.Freeze == null);
        _f.Ui(_f.App.EndSession);
        Assert.Equal(shown, SavedRect());
        _f.AssertNoErrors();
        RectD SavedRect() => _f.Ui(() => ((RedactAnnot)LectureSession.Open(folder).Scenes.Single().State.Objects.Single()).Rect);
    }

    [Fact]
    public void Exit_knows_about_an_old_lecture_that_could_not_be_saved()
    {
        var root = Path.Combine(_f.Root, "projects");
        var folder = _f.Ui(() =>
        {
            var p = LectureSession.Create(root, "지난 강의");
            p.Track(new Scene { Image = HackNyang.SCC.Capture.ScreenCapturer.CaptureVirtualScreen().Image });
            p.End();
            _f.App.OpenSessionManager(p.Folder);
            return p.Folder;
        });
        Thread.Sleep(500);
        var w = _f.Ui(() => Field<SessionWindow>(_f.App, "_sessionWindow")!);
        using (File.Open(Directory.GetFiles(folder, "scene.json", SearchOption.AllDirectories).Single(), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            _f.Ui(() => All<TextBox>(w).First().Text = "새 제목");
            Assert.NotNull(_f.Ui(() => _f.App.SaveOpenWork()));
        }
        Assert.Null(_f.Ui(() => _f.App.SaveOpenWork()));
        Assert.Equal("새 제목", _f.Ui(() => LectureSession.Open(folder).Scenes.Single().Title));
    }

    [Fact]
    public void Finished_export_does_not_pop_up_over_another_program()
    {
        _f.Ui(() => _f.App.OpenSessionManager());
        Thread.Sleep(400);
        var w = _f.Ui(() => Field<SessionWindow>(_f.App, "_sessionWindow")!);
        _f.FocusTarget(); // 내보내는 동안 슬라이드로 돌아간 상황
        _f.Post(() => Call(w, "ShowExported", new Exporter.ExportResult(_f.Root, 1, 1, new()), true));
        Thread.Sleep(700);
        var popups = _f.Ui(() =>
        {
            var d = Application.Current.Windows.OfType<SccDialog>().Where(x => x.IsVisible).ToList();
            d.ForEach(x => x.Close());
            return d.Count;
        });
        Assert.Equal(0, popups);
    }

    [Fact]
    public void Drawing_is_saved_while_the_freeze_screen_is_still_open()
    {
        string folder = _f.Ui(() => { _f.App.StartSession(); return _f.App.Session!.Folder; });
        _f.OpenFreeze();
        Input.Drag(200, 300, 400, 300);
        Input.Drag(200, 400, 400, 400);
        Input.Drag(200, 500, 400, 500);
        Assert.True(Wait(() => _f.Ui(() => LectureSession.Open(folder).Scenes.Single().State.Objects.Count) == 3, 8000), "화면을 떠나기 전에는 첫 획만 저장됨");
        Assert.NotNull(_f.Freeze);
        _f.AssertNoErrors();
    }

    [Fact]
    public void Class_screen_keeps_responding_while_student_material_is_exported()
    {
        var root = Path.Combine(_f.Root, "projects");
        var target = Path.Combine(_f.Root, "export-" + Guid.NewGuid().ToString("N")[..6]);
        var w = _f.Ui(() =>
        {
            var noise = new byte[1920 * 1080 * 4];
            new Random(1).NextBytes(noise);
            for (int i = 3; i < noise.Length; i += 4) noise[i] = 255;
            var img = System.Windows.Media.Imaging.BitmapSource.Create(1920, 1080, 96, 96, PixelFormats.Bgra32, null, noise, 1920 * 4);
            img.Freeze();
            var p = LectureSession.Create(root, "긴 강의");
            for (int n = 0; n < 2; n++)
            {
                var s = new Scene { Image = img };
                for (int i = 0; i < 12; i++) s.Apply(st => st.Objects.Add(new RectAnnot { Id = s.NewId(), Rect = new RectD(5 + i * 9, 5, 40, 40) }));
                p.Track(s);
            }
            p.End();
            _f.App.OpenSessionManager(p.Folder);
            return Field<SessionWindow>(_f.App, "_sessionWindow")!;
        });
        Thread.Sleep(1500);
        object? result = null;
        bool returned = false;
        _f.Post(() =>
        {
            var scenes = Field<LectureSession>(w, "_project")!.Scenes.ToList();
            result = typeof(SessionWindow).GetMethod("RunExport", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(w, new object[] { "긴 강의", scenes, target, true, true });
            returned = true;
        });
        long worst = 0;
        Assert.True(Wait(() =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            _f.Ui(() => { });
            worst = Math.Max(worst, sw.ElapsedMilliseconds);
            return returned && result is not System.Threading.Tasks.Task { IsCompleted: false };
        }, 60000), "내보내기가 끝나지 않음");
        Assert.True(File.Exists(Path.Combine(target, "index.html")));
        Assert.True(worst < 700, $"내보내는 동안 화면이 {worst}ms 멈춤");
        _f.AssertNoErrors();
    }

    [Fact]
    public void Finished_export_does_not_lock_the_freeze_screen()
    {
        _f.Ui(() => _f.App.OpenSessionManager());
        Thread.Sleep(400);
        var w = _f.Ui(() => Field<SessionWindow>(_f.App, "_sessionWindow")!);
        _f.OpenFreeze();
        _f.Post(() => Call(w, "ShowExported", new Exporter.ExportResult(_f.Root, 1, 1, new()), true));
        Thread.Sleep(500);
        Input.Keys(Input.Esc);
        Assert.True(Wait(() => _f.Freeze == null, 1500), "내보내기 확인 창 때문에 정지 화면이 닫히지 않음");
        _f.AssertNoErrors();
    }

    [Fact]
    public void Lecture_that_cannot_be_opened_does_not_leave_the_previous_one_selected_for_export()
    {
        var root = Path.Combine(_f.Root, "projects");
        var (good, bad) = _f.Ui(() =>
        {
            var g = LectureSession.Create(root, "정상 강의");
            var s = new Scene { Image = HackNyang.SCC.Capture.ScreenCapturer.CaptureVirtualScreen().Image };
            g.Track(s); g.End();
            var b = LectureSession.Create(root, "손상된 강의");
            File.WriteAllText(Path.Combine(b.Folder, "project.json"), "{");
            _f.App.OpenSessionManager(g.Folder);
            return (g.Folder, b.Folder);
        });
        Thread.Sleep(400);
        _f.Ui(() =>
        {
            var w = Field<SessionWindow>(_f.App, "_sessionWindow")!;
            Assert.Equal(good, Field<LectureSession>(w, "_project")!.Folder);
            var list = Field<ListBox>(w, "_projects")!;
            list.SelectedItem = list.Items.Cast<ListBoxItem>().Single(i => (string)i.Tag == bad);
            Assert.Null(Field<LectureSession>(w, "_project"));
            Assert.Empty(Field<ListBox>(w, "_scenes")!.Items);
        });
        Directory.Delete(bad, true);
    }

    [Fact]
    public void Saving_for_logoff_keeps_the_open_drawing_and_ends_the_lecture()
    {
        string folder = _f.Ui(() => { _f.App.StartSession(); return _f.App.Session!.Folder; });
        _f.OpenFreeze();
        Input.Drag(200, 300, 400, 300);
        Input.Keys((byte)'T');
        Input.Click(300, 400);
        Thread.Sleep(200);
        Input.Keys((byte)'A');
        _f.Ui(_f.App.SaveOpenWork); // Windows 로그오프 때 부르는 것과 같은 저장
        var saved = _f.Ui(() => LectureSession.Open(folder));
        Assert.NotNull(saved.Doc.EndedAt);
        Assert.Equal(2, saved.Scenes.Single().State.Objects.Count);
        _f.AssertNoErrors();
    }

    [Fact]
    public void Choosing_a_shortcut_does_not_start_listening_on_the_next_box()
    {
        _f.Ui(() => _f.App.OpenSettings("hotkeys"));
        Thread.Sleep(500);
        var w = _f.Ui(() => Field<SettingsWindow>(_f.App, "_settingsWindow")!);
        _f.Ui(() => { var boxes = All<HotkeyBox>(w).ToList(); boxes[2].Focus(); });
        Input.Keys(Input.Ctrl, Input.Shift, 0x77 /* F8 */);
        Assert.Equal("Ctrl+Shift+F8", _f.Ui(() => _f.App.Settings.Hotkeys.Global.Live));
        Assert.IsNotType<HotkeyBox>(_f.Ui(() => Keyboard.FocusedElement));
        Input.Keys(Input.Esc);
        Assert.True(Wait(() => _f.Ui(() => !w.IsVisible), 1000), "Esc 로 설정 창이 닫히지 않음");
        _f.Ui(() => { _f.App.TryChangeGlobalHotkey("live", null, out _); _f.App.Settings.Hotkeys.Global.Live = null; });
    }

    [Fact]
    public void Two_global_shortcuts_can_be_swapped()
    {
        var g = _f.App.Settings.Hotkeys.Global;
        _f.Ui(() =>
        {
            g.Region = "Ctrl+Shift+F9"; _f.App.RegisterGlobalHotkeys(false);
            (g.Freeze, g.Region) = (g.Region, g.Freeze); _f.App.RegisterGlobalHotkeys(false);
            var errors = $"{_f.App.HotkeyError("freeze")}{_f.App.HotkeyError("region")}";
            g.Freeze = "Ctrl+Shift+F2"; g.Region = null; _f.App.RegisterGlobalHotkeys(false);
            _f.App.TryChangeGlobalHotkey("freeze", "Ctrl+Shift+F2", out _);
            Assert.Equal("", errors);
        });
    }

    [Fact]
    public void Windows_fit_on_a_small_projector_screen()
    {
        _f.Ui(() => { _f.App.OpenSettings(); _f.App.OpenSessionManager(); });
        Thread.Sleep(500);
        foreach (var field in new[] { "_settingsWindow", "_sessionWindow" })
        {
            var (r, wa) = _f.Ui(() =>
            {
                NativeMethods.GetWindowRect(new WindowInteropHelper(Field<Window>(_f.App, field)!).Handle, out var x);
                return (x, Monitors.AtCursor().WorkArea);
            });
            // 창 테두리의 보이지 않는 여백(8px 안팎)은 화면 밖이어도 된다.
            Assert.True(r.Left >= wa.X - 9 && r.Top >= wa.Y - 1 && r.Right <= wa.X + wa.Width + 9 && r.Bottom <= wa.Y + wa.Height + 9,
                $"{field}: {r.Left},{r.Top},{r.Right},{r.Bottom} 가 {wa} 밖으로 나감");
        }
    }

    [Fact]
    public void Imported_settings_do_not_move_where_screens_are_saved_without_asking()
    {
        var file = Path.Combine(_f.Root, "received.json");
        Directory.CreateDirectory(_f.Root);
        File.WriteAllText(file, """
            { "schemaVersion": 1, "pen": { "widthDip": 7 },
              "save": { "autoSave": true, "folder": "\\\\server.example\\share" }, "session": { "startOnLaunch": true } }
            """);
        var s = _f.App.Settings;
        var (folder, width) = _f.Ui(() => (s.Save.Folder, s.Pen.WidthDip));
        _f.Ui(() => _f.App.OpenSettings());
        var w = _f.Ui(() => Field<SettingsWindow>(_f.App, "_settingsWindow")!);

        _f.Post(() => w.ImportFrom(file));
        Answer("취소");
        Assert.Equal((folder, width), _f.Ui(() => (s.Save.Folder, s.Pen.WidthDip)));

        _f.Post(() => w.ImportFrom(file));
        Wait(() => _f.Ui(() => Application.Current.Windows.OfType<SccDialog>().Any(d => d.IsVisible)));
        _f.Shot("settings-import-question");
        Answer("지금 값 유지");
        Assert.True(Wait(() => _f.Ui(() => s.Pen.WidthDip == 7)), "도구 설정을 가져오지 않음");
        Assert.Equal((folder, false, false), _f.Ui(() => (s.Save.Folder, s.Save.AutoSave, s.Session.StartOnLaunch)));
        _f.Ui(() => { s.Pen.WidthDip = width; _f.App.Store.Save(); });
        _f.AssertNoErrors();
    }

    [Fact]
    public void Every_settings_page_opens()
    {
        foreach (var page in new[] { "general", "toolbar", "pen", "number", "mask", "hotkeys", "recall", "live", "about" })
        {
            _f.Ui(() => _f.App.OpenSettings(page));
            Thread.Sleep(350);
            _f.Shot("settings-" + page);
        }
        _f.AssertNoErrors();
    }

    [Fact]
    public void Toolbar_opens_and_every_tool_key_works()
    {
        var w = _f.OpenFreeze();
        foreach (var (key, i) in "PHLAREBMFG".Select((c, i) => (c, i)))
        {
            Input.Keys((byte)key);
            Input.Drag(80 + i * 70, 200, 130 + i * 70, 260);
        }
        Input.Keys((byte)'N'); Input.Click(100, 450);
        Input.Keys((byte)'P');
        Input.RightClick(300, 330);
        _f.Shot("freeze-toolbar");
        // 펜, 형광펜, 직선, 화살표, 사각형, 타원, 가리기, 모자이크, 스포트라이트, 한 줄 강조, 번호
        Assert.Equal(11, w.CurrentScene.State.Objects.Select(o => o.KindLabel).Distinct().Count());
        _f.AssertNoErrors();
    }
}

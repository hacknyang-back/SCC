using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Core;
using HackNyang.SCC.Native;
using HackNyang.SCC.Session;
using HackNyang.SCC.UI;
using Xunit;
using static HackNyang.SCC.GuiTests.AppFixture;

namespace HackNyang.SCC.GuiTests;

/// <summary>무슨 일이 있어도 지키는 규칙. 특히 Esc 로 원래 화면에 돌아온다.</summary>
[Collection("gui")]
public class RulesTests
{
    private readonly AppFixture _f;
    public RulesTests(AppFixture f) { _f = f; _f.Reset(); }

    private TrayIcon Tray => _f.Ui(() => Field<TrayIcon>(_f.App, "_tray")!);

    private void EscReturnsToTheLecture(string why, int presses = 1)
    {
        for (int i = 0; i < presses && _f.Freeze != null; i++) { Input.Keys(Input.Esc); Wait(() => _f.Freeze == null, 600); }
        Assert.True(Wait(() => _f.Freeze == null, 2000), why + ": Esc 로 정지 화면이 닫히지 않음");
        Assert.True(Wait(() => NativeMethods.GetForegroundWindow() == _f.Ui(() => _f.TargetHandle), 2000), why + ": 원래 창으로 돌아오지 않음");
    }

    [Fact]
    public void Esc_leaves_even_when_another_key_was_chosen_for_leaving()
    {
        var keys = _f.Ui(() => _f.App.Settings.Hotkeys.Annotation);
        try
        {
            _f.Ui(() => { keys["exit"] = "Q"; keys["undo"] = "Escape"; });
            _f.OpenFreeze();
            EscReturnsToTheLecture("나가는 키를 Q 로 바꿈");
        }
        finally { _f.Ui(() => { keys["exit"] = HotkeyActions.DefaultAnnotation["exit"]; keys["undo"] = HotkeyActions.DefaultAnnotation["undo"]; }); }
    }

    [Fact]
    public void Esc_leaves_even_when_keeping_the_scene_fails()
    {
        Action broken = () => throw new InvalidOperationException("시험: 장면을 보관하지 못함");
        _f.OpenFreeze();
        Input.Drag(200, 300, 400, 300);
        _f.Ui(() => _f.App.Recall.Changed += broken);
        try { EscReturnsToTheLecture("닫는 중에 오류"); }
        finally { _f.Ui(() => _f.App.Recall.Changed -= broken); }
        _f.OpenFreeze(); // 다음 호출이 막히지 않아야 한다
        EscReturnsToTheLecture("오류 다음 화면");
    }

    [Fact]
    public void Esc_answers_no_to_saving_the_original()
    {
        _f.OpenFreeze();
        Input.Keys((byte)'B');
        Input.Drag(200, 200, 300, 260);
        var w = _f.Freeze!;
        _f.Post(() => Call(w, "SaveScene", true));
        IntPtr Box() => Input.FindWindow("#32770", "원본 별도 저장");
        Assert.True(Wait(() => Box() != IntPtr.Zero, 3000), "확인 창이 뜨지 않음");
        Input.Keys(Input.Esc);
        bool closed = Wait(() => Box() == IntPtr.Zero, 1500);
        if (!closed) { Input.PostMessage(Box(), 0x111, 7, 0); Wait(() => Box() == IntPtr.Zero, 1500); } // 다음 시험이 막히지 않게 [아니요]
        Assert.True(closed, "Esc 로 확인 창이 닫히지 않음");
        Assert.False(Directory.Exists(Path.Combine(_f.Root, "pics", "원본(공유 금지)")));
        EscReturnsToTheLecture("확인 창 다음", 2);
    }

    /// <summary>아무 키와 마우스를 아무 순서로 눌러도 Esc 두 번 안에(그리던 도형 취소, 나가기) 강의 화면으로 돌아온다.</summary>
    [Fact]
    public void Esc_leaves_after_any_order_of_keys_and_mouse()
    {
        for (int seed = 1; seed <= 12; seed++)
        {
            var r = new Random(seed);
            _f.OpenFreeze(r.Next(4) == 0 ? _f.App.Region : null);
            var done = new List<string>();
            for (int i = 0; i < 25 && _f.Freeze != null; i++)
            {
                int x = r.Next(60, 900), y = r.Next(60, 600);
                switch (r.Next(8))
                {
                    case 0 or 1: { var k = "PHLAREBMFGNV12345"[r.Next(17)]; done.Add(k.ToString()); Input.Keys((byte)k); break; }
                    case 2 or 3: done.Add($"끌기 {x},{y}"); Input.Drag(x, y, r.Next(60, 900), r.Next(60, 600)); break;
                    case 4: done.Add("취소"); Input.Keys(Input.Ctrl, (byte)'Z'); break;
                    case 5: done.Add("다시"); Input.Keys(Input.Ctrl, (byte)'Y'); break;
                    case 6: done.Add("휠"); Input.Move(x, y); Input.Wheel(r.Next(2) == 0 ? 120 : -120); break;
                    default: done.Add("이전·다음"); Input.Keys(r.Next(2) == 0 ? (byte)0x25 : (byte)0x27); break;
                }
            }
            if (r.Next(2) == 0) { Input.Move(300, 300); Input.Down(); Input.Move(420, 380); done.Add("누른 채"); }
            EscReturnsToTheLecture($"seed {seed}: {string.Join(" / ", done)}", 3);
            Input.Up();
            _f.AssertNoErrors();
        }
    }

    [Fact]
    public void Automatic_picture_that_could_not_be_saved_is_reported()
    {
        var blocked = Path.Combine(_f.Root, "막힌 곳");
        Directory.CreateDirectory(_f.Root); File.WriteAllText(blocked, ""); // 폴더 자리에 파일이 있어 만들 수 없다
        var before = _f.Ui(() => _f.App.Settings.Save.Folder);
        _f.Ui(() => { _f.App.Settings.Save.Folder = blocked; _f.App.Settings.Save.AutoSave = true; });
        try
        {
            _f.OpenFreeze();
            Input.Drag(200, 300, 400, 300);
            Input.Keys(Input.Esc);
            Assert.True(Wait(() => Tray.LastTitle == "판서한 화면을 자동으로 저장하지 못했습니다", 2000), "알리지 않음: " + Tray.LastTitle);
        }
        finally { _f.Ui(() => { _f.App.Settings.Save.Folder = before; _f.App.Settings.Save.AutoSave = false; }); }
    }

    [Fact]
    public void Setting_changed_on_the_freeze_screen_that_could_not_be_saved_is_reported()
    {
        var w = _f.OpenFreeze();
        using (File.Open(_f.Ui(() => _f.App.Store.FilePath), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            _f.Ui(() => _f.App.RememberRecentColor("#13579B"));
            Assert.True(Wait(() => Tray.LastTitle == "설정을 저장하지 못했습니다", 2000), "알리지 않음: " + Tray.LastTitle);
        }
        _f.Ui(() => _f.App.Store.Save());
        EscReturnsToTheLecture("설정 저장 실패 뒤");
    }

    /// <summary>설정 창이 뒤에 열려 있어도, 판서 화면에서 바꾼 설정을 저장하지 못하면 알린다.</summary>
    [Fact]
    public void Failed_setting_is_reported_even_with_the_settings_window_open()
    {
        _f.Ui(() => { _f.App.Store.Save(); _f.App.OpenSettings(); });
        using (File.Open(_f.Ui(() => _f.App.Store.FilePath), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            _f.Ui(() => { Tray.Balloon("시험", "앞의 알림을 지움"); _f.App.RememberRecentColor("#24680A"); });
            Assert.True(Wait(() => Tray.LastTitle == "설정을 저장하지 못했습니다", 2000), "알리지 않음: " + Tray.LastTitle);
        }
        _f.Ui(() => _f.App.Store.Save());
    }

    /// <summary>가져온 설정을 저장하지 못했는데 "가져왔습니다"라고 하지 않는다.</summary>
    [Fact]
    public void Import_that_could_not_be_saved_says_so()
    {
        Directory.CreateDirectory(_f.Root);
        var file = Path.Combine(_f.Root, "good.json");
        var width = _f.Ui(() => _f.App.Settings.Pen.WidthDip);
        _f.Ui(() => // 펜 굵기만 다른 설정 파일
        {
            _f.App.Settings.Pen.WidthDip = 9; _f.App.Store.Export(file);
            _f.App.Settings.Pen.WidthDip = width; _f.App.Store.Save(); _f.App.OpenSettings();
        });
        var w = _f.Ui(() => Field<SettingsWindow>(_f.App, "_settingsWindow")!);
        string text;
        using (File.Open(_f.Ui(() => _f.App.Store.FilePath), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            _f.Post(() => w.ImportFrom(file));
            Assert.True(Wait(() => _f.Ui(() => _f.App.Settings.Pen.WidthDip == 9)), "가져오지 않음");
            Thread.Sleep(300);
            text = _f.Ui(() => Field<System.Windows.Controls.TextBlock>(w, "_saveState")!.Text);
        }
        _f.Ui(() => { _f.App.Settings.Pen.WidthDip = width; _f.App.Store.Save(); });
        Assert.StartsWith("저장 안 됨", text);
    }

    [Fact]
    public void Session_that_cannot_start_does_not_lock_the_freeze_screen()
    {
        var blocked = Path.Combine(_f.Root, "막힌 강의");
        Directory.CreateDirectory(_f.Root); File.WriteAllText(blocked, "");
        var before = _f.Ui(() => _f.App.Settings.Session.ProjectsFolder);
        _f.Ui(() => _f.App.Settings.Session.ProjectsFolder = blocked);
        try
        {
            _f.OpenFreeze();
            _f.Post(_f.App.StartSession);
            Thread.Sleep(700);
            bool dialog = _f.Ui(() => Application.Current.Windows.OfType<SccDialog>().Any(d => d.IsVisible));
            if (dialog) _f.Ui(() => Application.Current.Windows.OfType<SccDialog>().First().Close());
            Assert.False(dialog, "정지 화면 위에 확인 창이 떠서 화면이 잠김");
            Assert.Equal("세션을 시작하지 못했습니다", Tray.LastTitle);
            EscReturnsToTheLecture("세션 시작 실패 뒤");
        }
        finally { _f.Ui(() => _f.App.Settings.Session.ProjectsFolder = before); }
    }

    /// <summary>열지 못한 장면을 조용히 빼면 교재에서 빠진 줄 모른다.</summary>
    [Fact]
    public void Lecture_with_a_broken_scene_says_so()
    {
        var folder = _f.Ui(() =>
        {
            var s = LectureSession.Create(Path.Combine(_f.Root, "projects"), "망가진 강의");
            foreach (var t in new[] { "a", "b" })
                s.Track(new Scene { Image = PixelTools.Copy(System.Windows.Media.Imaging.BitmapSource.Create(40, 30, 96, 96, PixelFormats.Bgr32, null, new byte[4800], 160)), Title = t });
            File.WriteAllText(Path.Combine(s.Scenes[0].ProjectFolder!, "scene.json"), "{");
            return s.Folder;
        });
        _f.Ui(() => _f.App.OpenSessionManager(folder));
        Thread.Sleep(500);
        var text = _f.Ui(() => Field<System.Windows.Controls.TextBlock>(Field<SessionWindow>(_f.App, "_sessionWindow")!, "_status")!.Text);
        Assert.Contains("열지 못한 장면 1개", text);
    }
}

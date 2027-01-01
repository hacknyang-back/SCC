using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Native;
using HackNyang.SCC.Session;
using HackNyang.SCC.UI;
using Xunit;
using static HackNyang.SCC.GuiTests.AppFixture;

namespace HackNyang.SCC.GuiTests;

[Collection("gui")]
public sealed class ClassroomRun
{
    private readonly AppFixture _f;
    public ClassroomRun(AppFixture f) { _f = f; _f.Reset(); }

    [DllImport("user32.dll")] private static extern int GetGuiResources(IntPtr process, int kind);

    [Fact]
    public void Terminal_to_board_to_comparison_and_back()
    {
        // 긴 실행은 리포지토리의 일회용 Windows 호스팅 러너에서만 켠다.
        bool full = Environment.GetEnvironmentVariable("SCC_CLASSROOM_MINUTES") == "120";
        if (full) Assert.True(Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true"
            && Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT") == "github-hosted");
        var trace = Environment.GetEnvironmentVariable("SCC_CLASSROOM_REPORT");
        var clock = Stopwatch.StartNew();
        void Until(int minute)
        {
            if (!full) return;
            while (clock.Elapsed < TimeSpan.FromMinutes(minute))
                Thread.Sleep((int)Math.Clamp((TimeSpan.FromMinutes(minute) - clock.Elapsed).TotalMilliseconds, 1, 30000));
        }
        using var proc = Process.GetCurrentProcess();
        void Record(int n, string stage, long freeze, long back)
        {
            if (trace == null) return;
            proc.Refresh();
            File.AppendAllText(trace, $"{n},{stage},{clock.ElapsedMilliseconds},{freeze},{back},{proc.PrivateMemorySize64},{proc.WorkingSet64},{GC.GetTotalMemory(false)},{proc.HandleCount},{proc.Threads.Count},{GetGuiResources(proc.Handle,0)},{GetGuiResources(proc.Handle,1)},{proc.TotalProcessorTime.TotalMilliseconds:F0}\n");
        }
        if (trace != null) File.WriteAllText(trace, "cycle,stage,elapsedMs,hotkeyObservedMs,escObservedMs,private,working,heap,handles,threads,gdi,user,cpuMs\n");
        int clicks = 0, letters = 0;
        void Clicked(object sender, MouseButtonEventArgs e) => clicks++;
        void Typed(object sender, KeyEventArgs e) { if (e.Key is >= Key.A and <= Key.Z or Key.Escape or Key.F2) letters++; }
        _f.Ui(() =>
        {
            _f.Target.PreviewMouseDown += Clicked;
            _f.Target.PreviewKeyDown += Typed;
            _f.Target.Content = new TextBlock { FontSize = 23, Foreground = Brushes.White, Margin = new Thickness(48), Text = "$ systemctl status web\nactive (running)\nID: 001   started 09:00" };
            _f.App.StartSelectedSession();
        });
        Record(0, "start", 0, 0);
        try
        {
            int cycles = full ? 100 : 2;
            int warmedGdi = 0;
            for (int i = 0; i < cycles; i++)
            {
                if (i == 50) { Until(50); Record(i,"break",0,0); }
                Until(i < 50 ? i : i + 10);
                _f.FocusTarget();
                _f.Ui(() => ((TextBlock)_f.Target.Content).Text = $"$ systemctl status web\nactive (running)\nID: {i+1:000}   started 09:{i%60:00}");
                Input.Move(220, 290);
                var watch = Stopwatch.StartNew();
                Input.Keys(Input.Ctrl, Input.Shift, 0x71);
                Assert.True(Wait(() => _f.Freeze != null && _f.Ui(() => _f.Freeze!.IsLoaded)));
                long freeze = watch.ElapsedMilliseconds;
                var scene = _f.Ui(() => _f.Freeze!.CurrentScene);
                Input.Drag(220, 290, 500, 290);
                Assert.True(_f.Ui(() => scene.State.Objects.OfType<StrokeAnnot>().Any()));
                Input.Keys((byte)'B'); Input.Drag(160, 165, 300, 210);
                Assert.True(_f.Ui(() => scene.HasMasks));
                Input.Keys(Input.Shift, 0x72);
                Input.Keys(Input.Ctrl, (byte)'C');
                _f.Ui(() =>
                {
                    var img = Clipboard.GetImage();
                    Assert.NotNull(img);
                    Assert.True(Px.Near(Px.At(img!, 390, 290), Backdrop));
                    Assert.False(Px.Near(Px.At(img!, 200, 180), Backdrop));
                    Assert.DoesNotContain(Clipboard.GetDataObject()!.GetFormats(), f => f is "FileDrop" or "Text" or "UnicodeText");
                });
                Input.Keys(Input.Shift, 0x72);
                Input.Wheel(120);
                var view = _f.Ui(() => Value(_f.Freeze!, "_view"));
                Input.Keys(0x75);
                Assert.Equal("board", _f.Ui(() => _f.Freeze!.CurrentScene.Source));
                Input.Keys((byte)'P'); Input.Drag(240, 370, 540, 370);
                Input.Keys((byte)'X'); Input.Click(360, 370); Input.Keys(Input.Ctrl, (byte)'Z');
                Input.Keys(0x75);
                Assert.Same(scene, _f.Ui(() => _f.Freeze!.CurrentScene));
                Assert.Equal(view, _f.Ui(() => Value(_f.Freeze!, "_view")));
                if (i % 20 == 0 || i == cycles - 1) { Input.Keys(Input.Ctrl, Input.Enter); Input.Keys(Input.Ctrl, Input.Enter); }
                if (i % 2 == 0) Input.Keys(Input.Ctrl, 0x73);
                else
                {
                    Input.Keys(0x73);
                    Assert.True(Wait(() => _f.Ui(() => Application.Current.Windows.OfType<CompareWindow>().Any())));
                    Input.Keys(0x20);
                    Input.Keys(Input.Ctrl, (byte)'C');
                    _f.Ui(() => Assert.False(Px.Near(Px.At(Clipboard.GetImage()!, 200, 180), Backdrop)));
                }
                watch.Restart();
                Input.Keys(Input.Esc);
                Assert.True(Wait(() => _f.Freeze == null && _f.Ui(() => NativeMethods.GetForegroundWindow() == _f.TargetHandle)));
                Record(i + 1,"lesson",freeze,watch.ElapsedMilliseconds);
                if (i == 9) warmedGdi = GetGuiResources(proc.Handle, 0);
                _f.AssertNoErrors();
            }
            Until(110);
            var project = _f.Ui(() => _f.App.Session!);
            _f.Ui(_f.App.EndSession);
            Assert.False(_f.Ui(() => _f.App.SessionActive));
            var read = LectureSession.Open(project.Folder);
            Assert.Equal(full ? 6 : 2, read.Scenes.Count);
            Assert.Equal(0, read.Unreadable);
            Assert.Equal(read.Scenes.Count, read.Scenes.DistinctBy(s => s.Id).Count());
            // 강의실에서 마지막으로 남긴 장면이 포함 필터 전후 같은 대상인지 확인한다.
            var manager = _f.Ui(() =>
            {
                _f.App.OpenSessionManager(project.Folder);
                return Field<SessionWindow>(_f.App, "_sessionWindow")!;
            });
            var scenes = _f.Ui(() => Field<ListBox>(manager, "_scenes")!);
            Assert.True(Wait(() => _f.Ui(() => scenes.IsLoaded && scenes.Items.Count == read.Scenes.Count)));
            _f.Ui(() =>
            {
                scenes.SelectedIndex = scenes.Items.Count - 1;
                Call(manager, "ToggleStudent");
            });
            Assert.True(Wait(() => _f.Ui(() => scenes.SelectedItem is Scene selected &&
                selected.Id == read.Scenes[^1].Id && scenes.ItemContainerGenerator.ContainerFromItem(selected) != null)));
            Record(cycles, "review", 0, 0);
            _f.Ui(() => { Call(manager, "ToggleStudent"); manager.Close(); });
            var result = _f.Ui(() => Exporter.ExportStudent("실습", read.Scenes, Path.Combine(_f.Root, "out"), true, true));
            Assert.Equal(read.Scenes.Count, result.Scenes);
            _f.Ui(() => _f.App.Recall.Clear());
            Record(cycles, "export", 0, 0);
            Until(120);
            Assert.Equal(0, clicks);
            Assert.Equal(0, letters);
            _f.AssertNoErrors();
            Record(cycles, "idle", 0, 0);
            // 수업 중 150회 복사할 때 150개씩 늘던 비트맵이 정리 뒤에도 남으면 실패시킨다.
            if (full) Assert.InRange(GetGuiResources(proc.Handle, 0), 1, warmedGdi + 16);
        }
        finally
        {
            _f.Ui(() =>
            {
                _f.Target.PreviewMouseDown -= Clicked;
                _f.Target.PreviewKeyDown -= Typed;
                _f.Target.Content = null;
            });
        }
    }
}

// 호스팅 Windows의 세 임시 GUI 시험 프로젝트에서만 실행한다.
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Session;
using HackNyang.SCC.UI;
using Xunit;
using static HackNyang.SCC.GuiTests.AppFixture;

namespace HackNyang.SCC.GuiTests;

[Collection("gui")]
public sealed class SelectionTime(AppFixture f)
{
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, int data, IntPtr extra);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);

    [Fact]
    public void Observe()
    {
        Assert.Equal("github-hosted", Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT"));
        var path = Environment.GetEnvironmentVariable("SCC_LATENCY")!;
        File.WriteAllText(path, "count,order,showMs,renderMs,clickedMs,selectionMs,private,handles\n");
        using var proc = Process.GetCurrentProcess();
        int[] sizes = [30,100,300];
        int round = int.Parse(Environment.GetEnvironmentVariable("SCC_ROUND")!);
        for (int order = 0; order < sizes.Length; order++)
        {
            int count = sizes[(round-1+order) % sizes.Length];
            var folder = f.Ui(() =>
            {
                var p = LectureSession.Create(f.App.ProjectsRoot, $"synthetic-{count}");
                var image = BitmapSource.Create(512, 288, 96, 96, PixelFormats.Bgr32, null, new byte[512*288*4], 2048);
                image.Freeze();
                for (int n = 0; n < count; n++)
                {
                    var scene = new Scene { Image = image, Title = $"장면 {n}" };
                    for (int j = 0; j < 5; j++)
                        scene.Apply(s => s.Objects.Add(new LineAnnot { P1 = new(60, 70+j*15), P2 = new(140, 70+j*15) }));
                    p.Track(scene);
                    scene.Pixels.Settle();
                }
                p.End();
                return p.Folder;
            });
            GC.Collect();
            GC.WaitForPendingFinalizers();
            using var rendered = new ManualResetEventSlim();
            using var selected = new ManualResetEventSlim();
            var watch = Stopwatch.StartNew();
            var w = f.Ui(() =>
            {
                f.App.OpenSessionManager(folder);
                var window = Field<SessionWindow>(f.App, "_sessionWindow")!;
                window.ContentRendered += (_,_) => rendered.Set();
                return window;
            });
            double show = watch.Elapsed.TotalMilliseconds;
            Assert.True(rendered.Wait(30000));
            double render = watch.Elapsed.TotalMilliseconds;
            Point pt = f.Ui(() =>
            {
                var list = Field<ListBox>(w, "_scenes")!;
                Assert.Equal(count, list.Items.Count);
                Assert.NotEqual(1, list.SelectedIndex);
                var item = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(1);
                list.SelectionChanged += (_,_) => { if (list.SelectedIndex == 1) selected.Set(); };
                return item.PointToScreen(new Point(item.ActualWidth * .35, item.ActualHeight * .5));
            });
            Assert.True(SetCursorPos((int)pt.X, (int)pt.Y));
            double click = watch.Elapsed.TotalMilliseconds;
            mouse_event(2,0,0,0,IntPtr.Zero);
            mouse_event(4,0,0,0,IntPtr.Zero);
            Assert.True(selected.Wait(10000));
            double chosen = watch.Elapsed.TotalMilliseconds;
            proc.Refresh();
            File.AppendAllText(path, FormattableString.Invariant($"{count},{order},{show:F3},{render:F3},{click:F3},{chosen:F3},{proc.PrivateMemorySize64},{proc.HandleCount}\n"));
            f.Ui(() => { Assert.Equal(1, Field<ListBox>(w, "_scenes")!.SelectedIndex); w.Close(); });
            f.AssertNoErrors();
        }
    }
}

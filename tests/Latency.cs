// 격리 러너에서만 세 버전의 임시 시험 프로젝트에 복사한다. 배포 코드에는 포함하지 않는다.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using HackNyang.SCC.Native;
using Xunit;
using static HackNyang.SCC.GuiTests.AppFixture;

namespace HackNyang.SCC.GuiTests;

[Collection("gui")]
public sealed class Latency(AppFixture f)
{
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern uint GetPixel(IntPtr dc, int x, int y);
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, IntPtr extra);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, int data, IntPtr extra);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);

    private static void Press(params byte[] keys)
    {
        foreach (byte key in keys) keybd_event(key, 0, 0, IntPtr.Zero);
        foreach (byte key in keys.Reverse()) keybd_event(key, 0, 2, IntPtr.Zero);
    }

    private static void Until(string label, Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds > 6000) throw new TimeoutException(label);
            Thread.Sleep(1);
        }
    }

    private static bool Red()
    {
        var dc = GetDC(IntPtr.Zero);
        try
        {
            uint rgb = GetPixel(dc, 350, 300);
            return (rgb & 255) > 200 && ((rgb >> 8) & 255) < 130 && ((rgb >> 16) & 255) < 130;
        }
        finally { ReleaseDC(IntPtr.Zero, dc); }
    }

    [Fact]
    public void Observe_five_real_freezes()
    {
        Assert.Equal("github-hosted", Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT"));
        Assert.Equal("true", Environment.GetEnvironmentVariable("GITHUB_ACTIONS"));
        var report = Environment.GetEnvironmentVariable("SCC_LATENCY")!;
        f.Reset();
        var pictures = Path.Combine(f.Root, "pics");
        Directory.CreateDirectory(pictures);
        File.WriteAllText(report, "iteration,dispatchMs,captureMs,prepareMs,contentMs,requestMs,redMs,copyMs,pngMs,focusMs,closingMs,closedMs,finishedMs,enterMs,recallMs,saveMs,settleMs,formats\n");
        for (int i = 1; i <= 5; i++)
        {
            f.FocusTarget();
            Input.Move(210, 300);
            Until("clean", () => !Red());
            f.Ui(() => AppController.ProbeRendered = 0);
            long key = Stopwatch.GetTimestamp();
            Press(Input.Ctrl, Input.Shift, 0x71);
            Until("content", () => Interlocked.Read(ref AppController.ProbeRendered) != 0);
            var freeze = f.Freeze!;
            long request = 0, closing = 0, closed = 0, finished = 0;
            f.Ui(() =>
            {
                freeze.Closing += (_, _) => Interlocked.Exchange(ref closing, Stopwatch.GetTimestamp());
                freeze.Closed += (_, _) => Interlocked.Exchange(ref closed, Stopwatch.GetTimestamp());
                freeze.Finished += _ => Interlocked.Exchange(ref finished, Stopwatch.GetTimestamp());
                void Frame(object? sender, EventArgs args)
                {
                    CompositionTarget.Rendering -= Frame;
                    Interlocked.Exchange(ref request, Stopwatch.GetTimestamp());
                }
                freeze.AddHandler(System.Windows.Input.Mouse.PreviewMouseDownEvent,
                    new System.Windows.Input.MouseButtonEventHandler((_, _) => CompositionTarget.Rendering += Frame), true);
            });
            long down = Stopwatch.GetTimestamp();
            mouse_event(2, 0, 0, 0, IntPtr.Zero);
            try
            {
                Thread.Sleep(12);
                SetCursorPos(360, 300);
                Thread.Sleep(12);
                SetCursorPos(490, 300);
            }
            finally { mouse_event(4, 0, 0, 0, IntPtr.Zero); }
            Until("red", Red);
            long red = Stopwatch.GetTimestamp();
            Until("ink", () => f.Ui(() => freeze.CurrentScene.State.Objects.Count == 1));
            Assert.True(Interlocked.Read(ref request) >= down);
            uint sequence = GetClipboardSequenceNumber();
            long copy = Stopwatch.GetTimestamp();
            Press(Input.Ctrl, (byte)'C');
            Until("clipboard", () => sequence != GetClipboardSequenceNumber());
            var formats = f.Ui(() =>
            {
                var data = Clipboard.GetDataObject()!;
                return string.Join("|", data.GetFormats().Order());
            });
            long copied = Stopwatch.GetTimestamp();
            Assert.DoesNotContain("FileDrop", formats);
            Assert.DoesNotContain("Text", formats);
            f.Ui(() =>
            {
                var image = Clipboard.GetImage()!;
                Assert.True(Px.Near(Px.At(image, 350, 300), Color.FromRgb(255, 64, 64), 40));
                Assert.True(Px.Near(Px.At(image, 350, 500), Backdrop));
            });
            long save = Stopwatch.GetTimestamp();
            Press(Input.Ctrl, (byte)'S');
            Until("save", () => Directory.GetFiles(pictures, "*.png").Length == i);
            long saved = Stopwatch.GetTimestamp();
            var target = f.Ui(() => f.TargetHandle);
            long escape = Stopwatch.GetTimestamp();
            Press(Input.Esc);
            Until("return", () => NativeMethods.GetForegroundWindow() == target && f.Freeze == null);
            long back = Stopwatch.GetTimestamp();
            Assert.True(escape <= closing && closing <= closed && closed <= finished && finished <= back);
            Assert.Empty(Directory.GetFiles(f.Root, "original.png", SearchOption.AllDirectories));
            f.AssertNoErrors();
            double Ms(long a, long b) => Stopwatch.GetElapsedTime(a,b).TotalMilliseconds;
            var start = AppController.ProbeStart;
            File.AppendAllText(report, FormattableString.Invariant($"{i},{Ms(key,start):F3},{Ms(start,AppController.ProbeCapture):F3},{Ms(AppController.ProbeCapture,AppController.ProbePrepared):F3},{Ms(start,AppController.ProbeRendered):F3},{Ms(down,request):F3},{Ms(down,red):F3},{Ms(copy,copied):F3},{Ms(save,saved):F3},{Ms(escape,back):F3},{Ms(escape,closing):F3},{Ms(escape,closed):F3},{Ms(escape,finished):F3},{Ms(closed,AppController.ProbeLeft):F3},{Ms(AppController.ProbeLeft,AppController.ProbeRecall):F3},{Ms(AppController.ProbeRecall,AppController.ProbeSettle):F3},{Ms(AppController.ProbeSettle,AppController.ProbeReturned):F3},{formats}\n"));
        }
    }
}

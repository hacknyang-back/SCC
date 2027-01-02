using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Xunit;
using static HackNyang.SCC.GuiTests.AppFixture;

namespace HackNyang.SCC.GuiTests;

// 호스팅 러너에서만 이 파일을 GUI 프로젝트에 복사한다. 쓰는 쪽과 시험이 읽는 쪽을 독립적으로 확인한다.
[Collection("gui")]
public sealed class ClipboardCost(AppFixture fixture)
{
    [DllImport("user32.dll")] private static extern int GetGuiResources(IntPtr process, int kind);

    [Fact]
    public void Measure()
    {
        Assert.Equal("github-hosted", Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT"));
        string output = Environment.GetEnvironmentVariable("SCC_CLIP_REPORT")!;
        File.WriteAllText(output,"step,count,gdi,private,heap,handles\n");
        using var p = Process.GetCurrentProcess();
        void Record(string step, int count)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Thread.Sleep(250);
            p.Refresh();
            File.AppendAllText(output,$"{step},{count},{GetGuiResources(p.Handle,0)},{p.PrivateMemorySize64},{GC.GetTotalMemory(false)},{p.HandleCount}\n");
        }
        var bmp = fixture.Ui(() =>
        {
            var buf = new byte[1024*768*4];
            buf[2] = 255;
            var img = BitmapSource.Create(1024,768,96,96,PixelFormats.Bgr32,null,buf,4096);
            img.Freeze();
            return img;
        });
        void Write() => Assert.True(fixture.App.CopyImage(bmp, out var error), error);
        void Read() => Assert.True(Px.Near(Px.At(Clipboard.GetImage()!,0,0), Colors.Red));
        void Formats() => Assert.Contains("Bitmap", Clipboard.GetDataObject()!.GetFormats());
        void Repeat(string name, Action step)
        {
            for (int i=1; i<=24; i++)
            {
                fixture.Ui(step);
                if (i % 8 == 0) Record(name,i);
            }
        }
        fixture.Ui(() => { Write(); Formats(); Read(); });
        Record("start",0);
        Repeat("write",Write);
        Repeat("formats",Formats);
        Repeat("read",Read);
        Repeat("both",() => { Write(); Read(); });
        fixture.Ui(Clipboard.Clear);
        Record("clear",0);
    }
}

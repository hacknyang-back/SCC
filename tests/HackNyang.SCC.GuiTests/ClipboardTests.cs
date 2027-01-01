using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Xunit;
using static HackNyang.SCC.GuiTests.AppFixture;

namespace HackNyang.SCC.GuiTests;

[Collection("gui")]
public sealed class ClipboardTests(AppFixture fixture)
{
    [DllImport("user32.dll")] private static extern int GetGuiResources(IntPtr process, int kind);
    [DllImport("user32.dll")] private static extern bool OpenClipboard(IntPtr window);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();

    [Fact]
    public void Repeated_copy_keeps_orientation_and_releases_bitmaps_even_when_busy()
    {
        fixture.Reset();
        using var process = Process.GetCurrentProcess();
        var image = fixture.Ui(() =>
        {
            var pixels = new byte[1023*768*4];
            pixels[2] = 255;
            pixels[^4] = 255;
            var bmp = BitmapSource.Create(1023, 768, 96, 96, PixelFormats.Bgr32, null, pixels, 4092);
            bmp.Freeze();
            return bmp;
        });
        void Copy() => fixture.Ui(() => Assert.True(fixture.App.CopyImage(image, out var error), error));
        void Check() => fixture.Ui(() =>
        {
            var result = Clipboard.GetImage();
            Assert.NotNull(result);
            Assert.Equal(1023, result.PixelWidth);
            Assert.Equal(768, result.PixelHeight);
            Assert.True(Px.Near(Px.At(result, 0, 0), Colors.Red));
            Assert.True(Px.Near(Px.At(result, 1022, 767), Colors.Blue));
            Assert.DoesNotContain(Clipboard.GetDataObject()!.GetFormats(), f => f is "Text" or "UnicodeText" or "FileDrop");
        });
        Copy();
        Check();
        int gdi = GetGuiResources(process.Handle, 0);
        for (int i = 0; i < 32; i++) Copy();
        Check();
        Assert.InRange(GetGuiResources(process.Handle, 0), 1, gdi + 6);

        // UI와 다른 시험 스레드에서 실제로 잠근다. 기존 그림도 보존해야 한다.
        Assert.True(OpenClipboard(IntPtr.Zero));
        try
        {
            process.Refresh();
            long before = process.PrivateMemorySize64;
            for (int i = 0; i < 8; i++)
                fixture.Ui(() => Assert.False(fixture.App.CopyImage(image, out _)));
            process.Refresh();
            Assert.True(process.PrivateMemorySize64 - before < 16 * 1024 * 1024, "실패한 복사 버퍼가 남음");
        }
        finally { CloseClipboard(); }
        Check();
        Copy();
        Check();
        fixture.AssertNoErrors();
    }
}

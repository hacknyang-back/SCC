using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HackNyang.SCC.Annotation;
using Xunit;
using static HackNyang.SCC.GuiTests.AppFixture;

namespace HackNyang.SCC.GuiTests;

[Collection("gui")]
public sealed class ClipboardTests(AppFixture fixture)
{
    [DllImport("user32.dll")] private static extern int GetGuiResources(IntPtr process, int kind);
    [DllImport("user32.dll")] private static extern bool OpenClipboard(IntPtr window);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();

    [DllImport("user32.dll")] private static extern IntPtr GetClipboardData(uint format);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr data);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr data);
    [DllImport("kernel32.dll")] private static extern nuint GlobalSize(IntPtr data);

    // CF_BITMAP의 WPF 변환뿐 아니라 Windows가 제공하는 DIB와 DIBV5에서도 보호를 검산한다.
    [Fact]
    public void Clipboard_bitmap_and_both_synthesized_DIBs_have_identical_protected_pixels()
    {
        fixture.Reset();
        fixture.Ui(() =>
        {
            foreach (int secret in new[] { 0xFF00FF, 0x00FF00 })
            {
                var pixels = new int[80 * 50];
                Array.Fill(pixels, 0x2468AC);
                for (int y = 10; y < 20; y++) Array.Fill(pixels, secret, y * 80 + 20, 30);
                var src = BitmapSource.Create(80, 50, 96, 96, PixelFormats.Bgr32, null, pixels, 320);
                var state = new SceneState();
                state.Objects.Add(new RedactAnnot { Rect = new(20,10,30,10), Color = "#121212" });
                Assert.True(fixture.App.CopyImage(Renderer.Flatten(src, state), out var error), error);
                var bmp = Clipboard.GetImage();
                Assert.NotNull(bmp);
                new FormatConvertedBitmap(bmp, PixelFormats.Bgr32, null, 0).CopyPixels(pixels, 320, 0);
                for (int j = 0; j < pixels.Length; j++) Assert.Equal(Expected(j%80, j/80), pixels[j] & 0xFFFFFF);
                Assert.True(OpenClipboard(IntPtr.Zero));
                try { CheckDib(8); CheckDib(17); }
                finally { CloseClipboard(); }
            }
        });

        static int Expected(int x, int y) => x >= 20 && x < 50 && y >= 10 && y < 20 ? 0x121212 : 0x2468AC;
        static void CheckDib(uint format)
        {
            var data = GetClipboardData(format);
            Assert.NotEqual(IntPtr.Zero, data);
            int length = checked((int)GlobalSize(data));
            Assert.InRange(length, 40, 100000);
            var ptr = GlobalLock(data);
            Assert.NotEqual(IntPtr.Zero, ptr);
            try
            {
                int header = Marshal.ReadInt32(ptr);
                Assert.InRange(header, 40, 124);
                Assert.Equal(80, Marshal.ReadInt32(ptr,4));
                int height = Marshal.ReadInt32(ptr,8);
                Assert.Equal(50, Math.Abs(height));
                int bpp = Marshal.ReadInt16(ptr,14);
                Assert.True(bpp == 24 || bpp == 32);
                int compression = Marshal.ReadInt32(ptr,16);
                Assert.True(compression == 0 || compression == 3);
                int offset = header;
                // Windows가 변환한 DIBV5에도 헤더 뒤 RGB 마스크 세 개가 더 붙는 경우가 있다.
                if (compression == 3 && length >= header + 12 + 80*50*(bpp/8))
                {
                    int r = Marshal.ReadInt32(ptr,header), g = Marshal.ReadInt32(ptr,header+4), b = Marshal.ReadInt32(ptr,header+8);
                    Assert.True(r == 0xFF0000 && g == 0xFF00 && b == 0xFF, $"DIB {format}: RGB masks={r:X8}/{g:X8}/{b:X8}");
                    offset += 12;
                }
                int stride = 80 * (bpp / 8);
                Assert.True(length >= offset + stride * 50);
                int first = -1, last = -1, bad = 0, marked = 0, unknown = 0;
                for (int y = 0; y < 50; y++)
                for (int x = 0; x < 80; x++)
                {
                    int pos = offset + stride * (height < 0 ? y : 49 - y) + x * (bpp / 8);
                    int color = Marshal.ReadByte(ptr,pos) | (Marshal.ReadByte(ptr,pos+1) << 8) | (Marshal.ReadByte(ptr,pos+2) << 16);
                    if (color == 0x121212)
                    {
                        if (first < 0) first = y*80+x;
                        last = y*80+x;
                        marked++;
                    }
                    else if (color != 0x2468AC) unknown++;
                    if (Expected(x,y) != color) bad++;
                }
                Assert.True(bad == 0, $"DIB {format}: header={header}, length={length}, bpp={bpp}, compression={compression}, height={height}, first={first}, last={last}, marked={marked}, unknown={unknown}, wrong={bad}");
            }
            finally { GlobalUnlock(data); }
        }
    }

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

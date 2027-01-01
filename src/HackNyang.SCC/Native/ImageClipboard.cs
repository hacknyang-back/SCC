using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HackNyang.SCC.Native;

/// <summary>합성을 마친 그림 하나만 즉시 게시한다. 성공하면 Windows가, 실패하면 이 메서드가 메모리를 반환한다.</summary>
internal static class ImageClipboard
{
    private const uint CF_DIB = 8;
    private const uint GMEM_MOVEABLE = 2, GMEM_ZEROINIT = 0x40;

    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GlobalAlloc(uint flags, nuint bytes);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GlobalLock(IntPtr memory);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr memory);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalFree(IntPtr memory);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll", SetLastError = true)] private static extern bool EmptyClipboard();
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetClipboardData(uint format, IntPtr memory);

    public static void Write(IntPtr owner, BitmapSource source)
    {
        if (owner == IntPtr.Zero) throw new InvalidOperationException("복사할 창이 닫혔습니다.");
        if (source.Format != PixelFormats.Bgr32 && source.Format != PixelFormats.Bgra32)
            source = new FormatConvertedBitmap(source, PixelFormats.Bgr32, null, 0);
        int stride = checked(source.PixelWidth * 4), size = checked(stride * source.PixelHeight);
        int header = Marshal.SizeOf<NativeMethods.BITMAPINFOHEADER>();
        var data = GlobalAlloc(GMEM_MOVEABLE | GMEM_ZEROINIT, checked((nuint)(header + size)));
        if (data == IntPtr.Zero) throw new Win32Exception();
        try
        {
            // 기존 내용을 비우기 전에 변환을 마친다. 위에서 아래 순서인 32비트 BI_RGB.
            var ptr = GlobalLock(data);
            if (ptr == IntPtr.Zero) throw new Win32Exception();
            try
            {
                Marshal.StructureToPtr(new NativeMethods.BITMAPINFOHEADER
                {
                    biSize = header, biWidth = source.PixelWidth, biHeight = -source.PixelHeight,
                    biPlanes = 1, biBitCount = 32, biSizeImage = size,
                }, ptr, false);
                source.CopyPixels(Int32Rect.Empty, ptr + header, size, stride);
                Annotation.PixelTools.MakeOpaque(ptr + header, size);
            }
            finally { GlobalUnlock(data); }

            // 다른 앱이 잠시 사용하는 경우에만 재시도한다. 변환과 할당은 한 번만 한다.
            for (int attempt = 0; !OpenClipboard(owner); attempt++)
            {
                if (attempt >= 5) throw new InvalidOperationException("클립보드를 다른 프로그램이 사용 중입니다.");
                Thread.Sleep(60);
            }
            try
            {
                if (!EmptyClipboard() || SetClipboardData(CF_DIB, data) == IntPtr.Zero) throw new Win32Exception();
                data = IntPtr.Zero;
            }
            finally { CloseClipboard(); }
        }
        finally { if (data != IntPtr.Zero) GlobalFree(data); }
    }
}

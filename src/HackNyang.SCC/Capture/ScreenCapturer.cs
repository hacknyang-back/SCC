using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HackNyang.SCC.Native;
using static HackNyang.SCC.Native.NativeMethods;

namespace HackNyang.SCC.Capture;

public sealed class CaptureResult
{
    public required BitmapSource Image { get; init; }
    /// <summary>가상 화면 기준 물리 픽셀 위치.</summary>
    public required Int32Rect ScreenRect { get; init; }
    public required DateTime CapturedAt { get; init; }
    /// <summary>모든 표본 픽셀이 검다 — 보호된 콘텐츠나 접근 불가 화면 가능성.</summary>
    public bool LooksBlack { get; init; }
    public string Source { get; init; } = "monitor";
}

/// <summary>GDI 로 화면을 한 번 복사한다. SCC 창이 보이기 전에 호출해야 한다. 커서는 포함되지 않는다.</summary>
public static class ScreenCapturer
{
    public static CaptureResult Capture(Int32Rect rect, string source)
    {
        if (rect.Width <= 0 || rect.Height <= 0) throw new ArgumentException("캡처 영역이 비어 있습니다.");
        var sw = Stopwatch.StartNew();
        IntPtr screenDc = GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero) throw new InvalidOperationException("화면 DC를 얻지 못했습니다.");
        IntPtr memDc = IntPtr.Zero, dib = IntPtr.Zero, old = IntPtr.Zero;
        try
        {
            memDc = CreateCompatibleDC(screenDc);
            var bmi = new BITMAPINFOHEADER
            {
                biSize = Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = rect.Width,
                biHeight = -rect.Height, // top-down
                biPlanes = 1,
                biBitCount = 32,
            };
            dib = CreateDIBSection(screenDc, ref bmi, 0, out var bits, IntPtr.Zero, 0);
            if (dib == IntPtr.Zero) throw new InvalidOperationException("캡처 버퍼를 만들지 못했습니다(메모리 부족 가능).");
            old = SelectObject(memDc, dib);
            if (!BitBlt(memDc, 0, 0, rect.Width, rect.Height, screenDc, rect.X, rect.Y, SRCCOPY | CAPTUREBLT))
                throw new InvalidOperationException("화면 복사(BitBlt)에 실패했습니다. 잠금 화면이나 보안 데스크톱일 수 있습니다.");

            int stride = rect.Width * 4;
            var buffer = new byte[stride * rect.Height];
            Marshal.Copy(bits, buffer, 0, buffer.Length);
            // GDI 32bpp 는 알파가 0 이다 — 불투명으로 맞춘다.
            for (int i = 3; i < buffer.Length; i += 4) buffer[i] = 255;
            bool black = LooksBlack(buffer, rect.Width, rect.Height);
            var bmp = BitmapSource.Create(rect.Width, rect.Height, 96, 96, PixelFormats.Bgra32, null, buffer, stride);
            bmp.Freeze();
            Core.Log.Info($"캡처 {source} {rect.Width}x{rect.Height} @({rect.X},{rect.Y}) {sw.ElapsedMilliseconds}ms");
            return new CaptureResult { Image = bmp, ScreenRect = rect, CapturedAt = DateTime.Now, LooksBlack = black, Source = source };
        }
        finally
        {
            if (old != IntPtr.Zero) SelectObject(memDc, old);
            if (dib != IntPtr.Zero) DeleteObject(dib);
            if (memDc != IntPtr.Zero) DeleteDC(memDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    public static CaptureResult CaptureMonitor(MonitorInfo m) => Capture(m.Bounds, "monitor");
    public static CaptureResult CaptureVirtualScreen() => Capture(Monitors.VirtualScreen(), "virtual");

    internal static bool LooksBlack(byte[] bgra, int w, int h)
    {
        // 격자 표본 ~2500점. 하나라도 밝으면 정상.
        int stepX = Math.Max(1, w / 50), stepY = Math.Max(1, h / 50);
        for (int y = 0; y < h; y += stepY)
            for (int x = 0; x < w; x += stepX)
            {
                int i = (y * w + x) * 4;
                if (bgra[i] > 6 || bgra[i + 1] > 6 || bgra[i + 2] > 6) return false;
            }
        return true;
    }
}

/// <summary>창 선택 캡처를 위한 보이는 최상위 창 목록(Z 순서, 위에서 아래).</summary>
public static class WindowEnumerator
{
    public sealed record WindowItem(IntPtr Handle, string Title, Int32Rect Bounds);

    public static List<WindowItem> VisibleTopLevel(IEnumerable<IntPtr> exclude)
    {
        var skip = new HashSet<IntPtr>(exclude);
        var list = new List<WindowItem>();
        EnumWindows((hwnd, _) =>
        {
            if (skip.Contains(hwnd) || !IsWindowVisible(hwnd) || IsIconic(hwnd)) return true;
            if (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return true;
            long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
            if ((ex & WS_EX_TOOLWINDOW) != 0 && (ex & WS_EX_TOPMOST) == 0) return true;
            var cls = new StringBuilder(64);
            GetClassName(hwnd, cls, 64);
            var c = cls.ToString();
            if (c is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return true;
            if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT r, Marshal.SizeOf<RECT>()) != 0)
                if (!GetWindowRect(hwnd, out r)) return true;
            if (r.Width < 40 || r.Height < 30) return true;
            var t = new StringBuilder(256);
            GetWindowText(hwnd, t, 256);
            list.Add(new WindowItem(hwnd, t.ToString(), new Int32Rect(r.Left, r.Top, r.Width, r.Height)));
            return true;
        }, IntPtr.Zero);
        return list;
    }
}

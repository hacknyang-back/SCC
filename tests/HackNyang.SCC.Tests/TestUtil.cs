using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HackNyang.SCC.Tests;

internal static class OwnFolder
{
    /// <summary>시험이 남기는 기록이 이 PC 에서 쓰는 SCC 의 폴더로 가지 않게 한다.</summary>
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void Init() => Core.AppInfo.DataFolder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "scc-unit-tests");
}

/// <summary>WPF 렌더링은 STA 스레드가 필요하다.</summary>
internal static class Sta
{
    public static void Run(Action action)
    {
        ExceptionDispatchInfo? error = null;
        var t = new Thread(() => { try { action(); } catch (Exception ex) { error = ExceptionDispatchInfo.Capture(ex); } });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        error?.Throw();
    }
}

internal static class Img
{
    /// <summary>단색 Bgra32 96 DPI 이미지. 지정 영역에 "비밀" 색을 칠할 수 있다.</summary>
    public static BitmapSource Solid(int w, int h, Color fill, Int32Rect? secret = null, Color? secretColor = null)
    {
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var c = fill;
                if (secret is { } r && x >= r.X && x < r.X + r.Width && y >= r.Y && y < r.Y + r.Height) c = secretColor ?? Colors.Magenta;
                int i = (y * w + x) * 4;
                px[i] = c.B; px[i + 1] = c.G; px[i + 2] = c.R; px[i + 3] = 255;
            }
        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
        bmp.Freeze();
        return bmp;
    }

    /// <summary>픽셀마다 값이 다른 그림(무손실 확인용).</summary>
    public static BitmapSource Gradient(int w, int h)
    {
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                px[i] = (byte)(x / 3); px[i + 1] = (byte)(y / 2); px[i + 2] = (byte)((x + y) / 5); px[i + 3] = 255;
            }
        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
        bmp.Freeze();
        return bmp;
    }

    public static Color At(BitmapSource bmp, int x, int y)
    {
        var conv = bmp.Format == PixelFormats.Bgra32 ? bmp : new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0);
        var px = new byte[4];
        conv.CopyPixels(new Int32Rect(x, y, 1, 1), px, 4, 0);
        return Color.FromArgb(px[3], px[2], px[1], px[0]);
    }

    public static bool ContainsColor(BitmapSource bmp, Color c, int tol = 0)
    {
        var conv = bmp.Format == PixelFormats.Bgra32 ? bmp : new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0);
        int w = conv.PixelWidth, h = conv.PixelHeight;
        var px = new byte[w * h * 4];
        conv.CopyPixels(px, w * 4, 0);
        for (int i = 0; i < px.Length; i += 4)
            if (Math.Abs(px[i] - c.B) <= tol && Math.Abs(px[i + 1] - c.G) <= tol && Math.Abs(px[i + 2] - c.R) <= tol) return true;
        return false;
    }
}

internal sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "scc-test-" + Guid.NewGuid().ToString("N")[..8]);
    public TempDir() => Directory.CreateDirectory(Path);
    public void Dispose() { try { Directory.Delete(Path, true); } catch { } }
}

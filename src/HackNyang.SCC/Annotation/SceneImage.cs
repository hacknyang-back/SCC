using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace HackNyang.SCC.Annotation;

/// <summary>
/// 장면의 원본 픽셀. 화면에 떠 있는 동안만 풀린 비트맵(4K 한 장 33MB)을 쥐고,
/// 떠난 뒤에는 무손실 PNG 바이트나 프로젝트 파일만 남긴다. 다시 열면 같은 픽셀로 되살린다.
/// </summary>
public sealed class SceneImage
{
    private const int ThumbWidth = 336;
    /// <summary>파일에서 여는 원본의 최대 픽셀 수. 8K 모니터 네 대(15360×8640)보다 조금 크다. 몇 KB 짜리 파일이 몇 GB 로 풀리지 않게 한다.</summary>
    private const long MaxFilePixels = 150_000_000;
    private readonly object _gate = new();
    private BitmapSource? _raw;
    private WeakReference<BitmapSource>? _recent;
    private byte[]? _packed;
    private string? _file;
    private (long Size, DateTime Modified)? _stamp;
    private static (long, DateTime) Stamp(FileStream fs) => (fs.Length, File.GetLastWriteTimeUtc(fs.SafeFileHandle));
    private BitmapSource? _thumb;
    private bool _inRecall;

    internal void SetInRecall(bool value)
    {
        lock (_gate)
        {
            _inRecall = value;
            if (!value) _thumb = null;
        }
    }
    /// <summary>같은 화면으로 보이는 앞 장면. 압축한 뒤 바이트까지 같으면 한 벌을 함께 쓴다.</summary>
    private SceneImage? _lookalike;

    public int Width { get; }
    public int Height { get; }

    public SceneImage(BitmapSource image, SceneImage? lookalike = null)
    {
        _lookalike = lookalike;
        _raw = image; Width = image.PixelWidth; Height = image.PixelHeight;
    }

    private SceneImage(string file, int w, int h) { _file = file; Width = w; Height = h; }

    /// <summary>파일의 크기만 읽고 픽셀은 필요할 때 푼다.</summary>
    public static SceneImage FromFile(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var frame = PixelTools.OpenPng(fs, BitmapCreateOptions.DelayCreation);
        if ((long)frame.PixelWidth * frame.PixelHeight > MaxFilePixels) throw new InvalidDataException($"그림이 너무 큽니다({frame.PixelWidth}×{frame.PixelHeight}).");
        return new SceneImage(path, frame.PixelWidth, frame.PixelHeight) { _stamp = Stamp(fs) };
    }

    /// <summary>지금 메모리에 쥐고 있는 크기.</summary>
    public long Bytes
    {
        get { lock (_gate) return (_raw != null ? (long)Width * Height * 4 : 0) + (_packed?.LongLength ?? 0); }
    }

    /// <summary>풀린 원본의 크기.</summary>
    internal long RawBytes { get { lock (_gate) return _raw != null ? (long)Width * Height * 4 : 0; } }
    /// <summary>압축해 둔 원본. 같은 화면을 찍은 장면끼리는 같은 배열이다.</summary>
    internal byte[]? Packed { get { lock (_gate) return _packed; } }

    public bool IsSettled { get { lock (_gate) return _raw == null; } }

    /// <summary>원본 비트맵. 오래 쓰는 쪽(판서 창)은 돌려받은 참조를 직접 쥐고 있어야 한다.</summary>
    public BitmapSource Get()
    {
        lock (_gate)
        {
            if (_raw != null) return _raw;
            if (_recent != null && _recent.TryGetTarget(out var alive)) return alive;
            BitmapSource image;
            if (_packed != null)
            {
                using var ms = new MemoryStream(_packed, false);
                image = PixelTools.Decode(ms);
            }
            else
            {
                try
                {
                    using var fs = new FileStream(_file!, FileMode.Open, FileAccess.Read, FileShare.Read);
                    if (_stamp is { } stamp && Stamp(fs) != stamp)
                        throw new InvalidDataException("열어 둔 원본 파일이 바뀌었습니다. 강의를 다시 열어 확인하세요.");
                    var frame = PixelTools.OpenPng(fs, BitmapCreateOptions.PreservePixelFormat);
                    if (frame.PixelWidth != Width || frame.PixelHeight != Height)
                        throw new InvalidDataException("열어 둔 원본의 크기가 달라졌습니다.");
                    image = PixelTools.Copy(frame);
                }
                catch (Exception ex) { throw new IOException($"장면 원본을 읽지 못했습니다: {_file}", ex); }
            }
            _recent = new WeakReference<BitmapSource>(image);
            return image;
        }
    }

    // 다른 프로젝트의 파일을 덮어쓰지 않고, 여러 장을 담아도 보이는 장면만 푼다.
    internal SceneImage Fork()
    {
        lock (_gate)
        {
            if (_raw != null) return new SceneImage(_raw);
            return new SceneImage(_file!, Width, Height) { _packed = _packed, _stamp = _stamp };
        }
    }

    /// <summary>같은 픽셀이 파일로 저장되었다. 이후에는 파일에서 되살릴 수 있다.</summary>
    public void AttachFile(string path, bool created = false)
    {
        lock (_gate)
        {
            if (!created && _file == path && _stamp != null) return;
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            _stamp = Stamp(fs);
            _file = path;
        }
    }

    /// <summary>풀린 비트맵을 내려놓는다. 파일이 없으면 먼저 압축한다(시간이 걸리므로 작업 스레드에서 부른다).</summary>
    public void Settle()
    {
        BitmapSource? raw; bool needPack;
        lock (_gate)
        {
            raw = _raw;
            needPack = _packed == null && (_file == null || !File.Exists(_file));
        }
        if (raw == null) return;
        bool preview;
        lock (_gate) preview = _inRecall;
        if (preview) _ = Thumbnail();
        var packed = needPack ? PixelTools.EncodePng(raw) : null;
        if (packed != null && _lookalike?.Packed is { } same && same.AsSpan().SequenceEqual(packed)) packed = same;
        lock (_gate)
        {
            _lookalike = null;
            _packed ??= packed;
            _recent = new WeakReference<BitmapSource>(raw);
            _raw = null;
        }
    }

    /// <summary>목록용 작은 그림(판서 없음).</summary>
    public BitmapSource Thumbnail()
    {
        lock (_gate) if (_thumb != null) return _thumb;
        var src = Get();
        double k = Math.Min(1, ThumbWidth / (double)Math.Max(Width, Height));
        BitmapSource t = k >= 1 ? src : PixelTools.Copy(new TransformedBitmap(src, new ScaleTransform(k, k)));
        lock (_gate) return _inRecall ? (_thumb ??= t) : t;
    }
}

/// <summary>관리 힙에 큰 배열을 만들지 않고 비트맵을 옮긴다.</summary>
public static class PixelTools
{
    /// <summary>불투명 Bgra32, 96 DPI 사본.</summary>
    public static unsafe BitmapSource Copy(BitmapSource src, Int32Rect? part = null)
    {
        if (src.Format != PixelFormats.Bgr32 && src.Format != PixelFormats.Bgra32) src = new FormatConvertedBitmap(src, PixelFormats.Bgr32, null, 0);
        var r = part ?? new Int32Rect(0, 0, src.PixelWidth, src.PixelHeight);
        int stride = r.Width * 4;
        nuint size = (nuint)((long)stride * r.Height);
        var mem = NativeMemory.Alloc(size);
        try
        {
            src.CopyPixels(r, (IntPtr)mem, checked((int)size), stride);
            return FromMemory((IntPtr)mem, r.Width, r.Height);
        }
        finally { NativeMemory.Free(mem); }
    }

    /// <summary>GDI의 네 번째 바이트는 알파가 아니다. Bgr32로 읽으면 버퍼 전체를 고쳐 쓸 필요가 없다.</summary>
    internal static BitmapSource FromGdi(IntPtr bits, int w, int h)
    {
        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, bits, checked(w * h * 4), w * 4);
        bmp.Freeze();
        return bmp;
    }

    /// <summary>32비트 픽셀 메모리로 불투명 비트맵을 만든다(알파를 제자리에서 255 로 맞춘다).</summary>
    public static unsafe BitmapSource FromMemory(IntPtr bits, int w, int h)
    {
        MakeOpaque(bits, checked(w * h * 4));
        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, bits, checked(w * h * 4), w * 4);
        bmp.Freeze();
        return bmp;
    }

    internal static unsafe void MakeOpaque(IntPtr bits, int bytes)
    {
        var px = new Span<uint>((void*)bits, bytes / 4);
        var vec = MemoryMarshal.Cast<uint, System.Numerics.Vector<uint>>(px);
        var alpha = new System.Numerics.Vector<uint>(0xFF000000);
        for (int i = 0; i < vec.Length; i++) vec[i] |= alpha;
        for (int i = vec.Length * System.Numerics.Vector<uint>.Count; i < px.Length; i++) px[i] |= 0xFF000000;
    }

    private static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public static BitmapSource Decode(Stream s) => Copy(OpenPng(s, BitmapCreateOptions.PreservePixelFormat));

    /// <summary>SCC 가 쓰는 PNG 만 연다. 첫 8바이트를 먼저 보아, 이름만 PNG 인 파일이 PC 에 깔린 다른 그림 해독기로 넘어가지 않게 한다.</summary>
    internal static BitmapFrame OpenPng(Stream s, BitmapCreateOptions options)
    {
        Span<byte> head = stackalloc byte[8];
        if (s.ReadAtLeast(head, 8, false) < 8 || !head.SequenceEqual(PngSignature)) throw new InvalidDataException("PNG 그림이 아닙니다.");
        s.Position = 0;
        return BitmapDecoder.Create(s, options, BitmapCacheOption.None).Frames[0];
    }

    public static byte[] EncodePng(BitmapSource bmp)
    {
        using var ms = new MemoryStream();
        PngWriter.Write(ms, bmp, together: false); // 쉬는 동안 뒤에서 하는 일이라 다른 프로그램을 밀어내지 않는다
        return ms.ToArray();
    }

    /// <summary>WPF 이미지 작업을 낮은 우선순위의 일회용 스레드에서 실행한다.</summary>
    public static void RunInBackground(Action work)
    {
        var t = new Thread(() =>
        {
            try { work(); }
            catch (Exception ex) { Core.Log.Error("백그라운드 정리 실패", ex); }
            finally { Dispatcher.FromThread(Thread.CurrentThread)?.InvokeShutdown(); }
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "SCC.Settle" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
    }
}

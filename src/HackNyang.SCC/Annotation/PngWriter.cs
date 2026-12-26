using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HackNyang.SCC.Annotation;

/// <summary>
/// 불투명한 화면 그림을 24비트 PNG 로 쓴다. 그림을 가로 띠로 나누어 동시에 압축하므로 Windows 압축기보다 빠르고 파일도 작다
/// (잰 값은 docs/bench). 띠마다 압축 흐름을 끊지 않고 이어 붙이므로 어느 프로그램에서나 열리는 보통 PNG 가 된다.
/// </summary>
internal static class PngWriter
{
    private const int ChunkRows = 16, MinBandRows = 64;

    /// <summary>together: 여러 코어를 함께 쓴다. 뒤에서 쉬엄쉬엄 할 일이면 끈다.</summary>
    public static void Write(Stream to, BitmapSource bmp, bool together)
    {
        // 얼린 비트맵만 여러 스레드가 함께 읽을 수 있다.
        if (!bmp.IsFrozen || bmp.Format != PixelFormats.Bgra32 && bmp.Format != PixelFormats.Bgr32) bmp = PixelTools.Copy(bmp);
        int w = bmp.PixelWidth, h = bmp.PixelHeight;
        int count = together ? Math.Clamp(Math.Min(Environment.ProcessorCount, h / MinBandRows), 1, 4) : 1;
        var bands = new (MemoryStream Data, uint Adler, long Raw)[count];
        void Make(int i) => bands[i] = Band(bmp, (int)((long)h * i / count), (int)((long)h * (i + 1) / count), i == count - 1);
        if (count == 1) Make(0); else Parallel.For(0, count, Make);

        to.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var head = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(head, w);
        BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(4), h);
        head[8] = 8; head[9] = 2; // 8비트 RGB
        Chunk(to, "IHDR"u8, head);
        Chunk(to, "sRGB"u8, [0]);
        Chunk(to, "pHYs"u8, [0, 0, 0x0E, 0xC4, 0, 0, 0x0E, 0xC4, 1]); // 1미터에 3780점 = 96 DPI. 문서에 붙였을 때의 크기가 된다
        uint adler = 1;
        for (int i = 0; i < count; i++)
        {
            Chunk(to, "IDAT"u8, bands[i].Data.GetBuffer().AsSpan(0, (int)bands[i].Data.Length));
            adler = Join(adler, bands[i].Adler, bands[i].Raw);
        }
        var sum = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(sum, adler);
        Chunk(to, "IDAT"u8, sum);
        Chunk(to, "IEND"u8, default);
    }

    /// <summary>몇 줄을 압축한다. 압축기가 앞뒤에 붙이는 머리말(2바이트)은 첫 띠에만 남기고, 끝의 검사값(4바이트)은 떼어 돌려준다.</summary>
    private static (MemoryStream, uint, long) Band(BitmapSource bmp, int from, int to, bool last)
    {
        int w = bmp.PixelWidth, line = w * 3, stride = w * 4;
        var src = new byte[stride * ChunkRows];
        var rgb = new byte[line];
        var row = new byte[line + 1];
        row[0] = 1; // 줄 바꿈 1: 왼쪽 점과의 차이. 글자 화면과 사진 모두에서 파일이 가장 작았다
        var data = new MemoryStream();
        long body;
        using (var z = new ZLibStream(data, CompressionLevel.Optimal, true))
        {
            for (int y = from; y < to; y += ChunkRows)
            {
                int rows = Math.Min(ChunkRows, to - y);
                bmp.CopyPixels(new Int32Rect(0, y, w, rows), src, stride, 0);
                for (int r = 0; r < rows; r++)
                {
                    var p = src.AsSpan(r * stride, stride);
                    for (int i = 0, k = 0; k < rgb.Length; i += 4, k += 3) { rgb[k] = p[i + 2]; rgb[k + 1] = p[i + 1]; rgb[k + 2] = p[i]; }
                    row[1] = rgb[0]; row[2] = rgb[1]; row[3] = rgb[2];
                    int n = 3;
                    for (; n <= line - Vector<byte>.Count; n += Vector<byte>.Count) (new Vector<byte>(rgb, n) - new Vector<byte>(rgb, n - 3)).CopyTo(row, n + 1);
                    for (; n < line; n++) row[n + 1] = (byte)(rgb[n] - rgb[n - 3]);
                    z.Write(row);
                }
            }
            z.Flush(); // 여기까지가 뒤에 다른 띠를 이을 수 있는 압축 내용이다
            body = data.Length;
        }
        uint adler = BinaryPrimitives.ReadUInt32BigEndian(data.GetBuffer().AsSpan((int)data.Length - 4));
        data.SetLength(last ? data.Length - 4 : body);
        if (from > 0)
        {
            int size = (int)data.Length - 2;
            Buffer.BlockCopy(data.GetBuffer(), 2, data.GetBuffer(), 0, size);
            data.SetLength(size);
        }
        return (data, adler, (long)(line + 1) * (to - from));
    }

    /// <summary>앞부분과 뒷부분의 검사값(Adler-32)으로 이어 붙인 전체의 검사값을 구한다.</summary>
    private static uint Join(uint first, uint second, long secondLength)
    {
        const uint M = 65521;
        ulong a1 = first & 0xFFFF, b1 = first >> 16, a2 = second & 0xFFFF, b2 = second >> 16, n = (ulong)(secondLength % M);
        ulong a = (a1 + a2 + M - 1) % M, b = (b1 + b2 + n * (a1 + M - 1)) % M;
        return (uint)(b << 16 | a);
    }

    private static void Chunk(Stream to, ReadOnlySpan<byte> name, ReadOnlySpan<byte> data)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        to.Write(number); to.Write(name); to.Write(data);
        BinaryPrimitives.WriteUInt32BigEndian(number, ~Crc(Crc(~0u, name), data));
        to.Write(number);
    }

    private static readonly uint[] CrcTable = MakeCrcTable();

    private static uint[] MakeCrcTable()
    {
        var t = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            t[i] = c;
        }
        return t;
    }

    private static uint Crc(uint c, ReadOnlySpan<byte> data)
    {
        foreach (var b in data) c = CrcTable[(byte)(c ^ b)] ^ (c >> 8);
        return c;
    }
}

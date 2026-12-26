using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HackNyang.SCC.Annotation;

namespace HackNyang.SCC.Bench;

/// <summary>앱에 넣기 전에 겨뤄 보는 방법들. 진 것도 다시 재 볼 수 있게 남긴다. --candidates 로 돌린다.</summary>
internal static class Candidates
{
    public delegate void Measure(string name, string label, Func<object?>? prepare, Action<object?> run, int inner = 1);

    public static void Run(Measure measure, string temp)
    {
        var screen = Screens.Make(3840, 2160, 1);
        int n = 0;
        string File_(string ext) => Path.Combine(temp, $"c{n++}{ext}");

        // ── 그림을 PNG 로 바꾸기 ──
        void Png(string name, string label, Func<byte[]> make)
        {
            measure("png." + name, $"{label}, {make().Length / 1024.0 / 1024:0.00} MB", null, _ => make());
        }
        byte[] Wic(PixelFormat f, PngInterlaceOption interlace = PngInterlaceOption.Default)
        {
            var enc = new PngBitmapEncoder { Interlace = interlace };
            enc.Frames.Add(BitmapFrame.Create(f == screen.Format ? screen : new FormatConvertedBitmap(screen, f, null, 0)));
            using var ms = new MemoryStream(); enc.Save(ms); return ms.ToArray();
        }
        Png("wic32", "PNG: Windows 압축기, 32비트", () => Wic(PixelFormats.Bgra32));
        Png("wic24", "PNG: Windows 압축기, 24비트", () => Wic(PixelFormats.Bgr24));
        foreach (var level in new[] { CompressionLevel.Fastest, CompressionLevel.Optimal })
            foreach (var filter in new[] { 0, 1, 2 })
                Png($"own.{level}.{filter}".ToLowerInvariant(), $"PNG: .NET 압축기 {level}, 줄 바꿈 {filter}", () => OwnPng(screen, level, filter));

        foreach (var parts in new[] { 1, 2, 4 }) Png($"bands{parts}", $"PNG: .NET 압축기 Optimal, 가로 띠 {parts}개를 동시에", () => Bands(screen, parts));

        // 줄마다 바꾸는 방법: 0 그대로, 1 왼쪽과의 차이, 2 윗줄과의 차이, 9 줄마다 가장 고른 것
        foreach (var (kind, src) in new[] { ("글자가 많은 화면", screen), ("사진 화면", Screens.Photo(3840, 2160)) })
        {
            var id = src == screen ? "text" : "photo";
            foreach (var level in new[] { CompressionLevel.Fastest, CompressionLevel.Optimal })
                foreach (var filter in new[] { 0, 1, 2, 9 })
                    Png($"rows.{id}.{level}.{filter}", $"PNG {level}, 줄 바꿈 {filter}, {kind}", () => OwnPng(src, level, filter));
            foreach (var f in new[] { PixelFormats.Bgra32, PixelFormats.Bgr24 })
                Png($"rows.{id}.{f}", $"PNG Windows 압축기 {f}, {kind}", () =>
                {
                    var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(src, f, null, 0)));
                    using var ms = new MemoryStream(); enc.Save(ms); return ms.ToArray();
                });
        }

        // ── 판서를 글로 적기 ──
        var doc = new Scene { Image = Screens.Make(800, 600, 1) };
        for (int i = 0; i < 200; i++) doc.State.Objects.Add(Screens.Stroke(i, 300, 3840, 2160));
        var flat = new JsonSerializerOptions(SceneSerializer.Options) { WriteIndented = false };
        var points = new JsonSerializerOptions(SceneSerializer.Options); points.Converters.Add(new PointsOnOneLine());
        foreach (var (name, label, o) in new[] { ("now", "글: 지금(점 하나에 네 줄)", new JsonSerializerOptions(SceneSerializer.Options)), ("flat", "글: 모두 한 줄", flat), ("points", "글: 점만 한 줄", points) })
        {
            var text = JsonSerializer.Serialize(SceneSerializer.ToDocument(doc), o);
            measure("json." + name, $"{label}, {Encoding.UTF8.GetByteCount(text) / 1024.0 / 1024:0.00} MB", null, _ => JsonSerializer.Serialize(SceneSerializer.ToDocument(doc), o));
        }

        // ── 파일을 바꿔치기 ──
        var small = new string('x', 200_000);
        void Swap(string name, string label, bool flush, bool replace)
        {
            var path = File_(".json"); File.WriteAllText(path, small);
            measure("swap." + name, label, null, _ =>
            {
                using (var fs = new FileStream(path + ".tmp", FileMode.Create)) { fs.Write(Encoding.UTF8.GetBytes(small)); if (flush) fs.Flush(true); }
                if (replace) File.Replace(path + ".tmp", path, null, true); else File.Move(path + ".tmp", path, true);
            }, 5);
        }
        Swap("now", "바꿔치기: 지금(File.Replace)", false, true);
        Swap("move", "바꿔치기: 이름 바꾸기 한 번", false, false);
        Swap("replace.flush", "바꿔치기: 디스크까지 쓴 뒤 File.Replace", true, true);
        Swap("move.flush", "바꿔치기: 디스크까지 쓴 뒤 이름 바꾸기", true, false);

        // ── 합친 그림 만들기: 어디에 시간이 드나 ──
        var state = new SceneState(); for (int i = 0; i < 20; i++) state.Objects.Add(Screens.Stroke(i, 300, 3840, 2160));
        measure("flatten.now", "합치기: 지금", null, _ => Renderer.Flatten(screen, state));
        measure("flatten.empty", "합치기: 판서 없이", null, _ => Renderer.Flatten(screen, new SceneState()));
        measure("flatten.copy", "합치기: 마지막에 옮겨 담는 일만", null, _ => PixelTools.Copy(screen));
        foreach (var mode in new[] { BitmapScalingMode.HighQuality, BitmapScalingMode.LowQuality, BitmapScalingMode.NearestNeighbor })
            measure("flatten." + mode, "합치기: 원본을 옮길 때 " + mode, null, _ =>
            {
                var v = new DrawingVisual(); RenderOptions.SetBitmapScalingMode(v, mode);
                using (var dc = v.RenderOpen()) Renderer.RenderScene(dc, screen, state);
                var rtb = new RenderTargetBitmap(3840, 2160, 96, 96, PixelFormats.Pbgra32); rtb.Render(v); PixelTools.Copy(rtb);
            });
        measure("flatten.overlay", "합치기: 판서만 그려 원본 픽셀에 직접 얹기", null, _ => Overlay(screen, state));
        measure("flatten.strokes", "합치기: 판서만 빈 바탕에", null, _ =>
        {
            var v = new DrawingVisual(); using (var dc = v.RenderOpen()) foreach (var a in state.Objects) Renderer.DrawAnnot(dc, a);
            new RenderTargetBitmap(3840, 2160, 96, 96, PixelFormats.Pbgra32).Render(v);
        });
    }

    /// <summary>PNG 를 직접 쓴다. filter: 0 그대로, 1 왼쪽과의 차이, 2 윗줄과의 차이, 9 줄마다 가장 고른 것.</summary>
    internal static unsafe byte[] OwnPng(BitmapSource bmp, CompressionLevel level, int filter)
    {
        int w = bmp.PixelWidth, h = bmp.PixelHeight, stride = w * 4, line = w * 3;
        var src = new byte[stride]; var cur = new byte[line]; var prev = new byte[line]; var row = new byte[line + 1];
        row[0] = (byte)filter;
        using var body = new MemoryStream();
        using (var z = new ZLibStream(body, level, true))
            for (int y = 0; y < h; y++)
            {
                bmp.CopyPixels(new(0, y, w, 1), src, stride, 0);
                for (int i = 0, k = 0; i < stride; i += 4, k += 3) { cur[k] = src[i + 2]; cur[k + 1] = src[i + 1]; cur[k + 2] = src[i]; }
                void Filter(int f) { row[0] = (byte)f; for (int k = 0; k < line; k++) row[k + 1] = f switch { 1 => (byte)(cur[k] - (k >= 3 ? cur[k - 3] : 0)), 2 => (byte)(cur[k] - prev[k]), _ => cur[k] }; }
                if (filter < 9) Filter(filter);
                else
                {
                    long best = long.MaxValue; int pick = 0;
                    for (int f = 0; f < 3; f++)
                    {
                        Filter(f); long sum = 0;
                        for (int k = 1; k <= line; k++) sum += Math.Abs((int)(sbyte)row[k]);
                        if (sum < best) { best = sum; pick = f; }
                    }
                    Filter(pick);
                }
                z.Write(row);
                (cur, prev) = (prev, cur);
            }
        return body.ToArray(); // 머리말과 검사값은 크기와 시간에 거의 들지 않아 뺐다
    }

    /// <summary>그림을 가로 띠로 나누어 동시에 압축한다.</summary>
    private static byte[] Bands(BitmapSource bmp, int parts)
    {
        int w = bmp.PixelWidth, h = bmp.PixelHeight, stride = w * 4;
        var px = new byte[stride * h]; bmp.CopyPixels(px, stride, 0);
        var outs = new MemoryStream[parts];
        Parallel.For(0, parts, p =>
        {
            var o = outs[p] = new MemoryStream(); var row = new byte[w * 3 + 1];
            using var z = new DeflateStream(o, CompressionLevel.Optimal, true);
            for (int y = h * p / parts; y < h * (p + 1) / parts; y++)
            {
                for (int i = y * stride, k = 1, e = i + stride; i < e; i += 4, k += 3) { row[k] = px[i + 2]; row[k + 1] = px[i + 1]; row[k + 2] = px[i]; }
                z.Write(row);
            }
        });
        return outs.SelectMany(o => o.ToArray()).ToArray();
    }

    private static unsafe BitmapSource Overlay(BitmapSource image, SceneState state)
    {
        int w = image.PixelWidth, h = image.PixelHeight, stride = w * 4;
        nuint size = (nuint)((long)stride * h);
        byte* px = (byte*)System.Runtime.InteropServices.NativeMemory.Alloc(size);
        try
        {
            image.CopyPixels(new(0, 0, w, h), (IntPtr)px, (int)size, stride);
            var v = new DrawingVisual(); using (var dc = v.RenderOpen()) foreach (var a in state.Objects) Renderer.DrawAnnot(dc, a);
            var b = v.ContentBounds; b.Inflate(2, 2); b.Intersect(new System.Windows.Rect(0, 0, w, h));
            int bx = (int)b.X, by = (int)b.Y, bw = Math.Min(w, (int)Math.Ceiling(b.Right)) - bx, bh = Math.Min(h, (int)Math.Ceiling(b.Bottom)) - by;
            v.Transform = new TranslateTransform(-bx, -by);
            var rtb = new RenderTargetBitmap(bw, bh, 96, 96, PixelFormats.Pbgra32); rtb.Render(v);
            var row = new byte[bw * 4];
            for (int y = 0; y < bh; y++)
            {
                rtb.CopyPixels(new(0, y, bw, 1), row, bw * 4, 0);
                byte* d = px + (long)(y + by) * stride + bx * 4;
                for (int i = 0; i < row.Length; i += 4, d += 4)
                {
                    int k = 255 - row[i + 3];
                    if (k == 255) continue;
                    d[0] = (byte)(row[i] + (d[0] * k + 127) / 255); d[1] = (byte)(row[i + 1] + (d[1] * k + 127) / 255); d[2] = (byte)(row[i + 2] + (d[2] * k + 127) / 255);
                }
            }
            return PixelTools.FromMemory((IntPtr)px, w, h);
        }
        finally { System.Runtime.InteropServices.NativeMemory.Free(px); }
    }

    private sealed class PointsOnOneLine : JsonConverter<List<Pt>>
    {
        public override List<Pt>? Read(ref Utf8JsonReader reader, Type t, JsonSerializerOptions o) => throw new NotSupportedException();
        public override void Write(Utf8JsonWriter writer, List<Pt> value, JsonSerializerOptions o)
        {
            using var ms = new MemoryStream(value.Count * 48);
            using (var w = new Utf8JsonWriter(ms))
            {
                w.WriteStartArray();
                foreach (var p in value) { w.WriteStartObject(); w.WriteNumber("x", p.X); w.WriteNumber("y", p.Y); w.WriteEndObject(); }
                w.WriteEndArray();
            }
            writer.WriteRawValue(ms.GetBuffer().AsSpan(0, (int)ms.Length), true);
        }
    }
}

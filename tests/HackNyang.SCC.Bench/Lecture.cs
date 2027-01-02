using System.Diagnostics;
using System.Runtime.InteropServices;
using System.IO;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Capture;
using HackNyang.SCC.Session;
using HackNyang.SCC.UI;

namespace HackNyang.SCC.Bench;

internal static partial class Program
{
    // 새 프로세스마다 한 번. 합성 GDI 버퍼가 준비된 시점부터 장면 생성까지, 창은 열지 않는다.
    private static unsafe void First()
    {
        int size = W4 * H4 * 4;
        var mem = NativeMemory.Alloc((nuint)size);
        try
        {
            new Span<uint>(mem, size / 4).Fill(0x00123456);
            var watch = Stopwatch.StartNew();
            var black = ScreenCapturer.LooksBlack(new ReadOnlySpan<byte>(mem, size), W4, H4);
            var image = PixelTools.FromGdi((IntPtr)mem, W4, H4);
            var scene = new RecallStore().CreateScene(new CaptureResult
            {
                Image = image, ScreenRect = new(0, 0, W4, H4), CapturedAt = DateTime.Now, LooksBlack = black
            });
            watch.Stop();
            GC.KeepAlive(scene);
            Console.WriteLine(watch.Elapsed.TotalMilliseconds);
        }
        finally { NativeMemory.Free(mem); }
    }

    // 장수마다 새 프로세스에서 측정. 디스크에 쓴 강의를 다시 열어 목록 첫 화면과 두 장 맞바꾸기를 잰다.
    private static void Lecture(int count)
    {
        if (count < 2) throw new ArgumentOutOfRangeException(nameof(count));
        Small(0, 5).Pixels.Settle();
        SessionWindow.MakeThumbnail(Small(0, 5), 200);
        double start = Private();
        var project = LectureSession.Create(Temp, "합성 강의");
        for (int i = 0; i < count; i++)
        {
            var scene = Small(i, 5);
            project.Track(scene);
            scene.Pixels.Settle();
        }
        double recorded = Private() - start;
        Console.WriteLine($"{count} recorded={recorded:F1} MiB");
        string folder = project.Folder;
        project = null!;
        start = Private();
        var timer = Stopwatch.StartNew();
        var opened = LectureSession.Open(folder);
        var load = timer.Elapsed.TotalMilliseconds;
        var previews = opened.Scenes.Take(8).Select(s => SessionWindow.MakeThumbnail(s, 200)).ToList();
        timer.Stop();
        var ready = timer.Elapsed.TotalMilliseconds;
        double retained = Private() - start;
        foreach (var s in opened.Scenes.Skip(previews.Count).Take(24 - previews.Count))
            previews.Add(SessionWindow.MakeThumbnail(s, 200));
        double cache = Private() - start;
        long bitmapBytes = previews.Sum(b => (long)b.PixelWidth * b.PixelHeight * 4);
        var json = Stopwatch.StartNew();
        var texts = opened.Scenes.Select(s => File.ReadAllText(Path.Combine(s.ProjectFolder!, "scene.json"))).ToList();
        double read = json.Elapsed.TotalMilliseconds;
        foreach (var text in texts) SceneSerializer.Deserialize(text);
        double parse = json.Elapsed.TotalMilliseconds - read;
        var list = opened.Scenes.ToList();
        (list[0], list[1]) = (list[1], list[0]);
        timer.Restart();
        opened.Reorder(list);
        timer.Stop();
        Console.WriteLine($"{count} load={load:F1}ms ready={ready:F1}ms previews={previews.Count} retained={retained:F1}MiB swap={timer.Elapsed.TotalMilliseconds:F1}ms cache={cache:F1}MiB bitmapBytes={bitmapBytes} read={read:F1}ms parse={parse:F1}ms");
        GC.KeepAlive(previews);
        GC.KeepAlive(opened);
    }
}

using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Capture;
using HackNyang.SCC.Core;
using HackNyang.SCC.Session;

namespace HackNyang.SCC.Bench;

public sealed record Metric(string Name, string Label, string Unit, double Median, double Min, double Max, int Runs);
public sealed record Report(string Version, string Date, string Os, int Cpus, List<Metric> Metrics);

/// <summary>
/// 재는 명령.
///   dotnet run -c Release (project tests/HackNyang.SCC.Bench) [--repeat 9] [--only 이름의일부] [--out 결과.json]
///   ... --compare 전.json 후.json     두 결과를 표로 견준다
/// 창을 띄우지 않고, 화면도 클립보드도 건드리지 않는다. 파일은 임시 폴더에만 쓰고 지운다.
/// </summary>
internal static partial class Program
{
    private const int W4 = 3840, H4 = 2160;
    private static readonly string Temp = Path.Combine(Path.GetTempPath(), "scc-bench-" + Environment.ProcessId);
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly List<Metric> Results = new();
    private static int _repeat = 9;
    private static string _only = "";

    [STAThread]
    public static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        AppInfo.DataFolder = Path.Combine(Temp, "data");
        string? Arg(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        if (args is ["--compare", var before, var after]) { Compare(before, after); return 0; }
        try
        {
            if (args is ["--boundary", var testRoot, var boundary]) { Boundary(testRoot, boundary); return 0; }
            if (Arg("--repeat-class") is { } csv) { RepeatClass(csv); return 0; }
            if (Arg("--sample") is { } root) { ComposeSample(root); return 0; }
            if (args.Contains("--layout"))
            {
                try { LayoutChecks.Run(Temp); return 0; }
                catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
            }
            if (args.Contains("--first")) { First(); return 0; }
            if (Arg("--lecture") is { } count) { Lecture(int.Parse(count)); return 0; }
            if (Arg("--keep-saving") is { } folder) { KeepSaving(folder); return 0; }
            if (Arg("--memory") is { } kind) { Console.WriteLine(MemoryCase(kind)); return 0; }
            _repeat = int.Parse(Arg("--repeat") ?? "9"); _only = Arg("--only") ?? "";
            Directory.CreateDirectory(Temp);
            if (args.Contains("--candidates")) Candidates.Run(Measure, Temp); else RunAll();
            var report = new Report(AppInfo.Version, DateTime.Now.ToString("yyyy-MM-dd"), RuntimeInformation.OSDescription, Environment.ProcessorCount, Results);
            if (Arg("--out") is { } file) File.WriteAllText(file, JsonSerializer.Serialize(report, Json));
            Console.WriteLine("\n| 무엇 | 가운데 값 | 가장 작은 값 | 가장 큰 값 |\n|---|---|---|---|");
            foreach (var m in Results) Console.WriteLine($"| {m.Label} | {m.Median:0.##} {m.Unit} | {m.Min:0.##} | {m.Max:0.##} |");
            return 0;
        }
        finally { try { Directory.Delete(Temp, true); } catch { } }
    }

    /// <summary>한 번은 버리고(처음에는 코드가 준비되지 않았다) 여러 번 재어 가운데 값을 남긴다. 준비는 시간에 넣지 않는다.</summary>
    internal static void Measure(string name, string label, Func<object?>? prepare, Action<object?> run, int inner = 1)
    {
        if (!name.Contains(_only)) return;
        var times = new List<double>();
        for (int i = -1; i < _repeat; i++)
        {
            var state = prepare?.Invoke();
            GC.Collect(); GC.WaitForPendingFinalizers();
            long t = Stopwatch.GetTimestamp();
            for (int k = 0; k < inner; k++) run(state);
            if (i >= 0) times.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds / inner);
        }
        Add(name, label, "ms", times);
    }

    private static void Add(string name, string label, string unit, List<double> values)
    {
        if (Environment.GetEnvironmentVariable("SCC_BENCH_RAW") is { Length: > 0 } raw)
            File.AppendAllText(raw, JsonSerializer.Serialize(new { name, unit, values }) + Environment.NewLine);
        values.Sort();
        int n = values.Count;
        var m = new Metric(name, label, unit, (values[(n - 1) / 2] + values[n / 2]) / 2, values[0], values[^1], n);
        Results.Add(m);
        Console.Error.WriteLine($"{m.Label}: {m.Median:0.##} {unit} ({m.Min:0.##}~{m.Max:0.##})");
    }

    private static unsafe void RunAll()
    {
        BitmapSource? made = null, wide = null;
        BitmapSource Four() => made ??= Screens.Make(W4, H4, 1);
        BitmapSource Fresh() => PixelTools.Copy(Four());

        // 멈춘 화면: 화면을 베낀 다음 창을 띄우기 전까지 하는 일
        CaptureResult Cap(BitmapSource b) => new() { Image = b, ScreenRect = new(0, 0, b.PixelWidth, b.PixelHeight), CapturedAt = DateTime.Now };
        void Prepare(BitmapSource from, RecallStore recall)
        {
            int size = from.PixelWidth * from.PixelHeight * 4;
            var mem = Buffers.Get(from, size);
            ScreenCapturer.LooksBlack(new ReadOnlySpan<byte>((void*)mem, size), from.PixelWidth, from.PixelHeight);
            recall.CreateScene(Cap(PixelTools.FromGdi(mem, from.PixelWidth, from.PixelHeight)));
        }
        Measure("freeze.new", "멈추기 준비, 4K 한 대", () => new RecallStore(), s => Prepare(Four(), (RecallStore)s!));
        Measure("freeze.wide", "멈추기 준비, 4K 두 대를 한 번에", () => new RecallStore(), s => Prepare(wide ??= Screens.Make(W4 * 2, H4, 2), (RecallStore)s!));
        wide = null; Buffers.Free();
        Measure("freeze.same", "멈추기 준비, 방금 판서한 화면을 다시(4K)", () =>
        {
            var r = new RecallStore();
            var scene = r.CreateScene(Cap(Fresh())); scene.Apply(st => st.Objects.Add(new RectAnnot())); r.Offer(scene);
            scene.Pixels.Settle(); GC.Collect(); GC.WaitForPendingFinalizers();
            return r;
        }, s => Prepare(Four(), (RecallStore)s!));

        // 판서 한 획
        Measure("pen.move", "펜을 한 번 움직일 때(점 600개짜리 획)", () => Screens.Stroke(7, 600, W4, H4), s =>
        {
            var all = ((StrokeAnnot)s!).Points; var live = new StrokeAnnot { Width = 4, Points = { all[0] } }; var v = new DrawingVisual();
            for (int i = 1; i < all.Count; i++) { live.Points.Add(all[i]); using var dc = v.RenderOpen(); Renderer.DrawAnnot(dc, live); }
        });
        ScaleLast(600);
        Measure("pen.up", "획을 마칠 때(앞서 그은 획 200개)", () => Busy(200), s => Finish((Scene)s!, 900));
        Measure("undo", "실행 취소 한 번(앞서 그은 획 200개)", () => Busy(200), s => { var c = (Scene)s!; c.Undo(); Draw(c); });
        Measure("mosaic", "모자이크 1200×700", () => Fresh(), s => Renderer.Mosaic((BitmapSource)s!, new(100, 100, 1200, 700), 12));

        // 저장
        Measure("save.first", "장면을 처음 저장(4K 원본과 판서)", () => { var c = Busy(20); return c; }, s => SceneSerializer.SaveToFolder((Scene)s!, NewFolder()));
        Measure("save.again", "그린 것만 다시 저장(획 200개)", () => { var c = Busy(200); SceneSerializer.SaveToFolder(c, NewFolder()); return c; }, s => SceneSerializer.SaveToFolder((Scene)s!, ((Scene)s!).ProjectFolder!));
        Measure("save.png", "그림으로 저장(4K, 합치기부터 파일까지)", () => Busy(20), s => SceneSerializer.SavePng(Renderer.Flatten(((Scene)s!).Image, ((Scene)s!).State), Path.Combine(NewFolder(), "a.png")));
        Measure("copy", "복사할 그림 만들기(4K)", () => Busy(20), s => Renderer.Flatten(((Scene)s!).Image, ((Scene)s!).State));
        Measure("settle", "쉬는 장면 줄이기(4K 한 장)", () => new SceneImage(Fresh()), s => ((SceneImage)s!).Settle());
        Measure("reopen", "줄여 둔 장면 다시 열기(4K 한 장)", () => { var p = new SceneImage(Fresh()); p.Settle(); GC.Collect(); GC.WaitForPendingFinalizers(); return p; }, s => ((SceneImage)s!).Get());
        Measure("export", "학생용 내보내기(1080p 장면 10개)", () => Enumerable.Range(0, 10).Select(i => Small(i, 6)).ToList(), s => Exporter.ExportStudent("재기", (List<Scene>)s!, NewFolder(), true, true));

        // 메모리는 앞에서 쓴 것이 섞이지 않게 매번 새 프로세스에서 잰다.
        Memory("mem.recall100", "장면 100개, 세션 없이(1080p)", "recall");
        Memory("mem.session100", "장면 100개, 세션에 저장한 뒤(1080p)", "session");
        Memory("mem.strokes", "한 화면에 300획을 그은 뒤 늘어난 메모리", "strokes");
    }

    private static class Buffers
    {
        private static readonly Dictionary<BitmapSource, IntPtr> Made = new();
        public static unsafe IntPtr Get(BitmapSource b, int size)
        {
            if (Made.TryGetValue(b, out var p)) return p;
            p = (IntPtr)NativeMemory.Alloc((nuint)size);
            b.CopyPixels(new(0, 0, b.PixelWidth, b.PixelHeight), p, size, b.PixelWidth * 4);
            return Made[b] = p;
        }
        public static unsafe void Free() { foreach (var p in Made.Values) NativeMemory.Free((void*)p); Made.Clear(); }
    }

    private static void ScaleLast(int by)
    {
        if (Results.Count == 0 || Results[^1].Name != "pen.move") return;
        var m = Results[^1];
        Results[^1] = m with { Median = m.Median / by, Min = m.Min / by, Max = m.Max / by };
    }

    private static int _folder;
    private static string NewFolder() { var d = Path.Combine(Temp, "f" + _folder++); Directory.CreateDirectory(d); return d; }

    private static Scene Busy(int strokes)
    {
        var c = new Scene { Image = Screens.Make(W4, H4, 3) };
        for (int i = 0; i < strokes; i++) { var s = Screens.Stroke(i, 300, W4, H4); s.Id = c.NewId(); c.Apply(st => st.Objects.Add(s)); }
        Draw(c);
        return c;
    }

    private static Scene Small(int seed, int strokes)
    {
        var c = new Scene { Image = Screens.Make(1920, 1080, seed), Title = "장면 " + seed };
        for (int i = 0; i < strokes; i++) { var s = Screens.Stroke(seed * 100 + i, 200, 1920, 1080); s.Id = c.NewId(); c.Apply(st => st.Objects.Add(s)); }
        return c;
    }

    private static readonly DrawingVisual Surface = new();
    private static void Draw(Scene c) { using var dc = Surface.RenderOpen(); Renderer.RenderScene(dc, c.Image, c.State); }
    private static void Finish(Scene c, int seed) { var s = Screens.Stroke(seed, 300, W4, H4); s.Id = c.NewId(); c.Apply(st => st.Objects.Add(s)); Draw(c); }

    /// <summary>꺼질 때까지 저장을 되풀이하고, 저장이 끝난 번호를 한 줄씩 적는다. 시험(KillRules)이 아무 때나 강제로 끝내고 무엇이 남았는지 본다.</summary>
    private static void KeepSaving(string folder)
    {
        var store = new SettingsStore(folder); store.Load();
        var session = LectureSession.Create(folder, "강의");
        var scene = Small(1, 3); session.Track(scene);
        for (int n = 1; ; n++)
        {
            scene.Title = n.ToString(); scene.Dirty = true;
            session.SaveScene(scene);
            SceneSerializer.SavePng(n % 2 == 0 ? scene.Image : Screens.Photo(200, 100), Path.Combine(folder, "shot.png"));
            store.Current.Save.Pattern = "n" + n; if (!store.Save()) return;
            Console.WriteLine(n); Console.Out.Flush();
        }
    }

    // ───────────── 메모리 ─────────────

    private static void Memory(string name, string label, string kind)
    {
        if (!name.Contains(_only)) return;
        var values = new List<double>();
        for (int i = 0; i < Math.Min(_repeat, 5); i++)
        {
            var host = Environment.ProcessPath!;
            var info = new ProcessStartInfo(host) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            if (Path.GetFileNameWithoutExtension(host) == "dotnet") info.ArgumentList.Add(typeof(Program).Assembly.Location);
            info.ArgumentList.Add("--memory"); info.ArgumentList.Add(kind);
            using var p = Process.Start(info)!;
            var text = p.StandardOutput.ReadToEnd().Trim();
            p.WaitForExit();
            values.Add(double.Parse(text, System.Globalization.CultureInfo.InvariantCulture));
        }
        Add(name, label, "MB", values);
    }

    private static double Private()
    {
        for (int i = 0; i < 3; i++) { GC.Collect(2, GCCollectionMode.Aggressive, true, true); GC.WaitForPendingFinalizers(); }
        using var p = Process.GetCurrentProcess();
        return p.PrivateMemorySize64 / 1048576.0;
    }

    private static string MemoryCase(string kind)
    {
        Directory.CreateDirectory(Temp);
        var keep = new List<Scene>();
        Small(1, 2).Pixels.Settle(); // 처음 한 번 쓰는 부품은 빼고 잰다
        Draw(Small(2, 2));
        double start = Private();
        if (kind == "strokes")
        {
            var c = new Scene { Image = Screens.Make(1920, 1080, 1) };
            start = Private();
            for (int i = 0; i < 300; i++) { var s = Screens.Stroke(i, 300, 1920, 1080); s.Id = c.NewId(); c.Apply(st => st.Objects.Add(s)); }
            keep.Add(c);
        }
        else for (int i = 0; i < 100; i++)
        {
            var c = Small(i, 5);
            if (kind == "session") SceneSerializer.SaveToFolder(c, Path.Combine(Temp, "s" + i));
            c.Pixels.Settle();
            keep.Add(c);
        }
        double used = Private() - start;
        GC.KeepAlive(keep);
        return used.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
    }

    // ───────────── 견주기 ─────────────

    private static void Compare(string before, string after)
    {
        var a = JsonSerializer.Deserialize<Report>(File.ReadAllText(before), Json)!;
        var b = JsonSerializer.Deserialize<Report>(File.ReadAllText(after), Json)!;
        Console.WriteLine($"| 무엇 | {a.Version} | {b.Version} | 바뀐 정도 |\n|---|---|---|---|");
        foreach (var x in a.Metrics)
        {
            if (b.Metrics.FirstOrDefault(m => m.Name == x.Name) is not { } y) continue;
            // 두 결과의 폭이 겹치면 차이가 아니라 흔들림일 수 있다.
            bool same = x.Min <= y.Max && y.Min <= x.Max;
            Console.WriteLine($"| {x.Label} | {x.Median:0.##} {x.Unit} | {y.Median:0.##} {y.Unit} | {(same ? "오차 안" : $"{(y.Median / x.Median - 1) * 100:+0;-0}%")} |");
        }
    }
}

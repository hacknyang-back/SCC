using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Overlay;
using HackNyang.SCC.Session;

namespace HackNyang.SCC.Bench;

internal static partial class Program
{
    [DllImport("user32.dll")] private static extern int GetGuiResources(IntPtr handle, int kind);

    private static void RepeatClass(string report)
    {
        var lecture = LectureSession.SelectedOnly(Temp);
        var recall = new RecallStore();
        using var proc = Process.GetCurrentProcess();
        using var csv = new StreamWriter(report, false) { AutoFlush = true };
        csv.WriteLine("cycle,ms,private,working,heap,handles,threads,gdi,user,recall,scenes");
        void Record(int i, double ms)
        {
            proc.Refresh();
            csv.WriteLine(FormattableString.Invariant($"{i},{ms:F3},{proc.PrivateMemorySize64},{proc.WorkingSet64},{GC.GetTotalMemory(false)},{proc.HandleCount},{proc.Threads.Count},{GetGuiResources(proc.Handle,0)},{GetGuiResources(proc.Handle,1)},{recall.Scenes.Count},{lecture.Scenes.Count}"));
        }
        Record(0, 0);
        Scene? previous = null;
        for (int n = 1; n <= 100; n++)
        {
            var watch = Stopwatch.StartNew();
            var s = new Scene { Image = Screens.Make(960, 540, n), Title = $"실습 {n}" };
            var mark = Screens.Stroke(n, 60, 960, 540);
            s.Apply(st => st.Objects.Add(mark));
            s.Apply(st => st.Objects.Add(new RedactAnnot { Rect = new(37, 30, 137, 30) }));
            recall.Offer(s);
            var pan = ViewTransform.Fit(960, 540, 800, 450, 1).ZoomAt(new Point(400, 225), 2);
            if (pan.ToImage(new Point(400, 225)).X != 480) throw new InvalidOperationException("zoom");
            var hits = Eraser.Targets(s.State.Objects, mark.Points[0], 10, false);
            if (!hits.Contains(mark)) throw new InvalidOperationException("erase");
            s.Apply(st => st.Objects.Remove(mark));
            if (!s.StepInk(false) || !s.HasMasks) throw new InvalidOperationException("undo");
            _ = Renderer.Flatten(s.Image, s.DisplayState(true));
            var board = FreezeWindow.BlankBoard(960, 540, n % 2 == 0);
            board.Apply(st => st.Objects.Add(new NumberAnnot { Value = n }));
            _ = Renderer.Flatten(board.Image, board.State);
            if (previous != null) _ = Comparison.Render(s, previous);
            if (n % 10 == 0)
            {
                lecture.Collect(s, false);
                lecture.FlushAsync().GetAwaiter().GetResult();
                if (lecture.Unsaved != 0) throw new IOException(lecture.SaveError);
                _ = Exporter.ExportStudent("실습", lecture.Scenes, Path.Combine(Temp, "결과"), true, true);
            }
            s.Pixels.Settle();
            previous = s;
            if (recall.Scenes.Count > 12) throw new InvalidOperationException("recall");
            Record(n, watch.Elapsed.TotalMilliseconds);
        }
        lecture.End();
        recall.Clear();
        var opened = LectureSession.Open(lecture.Folder);
        if (opened.Unreadable != 0 || !opened.Scenes.Select(s => s.Title).SequenceEqual(Enumerable.Range(1, 10).Select(i => $"실습 {i*10}")))
            throw new InvalidOperationException("누락·중복");
        Private();
        Record(101, 0);
    }
}

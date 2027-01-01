using System.IO;
using System.Diagnostics;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Session;

namespace HackNyang.SCC.Bench;

internal static partial class Program
{
    // 3판 모두 같은 파일, 같은 순서, 같은 합성 그림을 읽는다. 이 시험의 출력 폴더만 쓴다.
    private static void StageCosts(string root, string version, int round)
    {
        var folder = Path.Combine(root, "session");
        if (round == 0)
        {
            var p = LectureSession.Create(root, "session");
            for (int i = 0; i < 300; i++)
            {
                var scene = Small(i, 5);
                p.Track(scene);
                scene.Pixels.Settle();
            }
            p.End();
            return;
        }
        void Time(string what, Action action, int trial)
        {
            long t = Stopwatch.GetTimestamp();
            action();
            double elapsed = Stopwatch.GetElapsedTime(t).TotalMilliseconds;
            if (trial != 0)
                Console.WriteLine(FormattableString.Invariant($"{version},{round},{trial},{what},{elapsed:F4}"));
        }
        var initial = LectureSession.Open(folder);
        if (initial.Unreadable != 0 || initial.Scenes.Count != 300) throw new Exception("invalid input");
        var dirs = initial.Scenes.Select(s => s.ProjectFolder!).ToArray();
        var paths = dirs.Select(d => Path.Combine(d, "scene.json")).ToArray();
        var originals = dirs.Select(d => Path.Combine(d, "original.png")).ToArray();
        var links = dirs.SelectMany((d,i) => new[] { Path.GetDirectoryName(d)!, d, paths[i], originals[i] }).ToArray();
        for (int i = 0; i <= 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Time("open", () => {
                var p = LectureSession.Open(folder);
                if (p.Unreadable != 0 || p.Scenes.Count != 300) throw new Exception("missing scene");
            }, i);
            // 다음 네 값은 캐시가 있는 상태에서 별도 측정한 구성 비용이다. 더해도 open 값이 되지 않는다.
            Time("fourAttributes", () => {
                foreach (var file in links)
                    if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) throw new IOException("link");
            }, i);
            string[] input = [];
            Time("readJson", () => input = paths.Select(s => File.ReadAllText(s)).ToArray(), i);
            Time("parseJson", () => { foreach (var text in input) _ = SceneSerializer.Deserialize(text); }, i);
            Time("pngHeader", () => { foreach (var path in originals) _ = SceneImage.FromFile(path); }, i);
            for (int j = 0; j < 4; j++)
            {
                var image = Busy(20);
                var target = NewFolder();
                Time("saveFirst", () => SceneSerializer.SaveToFolder(image, target), i);
                Time("flatten", () => Renderer.Flatten(image.Image, image.State), i);
            }
        }
    }
}

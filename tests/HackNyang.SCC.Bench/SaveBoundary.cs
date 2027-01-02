using System.IO;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Session;

namespace HackNyang.SCC.Bench;

internal static partial class Program
{
    // 이 시험이 만든 자료만 다룬다. 부모 시험이 지정한 경계에서 이 자식만 끝낸다.
    private static void Boundary(string testRoot, string boundary)
    {
        void Pause(string phase)
        {
            if (phase != boundary) return;
            Console.WriteLine(phase);
            Console.Out.Flush();
            Thread.Sleep(60000);
        }
        var p = LectureSession.Create(testRoot, "project");
        p.Track(new Scene { Image = Screens.Make(800, 480, 0), Title = "committed" });
        var s = new Scene { Image = Screens.Make(800, 480, 1), Title = "second" };
        s.Apply(st => st.Objects.Add(new RedactAnnot { Rect = new(25, 25, 90, 40) }));
        p.Add(s);
        SceneSerializer.SavePng(s.Image, Path.Combine(s.ProjectFolder!, "original.png"));
        Pause("original");
        SceneSerializer.SaveToFolder(s, s.ProjectFolder!);
        Pause("scene");
        p.SaveProject();
        Pause("index");
        Exporter.ExportStudent("합성", p.Scenes, Path.Combine(testRoot, "student"), true, true,
            publish: commit => { Pause("before"); commit(); Pause("after"); });
    }
}

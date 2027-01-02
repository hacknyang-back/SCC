using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Core;
using HackNyang.SCC.Session;

namespace HackNyang.SCC.Bench;

internal static partial class Program
{
    // 같은 시험 코드를 각 버전의 벤치에만 넣고, 실행할 때마다 파일을 새로 연다.
    private static void Compatibility(string folder, string phase, bool toolbar)
    {
        var store = new SettingsStore(Path.Combine(folder, "profile"));
        var s = store.Load();
        var root = Path.Combine(folder, "projects");
        if (phase == "make")
        {
            s.Hotkeys.Annotation["pen"] = "F3";
            s.Pen.WidthDip = 7;
#if !V020
            if (toolbar) s.Toolbar.Items = [new("arrow"), new("pen", true, true), new("text")];
#endif
            if (!store.Save()) throw new IOException("settings");
            var p = LectureSession.Create(root, "course");
            var bmp = BitmapSource.Create(120, 80, 96, 96, PixelFormats.Bgr32, null, new byte[120 * 80 * 4], 480);
            bmp.Freeze();
            var a = new Scene { Image = bmp, Title = "기준", Notes = "PRIVATE" };
            a.Apply(st => st.Objects.Add(new RedactAnnot { Rect = new(30, 20, 21, 17), Color = "#888888" }));
            p.Track(a);
            p.End();
            return;
        }
        bool edited = phase == "edited";
        if (s.Hotkeys.Annotation["pen"] != "F3" || s.Pen.WidthDip != (edited ? 8 : 7)) throw new Exception("settings mismatch");
#if !V020
        if (toolbar && (s.Toolbar.Items[0].Id != "arrow" || s.Toolbar.Items[1] != new ToolbarItem("pen", true, true)
            || s.Toolbar.Items[2].Id != "text")) throw new Exception("toolbar mismatch");
#endif
        var project = LectureSession.Open(Path.Combine(root, "course"));
        var scene = project.Scenes.Single();
        if (project.Unreadable != 0 || scene.Title != (edited ? "수정" : "기준") || scene.Notes != "PRIVATE" ||
            !scene.HasMasks || scene.State.Objects.Count != (edited ? 2 : 1)) throw new Exception("lecture mismatch");
        var pixels = Renderer.Flatten(scene.Image, scene.State);
        var color = new byte[4];
        pixels.CopyPixels(new System.Windows.Int32Rect(35, 25, 1, 1), color, 4, 0);
        if (color[0] != 136) throw new Exception("unprotected");
        if (phase == "edit")
        {
            s.Pen.WidthDip = 8;
            if (!store.Save()) throw new IOException("settings update");
            scene.Title = "수정";
            scene.Apply(st => st.Objects.Add(new LineAnnot { P1 = new(2, 60), P2 = new(90, 60) }));
            project.SaveScene(scene);
            project.End();
        }
        Console.WriteLine(phase + " OK");
    }
}

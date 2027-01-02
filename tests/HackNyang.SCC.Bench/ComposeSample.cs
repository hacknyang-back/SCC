using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Session;

namespace HackNyang.SCC.Bench;

internal static partial class Program
{
    // 명령은 예시 문자열이다. 컨테이너나 셸을 실행하지 않는다.
    private static void ComposeSample(string root)
    {
        string[] titles = ["Compose 설정 저장", "아직 이전 포트로 동작", "적용 후 다시 확인"];
        string[] descriptions = [
            "compose.yaml에서 호스트 포트를 8080에서 8081로 바꾸고 저장합니다. 컨테이너 포트는 80입니다.",
            "설정 파일을 저장해도 실행 중인 web 서비스는 여전히 8080을 사용합니다.",
            "서비스를 다시 만든 뒤 8081과 컨테이너 포트 80의 연결을 확인합니다."];
        string[] commands = ["docker compose config", "docker compose ps web", "docker compose up -d web\ndocker compose ps web"];
        string[][] output = [
            ["services:", "  web:", "    ports:", "      - \"8081:80\""],
            ["NAME         SERVICE     STATUS      PORTS", "lab-web-1    web         Up          8080->80/tcp"],
            ["[+] Running 1/1    web  Recreated", "NAME         SERVICE     STATUS      PORTS", "lab-web-1    web         Up          8081->80/tcp"]];
        var session = LectureSession.SelectedOnly(Temp);
        var hashes = new List<string>();
        for (int i = 0; i < 3; i++)
        {
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                void Text(string s, double x, double y, double size, string color, string font = "Consolas") =>
                    dc.DrawText(new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(font), size, Renderer.Brush(color), 1), new Point(x, y));
                dc.DrawRectangle(Renderer.Brush("#101D30"), null, new Rect(0, 0, 1120, 580));
                Text($"SCC   /   COMPOSE LAB                                      0{i+1}   /   03", 52, 32, 22, "#6EE7CA");
                Text(titles[i], 52, 82, 36, "#F2F6FF", "Malgun Gothic");
                dc.DrawRoundedRectangle(Renderer.Brush("#08121F"), null, new Rect(48, 160, 1024, 330), 16, 16);
                int y = 188;
                foreach (var line in commands[i].Split('\n')) { Text("$ " + line, 78, y, 26, "#86CBFF"); y += 40; }
                y += 14;
                foreach (var line in output[i]) { Text(line, 78, y, 27, "#EFF4F9"); y += 42; }
                Text("LAB-ONLY-SECRET", 72, 517, 18, "#FFFFFF");
                Text("SYNTHETIC TERMINAL    /    LOCAL EXAMPLE", 582, 517, 20, "#92A4B9");
            }
            var bmp = new RenderTargetBitmap(1120, 580, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(visual); bmp.Freeze();
            var scene = new Scene { Title = titles[i], Description = descriptions[i], Command = commands[i],
                Notes = "PRIVATE-SCC-NOTE", Image = PixelTools.Copy(bmp) };
            scene.Apply(s => s.Objects.Add(new RedactAnnot { Id = 1, Color = "#26394E", Rect = new(60, 510, 210, 40) }));
            scene.Apply(s => s.Objects.Add(new RectAnnot { Id = 2, Color = "#FFB649", Width = 3,
                Rect = i == 0 ? new(177, 364, 158, 43) : new(618, i == 1 ? 280 : 362, 199, 43) }));
            session.Collect(scene, false);
            using var expected = new MemoryStream();
            PngWriter.Write(expected, Renderer.Flatten(scene.Image, scene.State), together: true);
            hashes.Add(Convert.ToHexString(SHA256.HashData(expected.ToArray())) + $"  images/{i+1:000}.png");
        }
        session.End();
        Directory.CreateDirectory(root);
        var result = Exporter.ExportStudent("Compose 포트 변경 실습", LectureSession.Open(session.Folder).Scenes, Path.Combine(root, "Compose"), true, true);
        File.WriteAllLines(result.Folder + ".sha256", hashes, Encoding.ASCII);
        Console.WriteLine(result.Folder);
    }
}

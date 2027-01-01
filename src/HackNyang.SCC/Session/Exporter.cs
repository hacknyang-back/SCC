using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Core;

namespace HackNyang.SCC.Session;

/// <summary>
/// 학생용 교재 출력. 새 폴더에 허용한 파일만 쓴다:
/// README.md, index.html, images/NNN.png(+ 단계 프레임).
/// 넣지 않는 것: 강사 메모, 가리기 전 원본, 삭제한 주석, 개인 경로, 편집용 JSON.
/// 가리기는 모든 프레임에서 첫 프레임부터 픽셀로 확정된다.
/// </summary>
public static class Exporter
{
    public const int MaxFramesPerScene = 12;

    public sealed record ExportResult(string Folder, int Scenes, int Images, List<string> Files)
    {
        /// <summary>파일이 망가져 처음부터 열지 못해 빠진 장면 수.</summary>
        public int Missing { get; init; }
    }

    public sealed class StudentScene
    {
        public string Title { get; set; } = "";
        public string Description { get; set; } = "";
        public string Command { get; set; } = "";
        public List<string> Frames { get; set; } = new();
        public string Final { get; set; } = "";
    }

    public static ExportResult ExportStudent(string projectName, IList<Scene> scenes, string targetFolder, bool markdown, bool html, Action<int, int>? progress = null,
        bool stepsEnabled = true, CancellationToken cancel = default, Action<Action>? publish = null)
    {
        if (!markdown && !html) throw new ArgumentException("Markdown 또는 HTML 중 하나를 고르세요.");
        if (!scenes.Any(s => !s.Excluded)) throw new InvalidOperationException("내보낼 장면이 없습니다.");
        // 교재가 완성된 뒤 이름을 얻는다. 그사이 다른 내보내기가 만든 폴더에는 쓰지도 지우지도 않는다.
        var target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(targetFolder));
        var parent = Path.GetDirectoryName(target) ?? throw new ArgumentException("교재 폴더 이름이 필요합니다.");
        var staging = Path.Combine(parent, $".scc-{Guid.NewGuid():N}.tmp");
        Directory.CreateDirectory(staging);
        try
        {
            var result = Write(projectName, scenes, staging, markdown, html, progress, stepsEnabled, cancel);
            for (int attempt = 0; ; attempt++)
            {
                var folder = FileNaming.Unique(target);
                void Commit()
                {
                    cancel.ThrowIfCancellationRequested();
                    Directory.Move(staging, folder);
                }
                try { if (publish == null) Commit(); else publish(Commit); }
                catch (IOException) when (attempt < 8 && (Directory.Exists(folder) || File.Exists(folder))) { continue; }
                Log.Info($"학생용 출력 {folder} 장면 {result.Scenes} 이미지 {result.Images}");
                return result with { Folder = folder };
            }
        }
        catch
        {
            try { Directory.Delete(staging, true); }
            catch (Exception ex) { throw new IOException($"임시 교재 삭제 실패 · 공유하지 마세요 · {staging}", ex); }
            throw;
        }
    }

    private static ExportResult Write(string projectName, IList<Scene> scenes, string folder, bool markdown, bool html, Action<int, int>? progress, bool stepsEnabled, CancellationToken cancel)
    {
        var images = Path.Combine(folder, "images");
        Directory.CreateDirectory(images);
        var files = new List<string>();
        var student = new List<StudentScene>();
        int n = 0, imageCount = 0;
        var included = scenes.Where(s => !s.Excluded).ToList();

        foreach (var scene in included)
        {
            cancel.ThrowIfCancellationRequested();
            n++;
            progress?.Invoke(n, included.Count);
            var ss = new StudentScene
            {
                Title = string.IsNullOrWhiteSpace(scene.Title) ? $"단계 {n}" : scene.Title.Trim(),
                Description = scene.Description?.Trim() ?? "",
                Command = scene.Command?.TrimEnd() ?? "",
            };
            var state = scene.State;
            var finalName = $"{n:000}.png";
            var image = scene.Image;
            SceneSerializer.SavePng(Renderer.Flatten(image, state), Path.Combine(images, finalName));
            files.Add("images/" + finalName); imageCount++;
            ss.Final = "images/" + finalName;

            if (html)
            {
                int visible = state.Objects.Count(o => !o.IsMask && !o.IsShade);
                // 프레임 0 = 가린 배경(판서 없음) … 마지막 = 완성본. 프레임 수 상한.
                var steps = FrameSteps(stepsEnabled ? visible : 0, MaxFramesPerScene);
                if (steps.Count > 1)
                {
                    var background = Renderer.Flatten(image, scene.DisplayState(true));
                    for (int i = 0; i < steps.Count - 1; i++)
                    {
                        var name = $"{n:000}_{i + 1:00}.png";
                        cancel.ThrowIfCancellationRequested();
                        var frame = i == 0 ? background : Renderer.ReviewFrame(background, image, state, steps[i]);
                        SceneSerializer.SavePng(frame, Path.Combine(images, name));
                        files.Add("images/" + name); imageCount++;
                        ss.Frames.Add("images/" + name);
                    }
                }
                ss.Frames.Add(ss.Final);
            }
            student.Add(ss);
        }

        if (markdown)
        {
            File.WriteAllText(Path.Combine(folder, "README.md"), BuildMarkdown(projectName, student), new UTF8Encoding(false));
            files.Add("README.md");
        }
        if (html)
        {
            File.WriteAllText(Path.Combine(folder, "index.html"), BuildHtml(projectName, student), new UTF8Encoding(false));
            files.Add("index.html");
        }
        return new ExportResult(folder, student.Count, imageCount, files);
    }

    /// <summary>내보내는 동안 판서를 이어 가도 섞이지 않는 사본. 강사 메모는 옮기지 않는다.</summary>
    public static Scene Snapshot(Scene s) => new()
    {
        Id = s.Id, CapturedAt = s.CapturedAt, Source = s.Source, Pixels = s.Pixels, State = s.State.Clone(), Title = s.Title, Description = s.Description, Command = s.Command, Excluded = s.Excluded,
    };

    /// <summary>보이는 판서 개수 visible 을 최대 max 단계로 나눈 누적 개수 목록(0 포함, 마지막=visible).</summary>
    public static List<int> FrameSteps(int visible, int max)
    {
        var list = new List<int> { 0 };
        if (visible == 0) return list;
        int count = Math.Min(visible, max - 1);
        for (int i = 1; i <= count; i++) list.Add((int)Math.Round(visible * i / (double)count));
        return list.Distinct().ToList();
    }

    internal static int FrameCount(Scene scene, bool steps) =>
        steps ? FrameSteps(scene.State.Objects.Count(o => !o.IsMask && !o.IsShade), MaxFramesPerScene).Count : 1;

    internal static void ValidateImage(string name)
    {
        if (!Regex.IsMatch(name, @"\A(?:images/)?[a-zA-Z0-9_-]+\.png\z", RegexOptions.CultureInvariant))
            throw new InvalidDataException("교재 내부의 PNG만 연결할 수 있습니다.");
    }

    public static string BuildMarkdown(string projectName, IList<StudentScene> scenes)
    {
        var sb = new StringBuilder();
        sb.Append("# ").AppendLine(MarkdownText(OneLine(projectName))).AppendLine();
        int i = 0;
        foreach (var s in scenes)
        {
            i++;
            sb.Append("## ").Append(i).Append(". ").AppendLine(MarkdownText(OneLine(s.Title))).AppendLine();
            if (s.Description.Length > 0) sb.AppendLine(MarkdownText(s.Description)).AppendLine();
            if (s.Command.Length > 0)
            {
                // 명령어 안에 같은 울타리가 있어도 코드 칸이 중간에 끝나지 않게 더 길게 잡는다.
                int tildes = Regex.Matches(s.Command, "~+").Select(m => m.Length).DefaultIfEmpty(0).Max();
                var fence = s.Command.Contains("```") ? new string('~', Math.Max(4, tildes + 1)) : "```";
                sb.AppendLine(fence).AppendLine(s.Command).AppendLine(fence).AppendLine();
            }
            ValidateImage(s.Final);
            sb.Append("![").Append(MarkdownText(OneLine(s.Title))).Append("](").Append(s.Final).AppendLine(")").AppendLine();
        }
        return sb.ToString();
    }

    /// <summary>
    /// 입력한 글자가 사라지거나 제목으로 바뀌지 않게 한다: &lt;user&gt;, \\서버\공유, "# apt update", 글 아래의 "---".
    /// 굵게(**)나 `코드`, 코드 울타리처럼 일부러 쓴 표시는 그대로 둔다.
    /// 백틱이나 물결이 길게 이어져도 한 번만 훑는다: 이어진 표시는 통째로 하나로 보고((?&gt;…)), 닫히지 않은 울타리는 글 끝까지를 코드로 본다.
    /// </summary>
    private static string MarkdownText(string s) => Regex.Replace(s, @"(?<=^ {0,3})(?<fence>(?>`{3,})(?![^\n]*`)|(?>~{3,}))(?=[^\n]*\n)[\s\S]*?(?:\n {0,3}\k<fence>|\z)|(?<!`)(?<tick>(?>`+))(?>(?:(?!\n\s*\n)[^`])+)\k<tick>|[\\<\[\]]|:(?=//)|(?<=\bwww)\.|&(?=#?\w+;)|(?<=^ {0,3})(?:#(?=#{0,5}(\s|$))|(?:-+|=+)(?=[ \t]*\r?$))",
        m => m.Value[0] is '`' or '~' ? m.Value : "\\" + m.Value, RegexOptions.Multiline);

    private static string OneLine(string s) => s.Replace("\r", " ").Replace("\n", " ").Trim();

    public static string BuildHtml(string projectName, IList<StudentScene> scenes)
    {
        foreach (var scene in scenes)
        {
            if (scene.Final.Length > 0) ValidateImage(scene.Final);
            foreach (var name in scene.Frames) ValidateImage(name);
        }
        var template = LoadTemplate();
        // 데이터는 JSON 으로만 넣고 스크립트는 textContent 로 표시한다(입력 텍스트가 코드로 실행되지 않음).
        var json = JsonSerializer.Serialize(scenes, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            Encoder = JavaScriptEncoder.Default, // <, >, &, ' 를 \uXXXX 로 — </script> 탈출 불가
        });
        // 사용자 입력에 들어 있는 {{DATA}} 같은 글은 다시 치환하지 않는다.
        return Regex.Replace(template, @"\{\{(TITLE|DATA|GENERATOR)\}\}", m => m.Groups[1].Value switch
        {
            "TITLE" => WebUtility.HtmlEncode(OneLine(projectName)),
            "DATA" => json,
            _ => WebUtility.HtmlEncode("HackNyang SCC " + AppInfo.Version)
        });
    }

    private static string LoadTemplate()
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("StudentTemplate.html")
                      ?? throw new InvalidOperationException("HTML 템플릿이 없습니다.");
        using var r = new StreamReader(s, Encoding.UTF8);
        return r.ReadToEnd();
    }
}

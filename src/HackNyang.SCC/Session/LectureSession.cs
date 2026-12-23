using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Core;

namespace HackNyang.SCC.Session;

public sealed class ProjectDocument
{
    public int FormatVersion { get; set; } = 1;
    public string App { get; set; } = "HackNyang SCC " + AppInfo.Version;
    public string Name { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime? EndedAt { get; set; }
    /// <summary>장면 폴더 이름(scenes/ 아래) 순서.</summary>
    public List<string> Scenes { get; set; } = new();
}

/// <summary>
/// 강의 세션 = 개인 편집 프로젝트 폴더. 강사가 직접 시작·종료한다.
/// 판서가 생긴 장면(또는 수동 저장한 장면)만 기록한다. 모든 클릭을 자동 캡처하지 않는다.
/// 폴더 구성: project.json, scenes/&lt;번호&gt;_&lt;id&gt;/original.png + scene.json
/// </summary>
public sealed class LectureSession
{
    public string Folder { get; }
    public ProjectDocument Doc { get; private set; }
    public List<Scene> Scenes { get; } = new();
    public bool ReadOnly { get; private set; }

    private LectureSession(string folder, ProjectDocument doc)
    {
        Folder = folder; Doc = doc;
    }

    public static LectureSession Create(string projectsRoot, string? name = null)
    {
        var now = DateTime.Now;
        var baseName = FileNaming.Sanitize(name ?? $"{now:yyyy-MM-dd_HHmm} 강의");
        var folder = FileNaming.Unique(Path.Combine(projectsRoot, baseName));
        Directory.CreateDirectory(Path.Combine(folder, "scenes"));
        var s = new LectureSession(folder, new ProjectDocument { Name = Path.GetFileName(folder), CreatedAt = now });
        s.SaveProject();
        Log.Info("세션 시작: " + folder);
        return s;
    }

    public static LectureSession Open(string folder)
    {
        var path = Path.Combine(folder, "project.json");
        var doc = JsonSerializer.Deserialize<ProjectDocument>(File.ReadAllText(path, Encoding.UTF8), SceneSerializer.Options)
                  ?? throw new InvalidDataException("project.json 이 비어 있습니다.");
        var s = new LectureSession(folder, doc) { ReadOnly = doc.FormatVersion > 1 };
        doc.Scenes ??= new List<string>();
        foreach (var dir in doc.Scenes)
        {
            // 폴더 이름만 받는다. 남에게 받은 프로젝트가 다른 위치의 파일을 가리키지 못하게 한다.
            if (string.IsNullOrWhiteSpace(dir) || dir is "." or ".." || Path.GetFileName(dir) != dir) { Log.Warn("장면 폴더 이름이 올바르지 않음: " + dir); continue; }
            var full = Path.Combine(folder, "scenes", dir);
            try { s.Scenes.Add(SceneSerializer.LoadFromFolder(full)); }
            catch (Exception ex) { Log.Warn($"장면 열기 실패 {dir}: {ex.Message}"); }
        }
        for (int i = 0; i < s.Scenes.Count; i++) s.Scenes[i].Order = i;
        return s;
    }

    public bool Contains(Scene scene) => Scenes.Contains(scene);

    /// <summary>장면을 프로젝트에 넣고(처음 한 번) 현재 상태를 저장한다.</summary>
    public void Track(Scene scene)
    {
        if (ReadOnly) return;
        if (!Scenes.Contains(scene))
        {
            scene.Order = Scenes.Count;
            Scenes.Add(scene);
            var dirName = $"{Scenes.Count:000}_{scene.Id}";
            scene.ProjectFolder = Path.Combine(Folder, "scenes", dirName);
            Doc.Scenes.Add(dirName);
            SaveProject();
        }
        SaveScene(scene);
    }

    public void SaveScene(Scene scene)
    {
        if (ReadOnly || scene.ProjectFolder == null) return;
        try { SceneSerializer.SaveToFolder(scene, scene.ProjectFolder); }
        catch (Exception ex) { Log.Error("장면 저장 실패", ex); throw; }
    }

    public void Reorder(IList<Scene> ordered)
    {
        if (ReadOnly) return;
        Scenes.Clear();
        Scenes.AddRange(ordered);
        // 열지 못한 장면은 화면에 없으므로 원래 자리에 그대로 둔다.
        var names = new Queue<string>(Scenes.Select(s => Path.GetFileName(s.ProjectFolder!)));
        var shown = names.ToHashSet();
        Doc.Scenes = Doc.Scenes.Select(d => shown.Contains(d) ? names.Dequeue() : d).ToList();
        for (int i = 0; i < Scenes.Count; i++) { Scenes[i].Order = i; SaveScene(Scenes[i]); }
        SaveProject();
    }

    /// <summary>저장하지 못한 장면이 있어도 나머지는 모두 저장하고, 그다음에 예외로 알린다. 다시 부르면 남은 장면만 저장한다.</summary>
    public void End()
    {
        Doc.EndedAt = DateTime.Now;
        int failed = 0;
        Exception? first = null;
        foreach (var s in Scenes.Where(s => s.Dirty).ToList())
        {
            try { SaveScene(s); }
            catch (Exception ex) { failed++; first ??= ex; }
        }
        SaveProject();
        if (first != null) throw new IOException($"장면 {failed}개를 저장하지 못했습니다. ({first.Message})", first);
        Log.Info("세션 종료: " + Folder);
    }

    public void SaveProject()
    {
        if (ReadOnly) return;
        Directory.CreateDirectory(Folder);
        SettingsStore.WriteAtomic(Path.Combine(Folder, "project.json"), JsonSerializer.Serialize(Doc, SceneSerializer.Options));
    }

    public static List<string> ListProjects(string root)
    {
        if (!Directory.Exists(root)) return new List<string>();
        return Directory.GetDirectories(root)
            .Where(d => File.Exists(Path.Combine(d, "project.json")))
            .OrderByDescending(Directory.GetLastWriteTime)
            .ToList();
    }
}

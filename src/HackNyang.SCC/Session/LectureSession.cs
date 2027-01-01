using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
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
    /// <summary>파일이 망가지거나 없어서 열지 못한 장면 수.</summary>
    public int Unreadable { get; private set; }
    private int _listVersion;
    private bool _listChanged; // 장면 목록(project.json)을 아직 저장하지 못했다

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
        if (string.IsNullOrWhiteSpace(doc.Name)) doc.Name = Path.GetFileName(folder.TrimEnd('\\', '/'));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var dir in doc.Scenes)
        {
            // 폴더 이름만 받는다. 남에게 받은 프로젝트가 다른 위치의 파일을 가리키지 못하게 한다.
            if (string.IsNullOrWhiteSpace(dir) || dir.EndsWith('.') || dir.EndsWith(' ') || dir.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || Path.GetFileName(dir) != dir || !seen.Add(dir)) { Log.Warn("장면 폴더 이름이 올바르지 않음: " + dir); s.Unreadable++; continue; }
            var full = Path.Combine(folder, "scenes", dir);
            try
            {
                RejectLinks(full);
                s.Scenes.Add(SceneSerializer.LoadFromFolder(full));
            }
            catch (Exception ex) { Log.Warn($"장면 열기 실패 {dir}: {ex.Message}"); s.Unreadable++; }
        }
        for (int i = 0; i < s.Scenes.Count; i++) s.Scenes[i].Order = i;
        return s;
    }

    private static void RejectLinks(string folder)
    {
        foreach (var path in new[] { Path.GetDirectoryName(folder)!, folder, Path.Combine(folder, "scene.json"), Path.Combine(folder, "original.png") })
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("외부 연결이 있는 장면은 열지 않습니다.");
    }

    public bool Contains(Scene scene) => Scenes.Contains(scene);

    /// <summary>장면을 프로젝트에 넣고(처음 한 번) 현재 상태를 저장한다.</summary>
    public void Track(Scene scene)
    {
        if (ReadOnly) return;
        Add(scene);
        SaveScene(scene);
    }

    /// <summary>장면을 목록에만 넣는다. 디스크에는 SaveScene 이 쓴다.</summary>
    public void Add(Scene scene)
    {
        if (ReadOnly || Scenes.Contains(scene)) return;
        scene.Order = Scenes.Count;
        Scenes.Add(scene);
        var dirName = $"{Scenes.Count:000}_{scene.Id}";
        scene.ProjectFolder = Path.Combine(Folder, "scenes", dirName);
        scene.Dirty = true;
        Doc.Scenes.Add(dirName);
        _listVersion++;
        _listChanged = true;
    }

    // 화면 스레드는 변경 여부와 순서를 소유한다. 동시에 쓰는 사본은 강의당 한 장뿐이다.
    private readonly object _disk = new();
    private long _generation;
    private bool _writing;
    internal bool Writing => _writing;
    internal bool ManualOnly { get; private set; }
    internal string? SaveError { get; private set; }
    internal int Unsaved => Scenes.Count(x => x.Dirty);
    internal Action? BeforeWrite { get; set; } // 합성 지연·실패 시험

    internal static LectureSession SelectedOnly(string root)
    {
        var session = Create(root);
        session.ManualOnly = true;
        return session;
    }

    internal bool ShouldRecord(Scene scene, bool onStroke) =>
        !ManualOnly && scene.Source != "board" && (scene.Kept || (onStroke && scene.HasAnnotations));

    private readonly Dictionary<Scene, Scene> _collected = new();
    internal Scene Collect(Scene source, bool separate)
    {
        if (!separate && Contains(source)) return source;
        if (!separate && _collected.TryGetValue(source, out var existing)) return existing;
        var scene = separate || source.ProjectFolder != null
            ? new Scene { Pixels = source.Pixels.Fork(), State = source.State.Clone(), Source = source.Source, ScreenRect = source.ScreenRect,
                CapturedAt = source.CapturedAt, Title = source.Title, Description = source.Description, Command = source.Command }
            : source;
        Add(scene);
        if (source != scene && !separate) _collected[source] = scene;
        return scene;
    }

    // 대기열 대신 이미 보유한 Dirty 장면에서 다음 한 장을 고른다. 저장 도중 여러 번 고쳐도 최신 판만 쓴다.
    private readonly Dictionary<Scene, long> _retryAfter = new();

    internal async Task FlushAsync(Action<Scene>? saved = null, bool respectDelay = false)
    {
        if (_writing || ReadOnly) return;
        _writing = true;
        SaveError = null;
        var failed = respectDelay
            ? _retryAfter.Where(x => x.Value > Environment.TickCount64).Select(x => x.Key).ToHashSet()
            : new HashSet<Scene>();
        try
        {
            while (Scenes.FirstOrDefault(s => s.Dirty && !failed.Contains(s)) is { } scene)
            {
                long generation = _generation;
                int revision = scene.Revision, listVersion = _listVersion;
                var copy = Exporter.Snapshot(scene);
                copy.Notes = scene.Notes;
                copy.Order = scene.Order;
                copy.Kept = scene.Kept;
                var path = scene.ProjectFolder!;
                var index = _listChanged ? JsonSerializer.Serialize(Doc, SceneSerializer.Options) : null;
                try
                {
                    await Task.Run(() =>
                    {
                        lock (_disk)
                        {
                            if (_generation != generation) return;
                            BeforeWrite?.Invoke();
                            SceneSerializer.SaveToFolder(copy, path);
                            if (index != null) SettingsStore.WriteAtomic(Path.Combine(Folder, "project.json"), index);
                        }
                    });
                    if (generation != _generation) return;
                    if (_listVersion == listVersion) _listChanged = false;
                    _retryAfter.Remove(scene);
                    if (revision == scene.Revision) { scene.Dirty = false; saved?.Invoke(scene); }
                }
                catch (Exception ex)
                {
                    if (generation != _generation) return;
                    SaveError ??= ex.Message;
                    failed.Add(scene);
                    _retryAfter[scene] = Environment.TickCount64 + 30_000;
                    Log.Error("강의 세션 저장 실패", ex);
                }
            }
        }
        finally { _writing = false; }
    }

    public void SaveScene(Scene scene)
    {
        RefuseIfNewer();
        if (scene.ProjectFolder == null) return;
        lock (_disk)
        {
            _generation++;
            try
            {
                SceneSerializer.SaveToFolder(scene, scene.ProjectFolder);
                _retryAfter.Remove(scene);
                if (_listChanged) SaveProject();
            }
            catch (Exception ex) { scene.MetadataChanged(); Log.Error("장면 저장 실패", ex); throw; }
        }
    }

    /// <summary>쓰지 않고 조용히 돌아가면 부른 쪽이 저장됐다고 알린다.</summary>
    private void RefuseIfNewer()
    {
        if (ReadOnly) throw new IOException("더 새 버전의 SCC가 만든 강의라 이 버전에서는 고쳐 저장하지 않습니다.");
    }

    public void Reorder(IList<Scene> ordered)
    {
        RefuseIfNewer();
        if (ordered.Count != Scenes.Count || !Scenes.ToHashSet().SetEquals(ordered))
            throw new ArgumentException("모든 장면을 한 번씩 넣어야 합니다.", nameof(ordered));
        var next = ordered.ToList();
        Scenes.Clear();
        Scenes.AddRange(next);
        // 열지 못한 장면은 화면에 없으므로 원래 자리에 그대로 둔다.
        var names = new Queue<string>(Scenes.Select(s => Path.GetFileName(s.ProjectFolder!)));
        var shown = names.ToHashSet();
        Doc.Scenes = Doc.Scenes.Select(d => shown.Remove(d) ? names.Dequeue() : d).ToList();
        _listVersion++;
        _listChanged = true; // 아래에서 한 장면을 저장하지 못해도 다음 저장 때 바꾼 순서를 쓴다
        for (int i = 0; i < Scenes.Count; i++)
        {
            if (Scenes[i].Order == i) continue;
            Scenes[i].Order = i;
            Scenes[i].MetadataChanged();
        }
        SaveProject();
        foreach (var s in Scenes.Where(s => s.Dirty)) SaveScene(s);
    }

    internal List<Scene> MoveSelection(ISet<Scene> selection, int direction)
    {
        if (direction is not (-1 or 1)) throw new ArgumentOutOfRangeException(nameof(direction));
        var next = Scenes.ToList();
        for (int n = 1; n < next.Count; n++)
        {
            int i = direction < 0 ? n : next.Count - 1 - n;
            int j = i + direction;
            if (selection.Contains(next[i]) && !selection.Contains(next[j]))
                (next[i], next[j]) = (next[j], next[i]);
        }
        return next;
    }

    // 디스크 쓰기에 실패한 장면도 선택한 상태와 Dirty를 유지해 다음 저장 때 재시도한다.
    internal List<Scene> SetExcluded(ISet<Scene> selected, bool excluded)
    {
        RefuseIfNewer();
        var pending = new List<Scene>();
        foreach (var scene in Scenes.Where(selected.Contains))
        {
            if (scene.Excluded != excluded)
            {
                scene.Excluded = excluded;
                scene.MetadataChanged();
            }
            if (scene.Dirty) pending.Add(scene);
        }
        return pending;
    }

    /// <summary>저장하지 못한 장면이 있어도 나머지는 모두 저장하고, 그다음에 예외로 알린다. 다시 부르면 남은 장면만 저장한다.</summary>
    public void End()
    {
        Doc.EndedAt = DateTime.Now;
        Exception? first = null;
        var watch = Stopwatch.StartNew();
        foreach (var s in Scenes.Where(s => s.Dirty).ToList())
        {
            try { SaveScene(s); }
            catch (Exception ex)
            {
                first ??= ex;
                if (watch.ElapsedMilliseconds > 2000) break; // 끊긴 네트워크 폴더에서 장면마다 기다리지 않는다
            }
        }
        if (first == null || watch.ElapsedMilliseconds <= 2000) SaveProject();
        if (first != null) throw new IOException($"장면 {Scenes.Count(s => s.Dirty)}개를 저장하지 못했습니다. ({first.Message})", first);
        Log.Info("세션 종료: " + Folder);
    }

    public void SaveProject()
    {
        if (ReadOnly) return;
        lock (_disk)
        {
            _generation++;
            Directory.CreateDirectory(Folder);
            SettingsStore.WriteAtomic(Path.Combine(Folder, "project.json"), JsonSerializer.Serialize(Doc, SceneSerializer.Options));
            _listChanged = false;
        }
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

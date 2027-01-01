using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Capture;
using HackNyang.SCC.Core;
using HackNyang.SCC.Live;
using HackNyang.SCC.Native;
using HackNyang.SCC.Overlay;
using HackNyang.SCC.Session;
using HackNyang.SCC.Theme;
using HackNyang.SCC.UI;

namespace HackNyang.SCC;

/// <summary>트레이·전역 단축키·화면 취득·판서 창·장면 보관·출력을 잇는 앱 중심.</summary>
public sealed class AppController : IAppHost, IAppHostLive, IDisposable
{
    private readonly Application _app;
    public SettingsStore Store { get; } = new();
    public AppSettings Settings => Store.Current;
    public RecallStore Recall { get; } = new();
    public LectureSession? Session { get; private set; }
    public bool SessionActive => Session != null;

    private TrayIcon? _tray;
    private GlobalHotkeyManager? _hotkeys;
    private FreezeWindow? _freeze;
    private Scene? _editScene; // 세션 관리에서 다시 편집 중인 장면(지금 강의 기록에는 넣지 않는다)
    private LiveOverlay? _live;
    private SettingsWindow? _settingsWindow;
    private SessionWindow? _sessionWindow;
    private Window? _menuHost;
    private bool _busy;
    private readonly Dictionary<string, string> _hotkeyErrors = new();
    private DispatcherTimer? _saveTimer;
    private Action? _saveEdit;
    private bool _saveFailed, _settingsFailed, _autoSaveFailed; // 같은 실패를 되풀이해서 알리지 않는다
    private long _retryAt; // 저장에 실패한 뒤 이 시각까지는 다시 쓰지 않는다(Environment.TickCount64)

    public AppController(Application app) { _app = app; }

    // ───────────────────────── 시작·종료 ─────────────────────────

    public void Start()
    {
        Store.Load();
        ThemeManager.Apply(_app, Settings.Appearance.Theme);
        ApplyRecallLimits();
        Store.Changed += _ => { _settingsFailed = false; ApplyRecallLimits(); };
        Store.SaveFailed += reason =>
        {
            if (_settingsFailed) return;
            _settingsFailed = true;
            _tray?.Balloon("설정을 저장하지 못했습니다", reason + "\n바꾼 설정은 SCC 를 끌 때까지만 쓰입니다.", warning: true);
        };

        _tray = new TrayIcon($"{AppInfo.ProductName} {AppInfo.Version}");
        _tray.LeftClick += () => Dispatch(Freeze);
        _tray.RightClick += () => Dispatch(ShowTrayMenu);

        _hotkeys = new GlobalHotkeyManager();
        _hotkeys.Pressed += name => Dispatch(() => OnGlobalHotkey(name));
        RegisterGlobalHotkeys(showProblems: true);

        if (Store.RecoveredCorruptCopy != null)
            _tray.Balloon("설정 파일을 복구했습니다",
                $"손상된 settings.json 을 보존하고 기본값으로 시작했습니다.\n보존 파일: {Path.GetFileName(Store.RecoveredCorruptCopy)}", warning: true);
        else if (Store.ReadOnlyNewerSchema)
            _tray.Balloon("설정을 읽기 전용으로 열었습니다", "더 새 버전의 SCC 가 만든 설정이라 이 버전에서는 저장하지 않습니다.", warning: true);
        else if (Store.LastSaveError != null)
            _tray.Balloon("설정을 저장하지 못했습니다", Store.LastSaveError, warning: true);

        if (Settings.General.LaunchAtLogin) AutoStart.Refresh();
        if (Settings.Session.StartOnLaunch) StartSession();

        if (!Settings.General.FirstRunDone) Dispatch(ShowWelcome);
        Log.Info($"시작 {AppInfo.Version}");
        CompactMemory();
    }

    private void ApplyRecallLimits()
    {
        Recall.Enabled = Settings.Recall.Enabled;
        Recall.MaxScenes = Settings.Recall.MaxScenes;
        Recall.CacheBytes = Settings.Recall.CacheMiB * 1024L * 1024;
        Recall.Trim(_freeze?.CurrentScene);
    }

    public void RegisterGlobalHotkeys(bool showProblems)
    {
        if (_hotkeys == null) return;
        _hotkeyErrors.Clear();
        var g = Settings.Hotkeys.Global;
        var wanted = new Dictionary<string, string?> { ["freeze"] = g.Freeze, ["region"] = g.Region, ["live"] = g.Live, ["recall"] = g.Recall };
        _hotkeys.ReleaseMoved(wanted);
        foreach (var (name, value) in wanted)
        {
            if (!_hotkeys.TrySet(name, value, out var err) && err != null) _hotkeyErrors[name] = err;
        }
        UpdateTrayTip();
        if (showProblems && _hotkeyErrors.TryGetValue("freeze", out var ferr))
        {
            Dispatch(() =>
            {
                int r = SccDialog.Show("호출 키를 등록하지 못했습니다",
                    $"{ferr}\n\n트레이의 Snap 아이콘을 클릭해도 정지 판서를 바로 쓸 수 있습니다.\n다른 키로 바꾸려면 [단축키 변경]을 누르세요.",
                    new[] { "단축키 변경", "트레이로 계속" }, 0, warning: true);
                if (r == 0) OpenSettings("hotkeys");
            });
        }
    }

    public string? HotkeyError(string name) => _hotkeyErrors.TryGetValue(name, out var e) ? e : null;

    /// <summary>설정 창에서 전역 키를 바꿀 때: 성공해야만 설정에 반영(실패 시 기존 키 유지).</summary>
    public bool TryChangeGlobalHotkey(string name, string? gesture, out string? error)
    {
        error = null;
        if (_hotkeys == null) return false;
        if (!_hotkeys.TrySet(name, gesture, out error)) return false;
        _hotkeyErrors.Remove(name);
        UpdateTrayTip();
        return true;
    }

    private void UpdateTrayTip()
    {
        var f = Settings.Hotkeys.Global.Freeze;
        bool ok = f != null && !_hotkeyErrors.ContainsKey("freeze");
        _tray?.SetTip($"{AppInfo.ProductName} {AppInfo.Version}\n{(ok ? "정지 판서: " + f : "정지 판서: 트레이 클릭")}{(Session != null ? "\n● 강의 세션 기록 중" : "")}");
    }

    private void OnGlobalHotkey(string name)
    {
        switch (name)
        {
            case "freeze": Freeze(); break;
            case "region": Region(); break;
            case "live": ToggleLive(); break;
            case "recall": OpenRecall(); break;
        }
    }

    /// <summary>화면 스레드에서 실행하고, 실패하면 기록만 하지 않고 사용자에게 알린다.</summary>
    public void Dispatch(Action a) => _app.Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
    {
        try { a(); }
        catch (Exception ex)
        {
            Log.Error("동작 실패", ex);
            _tray?.Balloon("SCC 오류", ex.Message, warning: true);
        }
    }));

    /// <summary>판서 중이던 장면과 강의 세션을 저장한다. 종료와 Windows 로그오프에서 함께 쓴다. 저장하지 못한 것이 있으면 그 이유를 돌려준다.</summary>
    public string? SaveOpenWork()
    {
        _freeze?.Finish();
        _live?.Stop();
        string? problem = null;
        try { Session?.End(); }
        catch (Exception ex) { Log.Error("종료 저장 실패", ex); problem = ex.Message; }
        var edits = _sessionWindow?.SaveCurrent(); // 다시 편집한 지난 강의도 잃지 않게
        problem ??= edits;
        if (problem == null) Session = null; // 종료를 취소하면 기록을 이어 간다
        return problem;
    }

    /// <summary>앱이나 Windows 가 끝나는 중이다. 이때는 창을 닫으면서 다시 묻지 않는다.</summary>
    public bool ShuttingDown { get; set; }

    /// <summary>강의 화면을 덮는 창이 떠 있다. 이때 확인 창을 띄우면 그 창까지 잠긴다.</summary>
    public bool OverlayOpen => _busy || _freeze != null || _live != null || _app.Windows.OfType<CompareWindow>().Any();

    internal bool EditingSelection(List<Scene> scenes) => _freeze != null && scenes.Contains(_freeze.CurrentScene);

    public void Notify(string title, string text) => _tray?.Balloon(title, text);

    public void Exit()
    {
        if (_sessionWindow is { Exporting: true })
        {
            Notify("학생용 교재를 만드는 중입니다", "다 만든 뒤에 다시 종료해 주세요.");
            return;
        }
        try
        {
            while (SaveOpenWork() is { } problem)
            {
                int r = SccDialog.Show("강의 세션을 저장하지 못했습니다",
                    problem + "\n\n저장 폴더(USB, 네트워크, 동기화 폴더)를 확인하고 다시 시도하세요.",
                    new[] { "다시 시도", "저장하지 않고 종료", "취소" }, 0, warning: true);
                if (r == 1) break;
                if (r != 0) return;
            }
            if (Settings.Recall.ClearOnExit) Recall.Clear();
        }
        catch (Exception ex) { Log.Error("종료 정리 실패", ex); }
        ShuttingDown = true;
        Dispose();
        _app.Shutdown();
    }

    public void Dispose()
    {
        _hotkeys?.Dispose(); _hotkeys = null; // 종료 시 등록 키 해제
        _tray?.Dispose(); _tray = null;
    }

    // ───────────────────────── 캡처 진입 ─────────────────────────

    private bool CanStartCapture()
    {
        if (_busy || _app.Windows.OfType<CompareWindow>().Any()) return false;
        if (_freeze != null)
        {
            // 이미 판서 중이면 그 창을 앞으로.
            NativeMethods.ForceForeground(new WindowInteropHelper(_freeze).Handle);
            _freeze.Activate();
            return false;
        }
        return true;
    }

    /// <summary>마우스가 있는 모니터를 한 번 캡처해 같은 자리에 정지 화면과 빨간펜을 띄운다.</summary>
    public void FinishFreeze() => _freeze?.Finish();
    public void Freeze() => StartCapture(FreezeMode.Annotate, "monitor");
    public void Region() => StartCapture(FreezeMode.Region, "monitor");
    public void WindowCapture() => StartCapture(FreezeMode.Window, "monitor");
    public void VirtualCapture() => StartCapture(FreezeMode.Annotate, "virtual");

    private async void StartCapture(FreezeMode mode, string source, int delayMs = 0)
    {
        if (!CanStartCapture()) return;
        long perfStart = Stopwatch.GetTimestamp();
        _busy = true;
        try
        {
            if (_live != null) { _live.ShowBar(false); delayMs = Math.Max(delayMs, 60); } // 실시간 도구 모음은 정지 화면에 찍히지 않게
            if (delayMs > 0) await Task.Delay(delayMs); // 트레이 메뉴·도구 모음이 화면에서 사라질 시간
            var returnTo = ReturnTarget();
            var monitor = Monitors.AtCursor();
            List<WindowEnumerator.WindowItem>? windows = null;
            if (mode == FreezeMode.Window)
                windows = WindowEnumerator.VisibleTopLevel(OwnWindows()).Where(w => Intersects(w.Bounds, monitor.Bounds)).ToList();
            CaptureResult cap;
            try
            {
                cap = source == "virtual" ? ScreenCapturer.CaptureVirtualScreen() : ScreenCapturer.CaptureMonitor(monitor);
            }
            catch (Exception ex)
            {
                Log.Error("캡처 실패", ex);
                SccDialog.Show("화면을 캡처하지 못했습니다",
                    ex.Message + "\n\nSCC는 보호된 화면을 우회하지 않습니다. 잠금 화면·관리자 권한 창·보안 앱 위에서는 캡처가 막힐 수 있습니다." +
                    "\n해당 앱의 자체 캡처 기능을 쓰거나 창을 바꾼 뒤 다시 시도하세요.", new[] { "확인" });
                return;
            }
            OpenFreeze(NewScene(cap), monitor, mode, returnTo, windows, perfStart);
        }
        catch (Exception ex)
        {
            Log.Error("정지 화면을 열지 못함", ex);
            _tray?.Balloon("정지 화면을 열지 못했습니다", ex.Message, warning: true);
        }
        finally
        {
            _busy = false;
            if (_freeze == null) _live?.ShowBar(true);
        }
    }

    private Scene NewScene(CaptureResult cap)
    {
        var scene = Recall.CreateScene(cap);
        scene.State.NumberStart = Settings.Number.Start;
        return scene;
    }

    private IntPtr ReturnTarget()
    {
        if (_live?.KeyboardTarget is { } drawing) return drawing; // 실시간 판서 위에서 멈췄으면 그 판서로 돌아간다
        var own = new List<IntPtr>();
        if (_menuHost != null) own.Add(new WindowInteropHelper(_menuHost).Handle);
        if (_live != null) own.AddRange(_live.Handles());
        return WindowEnumerator.ReturnTarget(own);
    }

    private static bool Intersects(Int32Rect a, Int32Rect b) =>
        a.X < b.X + b.Width && b.X < a.X + a.Width && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height;

    private IEnumerable<IntPtr> OwnWindows()
    {
        foreach (Window w in _app.Windows) yield return new WindowInteropHelper(w).Handle;
        if (_tray != null) yield return _tray.Handle;
    }

    private void OpenFreeze(Scene scene, MonitorInfo monitor, FreezeMode mode, IntPtr returnTo, List<WindowEnumerator.WindowItem>? windows = null, long perfStart = 0)
    {
        var w = new FreezeWindow(this, monitor, scene, mode, returnTo, windows);
        _freeze = w;
        w.Finished += f =>
        {
            if (_freeze == f) _freeze = null;
            _live?.ShowBar(true);
            CompactMemory();
        };
        if (perfStart != 0) w.ContentRendered += (_, _) => Log.Info($"정지 화면 표시 {Stopwatch.GetElapsedTime(perfStart).TotalMilliseconds:0}ms");
        try { w.Show(); }
        catch
        {
            _freeze = null; // 남겨 두면 다음 호출이 모두 막힌다
            try { w.Close(); } catch { }
            throw;
        }
    }

    /// <summary>세션 관리에서 저장된 장면을 다시 편집한다. 지금 기록 중인 강의나 최근 장면에는 넣지 않는다.</summary>
    public bool EditScene(Scene scene, Action save, Action finished)
    {
        if (!CanStartCapture()) return false;
        _editScene = scene; _saveEdit = save;
        try { OpenFreeze(scene, Monitors.AtCursor(), FreezeMode.Annotate, IntPtr.Zero); }
        catch { _editScene = null; _saveEdit = null; throw; }
        _freeze!.Finished += _ => { _editScene = null; _saveEdit = null; finished(); };
        return true;
    }

    /// <summary>판서 없이 Recall 의 최근 장면을 연다(새 캡처를 만들지 않는다).</summary>
    public void OpenRecall()
    {
        if (!CanStartCapture()) return;
        var last = Recall.Scenes.LastOrDefault();
        if (last == null)
        {
            _tray?.Balloon("최근 장면이 없습니다", "판서한 장면이나 보관한 장면이 여기에 남습니다.");
            return;
        }
        try { _ = last.Image; }
        catch (Exception ex) { _tray?.Balloon("장면을 열지 못했습니다", ex.Message, warning: true); return; }
        OpenFreeze(last, Monitors.AtCursor(), FreezeMode.Annotate, ReturnTarget());
    }

    public void AnnotateCapture(BitmapSource image, MonitorInfo monitor, IntPtr returnTo, string source)
    {
        var cap = new CaptureResult { Image = image, ScreenRect = new Int32Rect(0, 0, image.PixelWidth, image.PixelHeight), CapturedAt = DateTime.Now, Source = source };
        var scene = NewScene(cap);
        Dispatch(() => { if (CanStartCapture()) OpenFreeze(scene, monitor, FreezeMode.Annotate, returnTo); });
    }

    private DispatcherTimer? _compactTimer;

    /// <summary>
    /// 판서를 끝내고 잠시 쉬면 장면 원본을 압축하고 쓰지 않는 메모리를 돌려준다.
    /// 바로 다시 호출하면 미뤄서 연속 캡처를 느리게 하지 않는다.
    /// </summary>
    private void CompactMemory()
    {
        if (_compactTimer == null)
        {
            _compactTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(1200) };
            _compactTimer.Tick += (_, _) =>
            {
                if (_busy || _freeze != null || _live != null) return; // 쓰는 중이면 다음 차례에
                _compactTimer.Stop();
                var scenes = Recall.Scenes.Concat(Session?.Scenes ?? Enumerable.Empty<Scene>()).Select(s => s.Pixels).Where(p => !p.IsSettled).Distinct().ToList();
                PixelTools.RunInBackground(() =>
                {
                    foreach (var p in scenes) p.Settle();
                    // 네이티브 비트맵은 종료자가 놓아주므로 두 번 걷는다.
                    GC.Collect(2, GCCollectionMode.Aggressive, true, true);
                    GC.WaitForPendingFinalizers();
                    GC.Collect(2, GCCollectionMode.Aggressive, true, true);
                    NativeMethods.TrimWorkingSet();
                });
            };
        }
        _compactTimer.Stop();
        _compactTimer.Start();
    }

    // ───────────────────────── IAppHost ─────────────────────────

    public void OnSceneChanged(Scene scene)
    {
        _sessionWindow?.DrawingChanged(scene);
        if (scene.Source == "board" && Session?.Contains(scene) != true) return;
        if (scene != _editScene)
        {
            if (scene.Source != "board") Recall.Offer(scene, scene);
            if (Session != null && Session.ShouldRecord(scene, Settings.Session.RecordOnFirstStroke) && !Session.Contains(scene) && scene.ProjectFolder == null)
            {
                Session.Add(scene);
                WritePending(Session);
            }
        }
        if (scene == _editScene || Session?.Contains(scene) == true) SaveSoon();
    }

    public string Collect(Scene source, bool separate)
    {
        if (Session is not { } session) return "세션 관리에서 먼저 기록을 시작하세요";
        var selected = session.Collect(source, separate);
        if (selected != source && !selected.Pixels.IsSettled) PixelTools.RunInBackground(selected.Pixels.Settle);
        WritePending(session);
        return selected.Dirty ? "교재에 담는 중" : "이미 담은 장면입니다";
    }

    private async void WritePending(LectureSession session)
    {
        if (session.Writing) return;
        try
        {
            await session.FlushAsync(s =>
            {
                if (session.ManualOnly && _freeze?.CurrentScene == s) _freeze.ShowToast("교재에 저장됨", 1.2);
            }, respectDelay: true);
            if (Session != session) return;
            if (session.Unsaved == 0) { _saveFailed = false; return; }
            if (session.SaveError != null && !_saveFailed)
            {
                _saveFailed = true;
                string reason = $"미저장 {session.Unsaved}장 · {session.SaveError} · 30초 후 재시도";
                _freeze?.ShowToast(reason, 4);
                _tray?.Balloon("강의 세션에 저장하지 못했습니다", reason, warning: true);
            }
            SaveSoon();
        }
        catch (Exception ex) { TrySave(() => throw new IOException("저장 중단 · 다시 시도합니다", ex)); }
    }

    /// <summary>한 화면에 오래 그려도 몇 초 안에 디스크에 남긴다(갑자기 꺼졌을 때 첫 획만 남지 않게).</summary>
    private void SaveSoon()
    {
        if (_saveTimer == null)
        {
            _saveTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = SaveEvery };
            _saveTimer.Tick += (_, _) =>
            {
                _saveTimer.Stop();
                if (_freeze is { Dragging: true }) // 긋거나 옮기는 중에 끊기지 않게
                {
                    _saveTimer.Interval = TimeSpan.FromMilliseconds(300);
                    _saveTimer.Start();
                    return;
                }
                _saveTimer.Interval = SaveEvery;
                _retryAt = 0;
                var saves = new List<Action>();
                if (_editScene is { Dirty: true } && _saveEdit is { } save) saves.Add(save);
                if (Session is { } session) WritePending(session);
                var watch = Stopwatch.StartNew();
                if (TrySave(saves.ToArray())) _saveTimer.Interval = Longer(SaveEvery, watch.Elapsed);
            };
        }
        if (!_saveTimer.IsEnabled) _saveTimer.Start();
    }

    private static readonly TimeSpan SaveEvery = TimeSpan.FromSeconds(3), RetryEvery = TimeSpan.FromSeconds(30);

    /// <summary>느린 네트워크 폴더에서는 덜 자주 쓴다. 저장하는 동안 화면이 멈추기 때문이다.</summary>
    private static TimeSpan Longer(TimeSpan normal, TimeSpan took) =>
        TimeSpan.FromSeconds(Math.Clamp(took.TotalSeconds * 20, normal.TotalSeconds, 120));

    /// <summary>
    /// 저장하고, 실패하면 처음 한 번만 알린다. 저장하지 못한 장면은 남겨 두었다가 잠시 뒤와 강의를 끝낼 때 다시 저장한다.
    /// 실패한 직후에는 쓰지 않고 넘긴다.
    /// </summary>
    private bool TrySave(params Action[] saves)
    {
        if (Environment.TickCount64 < _retryAt) return false;
        var watch = Stopwatch.StartNew();
        Exception? error = null;
        foreach (var save in saves)
        {
            try { save(); }
            catch (Exception ex)
            {
                Log.Error("강의 세션 저장 실패", ex);
                error ??= ex;
                if (watch.ElapsedMilliseconds > 500) break; // 끊긴 네트워크 폴더에서 장면마다 기다리지 않는다
            }
        }
        if (error == null)
        {
            if (Session?.Scenes.Any(s => s.Dirty) != true) _saveFailed = false; // 저장하지 못한 장면이 남아 있으면 같은 알림을 되풀이하지 않는다
            return true;
        }
        if (!_saveFailed)
        {
            _freeze?.ShowToast("강의 세션에 저장하지 못했습니다: " + error.Message, 4);
            _tray?.Balloon("강의 세션에 저장하지 못했습니다", error.Message + "\n저장 폴더를 확인해 주세요. 판서는 앱에 남아 있습니다.", warning: true);
        }
        _saveFailed = true;
        var wait = Longer(RetryEvery, watch.Elapsed);
        _retryAt = Environment.TickCount64 + (long)wait.TotalMilliseconds;
        SaveSoon();
        _saveTimer!.Interval = wait; // 켜져 있어도 지금부터 다시 잰다
        return false;
    }

    public void OnSceneLeft(Scene scene)
    {
        if (scene.Source == "board" && Session?.Contains(scene) != true) return;
        if (scene != _editScene && scene.Source != "board") Recall.Offer(scene, scene);
        if (Session != null && Session.Contains(scene) && scene.Dirty) WritePending(Session);
        if (scene.Source == "board") return;
        bool saved = scene.AutoSavedPath != null && File.Exists(scene.AutoSavedPath);
        if (Settings.Save.AutoSave && scene.HasAnnotations && !(saved && scene.AutoSavedRevision == scene.Revision))
        {
            string? problem = null;
            try
            {
                int revision = scene.Revision;
                var bmp = Renderer.Flatten(scene.Image, scene.State);
                if (saved) SceneSerializer.SavePng(bmp, scene.AutoSavedPath!);
                else scene.AutoSavedPath = SaveImage(bmp, false, out problem);
                if (scene.AutoSavedPath != null) scene.AutoSavedRevision = revision; // 실패하면 다음에 떠날 때 다시 저장한다
            }
            catch (Exception ex) { Log.Error("자동 저장 실패", ex); problem = ex.Message; }
            if (problem != null && !_autoSaveFailed) _tray?.Balloon("판서한 화면을 자동으로 저장하지 못했습니다", problem, warning: true);
            _autoSaveFailed = problem != null;
        }
        // 판서 화면을 켠 채 장면을 오갈 때도 떠난 장면은 압축해 둔다.
        if (!scene.Pixels.IsSettled && (Recall.Contains(scene) || Session?.Contains(scene) == true))
        {
            // Esc의 창 닫기와 포커스 반납이 끝나고 나서 압축 스레드를 시작한다. 저장 예약은 위에서 이미 끝났다.
            var pixels = scene.Pixels;
            _app.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                if (!pixels.IsSettled) PixelTools.RunInBackground(pixels.Settle);
            }));
        }
    }

    public bool CopyImage(BitmapSource bmp, out string? error)
    {
        try
        {
            ImageClipboard.Write(_tray?.Handle ?? IntPtr.Zero, bmp);
            error = null;
            return true;
        }
        catch (Exception ex) { error = ex.Message; return false; }
    }

    public string SaveFolder => string.IsNullOrWhiteSpace(Settings.Save.Folder) ? AppInfo.DefaultPicturesFolder : Settings.Save.Folder!;

    public string? SaveImage(BitmapSource bmp, bool original, out string? error)
    {
        error = null;
        try
        {
            var folder = original ? Path.Combine(SaveFolder, "원본(공유 금지)") : SaveFolder;
            Directory.CreateDirectory(folder);
            var path = FileNaming.NextPath(folder, Settings.Save.Pattern + (original ? "_original" : ""), ".png", DateTime.Now);
            SceneSerializer.SavePng(bmp, path);
            Log.Info("저장 " + path);
            return path;
        }
        catch (Exception ex)
        {
            error = ex is UnauthorizedAccessException or IOException
                ? $"'{SaveFolder}' 에 쓸 수 없습니다. 설정 > 기록·저장에서 다른 폴더를 고르세요. ({ex.Message})"
                : ex.Message;
            Log.Error("저장 실패", ex);
            return null;
        }
    }

    public void RememberRecentColor(string hex)
    {
        var t = Settings.Toolbar;
        if (t.Palette.Contains(hex, StringComparer.OrdinalIgnoreCase)) return;
        t.RecentColors.RemoveAll(c => string.Equals(c, hex, StringComparison.OrdinalIgnoreCase));
        t.RecentColors.Insert(0, hex);
        if (t.RecentColors.Count > 6) t.RecentColors.RemoveRange(6, t.RecentColors.Count - 6);
        Store.Save();
    }

    public void OpenSettings(string? page = null)
    {
        if (_settingsWindow == null)
        {
            _settingsWindow = new SettingsWindow(this, page);
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            _settingsWindow.Show();
        }
        else _settingsWindow.ShowPage(page);
        _settingsWindow.Activate();
        NativeMethods.ForceForeground(new WindowInteropHelper(_settingsWindow).Handle); // 명령줄로 불러도 앞에 뜨게
    }

    public void OpenCompare(Scene left, Scene right, MonitorInfo monitor, IntPtr returnTo)
    {
        try
        {
            var compare = new CompareWindow(this, left, right, monitor, returnTo);
            compare.Show();
            _freeze?.Finish();
        }
        catch (Exception ex)
        {
            Log.Error("비교 창을 열지 못함", ex);
            _tray?.Balloon("비교 화면을 열지 못했습니다", ex.Message, warning: true);
        }
    }

    // ───────────────────────── 실시간 판서 ─────────────────────────

    public void ToggleLive()
    {
        if (_live != null) { _live.Stop(); return; }
        if (_freeze != null) _freeze.Finish();
        _live = new LiveOverlay(this, Monitors.AtCursor());
        _live.Stopped += () => { _live = null; CompactMemory(); };
        try { _live.Start(); }
        catch { _live?.Stop(); throw; }
    }

    public bool LiveActive => _live != null;

    // ───────────────────────── 강의 세션 ─────────────────────────

    public string ProjectsRoot => string.IsNullOrWhiteSpace(Settings.Session.ProjectsFolder) ? AppInfo.DefaultProjectsFolder : Settings.Session.ProjectsFolder!;

    public void StartSession() => BeginSession(false);
    public void StartSelectedSession() => BeginSession(true);

    private void BeginSession(bool manualOnly)
    {
        if (Session != null) return;
        try
        {
            Session = manualOnly ? LectureSession.SelectedOnly(ProjectsRoot) : LectureSession.Create(ProjectsRoot);
            UpdateTrayTip();
            _tray?.Balloon("강의 세션 기록 시작", manualOnly ? "직접 담은 장면만 기록합니다. 정지 화면에서 Ctrl+Enter" : $"판서한 장면이 '{Session.Doc.Name}' 프로젝트에 저장됩니다.");
            _sessionWindow?.SessionChanged();
        }
        catch (Exception ex)
        {
            Log.Error("세션 시작 실패", ex);
            Session = null;
            UpdateTrayTip();
            if (OverlayOpen) _tray?.Balloon("세션을 시작하지 못했습니다", ex.Message, warning: true); // 확인 창을 띄우면 판서 화면까지 잠긴다
            else SccDialog.Show("세션을 시작하지 못했습니다", ex.Message, new[] { "확인" });
        }
    }

    public void EndSession()
    {
        if (Session == null) return;
        var s = Session;
        bool saved = false;
        while (!saved)
        {
            try { s.End(); saved = true; }
            catch (Exception ex)
            {
                Log.Error("세션 종료 저장 실패", ex);
                if (OverlayOpen) // 확인 창을 띄우면 판서 화면까지 잠긴다
                {
                    _tray?.Balloon("강의 세션을 끝내지 못했습니다", ex.Message + "\n저장 폴더를 확인하고 다시 끝내 주세요. 기록은 계속됩니다.", warning: true);
                    return;
                }
                int r = SccDialog.Show("강의 세션을 저장하지 못했습니다",
                    ex.Message + "\n\n저장 폴더(USB, 네트워크, 동기화 폴더)를 확인하고 다시 시도하세요.",
                    new[] { "다시 시도", "저장하지 않고 끝내기", "계속 기록" }, 0, warning: true);
                if (Session != s) return; // 묻는 동안 다른 곳에서 끝냈다
                if (r == 1) { foreach (var scene in s.Scenes) scene.Dirty = false; break; }
                if (r != 0) return;
            }
        }
        Session = null;
        _saveFailed = false; _retryAt = 0;
        _saveTimer?.Stop(); _saveTimer = null; // 다음 강의는 처음 주기로 저장한다
        UpdateTrayTip();
        _tray?.Balloon("강의 세션 종료", saved
            ? $"장면 {s.Scenes.Count}개를 저장했습니다. 트레이 > 강의 세션 관리에서 정리·내보내기 할 수 있습니다."
            : "마지막 변경 일부를 저장하지 않고 끝냈습니다.");
        _sessionWindow?.SessionChanged();
    }

    public void OpenSessionManager(string? folder = null)
    {
        if (_sessionWindow == null)
        {
            _sessionWindow = new SessionWindow(this, folder);
            _sessionWindow.Closed += (_, _) => _sessionWindow = null;
            _sessionWindow.Show();
        }
        _sessionWindow.Activate();
        NativeMethods.ForceForeground(new WindowInteropHelper(_sessionWindow).Handle);
    }

    // ───────────────────────── 첫 실행 ─────────────────────────

    public void ShowWelcome()
    {
        var w = new WelcomeWindow(this);
        w.ShowDialog();
        Settings.General.FirstRunDone = true;
        Store.Save();
    }

    // ───────────────────────── 트레이 메뉴 ─────────────────────────

    private void ShowTrayMenu()
    {
        _menuHost ??= CreateMenuHost();
        var menu = new ContextMenu { Style = Ui.St("Scc.Menu"), Placement = PlacementMode.MousePoint, PlacementTarget = _menuHost };
        MenuItem Item(string icon, string text, Action act, string? gesture = null, bool enabled = true)
        {
            var mi = new MenuItem
            {
                Header = text, Style = Ui.St("Scc.MenuItem"), InputGestureText = gesture ?? "", IsEnabled = enabled,
                Icon = new ContentControl { Content = Icons.Make(icon, 16, 1.8), Foreground = new SolidColorBrush(Color.FromRgb(0xE8, 0xEA, 0xF0)) },
            };
            mi.Click += (_, _) => Dispatch(act);
            return mi;
        }
        Separator Sep() => new() { Style = Ui.St("Scc.MenuSeparator") };
        var g = Settings.Hotkeys.Global;

        // 머리말
        var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 6, 8, 8) };
        header.Children.Add(Ui.Mascot(30));
        var title = new StackPanel { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        title.Children.Add(new TextBlock { Text = "HackNyang SCC", Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = 14 });
        title.Children.Add(new TextBlock { Text = $"Snap · {AppInfo.Version}{(Session != null ? "  ● 세션 기록 중" : "")}", Foreground = new SolidColorBrush(Color.FromRgb(0x8D, 0x93, 0xA0)), FontSize = 11.5 });
        header.Children.Add(title);
        menu.Items.Add(new MenuItem { Header = header, IsEnabled = false, Style = null, Template = HeaderTemplate() });

        menu.Items.Add(Item("pen", "정지 판서", () => StartCapture(FreezeMode.Annotate, "monitor", 160), HotkeyError("freeze") == null ? g.Freeze : "트레이 클릭"));
        menu.Items.Add(Item("regionCopy", "영역 캡처", () => StartCapture(FreezeMode.Region, "monitor", 160), g.Region));
        menu.Items.Add(Item("window", "창 선택 캡처", () => StartCapture(FreezeMode.Window, "monitor", 160)));
        menu.Items.Add(Item("monitor", "이 모니터 캡처", () => StartCapture(FreezeMode.Annotate, "monitor", 160)));
        menu.Items.Add(Item("screens", "전체 화면(모든 모니터) 캡처", () => StartCapture(FreezeMode.Annotate, "virtual", 160)));
        menu.Items.Add(Sep());
        menu.Items.Add(Item("recall", $"최근 장면 ({Recall.Scenes.Count})", OpenRecall, g.Recall, Recall.Scenes.Count > 0));
        menu.Items.Add(Item("laser", LiveActive ? "실시간 판서 끝내기" : "실시간 판서·포인터", ToggleLive, g.Live));
        menu.Items.Add(Sep());
        menu.Items.Add(Session == null
            ? Item("session", "강의 세션 기록 시작", StartSession)
            : Item("session", "강의 세션 기록 종료", EndSession));
        menu.Items.Add(Item("folder", "강의 세션 관리·교재 내보내기", () => OpenSessionManager()));
        menu.Items.Add(Item("clear", "임시 기록 지금 비우기", () => { Recall.Clear(); _tray?.Balloon("임시 기록을 비웠습니다", "저장한 프로젝트와 파일은 그대로입니다."); }, null, Recall.Scenes.Count > 0 || Recall.Baseline != null));
        menu.Items.Add(Sep());
        menu.Items.Add(Item("settings", "설정", () => OpenSettings()));
        menu.Items.Add(Item("power", "종료", Exit));

        menu.Closed += (_, _) => _menuHost?.Hide();
        _menuHost.Show();
        NativeMethods.ForceForeground(new WindowInteropHelper(_menuHost).Handle);
        _menuHost.Activate();
        menu.IsOpen = true;
    }

    private static ControlTemplate HeaderTemplate()
    {
        var t = new ControlTemplate(typeof(MenuItem));
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(ContentPresenter.ContentSourceProperty, "Header");
        t.VisualTree = cp;
        return t;
    }

    private static Window CreateMenuHost() => new()
    {
        WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
        Width = 1, Height = 1, ShowInTaskbar = false, Topmost = true, Left = -32000, Top = -32000, ShowActivated = true,
    };
}

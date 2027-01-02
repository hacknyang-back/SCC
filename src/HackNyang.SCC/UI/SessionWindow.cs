using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Core;
using HackNyang.SCC.Native;
using HackNyang.SCC.Overlay;
using HackNyang.SCC.Session;
using HackNyang.SCC.Theme;

namespace HackNyang.SCC.UI;

/// <summary>
/// 강의 세션(개인 프로젝트) 관리: 장면 미리보기·순서 변경·제목/설명/명령어/강사 메모·제외·판서 다시 편집·학생용 내보내기.
/// </summary>
public sealed partial class SessionWindow : Window
{
    private readonly AppController _app;
    private readonly ListBox _projects = new();
    private readonly SceneList _scenes = new();
    private readonly ContentControl _detail = new();
    private LectureSession? _project;
    private readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly ContentControl _sessionButton = new() { Margin = new Thickness(0, 14, 0, 0), Focusable = false };
    private readonly TextBlock _count = new() { FontWeight = FontWeights.SemiBold, FontSize = 16, VerticalAlignment = VerticalAlignment.Center };
    private CheckBox? _excludeSwitch;
    private bool _binding, _savingBatch;
    private string? _boundFolder;
    private string _shown = "";
    private bool _exporting;
    private bool _reselecting;

    public SessionWindow(AppController app, string? folder)
    {
        _app = app;
        Title = "강의 세션 관리 — HackNyang SCC";
        ThemeManager.StyleWindow(this);
        Width = 1240; Height = 800; MinWidth = 360; MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(320) });
        root.ColumnDefinitions.Add(new ColumnDefinition());

        // 프로젝트 목록
        var left = new DockPanel { Margin = new Thickness(0) };
        left.SetResourceReference(BackgroundProperty, "Scc.Side");
        var lh = new StackPanel { Margin = new Thickness(18, 18, 18, 10) };
        var brand = new StackPanel { Orientation = Orientation.Horizontal };
        brand.Children.Add(Ui.Mascot(34));
        var bt = new StackPanel { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        bt.Children.Add(new TextBlock { Text = "강의 세션", FontWeight = FontWeights.SemiBold, FontSize = 16 });
        bt.Children.Add(Ui.Sub("개인용 · 가리기 전 원본 포함"));
        brand.Children.Add(bt);
        lh.Children.Add(brand);
        lh.Children.Add(_sessionButton);
        DockPanel.SetDock(lh, Dock.Top);
        left.Children.Add(lh);
        var openFolder = Ui.Button("프로젝트 폴더 열기", () => OpenInExplorer(_app.ProjectsRoot), icon: "folder");
        openFolder.Margin = new Thickness(18, 8, 18, 18);
        DockPanel.SetDock(openFolder, Dock.Bottom);
        left.Children.Add(openFolder);
        System.Windows.Automation.AutomationProperties.SetName(_projects, "강의 프로젝트");
        _projects.Background = Brushes.Transparent; _projects.BorderThickness = new Thickness(0);
        _projects.Margin = new Thickness(10, 0, 10, 0);
        _projects.ItemContainerStyle = Ui.St("Scc.ListItem");
        ScrollViewer.SetHorizontalScrollBarVisibility(_projects, ScrollBarVisibility.Disabled);
        _projects.SelectionChanged += (_, _) => { if (!_reselecting && _projects.SelectedItem is ListBoxItem { Tag: string f }) LoadProject(f); };
        left.Children.Add(_projects);
        root.Children.Add(left);

        // 장면 목록
        var mid = new DockPanel { Margin = new Thickness(14, 18, 8, 14) };
        var mh = new StackPanel { Margin = new Thickness(4, 0, 4, 8) };
        int[] widths = [72, 104, 152];
        int width = _app.Settings.Session.ThumbnailWidth;
        _scenes.ResizePreviews(width);
        var sizes = Ui.Segments(["작게", "보통", "크게"], Array.IndexOf(widths, width), i =>
        {
            _scenes.ResizePreviews(widths[i]);
            _app.Settings.Session.ThumbnailWidth = widths[i];
            _app.Store.Save();
        });
        System.Windows.Automation.AutomationProperties.SetName(sizes, "장면 썸네일 크기");
        mh.Children.Add(_count);
        mh.Children.Add(Ui.Horizontal(new TextBlock { Text = "미리보기  ", VerticalAlignment = VerticalAlignment.Center }, sizes));
        _selectionHint = Ui.Sub("Ctrl 여러 장 · Shift 범위 · Ctrl+A 전체");
        mh.Children.Add(_selectionHint);
        DockPanel.SetDock(mh, Dock.Top);
        mid.Children.Add(mh);
        var order = _orderButtons = new StackPanel { Margin = new Thickness(4, 6, 0, 0) };
        order.Children.Add(Ui.Horizontal(Ui.Button("전체 선택", _scenes.SelectAll), Ui.Button("선택 해제", _scenes.UnselectAll)));
        order.Children.Add(Ui.Horizontal(Ui.Button("교재에서 제외", () => SetExcluded(true)), Ui.Button("다시 포함", () => SetExcluded(false))));
        order.Children.Add(Ui.Horizontal(Ui.Button("위로", () => Move(-1), icon: "up"), Ui.Button("아래로", () => Move(1), icon: "down"), Ui.Button("정리…", Organize)));
        DockPanel.SetDock(order, Dock.Bottom);
        mid.Children.Add(order);
        _scenes.Background = Brushes.Transparent; _scenes.BorderThickness = new Thickness(0);
        _scenes.ItemContainerStyle = Ui.St("Scc.ListItem");
        ScrollViewer.SetHorizontalScrollBarVisibility(_scenes, ScrollBarVisibility.Disabled);
        _scenes.SelectionChanged += (_, _) => { if (!_binding) ShowDetail(); };
        mid.Children.Add(_scenes);
        Grid.SetColumn(mid, 1);
        root.Children.Add(mid);

        // 상세
        var right = new DockPanel { Margin = new Thickness(8, 18, 22, 14) };
        var exportBar = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        exportBar.Children.Add(Ui.Button("학생용 내보내기 (Markdown + HTML)", () => Export(true, true), primary: true, icon: "export"));
        exportBar.Children.Add(Ui.Button("Markdown만", () => Export(true, false)));
        exportBar.Children.Add(Ui.Button("HTML만", () => Export(false, true)));
        _reviewButton = Ui.Button("학생이 볼 모습", ToggleStudent);
        exportBar.Children.Add(_reviewButton);
        exportBar.Children.Add(Ui.Button("과정 포함 ✓", ToggleSteps));
        _modeButton = (Button)exportBar.Children[^1];
        _status.Margin = new Thickness(14, 3, 14, 4);
        _status.TextTrimming = TextTrimming.CharacterEllipsis;
        _status.MaxHeight = 46;
        DockPanel.SetDock(exportBar, Dock.Bottom);
        right.Children.Add(exportBar);
        right.Children.Add(new ScrollViewer { Content = _detail, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Grid.SetColumn(right, 2);
        root.Children.Add(right);

        Reload(folder);
        var layout = new AdaptiveColumns(root, ["프로젝트", "장면", "상세·내보내기"], _project == null ? 0 : 1, 980, 334, 412);
        DockPanel.SetDock(_status, Dock.Bottom);
        Content = new DockPanel { Children = { _status, layout } };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            if (_exporting) _cancel?.Cancel();
            else if (_student) ToggleStudent();
            else Close();
            e.Handled = true;
        };
        Closing += (_, e) =>
        {
            if (_exporting || _savingBatch) e.Cancel = true;
            else if (!SaveOrAsk("닫기")) e.Cancel = true;
        };
        Activated += (_, _) => { if (!_exporting && _project != null && Stamp() != _shown) RefreshScenes(); };
    }

    /// <summary>강의 세션이 시작·종료되었다(이 창의 버튼이나 트레이 메뉴).</summary>
    public void SessionChanged() => Reload(_app.Session?.Folder ?? _project?.Folder);

    /// <summary>목록에 그린 내용이 지금 장면과 같은지 보는 값.</summary>
    private string Stamp() => _project == null ? "" : string.Join(",", _project.Scenes.Select(s => $"{s.Id}:{s.Revision}"));

    private void Reload(string? select = null)
    {
        var toggle = _app.SessionActive
            ? Ui.Button("세션 기록 종료", _app.EndSession, icon: "session")
            : Ui.Button("세션 기록 시작", _app.StartSession, primary: true, icon: "session");
        toggle.Margin = new Thickness(0);
        toggle.HorizontalAlignment = HorizontalAlignment.Stretch;
        _sessionButton.Content = _app.SessionActive ? new StackPanel { Children = { toggle,
            Ui.Sub(_app.Session?.ManualOnly == true ? "직접 담은 장면만 기록" : "기존 설정으로 기록") } } :
            new StackPanel { Children = { toggle, Ui.Button("직접 담은 장면만", _app.StartSelectedSession) } };
        _projects.Items.Clear();
        var active = _app.Session?.Folder;
        var folders = LectureSession.ListProjects(_app.ProjectsRoot);
        if (active != null && !folders.Contains(active)) folders.Insert(0, active);
        foreach (var f in folders)
        {
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = Path.GetFileName(f), FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap });
            sp.Children.Add(Ui.Sub(f == active ? "● 지금 기록 중" : Directory.GetLastWriteTime(f).ToString("yyyy-MM-dd HH:mm")));
            var entry = new ListBoxItem { Content = sp, Tag = f };
            System.Windows.Automation.AutomationProperties.SetName(entry, Path.GetFileName(f));
            _projects.Items.Add(entry);
        }
        if (_projects.Items.Count == 0)
        {
            _detail.Content = Empty("아직 강의 세션이 없습니다",
                "[세션 기록 시작]을 누르면 판서한 장면이 개인 프로젝트에 저장됩니다.\n모든 클릭을 자동으로 캡처하지 않습니다. 판서가 생긴 화면만 하나의 장면이 됩니다.");
            _project = null;
            RefreshScenes();
            return;
        }
        var target = select ?? active ?? folders[0];
        _projects.SelectedItem = _projects.Items.Cast<ListBoxItem>().FirstOrDefault(i => (string)i.Tag == target) ?? _projects.Items[0];
    }

    private void LoadProject(string folder)
    {
        if (!SaveOrAsk("열기"))
        {
            _reselecting = true;
            _projects.SelectedItem = _projects.Items.Cast<ListBoxItem>().FirstOrDefault(i => (string)i.Tag == _project?.Folder);
            _reselecting = false;
            return;
        }
        try
        {
            _undoBatch = null;
            _reviewed.Clear();
            _project = _app.Session != null && _app.Session.Folder == folder ? _app.Session : LectureSession.Open(folder);
        }
        catch (Exception ex)
        {
            _project = null; // 이전 강의가 남아 있으면 그것이 내보내진다
            RefreshScenes();
            _detail.Content = Empty("프로젝트를 열지 못했습니다", ex.Message);
            return;
        }
        RefreshScenes();
        _status.Text = _project.Unreadable > 0 ? $"열지 못한 장면 {_project.Unreadable}개는 목록과 교재에서 빠집니다. 파일은 그대로 두었습니다." : "";
        if (_project.Scenes.Count == 0) _detail.Content = Empty("장면이 없습니다", _project.ManualOnly
            ? "정지 화면의 수업 메뉴에서 담기를 선택하세요. 기본 키는 Ctrl+Enter입니다."
            : "세션 기록 중 판서를 하면 그 화면이 장면으로 추가됩니다.");
    }

    internal void DrawingChanged(Scene s)
    {
        if (_project?.Contains(s) != true) return;
        _cancel?.Cancel();
        _scenes.RefreshRow(s);
        if (_scenes.SelectedItem == s && _detail.Content is StackPanel) _detail.Content = Empty("장면 편집 중", "편집을 마치면 최신 장면으로 갱신됩니다.");
    }

    private void RefreshScenes()
    {
        _binding = true;
        try
        {
            var visible = _project?.Scenes ?? [];
            if (_student) visible = visible.Where(s => !s.Excluded).ToList();
            _scenes.Bind(visible, _project != null && _project.Folder == _boundFolder, _student);
            _boundFolder = _project?.Folder;
            _shown = Stamp();
        }
        finally { _binding = false; }
        ShowDetail();
    }

    internal static BitmapSource MakeThumbnail(Scene s, int width)
        => Reduce(Renderer.Flatten(s.Image, s.State), width);

    private static BitmapSource Reduce(BitmapSource flat, int width)
    {
        double scale = Math.Min(1, width / (double)Math.Max(flat.PixelWidth, flat.PixelHeight));
        return scale >= 1 ? flat : PixelTools.Copy(new TransformedBitmap(flat, new ScaleTransform(scale, scale)));
    }

    private void ShowDetail()
    {
        _excludeSwitch = null;
        int count = _scenes.SelectedItems.Count;
        _count.Text = $"장면 {_scenes.Items.Count}개 · {count}개 선택";
        if (_scenes.Items.Count == 0)
        {
            if (_student) _detail.Content = Empty("포함한 장면 없음", "Esc로 편집에 돌아가 장면을 포함하세요.");
            return;
        }
        if (count != 1 || _scenes.SelectedItem is not Scene s)
        {
            int excluded = _scenes.Selection.Count(x => x.Excluded);
            _detail.Content = count == 0 ? Empty("장면을 선택하세요", "한 장을 고르면 판서와 설명을 편집할 수 있습니다.")
                : Empty($"{count}개 선택", $"교재 포함 {count - excluded}개 · 제외 {excluded}개\n선택한 장면의 순서와 포함 여부를 함께 바꿀 수 있습니다.");
            return;
        }
        BitmapSource flat;
        try { flat = Renderer.Flatten(s.Image, s.State); _scenes.Remember(s, Reduce(flat, 200)); }
        catch (Exception err) { _detail.Content = Empty("장면 원본을 열지 못했습니다", err.Message); return; }
        var sp = new StackPanel();
        var img = new Image { Source = flat, Stretch = Stretch.Uniform, MaxHeight = 380 };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        var frame = new Border { CornerRadius = new CornerRadius(12), ClipToBounds = true, Child = img, Margin = new Thickness(0, 0, 0, 12) };
        frame.SetResourceReference(Border.BackgroundProperty, "Scc.Canvas");
        sp.Children.Add(frame);
        if (_student && _project != null)
        {
            ShowStudent(sp, s, img, flat);
            return;
        }

        var actions = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        actions.Children.Add(Ui.Button("판서 다시 편집", () => EditScene(s), icon: "pen"));
        actions.Children.Add(Ui.Button("판서 포함 복사", () => _status.Text = _app.CopyImage(Renderer.Flatten(s.Image, s.State), out var err) ? "복사했습니다." : "복사 실패: " + err, icon: "copy"));
        sp.Children.Add(actions);

        TextBox Field(string label, string? hint, string value, Action<string> set, bool multi = false, bool mono = false)
        {
            sp.Children.Add(Ui.H2(label));
            if (hint != null) { var h = Ui.Sub(hint); h.Margin = new Thickness(0, -4, 0, 6); sp.Children.Add(h); }
            var tb = new TextBox
            {
                Text = value, Style = Ui.St("Scc.TextBox"), AcceptsReturn = multi, TextWrapping = mono ? TextWrapping.NoWrap : TextWrapping.Wrap,
                MinHeight = multi ? 74 : 34, VerticalContentAlignment = multi ? VerticalAlignment.Top : VerticalAlignment.Center,
                HorizontalScrollBarVisibility = mono ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled,
            };
            if (mono) tb.FontFamily = new FontFamily("Cascadia Mono, Consolas, D2Coding");
            System.Windows.Automation.AutomationProperties.SetName(tb, label);
            tb.TextChanged += (_, _) => { set(tb.Text); s.MetadataChanged(); };
            tb.LostFocus += (_, _) => SaveScene(s);
            sp.Children.Add(tb);
            return tb;
        }
        Field("제목", null, s.Title, v =>
        {
            s.Title = v;
            _scenes.RefreshRow(s);
        });
        Field("설명", "학생용 교재에 표시됩니다.", s.Description, v => s.Description = v, multi: true);
        Field("명령어", "직접 입력하거나 붙여넣은 텍스트만 사용합니다(이미지에서 추측하지 않음). 교재에서 복사 버튼이 생깁니다.", s.Command, v => s.Command = v, multi: true, mono: true);
        sp.Children.Add(Ui.Button("비공개 강사 메모…", () => EditNotes(s)));
        var ex = Ui.Row("학생용 내보내기에서 제외", null, _excludeSwitch = Ui.Switch(s.Excluded, SetExcluded));
        ex.Margin = new Thickness(0, 14, 0, 0);
        sp.Children.Add(ex);
        if (s.HasMasks)
        {
            var warn = Ui.Sub("가리기가 있는 장면입니다. 학생용 출력의 모든 이미지는 첫 프레임부터 가린 배경을 사용합니다.");
            warn.Foreground = Ui.Res("Scc.Warn");
            sp.Children.Add(warn);
        }
        _detail.Content = sp;
    }

    private string? SaveScene(Scene s)
    {
        if (_project == null || !s.Dirty) return null;
        try { _project.SaveScene(s); _status.Text = "저장됨"; return null; }
        catch (Exception ex) { _status.Text = "저장 실패: " + ex.Message; return ex.Message; }
    }

    /// <summary>고친 장면을 저장한다. 저장하지 못한 것이 있으면 그 이유를 돌려준다.</summary>
    public string? SaveCurrent()
    {
        string? problem = null;
        foreach (var s in _project?.Scenes.Where(x => x.Dirty).ToList() ?? new List<Scene>()) problem = SaveScene(s) ?? problem;
        return problem;
    }

    /// <summary>저장하고, 저장하지 못하면 어떻게 할지 묻는다. 이 강의를 떠나도 되면 true.</summary>
    private bool SaveOrAsk(string next)
    {
        while (SaveCurrent() is { } problem)
        {
            if (_app.ShuttingDown || _project == _app.Session) return true; // 끝나는 중에는 묻지 않는다. 기록 중인 강의는 앱이 들고 있다가 다시 저장한다
            if (_app.OverlayOpen) { _app.Notify("강의를 저장하지 못했습니다", problem); return false; }
            int r = SccDialog.Show("강의를 저장하지 못했습니다",
                problem + "\n\n저장 폴더(USB, 네트워크, 동기화 폴더)를 확인하고 다시 시도하세요.",
                new[] { "다시 시도", "저장하지 않고 " + next, "취소" }, 0, warning: true);
            if (r == 1) { foreach (var s in _project!.Scenes) s.Dirty = false; return true; }
            if (r != 0) return false;
        }
        return true;
    }

    private async void SetExcluded(bool excluded)
    {
        if (_student || _savingBatch || _project is not { } project || _scenes.SelectedItems.Count == 0) return;
        if (project.ReadOnly) { _status.Text = "읽기 전용 강의입니다."; ShowDetail(); return; }
        RememberBatch(project);
        var pending = project.SetExcluded(_scenes.Selection, excluded);
        _scenes.RefreshRows();
        _shown = Stamp();
        if (_scenes.SelectedItems.Count == 1 && _scenes.SelectedItem is Scene single && _detail.Content is StackPanel)
        {
            // 선택한 한 장의 미리보기와 입력 중인 내용을 그대로 둔다.
            if (_excludeSwitch != null) _excludeSwitch.IsChecked = single.Excluded;
        }
        else ShowDetail();
        if (pending.Count == 0) return;
        _savingBatch = true;
        var root = (UIElement)Content;
        root.IsEnabled = false;
        int failures = 0;
        string? error = null;
        try
        {
            for (int i = 0; i < pending.Count; i++)
            {
                try { project.SaveScene(pending[i]); }
                catch (Exception ex) { failures++; error ??= ex.Message; }
                if (i % 6 == 5)
                {
                    _status.Text = $"저장 중 {i + 1}/{pending.Count}";
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                }
            }
            _status.Text = failures == 0 ? $"{pending.Count}개 저장됨" : $"{failures}개 저장 실패 · 같은 작업으로 재시도 가능\n{error}";
        }
        finally { root.IsEnabled = true; _savingBatch = false; }
    }

    private void Move(int dir)
    {
        if (_student || _project == null || _scenes.SelectedItems.Count == 0) return;
        var list = _project.MoveSelection(_scenes.Selection, dir);
        if (list.SequenceEqual(_project.Scenes)) return;
        RememberBatch(_project);
        try { _project.Reorder(list); _status.Text = "순서 저장됨"; }
        catch (Exception ex) { _status.Text = "순서 저장 실패: " + ex.Message; }
        RefreshScenes();
    }

    private void EditScene(Scene s)
    {
        var project = _project;
        try
        {
            // 편집하는 동안 다른 강의를 골랐더라도 원래 강의에 저장한다.
            _app.EditScene(s, () => project?.SaveScene(s), () =>
            {
                try { if (s.Dirty) project?.SaveScene(s); }
                catch (Exception ex) { _status.Text = "저장 실패: " + ex.Message; }
                if (_project == project) RefreshScenes();
                else if (project != null && _project?.Folder == project.Folder) LoadProject(project.Folder); // 그사이 다시 읽은 옛 내용을 새것으로
                // 다른 앱으로 전환했다면 포커스를 가로채지 않는다.
            });
        }
        catch (Exception ex) { _status.Text = "장면을 열지 못했습니다: " + ex.Message; }
    }

    internal static bool IsInside(string path, string folder)
    {
        static string Full(string p) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)) + Path.DirectorySeparatorChar;
        return Full(path).StartsWith(Full(folder), StringComparison.OrdinalIgnoreCase);
    }

    private async void Export(bool md, bool html)
    {
        if (_project == null) return;
        if (SaveCurrent() is { } problem) { _status.Text = "미저장 · 다시 시도하세요 · " + problem; return; }
        var scenes = _project.Scenes.Where(s => !s.Excluded).ToList();
        if (_app.EditingSelection(scenes)) { _status.Text = "판서 편집을 마친 뒤 내보내세요."; return; }
        if (scenes.Count == 0) { _status.Text = "내보낼 장면이 없습니다(모두 제외됨)."; return; }
        var owner = _project;
        var approved = Stamp();
        var pending = scenes.Count(s => !Reviewed(s));
        if ((pending != 0 || owner.Unreadable > 0) && SccDialog.Show("학생용 교재 검토", Summary(owner) +
            "\n미검토 장면과 누락 수를 확인하세요. 강사 메모는 빠집니다.",
            ["검토로 돌아가기", "확인하고 내보내기"], 0, warning: true) != 1)
        { if (!_student) ToggleStudent(); return; }
        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "학생용 폴더를 만들 위치",
            InitialDirectory = Directory.Exists(AppInfo.DefaultExportsFolder) ? AppInfo.DefaultExportsFolder : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        try
        {
            if (dlg.ShowDialog(this) != true) return;
        }
        catch (Exception ex) { _status.Text = "저장 위치 선택 실패: " + ex.Message; return; }
        if (owner != _project || approved != Stamp()) { _status.Text = "강의가 바뀌어 다시 검토해야 합니다."; return; }
        // 원본 프로젝트 폴더 안에는 만들지 않는다.
        if (IsInside(dlg.FolderName, _project.Folder) || IsInside(dlg.FolderName, _app.ProjectsRoot))
        {
            _status.Text = "프로젝트 폴더 밖의 위치를 고르세요.";
            return;
        }
        try
        {
            var name = FileNaming.Sanitize($"{_project.Doc.Name}_학생용_{DateTime.Now:yyyyMMdd_HHmm}");
            int missing = _project.Unreadable;
            var result = await RunExport(_project.Doc.Name, scenes, Path.Combine(dlg.FolderName, name), md, html);
            ShowExported(result with { Missing = missing }, html);
        }
        catch (OperationCanceledException) { _status.Text = "내보내기 취소 · 변경된 장면을 다시 확인하세요."; }
        catch (Exception ex)
        {
            _status.Text = "내보내기 실패: " + ex.Message;
            Log.Error("내보내기 실패", ex);
        }
    }

    private void ShowExported(Exporter.ExportResult result, bool html)
    {
        var missing = result.Missing > 0 ? $"\n열지 못한 장면 {result.Missing}개는 빠졌습니다." : "";
        var sizes = SizeReport(result);
        _status.Text = $"내보냄: 장면 {result.Scenes}, 이미지 {result.Images}{missing} · {sizes}";
        if (_app.OverlayOpen || !IsActive)
        {
            // 확인 창은 앱의 다른 창을 모두 잠근다. 판서 중에 띄우면 정지 화면을 닫을 수 없게 된다. 슬라이드 위로 띄우지도 않는다.
            _app.Notify("학생용 교재를 만들었습니다", result.Folder + missing);
            _status.Text += "\n" + result.Folder;
            return;
        }
        try
        {
            int r = SccDialog.Show("학생용 교재를 만들었습니다",
                $"{result.Folder}\n\n장면 {result.Scenes}개 · 이미지 {result.Images}장\n강사 메모·가리기 전 원본·편집용 데이터는 넣지 않았습니다.{missing}\n{sizes}",
                html ? new[] { "폴더 열기", "HTML 열기", "닫기" } : new[] { "폴더 열기", "닫기" });
            if (r == 0) OpenInExplorer(result.Folder);
            else if (r == 1 && html) Process.Start(new ProcessStartInfo(Path.Combine(result.Folder, "index.html")) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error("만든 교재를 열지 못함", ex);
        }
    }

    /// <summary>학생용 교재를 만드는 중이다(이 창을 닫거나 앱을 끝낼 수 없다).</summary>
    public bool Exporting => _exporting;

    /// <summary>작업 스레드에서 만든다. 그동안 이 창만 잠기고, 강의 화면의 판서와 단축키는 그대로 쓸 수 있다.</summary>
    private async Task<Exporter.ExportResult> RunExport(string name, List<Scene> scenes, string target, bool md, bool html)
    {
        var root = (UIElement)Content;
        if (_exporting) throw new InvalidOperationException("이미 내보내는 중입니다.");
        _exporting = true;
        using var source = _cancel = new System.Threading.CancellationTokenSource();
        var owner = _project;
        var batch = new ReviewBatch(owner?.Scenes ?? scenes);
        bool steps = _steps;
        var body = ((DockPanel)root).Children[1];
        body.IsEnabled = false; Cursor = Cursors.Wait;
        try
        {
            var copies = scenes.Select(Exporter.Snapshot).ToList();
            var done = new TaskCompletionSource<Exporter.ExportResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            PixelTools.RunInBackground(() =>
            {
                try
                {
                    done.SetResult(Exporter.ExportStudent(name, copies, target, md, html,
                        (n, all) => Dispatcher.BeginInvoke(() =>
                        {
                            if (_cancel == source) _status.Text = $"내보내는 중 {n}/{all} · Esc 취소";
                        }), steps, source.Token, commit => Dispatcher.Invoke(() =>
                        {
                            if (_project != owner || _app.ShuttingDown || _app.EditingSelection(scenes)) throw new OperationCanceledException();
                            batch.Publish(commit);
                        })));
                }
                catch (Exception ex) { done.SetException(ex); }
            });
            return await done.Task;
        }
        finally { Cursor = null; body.IsEnabled = true; _exporting = false; _cancel = null; if (Stamp() != _shown) RefreshScenes(); }
    }

    private static UIElement Empty(string title, string text)
    {
        var sp = new StackPanel { Margin = new Thickness(10, 60, 10, 10), HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 460 };
        var m = Ui.Mascot(72);
        sp.Children.Add(m);
        var t = Ui.H1(title); t.FontSize = 18; t.TextAlignment = TextAlignment.Center; t.Margin = new Thickness(0, 14, 0, 6);
        sp.Children.Add(t);
        var d = Ui.Sub(text, 13.5); d.TextAlignment = TextAlignment.Center;
        sp.Children.Add(d);
        return sp;
    }

    public static void OpenInExplorer(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo(SystemFiles.Explorer, $"\"{folder}\"") { UseShellExecute = true });
        }
        catch (Exception ex) { Log.Error("탐색기 열기 실패", ex); }
    }
}

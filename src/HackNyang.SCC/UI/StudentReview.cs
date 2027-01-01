using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Session;
using HackNyang.SCC.Theme;

namespace HackNyang.SCC.UI;

public sealed partial class SessionWindow
{
    private bool _student, _steps = true;
    private Button _modeButton = null!, _reviewButton = null!;
    private StackPanel _orderButtons = null!;
    private TextBlock _selectionHint = null!;
    private CancellationTokenSource? _cancel;
    private readonly Dictionary<Scene, (int Revision, bool Steps)> _reviewed = new();
    private (Scene Scene, bool Excluded)[]? _undoBatch;

    private bool Reviewed(Scene s) => _reviewed.TryGetValue(s, out var mark) && mark == (s.Revision, _steps);

    private string Summary(LectureSession p)
    {
        var included = p.Scenes.Where(s => !s.Excluded).ToList();
        return $"포함 {included.Count} · 제외 {p.Scenes.Count - included.Count} · 누락 {p.Unreadable} · 미검토 {included.Count(s => !Reviewed(s))} · HTML {included.Sum(s => Exporter.FrameCount(s, _steps))}장";
    }

    private void ToggleStudent()
    {
        _student = !_student;
        _orderButtons.Visibility = _student ? Visibility.Collapsed : Visibility.Visible;
        _selectionHint.Text = _student ? "교재 순서 · 포함한 장면만 표시" : "Ctrl 여러 장 · Shift 범위 · Ctrl+A 전체";
        _reviewButton.Content = _student ? "편집으로 복귀" : "학생이 볼 모습";
        RefreshScenes();
        _status.Text = _student && _project != null ? Summary(_project) + " · Esc 편집" : "편집 화면";
    }

    private void ToggleSteps()
    {
        _steps = !_steps;
        _modeButton.Content = _steps ? "과정 포함 ✓" : "완성본만 ✓";
        if (_student) ShowDetail();
    }

    private void ShowStudent(StackPanel sp, Scene scene, Image image, BitmapSource final)
    {
        var p = _project!;
        int n = p.Scenes.Where(s => !s.Excluded).TakeWhile(s => s != scene).Count() + 1;
        int count = Exporter.FrameCount(scene, _steps);
        int at = count - 1;
        var marker = Ui.Sub("");
        void Step(int shift)
        {
            at = Math.Clamp(at + shift, 0, count - 1);
            if (at == count - 1) image.Source = final;
            else
            {
                var k = Exporter.FrameSteps(scene.State.Objects.Count(o => !o.IsMask && !o.IsShade), Exporter.MaxFramesPerScene)[at];
                try
                {
                    var original = scene.Image;
                    var background = Renderer.Flatten(original, scene.DisplayState(true));
                    image.Source = k == 0 ? background : Renderer.ReviewFrame(background, original, scene.State, k);
                }
                catch (IOException ex)
                {
                    image.Source = null;
                    _reviewed.Remove(scene);
                    _detail.Content = Empty("장면을 다시 확인하세요", ex.Message);
                    return;
                }
            }
            marker.Text = $"HTML {at + 1}/{count} · PNG {final.PixelWidth}×{final.PixelHeight} · {(scene.HasMasks ? "가리기 있음" : "가리기 없음")} · {(scene.State.Crop != null ? "자름" : "전체")}";
        }
        Step(0);
        sp.Children.Add(marker);
        if (count > 1) sp.Children.Add(Ui.Horizontal(Ui.Button("이전 단계", () => Step(-1)), Ui.Button("다음 단계", () => Step(1))));
        string title = string.IsNullOrWhiteSpace(scene.Title) ? $"단계 {n}" : scene.Title.Trim();
        sp.Children.Add(new TextBlock { Text = $"{n}. {title}", TextWrapping = TextWrapping.Wrap, FontSize = 18, FontWeight = FontWeights.SemiBold });
        foreach (var text in new[] { scene.Description.Trim(), scene.Command.TrimEnd() })
            if (text.Length != 0) sp.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 8) });
        sp.Children.Add(Ui.Sub("강사용 확인 · 메모 제외 · 완성본 PNG는 마지막 단계"));
        int revision = scene.Revision;
        sp.Children.Add(Ui.Button(Reviewed(scene) ? "검토됨 · 다음" : "이 장면 확인 후 다음", () =>
        {
            if (revision != scene.Revision) { RefreshScenes(); return; }
            _reviewed[scene] = (revision, _steps);
            if (_scenes.SelectedIndex < _scenes.Items.Count - 1)
            {
                _scenes.SelectedIndex++;
                _scenes.ScrollIntoView(_scenes.SelectedItem);
            }
            else ShowDetail();
            _status.Text = Summary(p);
        }, primary: true));
        _status.Text = Summary(p) + " · Esc 편집";
        _detail.Content = sp;
    }

    [DllImport("user32.dll")]
    private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);

    private void EditNotes(Scene scene)
    {
        if (_app.OverlayOpen || _student || _project == null || _project.ReadOnly) return;
        if (SccDialog.Show("비공개 강사 메모", "모든 화면 공유와 녹화를 종료한 후에만 여세요. 외부 카메라와 일부 캡처 방식은 차단할 수 없습니다.",
            ["취소", "공유 종료 확인"], 0, warning: true) != 1) return;
        var owner = _project;
        var w = new Window { Owner = this, Title = "비공개 강사 메모 · 학생용에서 제외", Width = 480, Height = 320, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        ThemeManager.StyleWindow(w);
        var box = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(12) };
        w.Content = box;
        if (!SetWindowDisplayAffinity(new WindowInteropHelper(w).EnsureHandle(), 0x11))
        { w.Close(); _status.Text = "메모 창 캡처 보호를 켤 수 없습니다."; return; }
        box.Text = scene.Notes;
        w.Deactivated += (_, _) => box.Visibility = Visibility.Hidden;
        w.Activated += (_, _) => box.Visibility = Visibility.Visible;
        w.ShowDialog();
        if (scene.Notes == box.Text) return;
        scene.Notes = box.Text;
        scene.MetadataChanged();
        try { owner.SaveScene(scene); }
        catch (Exception ex) { _status.Text = "메모 미저장 · " + ex.Message; }
    }

    private void RememberBatch(LectureSession p) => _undoBatch = p.Scenes.Select(s => (s, s.Excluded)).ToArray();

    private void Organize()
    {
        if (_project is not { } p) return;
        var menu = new ContextMenu { PlacementTarget = _scenes };
        void Item(string name, Action run, bool enabled = true)
        {
            var item = new MenuItem { Header = name, IsEnabled = enabled };
            item.Click += (_, _) =>
            {
                if (_project != p) return;
                try { run(); }
                catch (Exception ex) { _status.Text = "처리 실패 · " + ex.Message; }
            };
            menu.Items.Add(item);
        }
        Item(_student ? "편집으로 돌아가기" : "교재 포함 장면만 보기", ToggleStudent);
        Item("마지막 일괄 변경 되돌리기", () =>
        {
            var restore = _undoBatch!;
            foreach (var (s, excluded) in restore)
                if (s.Excluded != excluded) { s.Excluded = excluded; s.MetadataChanged(); }
            p.Reorder(restore.Select(x => x.Scene).Concat(p.Scenes.Skip(restore.Length)).ToList());
            _undoBatch = null;
            RefreshScenes();
        }, !_student && _undoBatch != null && !p.ReadOnly);
        Item("선택한 사본으로 새 세션 시작", () =>
        {
            var selected = p.Scenes.Where(_scenes.Selection.Contains).ToArray();
            if (selected.Length == 0 || !SaveOrAsk("새 세션 시작")) return;
            _app.StartSelectedSession();
            if (_app.Session is not { } session || session == p) return;
            foreach (var s in selected) _app.Collect(s, true);
            RefreshScenes();
        }, !_app.SessionActive && _scenes.Selection.Count != 0);
        Item($"미저장 {p.Unsaved}장 · 다시 저장", () => _status.Text = SaveCurrent() ?? "저장됨", !p.ReadOnly);
        menu.IsOpen = true;
    }

    private static string SizeReport(Exporter.ExportResult result)
    {
        var sizes = result.Files.Where(f => f.EndsWith(".png") && !f.Contains('_'))
            .Select(f => new FileInfo(Path.Combine(result.Folder, f))).Where(f => f.Exists).Select(f => f.Length).ToList();
        if (sizes.Count == 0) return "";
        var report = "최종 PNG " + string.Join(" · ", sizes.Take(3).Select((b, i) => $"{i+1:000} {b:N0} B")) + $" / 합계 {sizes.Sum():N0} B";
        if (sizes.Any(b => b > 10 << 20) || sizes.Sum() > 20 << 20)
            report += "\n플로우 첨부 한도 초과 · 보호된 완성본 사본만 나누거나 글자 크기를 확인하며 축소하세요.";
        return report;
    }
}

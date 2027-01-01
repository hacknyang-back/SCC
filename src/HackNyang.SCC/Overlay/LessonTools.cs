using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Core;

namespace HackNyang.SCC.Overlay;

public sealed partial class FreezeWindow
{
    private Key? _peekKey;
    private bool _hidden;
    private Scene? _behind, _dark, _light;
    private ViewTransform _savedView, _savedFit;
    private double _savedZoom;
    private TextBlock? _inkBadge;

    private void RestorePeek()
    {
        _peekKey = null;
        RefreshInk();
    }

    private void RefreshInk()
    {
        bool hide = _hidden || _peekKey != null;
        if (_sceneView.HideInk == hide) return;
        _sceneView.HideInk = hide;
        _selected = null;
        _sceneView.InvalidateVisual();
        _overlay.InvalidateVisual();
        if (_inkBadge == null)
        {
            _inkBadge = new TextBlock
            {
                Text = "설명 숨김 · 복사와 PNG에도 제외", IsHitTestVisible = false, Padding = new Thickness(10, 5, 10, 5),
                Background = Brushes.Black, Foreground = Brushes.White, FontSize = 14
            };
            Canvas.SetRight(_inkBadge, 16); Canvas.SetBottom(_inkBadge, 16);
            _ui.Children.Add(_inkBadge);
        }
        _inkBadge.Visibility = hide ? Visibility.Visible : Visibility.Collapsed;
    }

    private void LessonMenu()
    {
        var menu = new ContextMenu { PlacementTarget = _overlay };
        foreach (string id in HotkeyActions.Lesson.Skip(2))
        {
            if (id is "baseline" or "board" or "collect" or "unprotect") menu.Items.Add(new Separator());
            var item = new MenuItem { Header = HotkeyActions.Labels[id], InputGestureText = Gesture(id) };
            if (id is "collect" or "duplicate") item.IsEnabled = _host.SessionActive;
            if (id == "unprotect") item.IsEnabled = _scene.Protected;
            item.Click += (_, _) => RunAction(id);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    internal static Scene BlankBoard(int w, int h, bool light)
    {
        var bmp = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgr32, null);
        bmp.Lock();
        try
        {
            unsafe { new Span<uint>((void*)bmp.BackBuffer, checked(w * h)).Fill(light ? 0xfffaf9f3u : 0xff13262bu); }
            bmp.AddDirtyRect(new Int32Rect(0, 0, w, h));
        }
        finally { bmp.Unlock(); }
        bmp.Freeze();
        return new Scene { Image = bmp, Source = "board" };
    }

    private void ToggleBoard(bool light)
    {
        if (_dragging || _panning) return;
        FinishInput();
        if (_behind != null && _scene == (light ? _light : _dark)) { RestoreBoard(); return; }
        if (_behind == null)
        {
            _behind = _scene; _savedView = _view; _savedFit = _fitView; _savedZoom = _zoom;
            _host.OnSceneLeft(_scene);
        }
        else _host.OnSceneLeft(_scene);
        var board = light ? _light ??= BlankBoard(_monitor.Bounds.Width, _monitor.Bounds.Height, true)
                          : _dark ??= BlankBoard(_monitor.Bounds.Width, _monitor.Bounds.Height, false);
        DisplayBoard(board);
        ResetView();
        ShowToast($"임시 칠판 · {Gesture(light ? "paper" : "board")} 복귀 · {Gesture("collect")} 담기", 2);
    }

    private void RestoreBoard()
    {
        if (_behind == null) return;
        FinishInput();
        _host.OnSceneLeft(_scene);
        DisplayBoard(_behind);
        _behind = null;
        _fitView = _savedFit; _zoom = _savedZoom;
        ApplyView(_savedView);
        if (_scene.LooksBlack) ShowBlackBanner();
    }

    private void DisplayBoard(Scene scene)
    {
        HideRecallStrip(); HideBanner();
        _hidden = false; RestorePeek();
        _scene = scene;
        _selected = _preview = null;
        _eraseTargets.Clear();
        _sceneView.Scene = scene;
        UpdateSceneButtons();
    }

    private void SetBaseline()
    {
        CommitText();
        if (_behind != null) { ShowToast("칠판에서 돌아온 뒤 기준을 지정하세요", 2); return; }
        var recall = _host.Recall;
        recall.Baseline = recall.Baseline == _scene ? null : _scene;
        if (recall.Baseline != null && !_scene.Pixels.IsSettled) PixelTools.RunInBackground(_scene.Pixels.Settle);
        ShowToast(recall.Baseline == null ? "비교 기준 해제" : $"기준 지정 · 다음 정지에서 {Gesture("compareNow")} 비교", 2);
    }

    private void CompareNow()
    {
        if (_host.Recall.Baseline is not { } before || before == _scene || _behind != null)
        { ShowToast($"다른 정지 화면에서 {Gesture("baseline")}로 기준을 지정하세요", 2); return; }
        ComparePair(before, _scene);
    }

    private void ComparePair(Scene left, Scene right)
    {
        CommitText();
        HideRecallStrip();
        if (!Comparison.Aligned(left, right) && (left.Protected || right.Protected))
        {
            ShowToast("보호 위치가 맞지 않아 비교를 잠갔습니다 · 두 장을 개별 검토하세요", 4);
            return;
        }
        _host.OpenCompare(left, right, _monitor, _returnTo);
    }
}

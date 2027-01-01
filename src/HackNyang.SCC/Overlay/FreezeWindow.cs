using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Capture;
using HackNyang.SCC.Core;
using HackNyang.SCC.Native;
using HackNyang.SCC.Theme;
using Microsoft.Win32;

namespace HackNyang.SCC.Overlay;

public enum FreezeMode { Annotate, Region, Window }

/// <summary>
/// 정지 화면 판서 창. 캡처한 화면 사본을 같은 자리에 표시하고 그 위에 바로 그린다.
/// Esc 로 닫으면 호출 전 앱으로 포커스를 돌려준다. 캡처 결과물에는 이 창의 UI 가 들어가지 않는다
/// (출력은 Renderer.Flatten 으로 따로 그린다).
/// </summary>
public sealed partial class FreezeWindow : Window
{
    private readonly IAppHost _host;
    private readonly MonitorInfo _monitor;
    private readonly Scene _opened; // 이 창을 열 때의 장면
    private readonly IntPtr _returnTo;
    private FreezeMode _mode;
    private Scene _scene;
    private readonly List<WindowEnumerator.WindowItem> _windows;

    private readonly Grid _root = new() { Background = Brushes.Black, ClipToBounds = true };
    private readonly Canvas _sceneCanvas = new() { ClipToBounds = true };
    private readonly SceneView _sceneView = new();
    private readonly OverlayView _overlay = new();
    private readonly Canvas _ui = new();
    private Border? _toolbar;
    private Border? _recallStrip;
    private Border? _regionBar;
    private readonly Border _toast;
    private readonly TextBlock _toastText;
    private Border? _banner;
    private TextBox? _textBox;
    private TextAnnot? _editingText;

    private ViewTransform _view;
    private double _dpi = 1.0;
    private double _zoom = 1.0;
    private ViewTransform _fitView;

    private ToolKind _tool = ToolKind.Pen;
    private string _color;
    private double _widthFactor = 1.0;
    private readonly Dictionary<ToolKind, ToggleButton> _toolButtons = new();

    // 진행 중 상태
    private Annot? _preview;
    private Pt _dragStartImg;
    private Point _dragStartScreen;
    private bool _dragging;
    public bool Dragging => _dragging;
    private bool _panning;
    private Point _panStart;
    private ViewTransform _panStartView;
    private bool _spaceDown;
    private Annot? _selected;
    private bool _moveRecorded;
    private Pt _lastMoveImg;
    private bool _eraseRecorded, _eraseBackdrop, _eraserSizeChanged;
    private Pt _lastEraseImg;
    private List<Annot> _eraseTargets = new();
    private Border? _toolChip;
    private Point _mouse;
    private RectD? _regionSel;
    private WindowEnumerator.WindowItem? _hoverWindow;
    private bool _closing;
    private DispatcherTimer? _toastTimer;
    private readonly HashSet<Scene> _compareSel = new();

    public Scene CurrentScene => _scene;
    public event Action<FreezeWindow>? Finished;

    private AppSettings S => _host.Settings;

    public FreezeWindow(IAppHost host, MonitorInfo monitor, Scene scene, FreezeMode mode, IntPtr returnTo,
        List<WindowEnumerator.WindowItem>? windows = null)
    {
        _host = host; _monitor = monitor; _scene = _opened = scene; _mode = mode; _returnTo = returnTo;
        _windows = windows ?? new List<WindowEnumerator.WindowItem>();
        _color = S.Pen.Color;

        Title = "HackNyang SCC";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Brushes.Black;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = monitor.Bounds.X / monitor.DpiScale; Top = monitor.Bounds.Y / monitor.DpiScale;
        Width = monitor.Bounds.Width / monitor.DpiScale; Height = monitor.Bounds.Height / monitor.DpiScale;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        FontFamily = (FontFamily)Application.Current.FindResource("Scc.Font");

        _sceneCanvas.Children.Add(_sceneView);
        _root.Children.Add(_sceneCanvas);
        _root.Children.Add(_overlay);
        _root.Children.Add(_ui);
        Content = _root;

        _overlay.Draw = DrawOverlay;
        _sceneView.Skip = a => a == _editingText;
        _sceneView.Scene = _scene;

        _toastText = new TextBlock { Foreground = Brushes.White, FontSize = 14, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.NoWrap };
        _toast = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xEE, 0x1B, 0x1D, 0x23)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255)), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(18), Padding = new Thickness(18, 9, 18, 9), Child = _toastText,
            Opacity = 0, IsHitTestVisible = false,
        };
        _ui.Children.Add(_toast);

        _overlay.MouseDown += OnMouseDown;
        _overlay.MouseMove += OnMouseMove;
        _overlay.MouseUp += OnMouseUp;
        // 알림·Win 키처럼 다른 창이 마우스를 가져가면 버튼을 뗀 것을 알 수 없다. 그때까지 그린 것을 확정한다.
        _overlay.LostMouseCapture += (_, _) =>
        {
            if (_closing) return;
            if (_panning) { _panning = false; UpdateCursor(); }
            if (_dragging) EndDrag();
        };
        _overlay.MouseWheel += OnWheel;
        _overlay.MouseLeave += (_, _) =>
        {
            _mouse = new Point(-1000, -1000);
            if (_eraseTargets.Count > 0) _eraseTargets = new List<Annot>();
            _overlay.InvalidateVisual();
        };
        PreviewKeyDown += OnKeyDown;
        PreviewKeyUp += OnKeyUp;
        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        Deactivated += (_, _) => { _spaceDown = false; RestorePeek(); };
        DpiChanged += (_, e) => { _dpi = e.NewDpi.DpiScaleX; PlaceOnMonitor(); ResetView(); };
        SizeChanged += (_, _) => { if (IsLoaded) { ResetView(); } };
    }

    // ───────────────────────── 창 배치·포커스 ─────────────────────────

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        NativeMethods.AddExStyle(hwnd, NativeMethods.WS_EX_TOOLWINDOW);
        PlaceOnMonitor();
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
    }

    /// <summary>빔프로젝터가 빠지거나 해상도가 바뀌면 보이지 않는 정지 화면이 단축키를 막지 않게 끝낸다. 판서는 최근 장면에 남는다.</summary>
    private void OnDisplayChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        if (!_closing && !Monitors.Exists(_monitor.Bounds)) Finish();
    });

    private void PlaceOnMonitor()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        var b = _monitor.Bounds;
        NativeMethods.SetWindowPos(hwnd, NativeMethods.HWND_TOPMOST, b.X, b.Y, b.Width, b.Height, NativeMethods.SWP_NOACTIVATE);
    }

    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        _dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        PlaceOnMonitor();
        var hwnd = new WindowInteropHelper(this).Handle;
        NativeMethods.ForceForeground(hwnd);
        Activate();
        Keyboard.Focus(this);
        ResetView();
        SetTool(_mode == FreezeMode.Annotate ? ToolKind.Pen : ToolKind.Select, hideToolbar: false);
        UpdateCursor();
        if (_mode == FreezeMode.Annotate)
        {
            if (S.Toolbar.Pinned) ShowToolbar(null);
            if (!S.General.FirstRunDone) ShowToast("우클릭: 도구 모음 · 휠: 확대 · Esc: 원래 화면", 3.5);
        }
        else if (_mode == FreezeMode.Region) ShowToast("드래그해서 영역을 고르세요 · Esc: 취소", 2.2);
        else ShowToast("캡처할 창을 클릭하세요 · Esc: 취소", 2.2);
        if (_scene.LooksBlack) ShowBlackBanner();
    }

    private void ResetView()
    {
        double w = ActualWidth > 0 ? ActualWidth : Width, h = ActualHeight > 0 ? ActualHeight : Height;
        _fitView = ViewTransform.Fit(_scene.PixelWidth, _scene.PixelHeight, w, h, 1.0 / _dpi);
        _zoom = 1.0;
        ApplyView(_fitView);
    }

    private void ApplyView(ViewTransform v)
    {
        _view = v;
        _sceneView.RenderTransform = new MatrixTransform(v.Matrix);
        RenderOptions.SetBitmapScalingMode(_sceneView, v.Scale * _dpi > 1.6 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
        if (_textBox != null && _editingText != null) PositionTextBox();
        UpdateCursor();
        _overlay.InvalidateVisual();
    }

    // ───────────────────────── 렌더링(화면 좌표 오버레이) ─────────────────────────

    private bool DrawOverlay(DrawingContext dc)
    {
        double w = _overlay.ActualWidth, h = _overlay.ActualHeight;
        if (_mode != FreezeMode.Annotate)
        {
            var dim = new SolidColorBrush(Color.FromArgb(110, 0, 0, 0));
            Rect? hole = null;
            if (_regionSel is { } r && !r.IsEmpty) hole = _view.ToScreen(r);
            else if (_mode == FreezeMode.Window && _hoverWindow != null) hole = _view.ToScreen(WindowRectInImage(_hoverWindow));
            if (hole is { } hr)
            {
                var g = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, w, h)), new RectangleGeometry(hr));
                dc.DrawGeometry(dim, null, g);
                dc.DrawRectangle(null, new Pen((Brush)FindResource("Tb.Accent"), 2), hr);
                var img = _view.ToImage(hr.TopLeft);
                var label = $"{Math.Round(hr.Width / _view.Scale)} × {Math.Round(hr.Height / _view.Scale)}";
                DrawLabel(dc, label, new Point(hr.Left, Math.Max(4, hr.Top - 30)));
            }
            else
            {
                dc.DrawRectangle(dim, null, new Rect(0, 0, w, h));
                // 십자선
                var pen = new Pen(new SolidColorBrush(Color.FromArgb(140, 255, 255, 255)), 1);
                dc.DrawLine(pen, new Point(_mouse.X, 0), new Point(_mouse.X, h));
                dc.DrawLine(pen, new Point(0, _mouse.Y), new Point(w, _mouse.Y));
            }
            return true;
        }

        if (_preview != null)
        {
            dc.PushTransform(new MatrixTransform(_view.Matrix));
            DrawPreview(dc, _preview);
            dc.Pop();
        }
        if (_regionSel is { } sel && !sel.IsEmpty)
        {
            var sr = _view.ToScreen(sel);
            var pen = new Pen((Brush)FindResource("Tb.Accent"), 1.5) { DashStyle = new DashStyle(new double[] { 4, 3 }, 0) };
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(30, 255, 116, 72)), pen, sr);
        }
        if (_selected != null && _scene.State.Objects.Contains(_selected))
        {
            var b = _selected.Bounds();
            if (_selected is FocusLineAnnot) b = new RectD(0, b.Y, _scene.PixelWidth, b.H);
            var sr = _view.ToScreen(b.Inflate(3 / _view.Scale));
            var accent = (SolidColorBrush)FindResource("Tb.Accent");
            dc.DrawRoundedRectangle(null, new Pen(Brushes.White, 3) { DashStyle = DashStyles.Solid }, sr, 3, 3);
            dc.DrawRoundedRectangle(null, new Pen(accent, 1.5) { DashStyle = new DashStyle(new double[] { 3, 2 }, 0) }, sr, 3, 3);
        }
        // 지우개: 지금 누르면 지워질 판서를 미리 테두리로 알려 준다.
        if (_tool == ToolKind.Eraser && !_panning)
            foreach (var a in _eraseTargets)
            {
                var b = a is FocusLineAnnot ? new RectD(0, a.Bounds().Y, _scene.PixelWidth, a.Bounds().H) : a.Bounds();
                var r = _view.ToScreen(b.Inflate(4 / _view.Scale));
                dc.DrawRoundedRectangle(EraseFill, EraseDark, r, 5, 5);
                dc.DrawRoundedRectangle(null, EraseLight, r, 5, 5);
            }
        return true;
    }

    private static readonly Brush EraseFill = FrozenBrush(Color.FromArgb(34, 0xFF, 0x74, 0x48));
    private static readonly Pen EraseDark = FrozenPen(Color.FromArgb(0xC0, 0, 0, 0), 3.4, null);
    private static readonly Pen EraseLight = FrozenPen(Color.FromRgb(0xFF, 0x9A, 0x78), 1.6, new DashStyle(new double[] { 4, 2.5 }, 0));
    private static Brush FrozenBrush(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    private static Pen FrozenPen(Color c, double w, DashStyle? dash) { var p = new Pen(FrozenBrush(c), w) { DashStyle = dash ?? DashStyles.Solid }; p.Freeze(); return p; }

    private void DrawLabel(DrawingContext dc, string text, Point at)
    {
        var ft = new FormattedText(text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI Semibold"), 12.5, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var r = new Rect(at.X, at.Y, ft.Width + 16, ft.Height + 8);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(230, 27, 29, 35)), null, r, 6, 6);
        dc.DrawText(ft, new Point(at.X + 8, at.Y + 4));
    }

    private void DrawPreview(DrawingContext dc, Annot a)
    {
        switch (a)
        {
            case RedactAnnot r:
                dc.DrawRectangle(Renderer.Brush(ColorUtil.Opaque(r.Color)), new Pen(Brushes.White, 1 / _view.Scale), r.Rect.ToRect());
                break;
            case MosaicAnnot m:
                // 확정 전에는 원본을 다시 샘플링하지 않는다. 자르기 밖의 색도 보이지 않게 한다.
                dc.DrawRectangle(Brushes.DimGray, new Pen(Brushes.White, 1 / _view.Scale), m.Rect.ToRect());
                break;
            case SpotlightAnnot or FocusLineAnnot:
                Renderer.DrawShades(dc, new Rect(0, 0, _scene.PixelWidth, _scene.PixelHeight), new List<Annot> { a });
                break;
            default:
                Renderer.DrawAnnot(dc, a);
                break;
        }
    }

    // ───────────────────────── 도구 상태 ─────────────────────────

    private double DipToImg(double dip) => _fitView.Scale > 0 ? dip / _fitView.Scale : dip * _dpi;

    /// <summary>설정의 DIP 두께를 원본 이미지 픽셀로(정지 화면 1:1 기준). 확대 상태와 무관하게 같은 굵기로 기록한다.</summary>
    private double CurrentWidthImg() => _tool switch
    {
        ToolKind.Highlighter => DipToImg(S.Highlighter.WidthDip) * _widthFactor,
        ToolKind.Arrow => DipToImg(S.Arrow.WidthDip) * _widthFactor,
        ToolKind.Line or ToolKind.Rect or ToolKind.Ellipse => DipToImg(S.Shape.WidthDip) * _widthFactor,
        _ => DipToImg(S.Pen.WidthDip) * _widthFactor,
    };

    private T Styled<T>(T a, bool outline) where T : Annot
    {
        a.Color = _color;
        a.Width = CurrentWidthImg();
        a.Outline = outline;
        a.OutlineColor = S.Outline.Color;
        a.OutlineWidth = DipToImg(S.Outline.WidthDip);
        return a;
    }

    private void SetTool(ToolKind tool, bool hideToolbar = true)
    {
        CommitText();
        _tool = tool;
        RefreshEraseTargets();
        if (tool != ToolKind.Select) _selected = null;
        foreach (var (k, b) in _toolButtons) b.IsChecked = k == tool;
        UpdateCursor();
        RefreshWidthButtons();
        UpdateToolChip();
        _overlay.InvalidateVisual();
        if (hideToolbar && !S.Toolbar.Pinned) HideToolbar();
    }

    private void UpdateCursor()
    {
        if (_mode != FreezeMode.Annotate) { _overlay.Cursor = Cursors.Cross; return; }
        if (_spaceDown || _panning) { _overlay.Cursor = Cursors.SizeAll; return; }
        double px = _view.Scale;
        if (px <= 0) return; // 아직 배치 전
        var color = ColorUtil.ToColor(_color);
        _overlay.Cursor = _tool switch
        {
            ToolKind.Pen => ToolCursors.Brush("pen", color, CurrentWidthImg() * px, _dpi),
            ToolKind.Highlighter => ToolCursors.Brush("highlighter", WithAlpha(ColorUtil.ToColor(S.Highlighter.Color), 0x90), CurrentWidthImg() * px, _dpi),
            ToolKind.Eraser => ToolCursors.Eraser(S.Eraser.SizeDip, _dpi),
            ToolKind.Text => ToolCursors.Text(color, DipToImg(S.Text.SizeDip) * _widthFactor * 1.3 * px, _dpi),
            ToolKind.Number => ToolCursors.Number(_scene.State.NextNumber(), ColorUtil.ToColor(S.Number.Fill), ColorUtil.ToColor(S.Number.Text), DipToImg(S.Number.DiameterDip) * _widthFactor * px, _dpi),
            ToolKind.Select => Cursors.Arrow,
            ToolKind.Line or ToolKind.Arrow or ToolKind.Rect or ToolKind.Ellipse => ToolCursors.Cross(ToolIcon(_tool), color, _dpi),
            _ => ToolCursors.Cross(ToolIcon(_tool), null, _dpi),
        };
    }

    private static Color WithAlpha(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);

    /// <summary>도구의 아이콘·동작 이름(둘이 같다).</summary>
    private static string ToolIcon(ToolKind t) => t switch
    {
        ToolKind.RegionCopy => "regionCopy",
        _ => t.ToString().ToLowerInvariant(),
    };

    // ───────────────────────── 크기 조절·현재 도구 표시 ─────────────────────────

    private bool HasSize => _tool is ToolKind.Pen or ToolKind.Highlighter or ToolKind.Line or ToolKind.Arrow or ToolKind.Rect
        or ToolKind.Ellipse or ToolKind.Number or ToolKind.Text or ToolKind.Eraser;

    private string SizeText() => _tool switch
    {
        ToolKind.Eraser => $"{S.Eraser.SizeDip:0}",
        ToolKind.Number => $"{S.Number.DiameterDip * _widthFactor:0}",
        ToolKind.Text => $"{S.Text.SizeDip * _widthFactor:0}",
        _ => $"{CurrentWidthImg() / DipToImg(1):0.#}",
    };

    /// <summary>지금 도구의 크기를 한 단계 바꾼다([ ] 키, Shift+휠). 커서에 바로 반영된다.</summary>
    private void AdjustSize(int dir)
    {
        if (!HasSize) { ShowToast("이 도구에는 조절할 크기가 없습니다", 1); return; }
        if (_tool == ToolKind.Eraser) SetEraserSize(S.Eraser.SizeDip + dir * (S.Eraser.SizeDip + dir < 40 ? 4 : 8));
        else
        {
            _widthFactor = Math.Clamp(_widthFactor * Math.Pow(1.2, dir), 0.3, 6);
            SizeChangedByUser();
        }
    }

    private void SetEraserSize(double dip)
    {
        S.Eraser.SizeDip = Math.Clamp(Math.Round(dip), EraserSettings.Min, EraserSettings.Max);
        _eraserSizeChanged = true; // 저장은 판서를 끝낼 때 한 번만 한다.
        RefreshEraseTargets();
        SizeChangedByUser();
    }

    private void SizeChangedByUser()
    {
        UpdateCursor();
        RefreshWidthButtons();
        UpdateToolChip();
        _overlay.InvalidateVisual();
        ShowToast($"{HotkeyActions.Labels[ToolIcon(_tool)]} 크기 {SizeText()}", 0.9);
    }

    private void EraserHint() => ShowToast($"지우개 크기 {SizeText()}  ·  {Gesture("sizeDown")} {Gesture("sizeUp")} 키나 Shift+휠로 조절", 1.8);

    private void RefreshWidthButtons()
    {
        foreach (var (b, f) in _widthButtons)
            b.IsChecked = _tool == ToolKind.Eraser ? Math.Abs(S.Eraser.SizeDip - EraserPreset(f)) < 0.5 : Math.Abs(_widthFactor - f) < 0.01;
    }

    private static double EraserPreset(double factor) => factor < 0.9 ? 16 : factor > 1.1 ? 56 : 28;

    private void UpdateToolChip()
    {
        if (_mode != FreezeMode.Annotate || !S.Toolbar.ShowCurrentTool)
        {
            if (_toolChip != null) _toolChip.Visibility = Visibility.Collapsed;
            return;
        }
        if (_toolChip == null)
        {
            _toolChip = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xE0, 0x1B, 0x1D, 0x23)), BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 255, 255, 255)), CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 6, 12, 6), IsHitTestVisible = false,
            };
            _ui.Children.Add(_toolChip);
            Canvas.SetLeft(_toolChip, 16); Canvas.SetBottom(_toolChip, 16);
        }
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new ContentControl { Content = Icons.Make(ToolIcon(_tool), 18, 2), Foreground = (Brush)FindResource("Tb.Accent"), Focusable = false });
        row.Children.Add(new TextBlock
        {
            Text = HotkeyActions.Labels[ToolIcon(_tool)] + (HasSize ? "  " + SizeText() : ""), Foreground = Brushes.White, FontSize = 13, FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
        });
        string? hex = _tool switch
        {
            ToolKind.Highlighter => S.Highlighter.Color,
            ToolKind.Pen or ToolKind.Line or ToolKind.Arrow or ToolKind.Rect or ToolKind.Ellipse or ToolKind.Text => _color,
            _ => null,
        };
        if (hex != null) row.Children.Add(new Border
        {
            Width = 12, Height = 12, CornerRadius = new CornerRadius(6), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(ColorUtil.ToColor(hex)), BorderBrush = Brushes.White, BorderThickness = new Thickness(1),
        });
        _toolChip.Child = row;
        _toolChip.Visibility = Visibility.Visible;
    }

    /// <summary>표시가 그리는 자리를 가리지 않게 마우스가 다가오면 비켜 준다.</summary>
    private void FadeChipNear(Point p)
    {
        if (_toolChip == null) return;
        bool near = p.X < _toolChip.ActualWidth + 70 && p.Y > ActualHeight - _toolChip.ActualHeight - 70;
        _toolChip.Opacity = near ? 0.12 : 1;
    }

    private double EraserRadiusImg => S.Eraser.SizeDip / 2 / _view.Scale;

    private void RefreshEraseTargets()
    {
        var next = _tool == ToolKind.Eraser && _mouse.X > -500 && _view.Scale > 0
            ? Eraser.Targets(_scene.State.Objects, _view.ToImage(_mouse), EraserRadiusImg) : new List<Annot>();
        next.RemoveAll(o => o.IsMask);
        if (next.SequenceEqual(_eraseTargets)) return;
        _eraseTargets = next;
        _overlay.InvalidateVisual();
    }

    // ───────────────────────── 마우스 ─────────────────────────

    private bool IsOverUi(Point p)
    {
        foreach (var el in new FrameworkElement?[] { _toolbar, _recallStrip, _regionBar, _banner })
        {
            if (el == null || el.Visibility != Visibility.Visible) continue;
            var pos = el.TranslatePoint(new Point(0, 0), _root);
            if (new Rect(pos, new Size(el.ActualWidth, el.ActualHeight)).Contains(p)) return true;
        }
        return false;
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        var p = e.GetPosition(_overlay);
        _mouse = p;
        var img = _view.ToImage(p);

        if (e.ChangedButton == MouseButton.Middle || (e.ChangedButton == MouseButton.Left && _spaceDown))
        {
            _panning = true; _panStart = p; _panStartView = _view;
            _overlay.CaptureMouse(); UpdateCursor();
            e.Handled = true; return;
        }

        if (e.ChangedButton == MouseButton.Right)
        {
            if (!_dragging && _mode == FreezeMode.Annotate && Keyboard.Modifiers == ModifierKeys.Shift)
            { CommitText(); LessonMenu(); e.Handled = true; return; }
            if (_dragging) { CancelDrag(); e.Handled = true; return; }
            if (_mode == FreezeMode.Annotate) { CommitText(); ShowToolbar(p); }
            else Finish();
            e.Handled = true; return;
        }
        if (e.ChangedButton != MouseButton.Left) return;

        if (_textBox != null) { CommitText(); e.Handled = true; return; }
        if (_toolbar != null && _toolbar.Visibility == Visibility.Visible && !S.Toolbar.Pinned) HideToolbar();

        if (_mode == FreezeMode.Region)
        {
            HideRegionBar();
            _dragStartImg = ClampImg(img); _dragging = true; _regionSel = null;
            _overlay.CaptureMouse(); e.Handled = true; return;
        }
        if (_mode == FreezeMode.Window)
        {
            _hoverWindow = WindowAt(img); // 앞서 고른 창이 아니라 지금 누른 창
            if (_hoverWindow != null) { _regionSel = WindowRectInImage(_hoverWindow); ShowRegionBar(); }
            e.Handled = true; return;
        }

        if (_sceneView.HideInk && _tool != ToolKind.RegionCopy)
        { _hidden = false; RestorePeek(); }
        _dragStartImg = img; _dragStartScreen = p;
        double tol = 7 / _view.Scale;

        if (e.ClickCount == 2 && (_tool is ToolKind.Select or ToolKind.Text))
        {
            if (ShapeRecognizer.HitTop(_scene.State.Objects, img, tol) is TextAnnot ta) { BeginTextEdit(ta); e.Handled = true; return; }
        }

        switch (_tool)
        {
            case ToolKind.Pen:
            case ToolKind.Highlighter:
                var stroke = Styled(new StrokeAnnot { Points = { img } }, _tool == ToolKind.Pen && S.Pen.Outline);
                if (_tool == ToolKind.Highlighter) { stroke.Highlighter = true; stroke.Color = S.Highlighter.Color; stroke.Opacity = S.Highlighter.Opacity; }
                _preview = stroke;
                break;
            case ToolKind.Line: _preview = Styled(new LineAnnot { P1 = img, P2 = img }, S.Shape.Outline); break;
            case ToolKind.Arrow:
                _preview = Styled(new ArrowAnnot { P1 = img, P2 = img, Head = DipToImg(S.Arrow.HeadDip) * Math.Sqrt(_widthFactor) }, S.Arrow.Outline);
                break;
            case ToolKind.Rect: _preview = Styled(new RectAnnot { Rect = new RectD(img.X, img.Y, 0, 0) }, S.Shape.Outline); break;
            case ToolKind.Ellipse: _preview = Styled(new EllipseAnnot { Rect = new RectD(img.X, img.Y, 0, 0) }, S.Shape.Outline); break;
            case ToolKind.Redact: _preview = new RedactAnnot { Rect = new RectD(img.X, img.Y, 0, 0), Color = S.Mask.RedactColor }; break;
            case ToolKind.Mosaic: _preview = new MosaicAnnot { Rect = new RectD(img.X, img.Y, 0, 0), Block = DipToImg(S.Mask.MosaicBlockDip) }; break;
            case ToolKind.Spotlight: _preview = new SpotlightAnnot { Rect = new RectD(img.X, img.Y, 0, 0), Shade = S.Focus.ShadeOpacity }; break;
            case ToolKind.FocusLine:
                _preview = new FocusLineAnnot { Top = img.Y - DipToImg(S.Focus.LineHeightDip) / 2, Height = DipToImg(S.Focus.LineHeightDip), Shade = S.Focus.ShadeOpacity };
                break;
            case ToolKind.Crop:
            case ToolKind.RegionCopy:
                _regionSel = new RectD(img.X, img.Y, 0, 0);
                break;
            case ToolKind.Number:
                AddNumber(img);
                e.Handled = true; return;
            case ToolKind.Text:
                var hitText = ShapeRecognizer.HitTop(_scene.State.Objects, img, tol) as TextAnnot;
                if (hitText != null) BeginTextEdit(hitText); else BeginTextNew(img);
                e.Handled = true; return;
            case ToolKind.Eraser:
                _eraseRecorded = false;
                _lastEraseImg = img;
                // 바탕 효과(가리기·스포트라이트)는 그 위를 직접 눌렀을 때만 지운다. 글자를 문지르다 가리기가 풀리지 않게 한다.
                _eraseBackdrop = Eraser.Targets(_scene.State.Objects, img, EraserRadiusImg, allowBackdrop: false).Count == 0;
                EraseAt(img);
                _eraseBackdrop = false;
                break;
            case ToolKind.Select:
                _selected = ShapeRecognizer.HitTop(_scene.State.Objects, img, tol);
                if (_selected?.IsMask == true && Keyboard.Modifiers != ModifierKeys.Shift)
                {
                    _selected = null;
                    ShowToast("가리기 잠김 · Shift를 누르고 이동하면 이전 위치가 노출됩니다", 2.6);
                }
                _moveRecorded = false; _lastMoveImg = img;
                break;
        }
        _dragging = true;
        _overlay.CaptureMouse();
        _overlay.InvalidateVisual();
        e.Handled = true;
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        var p = e.GetPosition(_overlay);
        _mouse = p;
        FadeChipNear(p);
        var img = _view.ToImage(p);

        if (_panning)
        {
            ApplyView(new ViewTransform(_panStartView.Scale, _panStartView.OffsetX + p.X - _panStart.X, _panStartView.OffsetY + p.Y - _panStart.Y));
            return;
        }

        if (_mode == FreezeMode.Window && !_dragging && _regionBar == null)
        {
            _hoverWindow = WindowAt(img);
            _overlay.InvalidateVisual();
            return;
        }

        if (!_dragging)
        {
            // 커서는 Windows 가 움직인다. 판서 중이 아닐 때는 지우개 대상이 바뀔 때만 다시 그린다.
            if (_mode != FreezeMode.Annotate) _overlay.InvalidateVisual();
            else if (_tool == ToolKind.Eraser) RefreshEraseTargets();
            return;
        }
        bool shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);

        if (_mode == FreezeMode.Region)
        {
            _regionSel = RectD.FromPoints(_dragStartImg, ClampImg(img));
            _overlay.InvalidateVisual(); return;
        }

        switch (_preview)
        {
            case StrokeAnnot s:
                var last = s.Points[^1];
                if ((img - last).Length * _view.Scale >= 0.75)
                {
                    // 빠른 이동 시 사이 점이 빠져도 선분으로 이어진다. 이벤트 사이 중간점을 보간해 곡선이 각지지 않게 한다.
                    s.Points.Add(img);
                }
                break;
            case LineAnnot l:
                l.P2 = shift ? Snap45(l.P1, img) : img;
                break;
            case FocusLineAnnot f:
                double y0 = Math.Min(_dragStartImg.Y, img.Y), y1 = Math.Max(_dragStartImg.Y, img.Y);
                if (y1 - y0 > 4 / _view.Scale) { f.Top = y0; f.Height = y1 - y0; }
                break;
            case BoxAnnot b:
                var end = img;
                if (shift)
                {
                    double d = Math.Max(Math.Abs(img.X - _dragStartImg.X), Math.Abs(img.Y - _dragStartImg.Y));
                    end = new Pt(_dragStartImg.X + Math.Sign(img.X - _dragStartImg.X) * d, _dragStartImg.Y + Math.Sign(img.Y - _dragStartImg.Y) * d);
                }
                b.Rect = RectD.FromPoints(_dragStartImg, end);
                break;
        }
        if (_tool is ToolKind.Crop or ToolKind.RegionCopy) _regionSel = RectD.FromPoints(ClampImg(_dragStartImg), ClampImg(img));
        if (_tool == ToolKind.Eraser)
        {
            foreach (var step in Eraser.Path(_lastEraseImg, img, EraserRadiusImg)) EraseAt(step);
            _lastEraseImg = img;
            return;
        }
        if (_tool == ToolKind.Select && _selected != null)
        {
            var d = img - _lastMoveImg;
            if (Math.Abs(d.X) + Math.Abs(d.Y) > 0)
            {
                if (!_moveRecorded) { _scene.History.Record(_scene.State); _moveRecorded = true; _scene.Dirty = true; }
                if (_selected is FocusLineAnnot) _selected.Move(0, d.Y); else _selected.Move(d.X, d.Y);
                _lastMoveImg = img;
                _sceneView.InvalidateVisual();
            }
        }
        _overlay.InvalidateVisual();
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_panning && (e.ChangedButton == MouseButton.Middle || e.ChangedButton == MouseButton.Left))
        {
            _panning = false; _overlay.ReleaseMouseCapture(); UpdateCursor(); e.Handled = true; return;
        }
        if (e.ChangedButton != MouseButton.Left || !_dragging) return;
        // 마지막 Move가 병합되어도 버튼을 놓은 실제 지점까지 잇는다.
        OnMouseMove(sender, e);
        EndDrag();
        e.Handled = true;
    }

    /// <summary>끌기를 마치고 결과를 확정한다.</summary>
    private void EndDrag()
    {
        _dragging = false;
        _overlay.ReleaseMouseCapture();
        FinishMove();
        double minDrag = 4 / _view.Scale;

        if (_mode == FreezeMode.Region)
        {
            if (_regionSel is { } r && r.W > minDrag && r.H > minDrag) ShowRegionBar();
            else _regionSel = null;
            _overlay.InvalidateVisual(); return;
        }

        var p = _preview;
        _preview = null;
        switch (p)
        {
            case StrokeAnnot s:
                if (s.Points.Count == 1) s.Points.Add(new Pt(s.Points[0].X + 0.01, s.Points[0].Y));
                Commit(s);
                if (!s.Highlighter && S.Pen.ShapeAssist && ShapeRecognizer.Recognize(s) is { } shape)
                {
                    _scene.Apply(st => { var i = st.Objects.FindIndex(o => o.Id == s.Id); if (i >= 0) st.Objects[i] = shape; });
                    AfterChange();
                    ShowToast("도형으로 보정했습니다 · 실행 취소로 원래 필기", 1.6);
                }
                break;
            case LineAnnot l when (l.P2 - l.P1).Length > minDrag:
                Commit(l); break;
            case FocusLineAnnot f:
                Commit(f); break;
            case BoxAnnot b when b.Rect.W > minDrag && b.Rect.H > minDrag:
                Commit(b); break;
        }

        if (_tool == ToolKind.Crop)
        {
            var sel = _regionSel; _regionSel = null;
            if (sel is { } c && c.W > minDrag && c.H > minDrag)
            {
                var clipped = _scene.State.Crop?.Intersect(c) ?? c;
                if (!clipped.IsEmpty) { _scene.Apply(st => st.Crop = clipped); AfterChange(); ShowToast("자르기 적용", 1.6); }
            }
            else if (_scene.State.Crop != null) ReleaseProtection(cropOnly: true);
        }
        else if (_tool == ToolKind.RegionCopy)
        {
            var sel = _regionSel; _regionSel = null;
            if (sel is { } c && c.W > minDrag && c.H > minDrag) CopyRegion(c);
        }
        RefreshEraseTargets();
        _overlay.InvalidateVisual();
    }

    /// <summary>옮기는 동안 자동 저장이 돌면 중간 위치가 저장된다. 놓은 자리를 다시 저장하게 한다.</summary>
    private void FinishMove()
    {
        if (!_moveRecorded) return;
        _moveRecorded = false;
        _scene.Dirty = true;
        AfterChange();
    }

    private void CancelDrag()
    {
        _dragging = false; _preview = null; _regionSel = null;
        _overlay.ReleaseMouseCapture();
        FinishMove();
        _overlay.InvalidateVisual();
    }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (_mode != FreezeMode.Annotate) return;
        if (Keyboard.Modifiers == ModifierKeys.Shift) { if (!_dragging) AdjustSize(Math.Sign(e.Delta)); e.Handled = true; return; }
        var p = e.GetPosition(_overlay);
        double factor = e.Delta > 0 ? S.Zoom.Step : 1 / S.Zoom.Step;
        double newZoom = Math.Clamp(_zoom * factor, 1.0, S.Zoom.Max);
        if (Math.Abs(newZoom - _zoom) < 1e-6) return;
        if (newZoom <= 1.0001) { ResetView(); ShowZoom(); return; }
        _zoom = newZoom;
        ApplyView(_view.ZoomAt(p, _fitView.Scale * _zoom));
        ShowZoom();
        e.Handled = true;
    }

    private void ShowZoom() => ShowToast($"확대 {_zoom * 100:0}%  ·  원래 배율: {Gesture("zoomReset")}", 0.9);

    private static Pt Snap45(Pt a, Pt b)
    {
        var d = b - a;
        double ang = Math.Round(Math.Atan2(d.Y, d.X) / (Math.PI / 4)) * (Math.PI / 4);
        double len = d.Length;
        return new Pt(a.X + Math.Cos(ang) * len, a.Y + Math.Sin(ang) * len);
    }

    private Pt ClampImg(Pt p) => new(Math.Clamp(p.X, 0, _scene.PixelWidth), Math.Clamp(p.Y, 0, _scene.PixelHeight));

    private WindowEnumerator.WindowItem? WindowAt(Pt img)
    {
        double x = _monitor.Bounds.X + img.X, y = _monitor.Bounds.Y + img.Y; // 캡처 픽셀 = 화면 물리 픽셀
        return _windows.FirstOrDefault(w => w.Bounds.X <= x && x < w.Bounds.X + w.Bounds.Width && w.Bounds.Y <= y && y < w.Bounds.Y + w.Bounds.Height);
    }

    private RectD WindowRectInImage(WindowEnumerator.WindowItem w)
    {
        var r = new RectD(w.Bounds.X - _monitor.Bounds.X, w.Bounds.Y - _monitor.Bounds.Y, w.Bounds.Width, w.Bounds.Height);
        return r.Intersect(new RectD(0, 0, _scene.PixelWidth, _scene.PixelHeight));
    }

    // ───────────────────────── 편집 동작 ─────────────────────────

    private void Commit(Annot a)
    {
        a.Id = _scene.NewId();
        a.CreatedAt = DateTime.Now;
        _scene.Apply(s => s.Objects.Add(a));
        AfterChange();
    }

    private void AfterChange()
    {
        _sceneView.InvalidateVisual();
        _overlay.InvalidateVisual();
        _host.OnSceneChanged(_scene);
        if (_recallStrip != null) HideRecallStrip();
        UpdateSceneButtons();
        if (_tool == ToolKind.Number) UpdateCursor(); // 다음 번호 미리보기
        RefreshEraseTargets();
    }

    private void AddNumber(Pt at)
    {
        var n = new NumberAnnot
        {
            Center = at,
            Value = _scene.State.NextNumber(),
            Diameter = DipToImg(S.Number.DiameterDip) * _widthFactor,
            Color = S.Number.Fill,
            TextColor = S.Number.Text,
            Outline = S.Number.Outline,
            OutlineColor = S.Outline.Color,
            OutlineWidth = DipToImg(S.Outline.WidthDip),
        };
        Commit(n);
    }

    private void ResetNumbers()
    {
        _scene.Apply(s => { s.NumberStart = S.Number.Start; s.NumberAfterId = _scene.NewId(); });
        AfterChange();
        ShowToast($"번호를 {S.Number.Start}부터 다시 시작합니다", 1.4);
    }

    private void EraseAt(Pt img)
    {
        var hits = Eraser.Targets(_scene.State.Objects, img, EraserRadiusImg, _eraseBackdrop);
        hits.RemoveAll(o => o.IsMask);
        if (hits.Count == 0) return;
        if (!_eraseRecorded) { _scene.History.Record(_scene.State); _eraseRecorded = true; }
        foreach (var hit in hits) _scene.State.Objects.Remove(hit);
        _scene.Dirty = true;
        AfterChange();
    }

    private void DeleteSelected()
    {
        if (_selected == null || _selected.IsMask) return;
        var id = _selected.Id;
        _scene.Apply(s => s.Objects.RemoveAll(o => o.Id == id));
        _selected = null;
        AfterChange();
    }

    private void Undo()
    {
        CommitText();
        if (_scene.StepInk(false)) { _selected = null; AfterChange(); } else ShowToast("더 취소할 판서가 없습니다", 1);
    }

    private void Redo()
    {
        CommitText();
        if (_scene.StepInk(true)) { _selected = null; AfterChange(); }
    }

    private void ReleaseProtection(bool cropOnly = false)
    {
        if (!_scene.Protected) return;
        var title = cropOnly ? "자르기 해제" : "가리기·모자이크·자르기 모두 해제";
        if (MessageBox.Show(this, "원본이 다시 보이고 복사·저장에도 반영됩니다. 계속할까요?", title,
            MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
        _scene.Apply(s => { s.Crop = null; if (!cropOnly) s.Objects.RemoveAll(o => o.IsMask); });
        _selected = null;
        AfterChange();
    }

    private void ClearAll()
    {
        CommitText();
        if (!_scene.HasAnnotations) return;
        _scene.ClearInk(S.Number.Start);
        _selected = null;
        AfterChange();
        ShowToast("설명만 지웠습니다 · 가리기와 자르기 유지", 1.6);
    }

    // ───────────────────────── 텍스트 ─────────────────────────

    private void BeginTextNew(Pt at)
    {
        var t = new TextAnnot
        {
            Position = at, Text = "", FontSize = DipToImg(S.Text.SizeDip) * _widthFactor, Font = S.Text.Font, Bold = S.Text.Bold,
            Color = _color, Outline = S.Text.Outline, OutlineColor = S.Outline.Color, OutlineWidth = DipToImg(S.Outline.WidthDip),
            BackColor = S.Text.Background ? S.Text.BackColor : null,
        };
        StartTextBox(t, isNew: true);
    }

    private void BeginTextEdit(TextAnnot t)
    {
        _selected = null;
        StartTextBox(t, isNew: false);
        _sceneView.InvalidateVisual();
    }

    private bool _textIsNew;

    private void StartTextBox(TextAnnot t, bool isNew)
    {
        CommitText();
        _editingText = t; _textIsNew = isNew;
        var col = ColorUtil.ToColor(t.Color);
        _textBox = new TextBox
        {
            Text = t.Text,
            AcceptsReturn = true,
            Background = string.IsNullOrEmpty(t.BackColor) ? new SolidColorBrush(Color.FromArgb(40, 0, 0, 0)) : new SolidColorBrush(ColorUtil.ToColor(t.BackColor)),
            Foreground = new SolidColorBrush(col),
            CaretBrush = new SolidColorBrush(col),
            BorderBrush = (Brush)FindResource("Tb.Accent"),
            BorderThickness = new Thickness(1.5),
            FontFamily = new FontFamily(t.Font + ", Malgun Gothic"),
            FontWeight = t.Bold ? FontWeights.Bold : FontWeights.Normal,
            MinWidth = 120,
            Padding = new Thickness(2),
        };
        InputMethod.SetIsInputMethodEnabled(_textBox, true);
        _textBox.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { CommitText(); e.Handled = true; }
            else if (e.Key == Key.Return && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) { CommitText(); e.Handled = true; }
        };
        _ui.Children.Add(_textBox);
        PositionTextBox();
        _textBox.Loaded += (_, _) => { _textBox?.Focus(); Keyboard.Focus(_textBox); _textBox?.SelectAll(); };
        _overlay.InvalidateVisual();
    }

    private void PositionTextBox()
    {
        if (_textBox == null || _editingText == null) return;
        var p = _view.ToScreen(_editingText.Position);
        _textBox.FontSize = Math.Max(8, _editingText.FontSize * _view.Scale);
        Canvas.SetLeft(_textBox, p.X - 4);
        Canvas.SetTop(_textBox, p.Y - 4);
    }

    private void CommitText()
    {
        if (_textBox == null || _editingText == null) return;
        var text = _textBox.Text.TrimEnd();
        var t = _editingText;
        _ui.Children.Remove(_textBox);
        _textBox = null; _editingText = null;
        if (_textIsNew)
        {
            if (text.Length > 0) { t.Text = text; Commit(t); }
        }
        else
        {
            var id = t.Id;
            if (text != t.Text)
            {
                _scene.Apply(s =>
                {
                    var i = s.Objects.FindIndex(o => o.Id == id);
                    if (i < 0) return;
                    if (text.Length == 0) s.Objects.RemoveAt(i);
                    else if (s.Objects[i] is TextAnnot ta) ta.Text = text;
                });
                AfterChange();
            }
        }
        _sceneView.InvalidateVisual();
        Keyboard.Focus(this);
    }

    // ───────────────────────── 키보드 ─────────────────────────

    private string Gesture(string action) =>
        S.Hotkeys.Annotation.TryGetValue(action, out var g) && g != null ? g : "없음";

    private bool Is(string action, Key key, ModifierKeys mods) =>
        S.Hotkeys.Annotation.TryGetValue(action, out var g) && HotkeyGesture.TryParse(g, out var hk) && hk.Matches(key, mods);

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (_textBox != null && _textBox.IsKeyboardFocusWithin) return; // 텍스트 입력 중에는 글자 키를 도구로 해석하지 않는다.
        var key = HotkeyGesture.RealKey(e);
        var mods = Keyboard.Modifiers;
        if (e.IsRepeat && key is not (Key.Up or Key.Down or Key.OemOpenBrackets or Key.OemCloseBrackets)) { e.Handled = true; return; }

        if (key == Key.Space && mods == ModifierKeys.None)
        {
            if (!_spaceDown) { _spaceDown = true; UpdateCursor(); }
            e.Handled = true; return;
        }

        if (_mode != FreezeMode.Annotate)
        {
            if (key == Key.Escape) { if (_regionBar != null) { HideRegionBar(); _regionSel = null; _overlay.InvalidateVisual(); } else Finish(); }
            else if (key == Key.Return && _regionSel != null) RegionAction("copy");
            e.Handled = true; return;
        }

        // 나가는 키를 다른 키로 바꿨거나 Esc 에 다른 동작을 넣은 설정을 가져왔어도 Esc 는 언제나 나간다.
        if (key == Key.Escape || Is("exit", key, mods))
        {
            // Esc 한 번이면 원래 화면. 도구 모음이나 최근 장면 띠가 열려 있어도 바로 끝낸다.
            // 그리던 도형만은 먼저 취소한다(실수로 시작한 획을 버리는 용도).
            if (_dragging) CancelDrag();
            else Finish();
            e.Handled = true; return;
        }
        if (_dragging) { e.Handled = true; return; }

        string? action = HotkeyActions.DefaultAnnotation.Keys.FirstOrDefault(a => a != "exit" && Is(a, key, mods));
        if (action == null)
        {
            if (_selected is { IsMask: false } && mods == ModifierKeys.None && key is Key.Up or Key.Down)
            {
                double step = _selected is FocusLineAnnot fl ? fl.Height : 1;
                _scene.Apply(_ => { });
                var target = _scene.State.Objects.FirstOrDefault(o => o.Id == _selected.Id);
                target?.Move(0, key == Key.Up ? -step : step);
                _selected = target;
                AfterChange();
                e.Handled = true;
            }
            return;
        }
        e.Handled = true;
        if (action == "peek") { _peekKey = key; RefreshInk(); return; }
        RunAction(action);
    }

    private void OnKeyUp(object sender, KeyEventArgs e)
    {
        if (HotkeyGesture.RealKey(e) == _peekKey) { RestorePeek(); e.Handled = true; }
        if (HotkeyGesture.RealKey(e) == Key.Space && _spaceDown) { _spaceDown = false; UpdateCursor(); e.Handled = true; }
    }

    private void RunAction(string action)
    {
        if (_closing || _dragging) return;
        switch (action)
        {
            case "lesson": LessonMenu(); break;
            case "hideInk": _hidden = !_hidden; RefreshInk(); break;
            case "board": case "paper": ToggleBoard(action == "paper"); break;
            case "baseline": SetBaseline(); break;
            case "compareNow": CompareNow(); break;
            case "collect": case "duplicate":
                CommitText(); ShowToast(_host.Collect(_scene, action == "duplicate"), 1.8); break;
            case "unprotect": ReleaseProtection(); break;
            case "copy": CopyScene(); break;
            case "save": SaveScene(original: false); break;
            case "undo": Undo(); break;
            case "redo": Redo(); break;
            case "previous": Navigate(-1); break;
            case "next": Navigate(+1); break;
            case "toolbar": if (_toolbar?.Visibility == Visibility.Visible) HideToolbar(); else ShowToolbar(Mouse.GetPosition(_root)); break;
            case "select": SetTool(ToolKind.Select); break;
            case "pen": SetTool(ToolKind.Pen); break;
            case "highlighter": SetTool(ToolKind.Highlighter); break;
            case "line": SetTool(ToolKind.Line); break;
            case "arrow": SetTool(ToolKind.Arrow); break;
            case "rect": SetTool(ToolKind.Rect); break;
            case "ellipse": SetTool(ToolKind.Ellipse); break;
            case "number": SetTool(ToolKind.Number); break;
            case "text": SetTool(ToolKind.Text); break;
            case "eraser": SetTool(ToolKind.Eraser); EraserHint(); break;
            case "redact": SetTool(ToolKind.Redact); ShowToast("불투명 가리기: 학생 배포본의 개인정보는 이 도구로 가리세요", 2.2); break;
            case "mosaic": SetTool(ToolKind.Mosaic); ShowToast("모자이크는 정보를 완전히 지우지 못할 수 있습니다", 2.2); break;
            case "crop": SetTool(ToolKind.Crop); ShowToast("자를 영역을 드래그 · 클릭하면 자르기 해제", 1.8); break;
            case "spotlight": SetTool(ToolKind.Spotlight); break;
            case "focusline": SetTool(ToolKind.FocusLine); ShowToast("강조할 줄을 클릭하거나 위아래로 드래그 · ↑↓로 이동", 2); break;
            case "regionCopy": SetTool(ToolKind.RegionCopy); ShowToast("복사할 영역을 드래그하세요", 1.4); break;
            case "sizeDown": AdjustSize(-1); break;
            case "sizeUp": AdjustSize(+1); break;
            case "delete": DeleteSelected(); break;
            case "clearAll": ClearAll(); break;
            case "zoomReset": ResetView(); ShowZoom(); break;
            case "numberReset": ResetNumbers(); break;
            case "keep": ToggleKeep(); break;
            case "recallStrip": if (_recallStrip != null) HideRecallStrip(); else ShowRecallStrip(); break;
            default:
                if (action.StartsWith("color") && int.TryParse(action.AsSpan(5), out var ci))
                {
                    var pal = S.Toolbar.Palette;
                    if (ci - 1 < pal.Count) SetColor(pal[ci - 1]);
                }
                break;
        }
    }

    private void SetColor(string hex)
    {
        _color = hex;
        _host.RememberRecentColor(hex);
        if (_selected != null && _selected is not (RedactAnnot or MosaicAnnot or SpotlightAnnot or FocusLineAnnot))
        {
            var id = _selected.Id;
            _scene.Apply(s => { var o = s.Objects.FirstOrDefault(x => x.Id == id); if (o != null) o.Color = hex; });
            _selected = _scene.State.Objects.FirstOrDefault(x => x.Id == id);
            AfterChange();
        }
        RefreshSwatches();
        UpdateCursor();
        UpdateToolChip();
        _overlay.InvalidateVisual();
        if (_tool is ToolKind.Highlighter or ToolKind.Eraser or ToolKind.Select or ToolKind.Redact or ToolKind.Mosaic
            or ToolKind.Spotlight or ToolKind.FocusLine or ToolKind.Crop or ToolKind.RegionCopy)
            SetTool(ToolKind.Pen, hideToolbar: false);
    }

    // ───────────────────────── 출력 ─────────────────────────

    private void CopyScene()
    {
        CommitText();
        var bmp = Renderer.Flatten(_scene.Image, _scene.DisplayState(_sceneView.HideInk));
        if (_host.CopyImage(bmp, out var err))
            ShowToast(_sceneView.HideInk ? "설명 없이 복사했습니다 · 보호 유지" : _scene.HasMasks ? "판서 포함 이미지를 복사했습니다(가리기 확정)" : "판서 포함 이미지를 복사했습니다", 1.4);
        else ShowToast("복사 실패: " + err, 3);
    }

    private void CopyRegion(RectD r)
    {
        if (_scene.State.Crop is { } crop && crop.Intersect(r).IsEmpty)
        { ShowToast("자른 범위 안에서 선택하세요", 1.6); return; }
        var part = Renderer.Flatten(_scene.Image, _scene.DisplayState(_sceneView.HideInk), region: r);
        if (_host.CopyImage(part, out var err)) ShowToast($"선택 영역 {part.PixelWidth}×{part.PixelHeight} 을 복사했습니다", 1.4);
        else ShowToast("복사 실패: " + err, 3);
    }

    private void SaveScene(bool original)
    {
        CommitText();
        if (original && _scene.Protected)
        {
            var ok = MessageBox.Show(this, // [예/아니요] 창은 Esc 를 받지 않아 [확인/취소] 로 묻는다
                "이 장면에는 가리기 또는 자르기가 있습니다.\n원본 별도 저장은 가리기 전 화면을 그대로 저장합니다.\n공유 폴더가 아닌 곳에 보관하세요. 계속할까요?",
                "원본 별도 저장", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK;
            if (!ok) return;
        }
        var bmp = original ? _scene.Image : Renderer.Flatten(_scene.Image, _scene.DisplayState(_sceneView.HideInk));
        var path = _host.SaveImage(bmp, original, out var err);
        if (path != null) ShowToast((original ? "원본 저장: " : "저장: ") + System.IO.Path.GetFileName(path), 2);
        else ShowToast("저장하지 못했습니다(판서는 그대로 유지): " + err, 4);
    }

    // ───────────────────────── 장면 이동(Recall) ─────────────────────────

    private List<Scene> SceneList()
    {
        var list = _host.Recall.Scenes.ToList();
        // 아직 그리지 않은 화면이나 다시 편집 중인 지난 강의 장면도 ←/→ 로 돌아올 수 있어야 한다.
        if (!list.Contains(_opened)) list.Add(_opened);
        if (_behind == null && !list.Contains(_scene)) list.Add(_scene);
        return list;
    }

    private void Navigate(int dir)
    {
        CommitText();
        if (_behind != null) { RestoreBoard(); return; }
        var list = SceneList();
        int i = list.IndexOf(_scene);
        int j = i + dir;
        if (j < 0 || j >= list.Count) { ShowToast(dir < 0 ? "가장 오래된 장면입니다" : "가장 최근 장면입니다", 1); return; }
        SwitchTo(list[j]);
        ShowToast($"장면 {j + 1}/{list.Count} · {list[j].CapturedAt:HH:mm:ss}", 1.2);
    }

    /// <summary>장면을 바꾼다. 장면 조회는 새 캡처를 만들지 않으며, 떠나는 장면의 판서는 그대로 보존된다.</summary>
    public void SwitchTo(Scene target)
    {
        if (_behind != null) RestoreBoard();
        _hidden = false; RestorePeek();
        if (target == _scene) return;
        try { _ = target.Image; }
        catch (Exception ex) { ShowToast(ex.Message, 3); return; }
        FinishInput(); // 그리던 것과 입력하던 글자는 원래 장면에 남긴다
        var leaving = _scene;
        _host.OnSceneLeft(leaving);
        if (!leaving.HasAnnotations && !leaving.Kept && _host.Recall.Contains(leaving) && !leaving.EverAnnotated) _host.Recall.Remove(leaving);
        _scene = target;
        _selected = null; _preview = null; _eraseTargets = new List<Annot>();
        _sceneView.Scene = target;
        ResetView();
        UpdateSceneButtons();
        if (_recallStrip != null) ShowRecallStrip();
        HideBanner();
        if (target.LooksBlack) ShowBlackBanner();
    }

    private void ToggleKeep()
    {
        if (_behind != null) { ShowToast("칠판은 강의에 담거나 PNG로 저장하세요", 2); return; }
        _scene.Kept = !_scene.Kept;
        _scene.Dirty = true;
        _host.OnSceneChanged(_scene);
        UpdateSceneButtons();
        ShowToast(_scene.Kept ? $"보관 {_host.Recall.Scenes.Count(s => s.Kept)}장 · {_host.Recall.KeptBytes / 1048576.0:F1} MiB · 다시 누르면 해제" : "보관 해제", 1.2);
    }

    // ───────────────────────── 종료 ─────────────────────────

    public void Finish()
    {
        if (_closing) return;
        _closing = true;
        FinishInput();
        Close();
    }

    /// <summary>그리던 획과 입력하던 글자를 확정한다. 여기서 실패해도 정지 화면은 닫혀야 한다.</summary>
    private void FinishInput()
    {
        try
        {
            if (_dragging) EndDrag();
            CommitText();
        }
        catch (Exception ex) { Log.Error("마지막 판서를 확정하지 못함", ex); }
    }

    /// <summary>Alt+F4 처럼 Finish 를 거치지 않고 닫혀도 그리던 것과 입력하던 글자를 남긴다.</summary>
    private bool _returnFocus;
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel) return;
        _returnFocus = NativeMethods.GetForegroundWindow() == new WindowInteropHelper(this).Handle;
        _closing = true;
        FinishInput();
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _closing = true;
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        _toastTimer?.Stop();
        try
        {
            if (_eraserSizeChanged) _host.Store.Save();
            if (_mode == FreezeMode.Annotate) _host.OnSceneLeft(_scene);
            _sceneView.Scene = null; // 창이 수거되기 전에도 원본 비트맵을 바로 놓는다.
        }
        catch (Exception ex) { Log.Error("판서를 마무리하지 못함", ex); } // 여기서 멈추면 앱은 정지 화면이 아직 떠 있는 줄 알고 다음 호출을 모두 막는다
        try { Finished?.Invoke(this); }
        catch (Exception ex) { Log.Error("정지 화면을 닫은 뒤 처리 실패", ex); }
        // 원래 앱으로 입력을 돌려준다.
        if (_returnFocus && _returnTo != IntPtr.Zero && NativeMethods.IsWindow(_returnTo) && NativeMethods.GetForegroundWindow() == IntPtr.Zero) NativeMethods.SetForegroundWindow(_returnTo);
    }

    // ───────────────────────── 영역·창 선택 결과 ─────────────────────────

    private void ShowRegionBar()
    {
        HideRegionBar();
        if (_regionSel is not { } r) return;
        var bar = new StackPanel { Orientation = Orientation.Horizontal };
        bar.Children.Add(PillButton("draw", "판서하기", () => RegionAction("annotate")));
        bar.Children.Add(PillButton("copy", "복사  Enter", () => RegionAction("copy"), primary: true));
        bar.Children.Add(PillButton("save", "저장", () => RegionAction("save")));
        bar.Children.Add(PillButton("close", "취소", () => { HideRegionBar(); _regionSel = null; _overlay.InvalidateVisual(); }));
        _regionBar = ToolbarShell(bar);
        _ui.Children.Add(_regionBar);
        _regionBar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var sr = _view.ToScreen(r);
        double x = Math.Clamp(sr.Right - _regionBar.DesiredSize.Width, 8, ActualWidth - _regionBar.DesiredSize.Width - 8);
        double y = sr.Bottom + 10;
        if (y + _regionBar.DesiredSize.Height > ActualHeight - 8) y = Math.Max(8, sr.Top - _regionBar.DesiredSize.Height - 10);
        Canvas.SetLeft(_regionBar, x); Canvas.SetTop(_regionBar, y);
        _overlay.InvalidateVisual();
    }

    private void HideRegionBar()
    {
        if (_regionBar != null) _ui.Children.Remove(_regionBar);
        _regionBar = null;
    }

    private void RegionAction(string what)
    {
        if (_regionSel is not { } r || r.IsEmpty) return;
        var part = Renderer.Crop(_scene.Image, r);
        switch (what)
        {
            case "copy":
                if (_host.CopyImage(part, out var err)) { Finish(); }
                else ShowToast("복사 실패: " + err, 3);
                break;
            case "save":
                var path = _host.SaveImage(part, false, out var serr);
                if (path != null) Finish(); else ShowToast("저장 실패: " + serr, 4);
                break;
            case "annotate":
                _closing = true;
                Close();
                _host.AnnotateCapture(part, _monitor, _returnTo, _mode == FreezeMode.Window ? "window" : "region");
                break;
        }
    }

    // ───────────────────────── 도구 모음 ─────────────────────────

    private Border ToolbarShell(UIElement content)
    {
        var b = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb((byte)(255 * S.Toolbar.Opacity), 0x1B, 0x1D, 0x23)),
            BorderBrush = (Brush)FindResource("Tb.Border"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(6),
            Child = content,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 22, ShadowDepth = 4, Opacity = 0.45, Color = Colors.Black },
        };
        return b;
    }

    private Button PillButton(string icon, string label, Action click, bool primary = false)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 12, 0) };
        sp.Children.Add(Icons.Make(icon, 18));
        sp.Children.Add(new TextBlock { Text = label, Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold, FontSize = 13.5 });
        var b = new Button { Content = sp, Height = 38, Style = (Style)FindResource("Tb.Action"), Margin = new Thickness(2, 0, 2, 0) };
        if (primary) { b.Background = (Brush)FindResource("Tb.Accent"); b.Foreground = Brushes.White; }
        b.Click += (_, _) => click();
        return b;
    }

    private ToggleButton? _btnOutline, _btnAssist, _btnKeep, _btnPin;
    private Button? _btnPrev, _btnNext, _btnUndo, _btnRedo;
    private readonly List<(Border Ring, string Hex)> _swatches = new();
    private readonly List<(ToggleButton Btn, double Factor)> _widthButtons = new();

    internal Border PrepareToolbar(Size viewport)
    {
        if (_toolbar == null) BuildToolbar();
        var toolbar = _toolbar!;
        toolbar.MaxWidth = Math.Max(1, viewport.Width - 16);
        toolbar.MaxHeight = Math.Max(1, viewport.Height - 16);
        toolbar.Visibility = Visibility.Visible;
        toolbar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return toolbar;
    }

    private void BuildToolbar()
    {
        double hit = S.Toolbar.HitTargetDip, icon = S.Toolbar.IconDip;
        bool horizontal = S.Toolbar.Layout != "vertical";
        _toolButtons.Clear(); _swatches.Clear(); _widthButtons.Clear();

        ToggleButton Tool(ToolKind kind, string iconKey, string action)
        {
            var tb = new ToggleButton { Width = hit, Height = hit, Style = (Style)FindResource("Tb.Toggle"), Content = Icons.Make(iconKey, icon) };
            tb.ToolTip = Tip(HotkeyActions.Labels[action], action);
            tb.Click += (_, _) => { SetTool(kind); if (kind == ToolKind.Eraser) EraserHint(); };
            _toolButtons[kind] = tb;
            return tb;
        }
        Button Act(string iconKey, string label, string? action, Action run)
        {
            var b = new Button { Width = hit, Height = hit, Style = (Style)FindResource("Tb.Action"), Content = Icons.Make(iconKey, icon) };
            b.ToolTip = Tip(label, action);
            b.Click += (_, _) => { run(); if (!S.Toolbar.Pinned && action is not ("undo" or "redo" or "previous" or "next")) HideToolbar(); };
            return b;
        }
        Button LabeledAct(string iconKey, string text, string label, string? action, Action run)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(9, 0, 12, 0) };
            sp.Children.Add(Icons.Make(iconKey, icon * 0.85));
            sp.Children.Add(new TextBlock { Text = text, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold, FontSize = 13.5 });
            var b = new Button { Height = hit, Style = (Style)FindResource("Tb.Action"), Content = sp, Margin = new Thickness(0, 0, 2, 0) };
            b.ToolTip = Tip(label, action);
            b.Click += (_, _) => { run(); if (!S.Toolbar.Pinned) HideToolbar(); };
            return b;
        }
        ToggleButton Flag(string iconKey, string label, bool value, Action<bool> set)
        {
            var t = new ToggleButton { Width = hit, Height = hit, Style = (Style)FindResource("Tb.Toggle"), Content = Icons.Make(iconKey, icon), IsChecked = value };
            t.ToolTip = Tip(label, null);
            t.Click += (_, _) => set(t.IsChecked == true);
            return t;
        }

        var controls = new Dictionary<string, UIElement>();
        StackPanel Group() => new() { Orientation = horizontal ? Orientation.Horizontal : Orientation.Vertical };

        controls["select"] = Tool(ToolKind.Select, "select", "select");
        controls["pen"] = Tool(ToolKind.Pen, "pen", "pen");
        controls["highlighter"] = Tool(ToolKind.Highlighter, "highlighter", "highlighter");
        controls["line"] = Tool(ToolKind.Line, "line", "line");
        controls["arrow"] = Tool(ToolKind.Arrow, "arrow", "arrow");
        controls["rect"] = Tool(ToolKind.Rect, "rect", "rect");
        controls["ellipse"] = Tool(ToolKind.Ellipse, "ellipse", "ellipse");
        controls["number"] = Tool(ToolKind.Number, "number", "number");
        controls["text"] = Tool(ToolKind.Text, "text", "text");
        controls["eraser"] = Tool(ToolKind.Eraser, "eraser", "eraser");

        controls["redact"] = Tool(ToolKind.Redact, "redact", "redact");
        controls["mosaic"] = Tool(ToolKind.Mosaic, "mosaic", "mosaic");
        controls["spotlight"] = Tool(ToolKind.Spotlight, "spotlight", "spotlight");
        controls["focusline"] = Tool(ToolKind.FocusLine, "focusline", "focusline");
        controls["crop"] = Tool(ToolKind.Crop, "crop", "crop");
        controls["regionCopy"] = Tool(ToolKind.RegionCopy, "regionCopy", "regionCopy");

        var colors = S.Toolbar.Palette;
        for (int i = 0; i < Math.Min(6, colors.Count); i++)
            controls[$"color{i + 1}"] = Swatch(colors[i], hit, $"색상 {i + 1}", $"color{i + 1}");
        var recent = Group();
        foreach (var color in S.Toolbar.RecentColors.Where(c => !colors.Contains(c, StringComparer.OrdinalIgnoreCase)).Take(2))
            recent.Children.Add(Swatch(color, hit, "최근 색상", null));
        if (recent.Children.Count > 0)
        {
            foreach (UIElement swatch in recent.Children)
                System.Windows.Automation.AutomationProperties.SetName(swatch, "최근 색상");
            controls["recent"] = recent;
        }
        controls["picker"] = Act("plus", "다른 색 고르기", null, () =>
        {
            var picked = HackNyang.SCC.UI.ColorPicker.Pick(this, _color, S.Toolbar.Palette);
            if (picked != null) { SetColor(picked); ShowToast("색상 " + picked, 1); }
        });

        foreach (var (id, f, label) in new[] { ("thin", 0.66, "가늘게"), ("normal", 1.0, "보통"), ("thick", 1.8, "굵게") })
        {
            var t = new ToggleButton { Width = hit, Height = hit, Style = (Style)FindResource("Tb.Toggle"), IsChecked = Math.Abs(_widthFactor - f) < 0.01 };
            t.Content = new Border { Width = 18, Height = Math.Max(2, 3.5 * f), CornerRadius = new CornerRadius(2), Background = (Brush)FindResource("Tb.Icon") };
            t.ToolTip = Tip("크기 " + label + " · 세밀하게는 [ ] 키나 Shift+휠", null);
            var factor = f;
            t.Click += (_, _) =>
            {
                if (_tool == ToolKind.Eraser) SetEraserSize(EraserPreset(factor));
                else { _widthFactor = factor; SizeChangedByUser(); }
            };
            _widthButtons.Add((t, f));
            controls[id] = t;
        }
        _btnOutline = Flag("outline", "대비 외곽선(어두운·밝은 화면 모두에서 보이게)", S.Arrow.Outline, v =>
        {
            S.Arrow.Outline = v; S.Shape.Outline = v; S.Number.Outline = v; S.Text.Outline = v; S.Pen.Outline = v;
            _host.Store.Save();
            ShowToast(v ? "대비 외곽선 켬" : "대비 외곽선 끔", 1);
        });
        _btnAssist = Flag("assist", "도형 보정(손으로 그린 선·사각형·타원 정리)", S.Pen.ShapeAssist, v =>
        {
            S.Pen.ShapeAssist = v; _host.Store.Save();
            ShowToast(v ? "도형 보정 켬 · 잘못 보정되면 실행 취소" : "도형 보정 끔", 1.4);
        });
        controls["outline"] = _btnOutline;
        controls["assist"] = _btnAssist;

        controls["undo"] = _btnUndo = Act("undo", "실행 취소", "undo", Undo);
        controls["redo"] = _btnRedo = Act("redo", "다시 실행", "redo", Redo);
        controls["numberReset"] = Act("numberReset", "번호 초기화", "numberReset", ResetNumbers);
        controls["clearAll"] = Act("clear", "설명만 지우기 · 보호 유지", "clearAll", ClearAll);
        foreach (var item in S.Toolbar.Items.Where(t => !t.Hidden && HotkeyActions.Lesson.Contains(t.Id)))
            controls[item.Id] = LabeledAct("plus", item.Label, item.Label, item.Id, () => RunAction(item.Id));

        controls["previous"] = _btnPrev = Act("prev", "이전 장면", "previous", () => Navigate(-1));
        controls["recallStrip"] = Act("recall", "최근 장면 목록 · 비교", "recallStrip", () => { if (_recallStrip != null) HideRecallStrip(); else ShowRecallStrip(); });
        controls["next"] = _btnNext = Act("next", "다음 장면", "next", () => Navigate(+1));
        _btnKeep = Flag("bookmark", "이 장면 보관", _scene.Kept, _ => ToggleKeep());
        _btnKeep.ToolTip = Tip("이 장면 보관(최근 장면에서 지워지지 않음)", "keep");
        controls["keep"] = _btnKeep;
        controls["zoomReset"] = Act("zoomReset", "원래 배율", "zoomReset", () => { ResetView(); ShowZoom(); });

        if (horizontal)
        {
            controls["copy"] = LabeledAct("copy", "복사", "판서 포함 복사", "copy", CopyScene);
            controls["save"] = LabeledAct("save", "저장", "PNG 빠른 저장", "save", () => SaveScene(false));
        }
        else
        {
            controls["copy"] = Act("copy", "판서 포함 복사", "copy", CopyScene);
            controls["save"] = Act("save", "PNG 빠른 저장", "save", () => SaveScene(false));
        }
        controls["original"] = Act("camera", "원본(판서 없음) 별도 저장", null, () => SaveScene(true));
        controls["settings"] = Act("settings", "설정", null, () => { Finish(); _host.OpenSettings(); });
        _btnPin = Flag("keep", "도구 모음 고정(선택해도 숨기지 않음)", S.Toolbar.Pinned, v => { S.Toolbar.Pinned = v; _host.Store.Save(); ShowToast(v ? "도구 모음 고정" : "도구를 고르면 도구 모음을 숨깁니다", 1.2); });
        controls["pin"] = _btnPin;
        controls["exit"] = Act("close", "판서 종료 · 원래 화면으로", "exit", Finish);

        var stack = new StackPanel { Orientation = horizontal ? Orientation.Vertical : Orientation.Horizontal };
        foreach (var row in ToolbarLayout.VisibleRows(S.Toolbar.Items))
        {
            var group = Group();
            foreach (var id in row)
            {
                if (!controls.TryGetValue(id, out var control)) continue;
                if (group.Children.Count > 0 && id is "undo" or "previous" or "recent" or "pin")
                    group.Children.Add(Divider(horizontal, hit));
                System.Windows.Automation.AutomationProperties.SetName(control, new ToolbarItem(id).Label);
                group.Children.Add(control);
            }
            if (group.Children.Count == 0) continue;
            if (stack.Children.Count > 0) stack.Children.Add(new Border
            {
                Background = (Brush)FindResource("Tb.Divider"),
                Height = horizontal ? 1 : double.NaN, Width = horizontal ? double.NaN : 1, Margin = new Thickness(4)
            });
            stack.Children.Add(group);
        }
        if (stack.Children.Count == 0) stack.Children.Add(controls["settings"]);
        _toolbar = ToolbarShell(new ScrollViewer
        {
            Content = stack, Focusable = false, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        });
        _toolbar.Opacity = 1;
        _toolbar.Visibility = Visibility.Collapsed;
        // 빈 곳 드래그로 이동
        Point? grab = null;
        _toolbar.MouseLeftButtonDown += (_, e) => { if (e.OriginalSource is Border or Panel) { grab = e.GetPosition(_toolbar); _toolbar.CaptureMouse(); e.Handled = true; } };
        _toolbar.MouseMove += (_, e) =>
        {
            if (grab is not { } g || e.LeftButton != MouseButtonState.Pressed) return;
            var p = e.GetPosition(_root);
            Canvas.SetLeft(_toolbar, Math.Clamp(p.X - g.X, 0, Math.Max(0, ActualWidth - _toolbar.ActualWidth)));
            Canvas.SetTop(_toolbar, Math.Clamp(p.Y - g.Y, 0, Math.Max(0, ActualHeight - _toolbar.ActualHeight)));
        };
        _toolbar.MouseLeftButtonUp += (_, _) => { grab = null; _toolbar.ReleaseMouseCapture(); };
        _toolbar.MouseRightButtonDown += (_, e) => e.Handled = true;
        _ui.Children.Add(_toolbar);
        foreach (var (k, b) in _toolButtons) b.IsChecked = k == _tool;
        RefreshWidthButtons();
        RefreshSwatches();
        UpdateSceneButtons();
    }

    private UIElement Divider(bool horizontal, double hit) => new Border
    {
        Width = horizontal ? 1 : hit * 0.6, Height = horizontal ? hit * 0.6 : 1,
        Background = (Brush)FindResource("Tb.Divider"), Margin = horizontal ? new Thickness(4, 0, 4, 0) : new Thickness(0, 4, 0, 4),
        VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
    };

    private object Tip(string label, string? action)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(new TextBlock { Text = label, Foreground = Brushes.White });
        if (action != null && S.Hotkeys.Annotation.TryGetValue(action, out var g) && g != null)
            sp.Children.Add(new Border
            {
                Margin = new Thickness(10, 0, 0, 0), Padding = new Thickness(6, 0, 6, 1), CornerRadius = new CornerRadius(4),
                Background = new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255)),
                Child = new TextBlock { Text = g, Foreground = new SolidColorBrush(Color.FromRgb(0xC8, 0xCC, 0xD4)), FontSize = 11.5 },
            });
        return sp;
    }

    private UIElement Swatch(string hex, double hit, string label, string? action)
    {
        var dot = new Border
        {
            Width = 18, Height = 18, CornerRadius = new CornerRadius(9),
            Background = new SolidColorBrush(ColorUtil.ToColor(hex)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, 255, 255, 255)), BorderThickness = new Thickness(1),
        };
        var ring = new Border
        {
            Width = 28, Height = 28, CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(2),
            BorderBrush = Brushes.Transparent, Child = dot,
        };
        var b = new Button { Width = hit, Height = hit, Style = (Style)FindResource("Tb.Action"), Content = ring, ToolTip = Tip(label + " " + hex, action) };
        b.Click += (_, _) => { SetColor(hex); if (!S.Toolbar.Pinned) HideToolbar(); };
        _swatches.Add((ring, hex));
        return b;
    }

    private void RefreshSwatches()
    {
        foreach (var (ring, hex) in _swatches)
            ring.BorderBrush = string.Equals(hex, _color, StringComparison.OrdinalIgnoreCase) ? (Brush)FindResource("Tb.Accent") : Brushes.Transparent;
    }

    private void UpdateSceneButtons()
    {
        var list = SceneList();
        int i = list.IndexOf(_scene);
        if (_btnPrev != null) _btnPrev.IsEnabled = i > 0;
        if (_btnNext != null) _btnNext.IsEnabled = i < list.Count - 1;
        if (_btnUndo != null) _btnUndo.IsEnabled = _scene.History.CanUndo;
        if (_btnRedo != null) _btnRedo.IsEnabled = _scene.History.CanRedo;
        if (_btnKeep != null) _btnKeep.IsChecked = _scene.Kept;
    }

    /// <summary>커서 옆에 도구 모음을 띄운다. 화면 밖으로 넘어가지 않게 위치를 조정한다.</summary>
    private void ShowToolbar(Point? at)
    {
        if (_mode != FreezeMode.Annotate) return;
        var tb = PrepareToolbar(new Size(ActualWidth, ActualHeight));
        var size = tb.DesiredSize;
        Point p = at ?? new Point((ActualWidth - size.Width) / 2, 16);
        if (at != null) p = new Point(p.X + 14, p.Y + 14);
        double x = p.X, y = p.Y;
        if (x + size.Width > ActualWidth - 8) x = (at?.X ?? x) - size.Width - 14;
        if (y + size.Height > ActualHeight - 8) y = ActualHeight - size.Height - 8;
        Canvas.SetLeft(tb, Math.Clamp(x, 8, Math.Max(8, ActualWidth - size.Width - 8)));
        Canvas.SetTop(tb, Math.Clamp(y, 8, Math.Max(8, ActualHeight - size.Height - 8)));
        UpdateSceneButtons();
        tb.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(110)));
    }

    private void HideToolbar()
    {
        if (_toolbar != null) _toolbar.Visibility = Visibility.Collapsed;
    }

    // ───────────────────────── 최근 장면 띠 ─────────────────────────

    private void ShowRecallStrip()
    {
        HideRecallStrip();
        var list = SceneList();
        _compareSel.IntersectWith(list);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var s in list)
        {
            var scene = s;
            double tw = 168, th = Math.Max(40, tw * s.PixelHeight / (double)s.PixelWidth);
            th = Math.Min(th, 110);
            var img = new Image { Source = s.Protected ? UI.SessionWindow.MakeThumbnail(s, (int)tw) : s.Pixels.Thumbnail(), Width = tw, Height = th, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            var thumbHost = new Grid { Width = tw, Height = th, ClipToBounds = true };
            thumbHost.Children.Add(img);
            if (!s.Protected && s.HasAnnotations)
                thumbHost.Children.Add(new Image { Source = Thumb(s, tw, th), Width = tw, Height = th, Stretch = Stretch.Uniform });
            var check = new CheckBox
            {
                IsChecked = _compareSel.Contains(s), Margin = new Thickness(6), HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top, ToolTip = "비교할 장면으로 선택", Cursor = Cursors.Hand,
            };
            check.Click += (_, _) =>
            {
                if (check.IsChecked == true) { _compareSel.Add(scene); if (_compareSel.Count > 2) _compareSel.Remove(_compareSel.First(x => x != scene)); }
                else _compareSel.Remove(scene);
                ShowRecallStrip();
            };
            thumbHost.Children.Add(check);
            var caption = new TextBlock
            {
                Text = $"{s.CapturedAt:HH:mm:ss}{(s.Kept ? " · 보관" : "")}{(s == _scene ? " · 지금" : "")}",
                Foreground = new SolidColorBrush(Color.FromRgb(0xC8, 0xCC, 0xD4)), FontSize = 12, Margin = new Thickness(2, 5, 0, 0),
            };
            var card = new StackPanel();
            card.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(2), ClipToBounds = true,
                BorderBrush = s == _scene ? (Brush)FindResource("Tb.Accent") : new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)),
                Child = thumbHost,
            });
            card.Children.Add(caption);
            var btn = new Button { Style = (Style)FindResource("Tb.Action"), Content = card, Margin = new Thickness(4), Padding = new Thickness(4) };
            btn.Click += (_, e) => { if (e.OriginalSource is not CheckBox) SwitchTo(scene); };
            row.Children.Add(btn);
        }
        var scroller = new ScrollViewer
        {
            Content = row, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MaxWidth = Math.Max(300, ActualWidth - 80),
        };
        var header = new DockPanel { Margin = new Thickness(6, 2, 6, 6), LastChildFill = false };
        header.Children.Add(new TextBlock
        {
            Text = $"최근 장면 {list.Count} · 판서가 생긴 장면과 보관한 장면만 남습니다",
            Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center,
        });
        var closeBtn = PillButton("close", "닫기", HideRecallStrip);
        DockPanel.SetDock(closeBtn, Dock.Right);
        var compareBtn = PillButton("compare", _compareSel.Count == 2 ? "전후 비교" : $"비교할 장면 2개 선택 ({_compareSel.Count}/2)", OpenCompare, primary: _compareSel.Count == 2);
        compareBtn.IsEnabled = _compareSel.Count == 2;
        DockPanel.SetDock(compareBtn, Dock.Right);
        var clearBtn = PillButton("trash", "기록 비우기", () =>
        {
            foreach (var sc in _host.Recall.Scenes.ToList()) if (sc != _scene) _host.Recall.Remove(sc);
            _compareSel.Clear(); ShowRecallStrip(); UpdateSceneButtons();
            ShowToast("임시 기록을 비웠습니다(저장한 프로젝트는 그대로)", 1.6);
        });
        DockPanel.SetDock(clearBtn, Dock.Right);
        header.Children.Add(closeBtn);
        header.Children.Add(compareBtn);
        header.Children.Add(clearBtn);
        var panel = new StackPanel();
        panel.Children.Add(header);
        panel.Children.Add(scroller);
        _recallStrip = ToolbarShell(panel);
        _recallStrip.MouseRightButtonDown += (_, e) => e.Handled = true;
        _ui.Children.Add(_recallStrip);
        _recallStrip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(_recallStrip, Math.Max(8, (ActualWidth - Math.Min(_recallStrip.DesiredSize.Width, ActualWidth - 16)) / 2));
        Canvas.SetTop(_recallStrip, Math.Max(8, ActualHeight - _recallStrip.DesiredSize.Height - 24));
    }

    internal static BitmapSource Thumb(Scene s, double w, double h)
    {
        // 판서 레이어만 작게 그린다(원본은 공유 비트맵을 그대로 축소 표시).
        var dv = new DrawingVisual();
        double sc = Math.Min(1, Math.Min(w / s.PixelWidth, h / s.PixelHeight)); // 좁고 긴 그림을 늘리면 몇 GB 가 된다
        using (var dc = dv.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(sc, sc));
            var st = s.State;
            foreach (var m in Renderer.Masks(st.Objects)) Renderer.DrawMask(dc, s.Image, m, st.Objects);
            foreach (var a in st.Objects.Where(o => !o.IsMask && !o.IsShade)) Renderer.DrawAnnot(dc, a);
            Renderer.DrawShades(dc, new Rect(0, 0, s.PixelWidth, s.PixelHeight), st.Objects.Where(o => o.IsShade).ToList());
            dc.Pop();
        }
        var rtb = new RenderTargetBitmap((int)Math.Ceiling(s.PixelWidth * sc), (int)Math.Ceiling(s.PixelHeight * sc), 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }

    private void HideRecallStrip()
    {
        if (_recallStrip != null) _ui.Children.Remove(_recallStrip);
        _recallStrip = null;
    }

    private void OpenCompare()
    {
        var pair = SceneList().Where(_compareSel.Contains).ToList(); // 시간 순(왼쪽=이전)
        if (pair.Count != 2)
        {
            // 고른 뒤에 기록에서 정리된 장면이 있다.
            ShowRecallStrip();
            ShowToast("고른 장면이 기록에서 정리되었습니다. 비교할 장면을 다시 고르세요", 2);
            return;
        }
        ComparePair(pair[0], pair[1]);
    }

    // ───────────────────────── 알림 ─────────────────────────

    public void ShowToast(string text, double seconds)
    {
        _toastText.Text = text;
        _toast.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double w = ActualWidth > 0 ? ActualWidth : Width, h = ActualHeight > 0 ? ActualHeight : Height;
        Canvas.SetLeft(_toast, (w - _toast.DesiredSize.Width) / 2);
        Canvas.SetTop(_toast, h - _toast.DesiredSize.Height - 36);
        _toast.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(90)));
        _toastTimer?.Stop();
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer?.Stop();
            _toast.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(260)));
        };
        _toastTimer.Start();
    }

    private void ShowBlackBanner()
    {
        HideBanner();
        var text = new TextBlock
        {
            Text = "캡처한 화면이 검게 나왔습니다. 보호된 창(영상·보안 앱), 잠긴 화면이거나 접근할 수 없는 화면일 수 있습니다.\n" +
                   "SCC는 보호를 우회하지 않습니다. 해당 앱의 자체 캡처 기능을 쓰거나, 다른 창 위에서 다시 호출해 보세요.",
            Foreground = Brushes.White, FontSize = 13.5, MaxWidth = 720, Margin = new Thickness(10, 4, 6, 4),
        };
        var close = PillButton("close", "닫기", HideBanner);
        var dp = new DockPanel();
        DockPanel.SetDock(close, Dock.Right);
        dp.Children.Add(close);
        dp.Children.Add(text);
        _banner = ToolbarShell(dp);
        _banner.BorderBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xC0, 0x48));
        _ui.Children.Add(_banner);
        _banner.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(_banner, Math.Max(8, (Width - _banner.DesiredSize.Width) / 2));
        Canvas.SetTop(_banner, 24);
    }

    private void HideBanner()
    {
        if (_banner != null) _ui.Children.Remove(_banner);
        _banner = null;
    }
}

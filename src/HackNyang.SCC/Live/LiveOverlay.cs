using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Core;
using HackNyang.SCC.Native;
using HackNyang.SCC.Theme;
using Microsoft.Win32;

namespace HackNyang.SCC.Live;

public enum LiveMode { Draw, Interact }
public enum LiveTool { Pen, FadePen, Highlighter, Arrow, Eraser, Laser }

/// <summary>
/// 실시간 판서. 실제 화면이 계속 바뀌는 동안 투명 창 위에 그린다.
/// 판서는 화면에 고정된 표시일 뿐 앱 내용과 함께 움직이지 않는다.
/// 조작 모드에서는 창이 클릭 통과(WS_EX_TRANSPARENT)가 되어 클릭·스크롤이 원래 앱으로 간다.
/// 기능이 꺼져 있으면 타이머·렌더링을 멈춘다.
/// </summary>
public sealed class LiveOverlay
{
    private readonly IAppHostLive _host;
    private readonly MonitorInfo _monitor;
    private Window? _surface;
    private LiveCanvas? _canvas;
    private Window? _bar;
    private LiveMode _mode = LiveMode.Draw;
    private LiveTool _tool = LiveTool.Pen;
    private bool _clickHighlight;
    private DispatcherTimer? _timer;
    private bool _prevLButton;
    private bool _stopped;
    private double _dpi = 1;
    private readonly Dictionary<object, ToggleButton> _buttons = new();

    public event Action? Stopped;

    public LiveOverlay(IAppHostLive host, MonitorInfo monitor)
    {
        _host = host; _monitor = monitor;
        _clickHighlight = host.Settings.Live.ClickHighlight;
    }

    private AppSettings S => _host.Settings;

    public void Start()
    {
        var b = _monitor.Bounds;
        // 모니터와 크기가 똑같으면 Windows 가 전체 화면 앱으로 보고 작업 표시줄을 숨긴다. 맨 아래 1px 을 비워 강의 중에도 작업 표시줄을 남긴다.
        _canvas = new LiveCanvas(S);
        _surface = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, Topmost = true,
            ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize, Title = "SCC Live",
            Left = b.X / _monitor.DpiScale, Top = b.Y / _monitor.DpiScale, Width = b.Width / _monitor.DpiScale, Height = b.Height / _monitor.DpiScale,
            Content = _canvas, ShowActivated = true,
        };
        _surface.SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(_surface).Handle;
            NativeMethods.AddExStyle(h, NativeMethods.WS_EX_TOOLWINDOW);
            NativeMethods.SetWindowPos(h, NativeMethods.HWND_TOPMOST, b.X, b.Y, b.Width, b.Height - 1, NativeMethods.SWP_SHOWWINDOW);
        };
        _surface.Loaded += (_, _) => { _dpi = VisualTreeHelper.GetDpi(_surface).DpiScaleX; ApplyMode(); };
        _surface.DpiChanged += (_, _) =>
        {
            var h = new WindowInteropHelper(_surface).Handle;
            NativeMethods.SetWindowPos(h, NativeMethods.HWND_TOPMOST, b.X, b.Y, b.Width, b.Height - 1, NativeMethods.SWP_NOACTIVATE);
            _dpi = VisualTreeHelper.GetDpi(_surface).DpiScaleX;
        };
        _surface.PreviewKeyDown += (_, e) =>
        {
            var key = HotkeyGesture.RealKey(e); // 한글 입력 상태에서도 같은 키로 읽는다
            if (key == Key.Escape) Stop();
            else if (key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control) _canvas?.Undo();
            else if (key is Key.OemOpenBrackets or Key.OemCloseBrackets && _tool == LiveTool.Eraser) ResizeEraser(key == Key.OemCloseBrackets ? 1 : -1);
            else return;
            e.Handled = true;
        };
        _surface.PreviewMouseWheel += (_, e) =>
        {
            if (_tool != LiveTool.Eraser || Keyboard.Modifiers != ModifierKeys.Shift) return;
            ResizeEraser(Math.Sign(e.Delta)); e.Handled = true;
        };
        _canvas.MouseDown += OnDown;
        _canvas.MouseMove += OnMove;
        _canvas.MouseUp += (_, e) => { if (e.ChangedButton == MouseButton.Left) EndStroke(); };
        _canvas.LostMouseCapture += (_, _) => EndStroke(); // 다른 창이 마우스를 가져가도 그리던 획을 끝맺는다
        _canvas.FadesChanged += UpdateTimer;
        _surface.Closed += (_, _) => Stop();
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        _surface.Show();
        BuildBar();
        UpdateTimer();
        Log.Info("실시간 판서 시작");
    }

    private void OnDisplayChanged(object? sender, EventArgs e) =>
        Application.Current.Dispatcher.BeginInvoke(new Action(Stop)); // 디스플레이 변경 후 투명 창이 입력을 막고 남지 않게 끝낸다.

    public void Stop()
    {
        if (_stopped) return;
        _stopped = true;
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        _timer?.Stop(); _timer = null;
        if (_eraserResized) _host.Store.Save();
        try { _bar?.Close(); } catch { }
        try { _surface?.Close(); } catch { }
        _bar = null; _surface = null;
        Log.Info("실시간 판서 종료");
        Stopped?.Invoke();
    }

    /// <summary>정지 화면을 찍는 동안 도구 모음만 숨긴다. 그려 둔 판서는 그대로 찍힌다.</summary>
    public void ShowBar(bool visible)
    {
        if (_bar != null && !_stopped) _bar.Visibility = visible ? Visibility.Visible : Visibility.Hidden;
    }

    /// <summary>실시간 판서 창들의 핸들(포커스를 돌려줄 창을 고를 때 뺀다).</summary>
    public IEnumerable<IntPtr> Handles()
    {
        foreach (var w in new[] { _surface, _bar }) if (w != null) yield return new WindowInteropHelper(w).Handle;
    }

    /// <summary>그리는 중이면 키보드(Esc, Ctrl+Z)를 받아야 할 창. 조작·레이저 모드면 null.</summary>
    public IntPtr? KeyboardTarget =>
        _surface != null && _mode == LiveMode.Draw && _tool != LiveTool.Laser ? new WindowInteropHelper(_surface).Handle : null;

    // ───────────── 모드 ─────────────

    private void ApplyMode()
    {
        if (_surface == null || _canvas == null) return;
        var h = new WindowInteropHelper(_surface).Handle;
        bool passThrough = _mode == LiveMode.Interact || _tool == LiveTool.Laser;
        NativeMethods.SetClickThrough(h, passThrough);
        _canvas.CatchInput = !passThrough;
        _canvas.Cursor = passThrough ? null : ToolCursor();
        _canvas.ShowLaser = _tool == LiveTool.Laser && _mode == LiveMode.Draw;
        foreach (var (k, b) in _buttons)
        {
            b.IsChecked = k switch
            {
                LiveTool t => _mode == LiveMode.Draw && t == _tool,
                LiveMode.Interact => _mode == LiveMode.Interact,
                "click" => _clickHighlight,
                _ => b.IsChecked,
            };
        }
        if (!passThrough)
        {
            NativeMethods.ForceForeground(h);
            _surface.Activate();
        }
        UpdateTimer();
    }

    private Cursor ToolCursor() => _tool switch
    {
        LiveTool.Arrow => Overlay.ToolCursors.Cross("arrow", ColorUtil.ToColor(S.Arrow.Color), _dpi),
        LiveTool.Eraser => Overlay.ToolCursors.Eraser(S.Eraser.SizeDip, _dpi),
        LiveTool.Highlighter => Overlay.ToolCursors.Brush("highlighter", WithAlpha(ColorUtil.ToColor(S.Highlighter.Color)), S.Highlighter.WidthDip, _dpi),
        _ => Overlay.ToolCursors.Brush(_tool == LiveTool.FadePen ? "fade" : "pen", ColorUtil.ToColor(S.Pen.Color), S.Pen.WidthDip, _dpi),
    };

    private static Color WithAlpha(Color c) => Color.FromArgb(0x90, c.R, c.G, c.B);

    private bool _eraserResized;

    private void ResizeEraser(int dir)
    {
        S.Eraser.SizeDip = Math.Clamp(S.Eraser.SizeDip + dir * 4, EraserSettings.Min, EraserSettings.Max);
        _eraserResized = true;
        if (_canvas != null) _canvas.Cursor = ToolCursor();
    }

    private void SetTool(LiveTool t) { _tool = t; _mode = LiveMode.Draw; ApplyMode(); }

    /// <summary>레이저·클릭 강조·사라지는 선이 있을 때만 타이머를 돈다.</summary>
    private void UpdateTimer()
    {
        bool need = !_stopped && ((_tool == LiveTool.Laser && _mode == LiveMode.Draw) || _clickHighlight || (_canvas?.HasAnimations ?? false));
        if (need && _timer == null)
        {
            _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
            _timer.Tick += Tick;
            _timer.Start();
        }
        else if (!need && _timer != null)
        {
            _timer.Stop(); _timer = null;
            _canvas?.SetLaser(null);
        }
    }

    private void Tick(object? sender, EventArgs e)
    {
        try
        {
            if (_canvas == null) return;
            NativeMethods.GetCursorPos(out var p);
            var local = new Point((p.X - _monitor.Bounds.X) / _dpi, (p.Y - _monitor.Bounds.Y) / _dpi);
            bool inside = p.X >= _monitor.Bounds.X && p.X < _monitor.Bounds.X + _monitor.Bounds.Width && p.Y >= _monitor.Bounds.Y && p.Y < _monitor.Bounds.Y + _monitor.Bounds.Height;
            _canvas.SetLaser(_tool == LiveTool.Laser && _mode == LiveMode.Draw && inside ? local : null);
            if (_clickHighlight)
            {
                bool down = (NativeMethods.GetAsyncKeyState(NativeMethods.VK_LBUTTON) & 0x8000) != 0;
                if (down && !_prevLButton && inside && !OverBar(p)) _canvas.AddRipple(local);
                _prevLButton = down;
            }
            _canvas.Animate();
            if (!_canvas.HasAnimations && !(_tool == LiveTool.Laser && _mode == LiveMode.Draw) && !_clickHighlight) UpdateTimer();
        }
        catch (Exception ex)
        {
            Log.Error("실시간 판서 오류", ex);
            Stop();
        }
    }

    private bool OverBar(NativeMethods.POINT p)
    {
        if (_bar == null) return false;
        var h = new WindowInteropHelper(_bar).Handle;
        NativeMethods.GetWindowRect(h, out var r);
        return p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom;
    }

    // ───────────── 그리기 ─────────────

    private Annot? _current;
    private Pt? _erasing;

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        if (_canvas == null) return;
        if (e.ChangedButton == MouseButton.Right) { EndStroke(); _mode = LiveMode.Interact; ApplyMode(); return; }
        if (e.ChangedButton != MouseButton.Left) return;
        var p = Pt.From(e.GetPosition(_canvas));
        if (_tool == LiveTool.Eraser)
        {
            _erasing = p;
            _canvas.CaptureMouse();
            _canvas.Snapshot();
            _canvas.Erase(p, S.Eraser.SizeDip / 2);
            return;
        }
        _current = _tool switch
        {
            LiveTool.Arrow => new ArrowAnnot { P1 = p, P2 = p, Color = S.Arrow.Color, Width = S.Arrow.WidthDip, Head = S.Arrow.HeadDip, Outline = S.Arrow.Outline, OutlineColor = S.Outline.Color, OutlineWidth = S.Outline.WidthDip },
            LiveTool.Highlighter => new StrokeAnnot { Points = { p }, Highlighter = true, Color = S.Highlighter.Color, Width = S.Highlighter.WidthDip, Opacity = S.Highlighter.Opacity },
            _ => new StrokeAnnot { Points = { p }, Color = S.Pen.Color, Width = S.Pen.WidthDip, Outline = S.Pen.Outline, OutlineColor = S.Outline.Color, OutlineWidth = S.Outline.WidthDip },
        };
        _canvas.Preview = _current;
        _canvas.CaptureMouse();
        _canvas.InvalidateVisual();
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (_canvas == null) return;
        if (_erasing is { } from)
        {
            var to = Pt.From(e.GetPosition(_canvas));
            foreach (var step in Annotation.Eraser.Path(from, to, S.Eraser.SizeDip / 2)) _canvas.Erase(step, S.Eraser.SizeDip / 2);
            _erasing = to;
            return;
        }
        if (_current == null) return;
        var p = Pt.From(e.GetPosition(_canvas));
        if (_current is StrokeAnnot s) { if ((p - s.Points[^1]).Length > 0.6) s.Points.Add(p); }
        else if (_current is LineAnnot l) l.P2 = p;
        _canvas.InvalidateVisual();
    }

    private void EndStroke()
    {
        if (_canvas == null || _stopped) return;
        if (_erasing != null) { _erasing = null; _canvas.ReleaseMouseCapture(); _canvas.DropEmptySnapshot(); return; }
        if (_current == null) return;
        var a = _current; _current = null; _canvas.Preview = null;
        _canvas.ReleaseMouseCapture();
        if (a is StrokeAnnot s && s.Points.Count == 1) s.Points.Add(new Pt(s.Points[0].X + 0.01, s.Points[0].Y));
        if (a is LineAnnot l && (l.P2 - l.P1).Length < 4) { _canvas.InvalidateVisual(); return; }
        _canvas.Add(a, fade: _tool == LiveTool.FadePen ? S.Live.FadeSeconds : 0);
        UpdateTimer();
    }

    // ───────────── 도구 모음 ─────────────

    private void BuildBar()
    {
        double hit = 38, icon = 22;
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        ToggleButton T(object key, string ic, string tip, Action click)
        {
            var b = new ToggleButton { Width = hit, Height = hit, Style = (Style)Application.Current.FindResource("Tb.Toggle"), Content = Icons.Make(ic, icon), ToolTip = tip };
            b.Click += (_, _) => click();
            _buttons[key] = b;
            return b;
        }
        Button A(string ic, string tip, Action click)
        {
            var b = new Button { Width = hit, Height = hit, Style = (Style)Application.Current.FindResource("Tb.Action"), Content = Icons.Make(ic, icon), ToolTip = tip };
            b.Click += (_, _) => click();
            return b;
        }
        var grip = new Border { Width = 18, Height = hit, Background = Brushes.Transparent, Cursor = Cursors.SizeAll, Child = Icons.Make("grip", 16), ToolTip = "끌어서 옮기기" };
        grip.SetValue(Control.ForegroundProperty, Application.Current.FindResource("Tb.IconDim"));
        var gripHost = new ContentControl { Content = grip, Foreground = (Brush)Application.Current.FindResource("Tb.IconDim") };
        row.Children.Add(gripHost);
        row.Children.Add(new TextBlock { Text = "실시간", Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 8, 0) });
        row.Children.Add(T(LiveTool.Pen, "pen", "펜 — 화면에 고정된 판서", () => SetTool(LiveTool.Pen)));
        row.Children.Add(T(LiveTool.FadePen, "fade", $"사라지는 선 ({S.Live.FadeSeconds:0.#}초)", () => SetTool(LiveTool.FadePen)));
        row.Children.Add(T(LiveTool.Highlighter, "highlighter", "형광펜", () => SetTool(LiveTool.Highlighter)));
        row.Children.Add(T(LiveTool.Arrow, "arrow", "화살표", () => SetTool(LiveTool.Arrow)));
        row.Children.Add(T(LiveTool.Eraser, "eraser", "지우개 · 원에 닿은 판서를 지움 ([ ] 키나 Shift+휠로 크기 조절)", () => SetTool(LiveTool.Eraser)));
        row.Children.Add(T(LiveTool.Laser, "laser", "레이저 포인터 — 클릭은 원래 앱으로 전달", () => SetTool(LiveTool.Laser)));
        row.Children.Add(new Border { Width = 1, Height = 22, Margin = new Thickness(5, 0, 5, 0), Background = (Brush)Application.Current.FindResource("Tb.Divider") });
        row.Children.Add(T(LiveMode.Interact, "mouse", "조작 모드 — 클릭·스크롤을 원래 앱으로 (우클릭으로도 전환)", () => { _mode = LiveMode.Interact; ApplyMode(); }));
        row.Children.Add(T("click", "click", "클릭 강조", () => { _clickHighlight = !_clickHighlight; S.Live.ClickHighlight = _clickHighlight; _host.Store.Save(); ApplyMode(); }));
        row.Children.Add(A("undo", "실행 취소 (Ctrl+Z)", () => _canvas?.Undo()));
        row.Children.Add(A("clear", "판서 모두 지우기", () => { _canvas?.ClearAll(); UpdateTimer(); }));
        row.Children.Add(A("close", "실시간 판서 끝내기 (Esc)", Stop));

        var shell = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x1B, 0x1D, 0x23)), BorderBrush = (Brush)Application.Current.FindResource("Tb.Border"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Padding = new Thickness(6), Child = row, Margin = new Thickness(12),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Opacity = 0.4 },
        };
        _bar = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, Topmost = true, ShowInTaskbar = false,
            SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize, Content = shell, ShowActivated = false,
            FontFamily = (FontFamily)Application.Current.FindResource("Scc.Font"), Title = "SCC Live Toolbar",
        };
        _bar.SourceInitialized += (_, _) => NativeMethods.AddExStyle(new WindowInteropHelper(_bar).Handle, NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE);
        _bar.Loaded += (_, _) =>
        {
            var wa = _monitor.WorkArea;
            double d = VisualTreeHelper.GetDpi(_bar).DpiScaleX;
            var h = new WindowInteropHelper(_bar).Handle;
            int pw = (int)(_bar.ActualWidth * d);
            NativeMethods.SetWindowPos(h, NativeMethods.HWND_TOPMOST, wa.X + (wa.Width - pw) / 2, wa.Y + 8, 0, 0, NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        };
        grip.MouseLeftButtonDown += (_, _) => { try { _bar.DragMove(); } catch { } };
        _bar.Closed += (_, _) => Stop();
        _bar.Show();
        ApplyMode();
    }
}

/// <summary>실시간 판서 표면. 화면 좌표(DIP)로 그린다.</summary>
internal sealed class LiveCanvas : FrameworkElement
{
    private readonly AppSettings _s;
    private readonly List<(Annot A, DateTime? FadeStart, double FadeSec)> _items = new();
    private readonly List<List<(Annot A, DateTime? FadeStart, double FadeSec)>> _undo = new();
    private readonly List<(Point P, DateTime T)> _ripples = new();
    private readonly List<(Point P, DateTime T)> _trail = new();
    private Point? _laser;
    public Annot? Preview { get; set; }
    public bool CatchInput { get; set; } = true;
    public bool ShowLaser { get; set; }
    public event Action? FadesChanged;

    public LiveCanvas(AppSettings s) { _s = s; }

    public bool HasAnimations => _ripples.Count > 0 || _items.Any(i => i.FadeStart != null) || _trail.Count > 0;

    /// <summary>실행 취소용 사본. 사라지는 선은 되돌릴 대상이 아니다.</summary>
    public void Snapshot()
    {
        _undo.Add(_items.Where(i => i.FadeStart == null).ToList());
        if (_undo.Count > 60) _undo.RemoveAt(0);
    }

    /// <summary>아무것도 지우지 않은 지우개 동작은 실행 취소에 남기지 않는다.</summary>
    public void DropEmptySnapshot()
    {
        if (_undo.Count > 0 && _undo[^1].Count == _items.Count(i => i.FadeStart == null)) _undo.RemoveAt(_undo.Count - 1);
    }

    public void Undo()
    {
        if (_undo.Count == 0) return;
        var prev = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _items.RemoveAll(i => i.FadeStart == null);
        _items.InsertRange(0, prev);
        InvalidateVisual();
    }

    public void Erase(Pt p, double radius)
    {
        if (_items.RemoveAll(i => ShapeRecognizer.Hit(i.A, p, radius)) > 0) InvalidateVisual();
    }

    public void Add(Annot a, double fade)
    {
        if (fade <= 0) Snapshot();
        _items.Add((a, fade > 0 ? DateTime.Now : null, fade));
        InvalidateVisual();
        if (fade > 0) FadesChanged?.Invoke();
    }

    public void ClearAll() { if (_items.Any(i => i.FadeStart == null)) Snapshot(); _items.Clear(); _ripples.Clear(); _trail.Clear(); InvalidateVisual(); }

    public void AddRipple(Point p) { _ripples.Add((p, DateTime.Now)); InvalidateVisual(); }

    public void SetLaser(Point? p)
    {
        if (p is { } lp) { _trail.Add((lp, DateTime.Now)); }
        _laser = p;
        InvalidateVisual();
    }

    public void Animate()
    {
        var now = DateTime.Now;
        _items.RemoveAll(i => i.FadeStart is { } t && (now - t).TotalSeconds > i.FadeSec);
        _ripples.RemoveAll(r => (now - r.T).TotalMilliseconds > 450);
        _trail.RemoveAll(t => (now - t.T).TotalMilliseconds > 220);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        // 그리기 모드에서는 거의 투명한 배경으로 입력을 받는다(완전 투명은 클릭이 통과).
        dc.DrawRectangle(CatchInput ? new SolidColorBrush(Color.FromArgb(1, 255, 255, 255)) : Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
        var now = DateTime.Now;
        foreach (var (a, fs, sec) in _items)
        {
            double op = 1;
            if (fs is { } t) op = Math.Clamp(1 - (now - t).TotalSeconds / sec, 0, 1);
            if (op < 1) dc.PushOpacity(op * op);
            Renderer.DrawAnnot(dc, a);
            if (op < 1) dc.Pop();
        }
        if (Preview != null) Renderer.DrawAnnot(dc, Preview);
        var click = ColorUtil.ToColor(_s.Live.ClickColor);
        foreach (var (p, t) in _ripples)
        {
            double k = Math.Clamp((now - t).TotalMilliseconds / 450, 0, 1);
            var c = Color.FromArgb((byte)(220 * (1 - k)), click.R, click.G, click.B);
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb((byte)(70 * (1 - k)), click.R, click.G, click.B)), new Pen(new SolidColorBrush(c), 3), p, 8 + 26 * k, 8 + 26 * k);
        }
        if (_laser is { } lp)
        {
            var col = ColorUtil.ToColor(_s.Live.LaserColor);
            double r = _s.Live.LaserSizeDip / 2;
            for (int i = 0; i < _trail.Count; i++)
            {
                double k = (i + 1) / (double)_trail.Count;
                dc.DrawEllipse(new SolidColorBrush(Color.FromArgb((byte)(90 * k), col.R, col.G, col.B)), null, _trail[i].P, r * 0.55 * k, r * 0.55 * k);
            }
            var glow = new RadialGradientBrush(Color.FromArgb(150, col.R, col.G, col.B), Color.FromArgb(0, col.R, col.G, col.B));
            dc.DrawEllipse(glow, null, lp, r * 2.2, r * 2.2);
            dc.DrawEllipse(new SolidColorBrush(col), new Pen(new SolidColorBrush(Color.FromArgb(230, 255, 255, 255)), 1.5), lp, r * 0.62, r * 0.62);
        }
    }
}

/// <summary>실시간 판서가 쓰는 앱 기능.</summary>
public interface IAppHostLive
{
    SettingsStore Store { get; }
    AppSettings Settings { get; }
}

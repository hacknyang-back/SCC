using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Native;
using HackNyang.SCC.Overlay;
using HackNyang.SCC.Theme;
using Microsoft.Win32;

namespace HackNyang.SCC.UI;

/// <summary>실행 전·후 두 장면을 좌우로 비교한다. 확대·이동은 양쪽이 함께 움직인다.</summary>
public sealed class CompareWindow : Window
{
    private readonly IAppHost _host;
    private readonly MonitorInfo _monitor;
    private readonly IntPtr _returnTo;
    private Scene _left, _right;
    private BitmapSource _leftImg = null!, _rightImg = null!;
    private readonly Image _imgL = new() { Stretch = Stretch.Uniform };
    private readonly Image _imgR = new() { Stretch = Stretch.Uniform };
    // 배율은 칸 전체 크기의 판에 건다. 그림에 직접 걸면 가운데 정렬 여백만큼 마우스 위치가 어긋난다.
    private readonly Grid _zoomL = new(), _zoomR = new();
    private readonly TextBlock _capL = new(), _capR = new();
    private readonly TextBlock _toast = new() { Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private Matrix _m = Matrix.Identity;
    private Point? _pan;
    private bool _both, _after;
    private readonly Grid _pair = new() { Margin = new Thickness(14, 0, 14, 14) };
    private readonly int _revL, _revR;
    private Grid _paneL = null!, _paneR = null!;

    public CompareWindow(IAppHost host, Scene left, Scene right, MonitorInfo monitor, IntPtr returnTo)
    {
        _host = host; _left = left; _right = right; _monitor = monitor; _returnTo = returnTo;
        Title = "SCC 전후 비교";
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; Topmost = true; ShowInTaskbar = false;
        Background = new SolidColorBrush(Color.FromRgb(0x0E, 0x0F, 0x12));
        FontFamily = (FontFamily)FindResource("Scc.Font");
        Left = monitor.Bounds.X / monitor.DpiScale; Top = monitor.Bounds.Y / monitor.DpiScale;
        Width = monitor.Bounds.Width / monitor.DpiScale; Height = monitor.Bounds.Height / monitor.DpiScale;

        var root = new DockPanel();
        _revL = left.DrawingRevision; _revR = right.DrawingRevision;
        var bar = new WrapPanel();
        bar.Children.Add(Btn("swap", "전·후  Space", Flip));
        bar.Children.Add(Btn("recall", "나란히", () => { _both = !_both; LayoutPair(); }));
        bar.Children.Add(Btn("swap", "좌우 교체", Swap));
        bar.Children.Add(Btn("zoomReset", "원래 배율", () => { _m = Matrix.Identity; ApplyZoom(); }));
        bar.Children.Add(Btn("copy", "비교 화면 복사", Copy));
        bar.Children.Add(Btn("save", "비교 화면 저장", Save));
        bar.Children.Add(Btn("close", "닫기  Esc", Close));
        bar.Children.Add(_toast);
        var shell = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x1B, 0x1D, 0x23)), BorderBrush = (Brush)FindResource("Tb.Border"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Padding = new Thickness(6),
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 10), Child = bar,
        };
        DockPanel.SetDock(shell, Dock.Top);
        root.Children.Add(shell);

        var grid = _pair;
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        _paneL = Pane(_imgL, _zoomL, _capL);
        _paneR = Pane(_imgR, _zoomR, _capR);
        Grid.SetColumn(_paneR, 2);
        grid.Children.Add(_paneL);
        grid.Children.Add(_paneR);
        root.Children.Add(grid);
        Content = root;

        bool locked = !Comparison.Aligned(left, right) && (left.Protected || right.Protected);
        if (locked) BuildReview(bar);
        else { Render(); LayoutPair(); }
        PreviewKeyDown += (_, e) =>
        {
            if (e.IsRepeat) { e.Handled = true; return; }
            if (e.Key == Key.Escape) Close();
            else if (locked) return;
            else if (e.Key is Key.Space or Key.F4 && Keyboard.Modifiers == ModifierKeys.None) Flip();
            else if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control) Copy();
            else if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control) Save();
            else return;
            e.Handled = true;
        };
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            var b = _monitor.Bounds;
            NativeMethods.SetWindowPos(h, NativeMethods.HWND_TOPMOST, b.X, b.Y, b.Width, b.Height, NativeMethods.SWP_SHOWWINDOW);
        };
        Loaded += (_, _) => { NativeMethods.ForceForeground(new WindowInteropHelper(this).Handle); Activate(); };
        EventHandler displayChanged = (_, _) => Dispatcher.BeginInvoke(() => { if (IsLoaded && !Monitors.Exists(_monitor.Bounds)) Close(); });
        SystemEvents.DisplaySettingsChanged += displayChanged;
        Closed += (_, _) => SystemEvents.DisplaySettingsChanged -= displayChanged;
        bool restore = false;
        Closing += (_, _) => restore = IsActive;
        Closed += (_, _) =>
        {
            if (restore && _returnTo != IntPtr.Zero && NativeMethods.IsWindow(_returnTo) && NativeMethods.GetForegroundWindow() == IntPtr.Zero)
                NativeMethods.SetForegroundWindow(_returnTo);
        };
    }

    // 좌표를 맞출 수 없으면 양쪽을 모두 비운 채 연다. 명시적으로 고른 한 장만 확인한다.
    private void BuildReview(WrapPanel bar)
    {
        _paneL.Visibility = _paneR.Visibility = Visibility.Collapsed;
        bar.Children.Clear();
        var cover = new TextBlock
        {
            Text = "보호 위치가 달라 비교와 복사를 잠갔습니다.\n화면 공유를 끄고 한 장씩 확인하세요.",
            Foreground = Brushes.White, TextAlignment = TextAlignment.Center, FontSize = 18,
            VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap
        };
        Grid.SetColumnSpan(cover, 3);
        _pair.Children.Add(cover);
        void Clear()
        {
            _imgL.Source = _imgR.Source = null;
            _paneL.Visibility = _paneR.Visibility = Visibility.Collapsed;
            cover.Visibility = Visibility.Visible;
        }
        void Inspect(Scene scene, string label)
        {
            Clear();
            _m = Matrix.Identity;
            ApplyZoom();
            try
            {
                _imgL.Source = Renderer.Flatten(scene.Image, scene.State);
                _capL.Text = label + " · 단독 확인 · 반대편 보호는 적용되지 않습니다";
                Grid.SetColumnSpan(_paneL, 3);
                cover.Visibility = Visibility.Collapsed;
                _paneL.Visibility = Visibility.Visible;
            }
            catch (Exception ex) { Clear(); cover.Text = "장면을 읽지 못했습니다."; Core.Log.Error("단독 확인 실패", ex); }
        }
        bar.Children.Add(Btn("recall", "이전만 확인", () => Inspect(_left, "이전")));
        bar.Children.Add(Btn("recall", "이후만 확인", () => Inspect(_right, "이후")));
        bar.Children.Add(Btn("clear", "다시 가리기", Clear));
        bar.Children.Add(Btn("close", "닫기  Esc", Close));
        Deactivated += (_, _) => Clear();
    }

    private void Flip()
    {
        _both = false;
        _after = !_after;
        LayoutPair();
    }

    private void LayoutPair()
    {
        _paneL.Visibility = _both || !_after ? Visibility.Visible : Visibility.Collapsed;
        _paneR.Visibility = _both || _after ? Visibility.Visible : Visibility.Collapsed;
        Grid.SetColumn(_paneR, _both && _pair.Children[0] == _paneL ? 2 : 0);
        Grid.SetColumn(_paneL, _both && _pair.Children[0] == _paneR ? 2 : 0);
        Grid.SetColumnSpan(_paneR, _both ? 1 : 3);
        Grid.SetColumnSpan(_paneL, _both ? 1 : 3);
        _toast.Text = !Comparison.Aligned(_left, _right) ? "크기·범위 다름 · 비율 유지"
            : _left.Protected || _right.Protected ? "양쪽 보호 합침 · 공유 전 두 장 확인" : "";
    }

    private Grid Pane(Image img, Grid zoom, TextBlock cap)
    {
        var g = new Grid { ClipToBounds = true, Background = new SolidColorBrush(Color.FromRgb(0x16, 0x18, 0x1D)) };
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition());
        cap.Foreground = new SolidColorBrush(Color.FromRgb(0xC8, 0xCC, 0xD4));
        cap.Margin = new Thickness(12, 8, 12, 8);
        cap.FontSize = 13.5;
        g.Children.Add(cap);
        var host = new Grid { ClipToBounds = true, Background = Brushes.Transparent };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        zoom.Children.Add(img);
        host.Children.Add(zoom);
        Grid.SetRow(host, 1);
        g.Children.Add(host);
        host.MouseWheel += (_, e) =>
        {
            var p = e.GetPosition(host);
            double f = e.Delta > 0 ? 1.2 : 1 / 1.2;
            double next = Math.Clamp(_m.M11 * f, 1, 8);
            f = next / _m.M11;
            _m.ScaleAt(f, f, p.X, p.Y);
            if (next <= 1.0001) _m = Matrix.Identity;
            ApplyZoom();
        };
        host.MouseDown += (_, e) => { if (e.ChangedButton is MouseButton.Left or MouseButton.Middle) { _pan = e.GetPosition(host); host.CaptureMouse(); } };
        host.MouseMove += (_, e) =>
        {
            if (_pan is not { } s) return;
            var p = e.GetPosition(host);
            _m.Translate(p.X - s.X, p.Y - s.Y);
            _pan = p;
            ApplyZoom();
        };
        host.MouseUp += (_, _) => { _pan = null; host.ReleaseMouseCapture(); };
        host.LostMouseCapture += (_, _) => _pan = null;
        return g;
    }

    private void ApplyZoom()
    {
        var t = new MatrixTransform(_m);
        _zoomL.RenderTransform = t;
        _zoomR.RenderTransform = t;
    }

    private void Render()
    {
        _leftImg = Comparison.Render(_left, _right);
        _rightImg = Comparison.Render(_right, _left);
        _imgL.Source = _leftImg;
        _imgR.Source = _rightImg;
        _capL.Text = $"이전 · {_left.CapturedAt:HH:mm:ss} · {_leftImg.PixelWidth}×{_leftImg.PixelHeight}";
        _capR.Text = $"이후 · {_right.CapturedAt:HH:mm:ss} · {_rightImg.PixelWidth}×{_rightImg.PixelHeight}";
    }

    private void Swap()
    {
        _both = true;
        int col = _pair.Children.IndexOf(_paneL);
        _pair.Children.Remove(_paneL);
        _pair.Children.Insert(1 - col, _paneL);
        LayoutPair();
    }

    private Button Btn(string icon, string text, Action click)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 12, 0) };
        sp.Children.Add(Icons.Make(icon, 18));
        sp.Children.Add(new TextBlock { Text = text, Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold });
        var b = new Button { Content = sp, Height = 38, Style = (Style)FindResource("Tb.Action"), Margin = new Thickness(2, 0, 2, 0) };
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>좌우 합성. 높이를 맞추되 각 이미지의 비율을 보존한다.</summary>
    public static BitmapSource Compose(BitmapSource a, BitmapSource b, int gap = 16)
    {
        int h = Math.Max(a.PixelHeight, b.PixelHeight);
        double ratio = (double)a.PixelWidth / a.PixelHeight + (double)b.PixelWidth / b.PixelHeight;
        h = Math.Max(1, Math.Min(h, (int)Math.Min(16384, Math.Min((16384 - gap) / ratio, Math.Sqrt(64_000_000 / ratio)))));
        double sa = h / (double)a.PixelHeight, sb = h / (double)b.PixelHeight;
        int wa = Math.Max(1, (int)Math.Round(a.PixelWidth * sa)), wb = Math.Max(1, (int)Math.Round(b.PixelWidth * sb));
        var dv = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(dv, BitmapScalingMode.HighQuality);
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x16, 0x18, 0x1D)), null, new Rect(0, 0, wa + gap + wb, h));
            dc.DrawImage(a, new Rect(0, 0, wa, h));
            dc.DrawImage(b, new Rect(wa + gap, 0, wb, h));
        }
        var rtb = new RenderTargetBitmap(wa + gap + wb, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }

    private void Copy()
    {
        if (_left.DrawingRevision != _revL || _right.DrawingRevision != _revR) { Close(); return; }
        var img = !_both ? (_after ? _rightImg : _leftImg) : _pair.Children[0] == _paneL ? Compose(_leftImg, _rightImg) : Compose(_rightImg, _leftImg);
        _toast.Text = _host.CopyImage(img, out var err) ? "비교 화면을 복사했습니다" : "복사 실패: " + err;
    }

    private void Save()
    {
        if (_left.DrawingRevision != _revL || _right.DrawingRevision != _revR) { Close(); return; }
        var img = !_both ? (_after ? _rightImg : _leftImg) : _pair.Children[0] == _paneL ? Compose(_leftImg, _rightImg) : Compose(_rightImg, _leftImg);
        var path = _host.SaveImage(img, false, out var err);
        _toast.Text = path != null ? "저장: " + System.IO.Path.GetFileName(path) : "저장 실패: " + err;
    }
}

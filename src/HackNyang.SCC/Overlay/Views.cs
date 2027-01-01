using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HackNyang.SCC.Annotation;

namespace HackNyang.SCC.Overlay;

/// <summary>원본 이미지 좌표 ↔ 화면(DIP) 좌표 변환. 판서는 항상 이미지 좌표로 기록한다.</summary>
public readonly record struct ViewTransform(double Scale, double OffsetX, double OffsetY)
{
    public Point ToScreen(Pt p) => new(p.X * Scale + OffsetX, p.Y * Scale + OffsetY);
    public Pt ToImage(Point p) => new((p.X - OffsetX) / Scale, (p.Y - OffsetY) / Scale);
    public Matrix Matrix => new(Scale, 0, 0, Scale, OffsetX, OffsetY);
    public Rect ToScreen(RectD r) => new(r.X * Scale + OffsetX, r.Y * Scale + OffsetY, r.W * Scale, r.H * Scale);

    /// <summary>화면 점 anchor 아래의 이미지 점을 고정한 채 배율을 바꾼다.</summary>
    public ViewTransform ZoomAt(Point anchor, double newScale)
    {
        var img = ToImage(anchor);
        return new ViewTransform(newScale, anchor.X - img.X * newScale, anchor.Y - img.Y * newScale);
    }

    /// <summary>이미지를 뷰 안에 맞춘다. 맞출 수 있으면 물리 픽셀 1:1(=1/dpi) 을 넘지 않는다.</summary>
    public static ViewTransform Fit(double imgW, double imgH, double viewW, double viewH, double oneToOne)
    {
        double s = Math.Min(oneToOne, Math.Min(viewW / imgW, viewH / imgH));
        double ox = Math.Round((viewW - imgW * s) / 2 * (1 / oneToOne)) * oneToOne;
        double oy = Math.Round((viewH - imgH * s) / 2 * (1 / oneToOne)) * oneToOne;
        return new ViewTransform(s, ox, oy);
    }
}

/// <summary>확정된 장면(원본+판서)을 이미지 좌표로 그린다. 확대·이동은 RenderTransform 으로만 처리한다.</summary>
public sealed class SceneView : FrameworkElement
{
    private Scene? _scene;
    private BitmapSource? _image; // 보고 있는 동안 원본을 붙잡아 둔다.
    public Func<Annot, bool>? Skip { get; set; }
    private DrawingGroup? _background;
    private (int Id, RectD Rect, string Color, double Block)[] _masks = [];
    private RectD? _crop;
    public bool HideInk { get; set; }
    public bool ShowCrop { get; set; } = true;

    public Scene? Scene
    {
        get => _scene;
        set
        {
            _background = null;
            _image = value?.Image;
            _scene = value;
            if (value != null) { Width = value.PixelWidth; Height = value.PixelHeight; }
            InvalidateVisual();
        }
    }

    public SceneView()
    {
        IsHitTestVisible = false;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_scene == null || _image == null) return;
        var state = _scene.State;
        if (!_scene.Protected) { _background = null; dc.DrawImage(_image, new Rect(0, 0, Width, Height)); }
        else
        {
            var masks = state.Objects.OfType<BoxAnnot>().Where(m => m.IsMask)
                .Select(m => (m.Id, m.Rect, m.Color, m is MosaicAnnot mo ? mo.Block : -1d)).ToArray();
            if (_background == null || state.Crop != _crop || !masks.SequenceEqual(_masks))
            {
                var drawing = new DrawingGroup();
                using (var layer = drawing.Open()) Renderer.DrawBackground(layer, _image, state);
                drawing.Freeze();
                _background = drawing;
                _masks = masks;
                _crop = state.Crop;
            }
            dc.DrawDrawing(_background);
        }
        if (!HideInk) Renderer.DrawInk(dc, _image, state, int.MaxValue, Skip);
        if (ShowCrop && _scene.State.Crop is { } crop)
        {
            var full = new Rect(0, 0, _scene.PixelWidth, _scene.PixelHeight);
            var outside = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(full), new RectangleGeometry(crop.ToRect()));
            dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), null, outside);
            var pen = new Pen(Brushes.White, 1.5) { DashStyle = new DashStyle(new double[] { 4, 3 }, 0) };
            dc.DrawRectangle(null, pen, crop.ToRect());
        }
    }
}

/// <summary>진행 중인 판서, 선택 표시, 브러시 미리보기, 영역 선택을 화면 좌표로 그린다.</summary>
public sealed class OverlayView : FrameworkElement
{
    public Func<DrawingContext, bool>? Draw { get; set; }

    public OverlayView()
    {
        // 입력은 이 요소가 받는다. 완전 투명 배경이라도 히트 테스트가 되도록 OnRender 에서 투명 사각형을 그린다.
        Focusable = false;
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
        Draw?.Invoke(dc);
    }
}

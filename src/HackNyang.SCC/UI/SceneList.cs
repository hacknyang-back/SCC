using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Core;
using HackNyang.SCC.Session;

namespace HackNyang.SCC.UI;

/// <summary>장면 객체를 선택 단위로 쓴다. 화면에 나온 행에만 컨트롤과 그림을 만든다.</summary>
internal sealed class SceneList : ListBox
{
    private sealed record Row(Image Image, TextBlock Title, TextBlock Info, ListBoxItem Container);
    private readonly Dictionary<Scene, Row> _rows = new();
    private readonly Dictionary<Scene, (int Revision, BitmapSource Image)> _cache = new();
    private readonly HashSet<Scene> _queued = new();
    private bool _running;
    private int _width = 104;
    private bool _student;

    public SceneList()
    {
        SelectionMode = SelectionMode.Extended;
        Loaded += (_, _) => RefreshRows();
        ScrollViewer.SetCanContentScroll(this, true);
        ScrollViewer.SetHorizontalScrollBarVisibility(this, ScrollBarVisibility.Disabled);
        VirtualizingPanel.SetIsVirtualizing(this, true);
        VirtualizingPanel.SetCacheLength(this, new VirtualizationCacheLength(0));
        VirtualizingPanel.SetScrollUnit(this, ScrollUnit.Item);
        AutomationProperties.SetName(this, "강의 장면");
        AutomationProperties.SetHelpText(this, "Ctrl로 여러 장, Shift로 범위, Ctrl+A로 전체 선택");
    }

    public HashSet<Scene> Selection => SelectedItems.Cast<Scene>().ToHashSet();

    public void Bind(IReadOnlyList<Scene> scenes, bool sameProject, bool student = false)
    {
        bool changedMode = _student != student;
        _student = student;
        var offset = sameProject ? Viewport?.VerticalOffset ?? 0 : 0;
        var keys = Selection.Select(s => s.ProjectFolder).ToHashSet();
        bool first = !sameProject || Items.Count == 0;
        if (!sameProject) _cache.Clear();
        if (!Items.Cast<Scene>().SequenceEqual(scenes))
        {
            ItemsSource = scenes.ToList();
            if (first && Items.Count > 0) SelectedIndex = 0;
            else if (sameProject) SetSelectedItems(scenes.Where(s => keys.Contains(s.ProjectFolder)));
            if (!changedMode) Viewport?.ScrollToVerticalOffset(offset);
        }
        if (changedMode && Items.Count > 0)
        {
            if (student && SelectedItems.Count != 1)
            {
                var keep = SelectedItem ?? Items[0];
                UnselectAll();
                SelectedItem = keep;
            }
            if (SelectedItem is { } chosen) ScrollIntoView(chosen);
        }
        RefreshRows();
    }

    internal ScrollViewer? Viewport => FindScroller(this);

    private static ScrollViewer? FindScroller(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is ScrollViewer viewer) return viewer;
            if (FindScroller(child) is { } nested) return nested;
        }
        return null;
    }

    public void ResizePreviews(int width)
    {
        _width = width;
        foreach (var row in _rows.Values) SizeImage(row.Image);
    }

    private void SizeImage(Image image)
    {
        image.Width = _width;
        image.Height = Math.Round(_width * 9.0 / 16);
    }

    protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
    {
        base.PrepareContainerForItemOverride(element, item);
        var scene = (Scene)item;
        var container = (ListBoxItem)element;
        var image = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 8, 0) };
        SizeImage(image);
        var title = new TextBlock { FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap };
        var info = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, info } };
        container.Content = new DockPanel { Children = { image, text } };
        _rows[scene] = new(image, title, info, container);
        RefreshRow(scene);
    }

    protected override void ClearContainerForItemOverride(DependencyObject element, object item)
    {
        if (item is Scene scene)
        {
            _rows.Remove(scene);
            _queued.Remove(scene);
        }
        ((ListBoxItem)element).ClearValue(ContentControl.ContentProperty);
        base.ClearContainerForItemOverride(element, item);
    }

    public void RefreshRows()
    {
        foreach (var scene in _rows.Keys) RefreshRow(scene);
    }

    public void RefreshRow(Scene scene)
    {
        if (!_rows.TryGetValue(scene, out var row)) return;
        int number = (_student ? Items.IndexOf(scene) : scene.Order) + 1;
        string title = string.IsNullOrWhiteSpace(scene.Title) ? (_student ? $"단계 {number}" : "제목 없음") : scene.Title.Trim();
        row.Title.Text = $"{number}. {title}";
        row.Info.Text = (scene.Excluded ? "교재 제외 · " : "") + (scene.HasMasks ? "가리기 · " : "") + $"판서 {scene.State.Objects.Count} · {scene.CapturedAt:HH:mm:ss}";
        row.Info.SetResourceReference(TextBlock.ForegroundProperty, scene.Excluded ? "Scc.Warn" : "Scc.SubText");
        row.Image.Opacity = scene.Excluded ? 0.55 : 1;
        AutomationProperties.SetName(row.Container, row.Title.Text + " " + row.Info.Text);
        if (_cache.TryGetValue(scene, out var hit) && hit.Revision == scene.DrawingRevision)
        {
            row.Image.Source = hit.Image;
            return;
        }
        row.Image.Source = null;
        _queued.Add(scene);
        if (_running) return;
        _running = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(LoadPreviews));
    }

    public void Remember(Scene scene, BitmapSource preview)
    {
        _queued.Remove(scene);
        if (_cache.Count >= 24 && !_cache.ContainsKey(scene)) _cache.Remove(_cache.Keys.First());
        _cache[scene] = (scene.DrawingRevision, preview);
        if (_rows.TryGetValue(scene, out var row)) row.Image.Source = preview;
    }

    private async void LoadPreviews()
    {
        try
        {
            while (_queued.Count != 0 && IsLoaded)
            {
                var scene = _queued.First();
                _queued.Remove(scene);
                if (!_rows.ContainsKey(scene)) continue;
                int revision = scene.DrawingRevision;
                var snapshot = Exporter.Snapshot(scene);
                var done = new TaskCompletionSource<BitmapSource>(TaskCreationOptions.RunContinuationsAsynchronously);
                PixelTools.RunInBackground(() =>
                {
                    try { done.SetResult(SessionWindow.MakeThumbnail(snapshot, 200)); }
                    catch (Exception ex) { done.SetException(ex); }
                });
                try
                {
                    var preview = await done.Task;
                    if (scene.DrawingRevision == revision && _rows.ContainsKey(scene)) Remember(scene, preview);
                }
                catch (Exception ex) { Log.Error("장면 미리보기 실패", ex); }
            }
        }
        finally { _running = false; }
    }
}

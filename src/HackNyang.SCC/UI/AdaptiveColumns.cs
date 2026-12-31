using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace HackNyang.SCC.UI;

/// <summary>화면이 좁으면 같은 패널을 하나씩 보여 준다. 목록과 편집기를 다시 만들지 않는다.</summary>
internal sealed class AdaptiveColumns : DockPanel
{
    private readonly Grid _columns;
    private readonly GridLength[] _widths;
    private readonly FrameworkElement _navigation;
    private readonly double _threshold;
    private int _active;
    private bool _compact;

    internal AdaptiveColumns(Grid columns, string[] labels, int initial, double threshold, double minWidth, double minHeight)
    {
        _columns = columns;
        _threshold = threshold;
        _active = initial;
        _widths = columns.ColumnDefinitions.Select(c => c.Width).ToArray();
        _navigation = Ui.Segments(labels, initial, ActivateColumn);
        _navigation.Visibility = Visibility.Collapsed;
        _navigation.HorizontalAlignment = HorizontalAlignment.Center;
        SetDock(_navigation, Dock.Top);
        Children.Add(_navigation);
        columns.MinHeight = minHeight;
        columns.MinWidth = minWidth;
        Children.Add(new ScrollViewer
        {
            Content = columns, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false
        });
    }

    internal void SelectColumn(int index)
    {
        if (_navigation is Border { Child: StackPanel tabs } && tabs.Children[index] is RadioButton button)
            button.IsChecked = true;
    }

    private void ActivateColumn(int index)
    {
        _active = index;
        for (int i = 0; i < _widths.Length; i++)
            _columns.ColumnDefinitions[i].Width = !_compact ? _widths[i] :
                i == index ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        foreach (UIElement panel in _columns.Children)
            panel.Visibility = !_compact || Grid.GetColumn(panel) == index ? Visibility.Visible : Visibility.Collapsed;
    }

    protected override Size MeasureOverride(Size constraint)
    {
        bool compact = constraint.Width < _threshold;
        if (compact != _compact)
        {
            _compact = compact;
            _navigation.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
            ActivateColumn(_active);
        }
        // 바깥 스크롤 영역의 무한 크기가 안쪽 장면 목록에 전달되면 모든 행이 한 번에 생성된다.
        _navigation.Measure(constraint);
        double height = Math.Max(0, constraint.Height - _navigation.DesiredSize.Height);
        double width = constraint.Width;
        if (height < _columns.MinHeight) width -= SystemParameters.VerticalScrollBarWidth;
        if (width < _columns.MinWidth) height -= SystemParameters.HorizontalScrollBarHeight;
        _columns.Width = double.IsFinite(width) ? Math.Max(_columns.MinWidth, width) : double.NaN;
        _columns.Height = double.IsFinite(height) ? Math.Max(_columns.MinHeight, height) : double.NaN;
        return base.MeasureOverride(constraint);
    }
}

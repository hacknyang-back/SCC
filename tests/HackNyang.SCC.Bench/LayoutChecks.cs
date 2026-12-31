using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using HackNyang.SCC.Native;
using HackNyang.SCC.Overlay;
using System.Windows.Media;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Session;
using HackNyang.SCC.Theme;
using HackNyang.SCC.UI;

namespace HackNyang.SCC.Bench;

/// <summary>창을 표시하지 않고 분리한 WPF 내용의 Measure/Arrange만 수행한다. 컨트롤러를 시작하지 않는다.</summary>
internal static class LayoutChecks
{
    public static void Run(string temp)
    {
        var app = new Application();
        ThemeManager.Load(app);
        ThemeManager.Apply(app, "light");
        using var controller = new AppController(app);
        controller.Settings.Session.ProjectsFolder = temp;
        var project = LectureSession.Create(temp, "합성 수업");
        project.Track(new Scene { Image = Screens.Make(800, 480, 3), Title = "첫 장" });
        var small = Screens.Photo(64, 36);
        for (int i = 0; i < 38; i++) project.Track(new Scene { Image = small });
        var session = Detach(new SessionWindow(controller, project.Folder));
        var settings = Detach(new SettingsWindow(controller, "toolbar"));
        foreach (var scale in new[] { 2.5, 2, 1.5, 1.25 })
        foreach (var (w, h) in new[] { (1920, 1080), (1024, 768) })
        {
            var size = new Size(Math.Floor(w / scale) - 16, Math.Floor(h / scale) - 48);
            foreach (var root in new[] { session, settings })
            {
                var layout = Descendants(root).OfType<AdaptiveColumns>().Single();
                int count = root == session ? 3 : 2;
                for (int index = 0; index < count; index++)
                {
                    layout.SelectColumn(index);
                    root.Measure(size);
                    root.Arrange(new Rect(size));
                    root.UpdateLayout();
                    var columns = (Grid)((ScrollViewer)layout.Children[1]).Content;
                    if (columns.Children[index].Visibility != Visibility.Visible)
                        throw new InvalidOperationException("선택한 영역이 숨겨졌습니다.");
                    if (root == session && index == 1)
                    {
                        var list = Descendants(root).OfType<SceneList>().Single();
                        if (list.ItemContainerGenerator.ContainerFromIndex(0) == null || list.ItemContainerGenerator.ContainerFromIndex(35) != null)
                            throw new InvalidOperationException($"목록이 화면 높이를 벗어납니다. {list.RenderSize}");
                    }
                    foreach (FrameworkElement panel in columns.Children)
                        if (panel.Visibility == Visibility.Visible && (panel.ActualWidth < 180 || panel.ActualHeight < 190))
                            throw new InvalidOperationException($"{scale:P0} {size} 패널 잘림 {panel.RenderSize}");
                    foreach (var button in Descendants(root).OfType<Button>().Where(b => b.Content is StackPanel))
                        if (string.IsNullOrWhiteSpace(AutomationProperties.GetName(button)))
                            throw new InvalidOperationException("그림 단추에 접근성 이름이 없습니다.");
                }
            }
            foreach (var orientation in new[] { "horizontal", "vertical" })
            {
                var bounds = new Int32Rect(0, 0, w, h);
                var monitor = new MonitorInfo(IntPtr.Zero, bounds, bounds, "synthetic", true, scale);
                var toolbar = controller.Settings.Toolbar;
                toolbar.Items = Core.ToolbarLayout.Defaults();
                if (orientation == "vertical")
                {
                    toolbar.Items.Reverse();
                    toolbar.Items = toolbar.Items.Select(i => i with { NewRow = false, Hidden = i.Id == "pen" }).ToList();
                }
                controller.Settings.Toolbar.Layout = orientation;
                controller.Settings.Toolbar.HitTargetDip = 64;
                var overlay = new FreezeWindow(controller, monitor, project.Scenes[0], FreezeMode.Annotate, IntPtr.Zero);
                var bar = overlay.PrepareToolbar(size);
                bar.Arrange(new Rect(bar.DesiredSize));
                if (bar.ActualWidth > size.Width || bar.ActualHeight > size.Height)
                    throw new InvalidOperationException("도구 모음이 화면 밖으로 나갑니다.");
                var buttons = Descendants(bar).OfType<ButtonBase>().Where(b => b is Button or ToggleButton).ToList();
                var expected = toolbar.Items.Where(i => !i.Hidden && i.Id != "recent").Select(i => i.Label);
                if (!expected.SequenceEqual(buttons.Select(AutomationProperties.GetName)))
                    throw new InvalidOperationException($"도구 수/이름 오류 {buttons.Count}");
            }
            Console.WriteLine($"{scale:P0} {w}×{h} → {size} DIP");
        }
    }

    private static Grid Detach(Window window)
    {
        var content = (FrameworkElement)window.Content;
        window.Content = null;
        return new Grid { Children = { content } };
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }
}

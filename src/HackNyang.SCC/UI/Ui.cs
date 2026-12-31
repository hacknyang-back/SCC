using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using HackNyang.SCC.Theme;

namespace HackNyang.SCC.UI;

/// <summary>설정·관리 창 공용 구성 요소.</summary>
public static class Ui
{
    public static Brush Res(string key) => (Brush)Application.Current.FindResource(key);
    public static Style St(string key) => (Style)Application.Current.FindResource(key);

    public static TextBlock H1(string text) => new()
    {
        Text = text, FontSize = 22, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4),
        FontFamily = (FontFamily)Application.Current.FindResource("Scc.FontDisplay"),
    };

    public static TextBlock H2(string text) => new()
    {
        Text = text, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 18, 0, 8),
    };

    public static TextBlock Sub(string text, double size = 12.5)
    {
        var t = new TextBlock { Text = text, FontSize = size, Margin = new Thickness(0, 2, 0, 0) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Scc.SubText");
        return t;
    }

    public static Border Card(UIElement content, Thickness? padding = null)
    {
        var b = new Border
        {
            CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Padding = padding ?? new Thickness(16, 6, 16, 6),
            Margin = new Thickness(0, 0, 0, 10), Child = content,
        };
        b.SetResourceReference(Border.BackgroundProperty, "Scc.Surface");
        b.SetResourceReference(Border.BorderBrushProperty, "Scc.Border");
        return b;
    }

    /// <summary>카드 안 한 줄: 왼쪽 제목·설명, 오른쪽 컨트롤.</summary>
    public static Grid Row(string title, string? desc, UIElement control, bool last = false)
    {
        var g = new Grid { Margin = new Thickness(0, 9, 0, 9), MinHeight = 34 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0) };
        left.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.Medium });
        if (!string.IsNullOrEmpty(desc)) left.Children.Add(Sub(desc));
        g.Children.Add(left);
        if (control is FrameworkElement fe) { fe.VerticalAlignment = VerticalAlignment.Center; }
        System.Windows.Automation.AutomationProperties.SetName(control, title);
        if (control is Panel panel)
            foreach (var child in panel.Children)
                if (child is Slider slider) System.Windows.Automation.AutomationProperties.SetName(slider, title);
        Grid.SetColumn(control, 1);
        g.Children.Add(control);
        return g;
    }

    public static Border Separator()
    {
        var b = new Border { Height = 1 };
        b.SetResourceReference(Border.BackgroundProperty, "Scc.Border");
        return b;
    }

    public static StackPanel Rows(params UIElement[] rows)
    {
        var sp = new StackPanel();
        for (int i = 0; i < rows.Length; i++)
        {
            if (i > 0) sp.Children.Add(Separator());
            sp.Children.Add(rows[i]);
        }
        return sp;
    }

    public static Button Button(string text, Action click, bool primary = false, string? icon = null)
    {
        object content = text;
        if (icon != null)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            var ic = Icons.Make(icon, 16, 1.8);
            sp.Children.Add(ic);
            sp.Children.Add(new TextBlock { Text = text, Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            content = sp;
        }
        var b = new Button { Content = content, Style = St(primary ? "Scc.PrimaryButton" : "Scc.Button"), Margin = new Thickness(0, 0, 8, 0) };
        if (icon != null) System.Windows.Automation.AutomationProperties.SetName(b, text);
        b.Click += (_, _) => click();
        return b;
    }

    public static CheckBox Switch(bool value, Action<bool> changed)
    {
        var c = new CheckBox { IsChecked = value, Style = St("Scc.Switch") };
        c.Click += (_, _) => changed(c.IsChecked == true);
        return c;
    }

    public static FrameworkElement Slider(double min, double max, double value, double step, Func<double, string> fmt, Action<double> changed, double width = 220)
    {
        var label = new TextBlock { Width = 64, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Text = fmt(value) };
        var s = new Slider { Minimum = min, Maximum = max, Value = value, Width = width, Style = St("Scc.Slider"), TickFrequency = step, IsSnapToTickEnabled = step > 0, SmallChange = step, LargeChange = step };
        s.ValueChanged += (_, e) => { label.Text = fmt(e.NewValue); changed(e.NewValue); };
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(s);
        sp.Children.Add(label);
        return sp;
    }

    public static FrameworkElement Segments(string[] labels, int selected, Action<int> changed)
    {
        var border = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(2) };
        border.SetResourceReference(Border.BackgroundProperty, "Scc.Side");
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        var group = Guid.NewGuid().ToString();
        for (int i = 0; i < labels.Length; i++)
        {
            int idx = i;
            var rb = new RadioButton { Content = labels[i], GroupName = group, IsChecked = i == selected, Style = St("Scc.Segment") };
            rb.Checked += (_, _) => changed(idx);
            sp.Children.Add(rb);
        }
        border.Child = sp;
        return border;
    }

    public static TextBox TextBox(string text, double width = 260, Action<string>? changed = null)
    {
        var t = new TextBox { Text = text, Width = width, Style = St("Scc.TextBox") };
        if (changed != null) t.TextChanged += (_, _) => changed(t.Text);
        return t;
    }

    public static StackPanel Horizontal(params UIElement[] items)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var i in items) sp.Children.Add(i);
        return sp;
    }

    public static Image Mascot(double size)
    {
        var image = new Image { Source = SnapArt.Image(size), Width = size, Height = size };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        return image;
    }
}

/// <summary>테마에 맞춘 간단한 확인 창.</summary>
public sealed class SccDialog : Window
{
    public int Result { get; private set; } = -1;

    private SccDialog(string title, string message, string[] buttons, int primary, bool warning)
    {
        Title = title;
        ThemeManager.StyleWindow(this);
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;
        ShowInTaskbar = true;
        var root = new StackPanel { Margin = new Thickness(24, 22, 24, 20), MaxWidth = 520 };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        head.Children.Add(Ui.Mascot(40));
        var ht = Ui.H1(title);
        ht.FontSize = 18; ht.VerticalAlignment = VerticalAlignment.Center; ht.Margin = new Thickness(12, 0, 0, 0);
        head.Children.Add(ht);
        root.Children.Add(head);
        var msg = new TextBlock { Text = message, LineHeight = 21, Margin = new Thickness(0, 0, 0, 18) };
        if (warning) msg.SetResourceReference(TextBlock.ForegroundProperty, "Scc.Text");
        root.Children.Add(msg);
        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        for (int i = 0; i < buttons.Length; i++)
        {
            int idx = i;
            var b = Ui.Button(buttons[i], () => { Result = idx; Close(); }, primary: i == primary);
            b.Margin = new Thickness(8, 0, 0, 0);
            if (i == primary) b.IsDefault = true;
            bar.Children.Add(b);
        }
        root.Children.Add(bar);
        Content = root;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    public static int Show(string title, string message, string[] buttons, int primary = 0, bool warning = false)
    {
        var d = new SccDialog(title, message, buttons, primary, warning);
        d.ShowDialog();
        return d.Result;
    }
}

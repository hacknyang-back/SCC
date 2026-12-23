using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using HackNyang.SCC.Core;
using HackNyang.SCC.Theme;

namespace HackNyang.SCC.UI;

/// <summary>키 입력으로 직접 지정하는 단축키 칸.</summary>
public sealed class HotkeyBox : Border
{
    private readonly TextBlock _text = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, FontFamily = new FontFamily("Segoe UI Semibold, Malgun Gothic") };
    private string? _value;
    private readonly bool _allowClear;
    private bool _listening;

    /// <summary>새 키(null=해제). false 를 돌려주면 이전 값으로 되돌린다.</summary>
    public event Func<string?, bool>? GestureChosen;

    public HotkeyBox(string? value, bool allowClear)
    {
        _value = value; _allowClear = allowClear;
        Width = 170; Height = 34; CornerRadius = new CornerRadius(8); BorderThickness = new Thickness(1);
        Focusable = true; Cursor = Cursors.Hand; Child = _text;
        SetResourceReference(BackgroundProperty, "Scc.Side");
        SetResourceReference(BorderBrushProperty, "Scc.Border");
        InputMethod.SetIsInputMethodEnabled(this, false);
        Show();
        MouseLeftButtonDown += (_, e) => { Focus(); e.Handled = true; };
        GotKeyboardFocus += (_, _) => { _listening = true; SetResourceReference(BorderBrushProperty, "Scc.Accent"); _text.Text = "키를 누르세요…"; };
        LostKeyboardFocus += (_, _) => { _listening = false; SetResourceReference(BorderBrushProperty, "Scc.Border"); Show(); };
        PreviewKeyDown += OnKey;
    }

    private void Show()
    {
        _text.Text = string.IsNullOrEmpty(_value) ? "없음" : _value;
        _text.SetResourceReference(TextBlock.ForegroundProperty, string.IsNullOrEmpty(_value) ? "Scc.SubText" : "Scc.Text");
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (!_listening) return;
        e.Handled = true;
        var key = HotkeyGesture.RealKey(e);
        var mods = Keyboard.Modifiers;
        if (key == Key.Escape && mods == ModifierKeys.None && _value != "Escape") { Leave(); return; }
        if (mods == ModifierKeys.None && key == Key.Back)
        {
            if (!_allowClear) return;
            if (GestureChosen?.Invoke(null) != false) _value = null;
            Leave();
            return;
        }
        if (!HotkeyGesture.TryFromKeyEvent(key, mods, out var g)) { _text.Text = (mods != ModifierKeys.None ? mods.ToString().Replace(", ", "+").Replace("Control", "Ctrl") + "+" : "") + "…"; return; }
        var text = g.ToString();
        if (GestureChosen?.Invoke(text) != false) _value = text;
        Leave();
    }

    /// <summary>입력을 마친다. 다음 칸으로 옮기면 그 칸이 바로 키를 기다려 다음에 누른 키를 가로챈다.</summary>
    private void Leave()
    {
        // 창은 마지막에 초점이 있던 칸을 기억했다가 초점을 되돌려 준다. 그 기억부터 지운다.
        FocusManager.SetFocusedElement(FocusManager.GetFocusScope(this), null);
        if (Window.GetWindow(this) is { } w) Keyboard.Focus(w);
        else Keyboard.ClearFocus();
    }
}

/// <summary>간단한 색 고르기 창(팔레트 + 16진수 입력).</summary>
public sealed class ColorPicker : Window
{
    private string? _result;
    private string _current;
    private readonly Border _preview = new() { Width = 64, Height = 64, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1) };
    private readonly TextBox _hex;

    private static readonly string[] Presets =
    {
        "#FF4040", "#FF7448", "#FFB020", "#FFD43B", "#FFE45C", "#C0EB75",
        "#3DDC84", "#20C997", "#22B8CF", "#3B9CFF", "#5C7CFA", "#9775FA",
        "#E64980", "#F783AC", "#D82830", "#A61E4D", "#795548", "#868E96",
        "#FFFFFF", "#DEE2E6", "#ADB5BD", "#495057", "#212529", "#000000",
    };

    private ColorPicker(string current, IEnumerable<string> palette)
    {
        _current = current;
        Title = "색 고르기";
        ThemeManager.StyleWindow(this);
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var root = new StackPanel { Margin = new Thickness(22) };
        var grid = new WrapPanel { Width = 6 * 40 };
        foreach (var c in Presets.Concat(palette).Distinct(StringComparer.OrdinalIgnoreCase).Take(30))
        {
            var hex = c;
            var b = new Border
            {
                Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Margin = new Thickness(5), Cursor = Cursors.Hand,
                Background = new SolidColorBrush(ColorUtil.ToColor(c)), BorderThickness = new Thickness(1), ToolTip = c,
            };
            b.SetResourceReference(Border.BorderBrushProperty, "Scc.Border");
            b.MouseLeftButtonUp += (_, _) => Set(hex);
            b.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) { Set(hex); _result = _current; Close(); } };
            grid.Children.Add(b);
        }
        root.Children.Add(grid);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 0) };
        _preview.SetResourceReference(Border.BorderBrushProperty, "Scc.Border");
        row.Children.Add(_preview);
        var right = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        right.Children.Add(Ui.Sub("16진수 (#RRGGBB 또는 #AARRGGBB)"));
        _hex = Ui.TextBox(current, 170, t => { if (ColorUtil.TryParse(t.Trim(), out _)) { _current = t.Trim().ToUpperInvariant(); _preview.Background = new SolidColorBrush(ColorUtil.ToColor(_current)); } });
        _hex.FontFamily = new FontFamily("Cascadia Mono, Consolas");
        right.Children.Add(_hex);
        row.Children.Add(right);
        root.Children.Add(row);
        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        bar.Children.Add(Ui.Button("취소", Close));
        var ok = Ui.Button("확인", () => { _result = _current; Close(); }, primary: true);
        ok.IsDefault = true; ok.Margin = new Thickness(0);
        bar.Children.Add(ok);
        root.Children.Add(bar);
        Content = root;
        Set(current);
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    private void Set(string hex)
    {
        _current = hex.ToUpperInvariant();
        _preview.Background = new SolidColorBrush(ColorUtil.ToColor(_current));
        if (_hex != null && _hex.Text != _current) _hex.Text = _current;
    }

    public static string? Pick(Window owner, string current, IEnumerable<string> palette)
    {
        var w = new ColorPicker(current, palette) { Owner = owner };
        w.ShowDialog();
        return w._result;
    }
}

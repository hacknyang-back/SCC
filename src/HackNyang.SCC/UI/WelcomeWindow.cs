using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using HackNyang.SCC.Core;
using HackNyang.SCC.Theme;

namespace HackNyang.SCC.UI;

/// <summary>첫 실행 안내 — 호출 방법과 단축키 변경 위치만 짧게.</summary>
public sealed class WelcomeWindow : Window
{
    public WelcomeWindow(AppController app)
    {
        Title = "HackNyang SCC";
        ThemeManager.StyleWindow(this);
        SizeToContent = SizeToContent.Height;
        Width = 520;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;

        var freeze = app.Settings.Hotkeys.Global.Freeze;
        bool hotkeyOk = freeze != null && app.HotkeyError("freeze") == null;

        var root = new StackPanel { Margin = new Thickness(30, 26, 30, 24) };
        var head = new StackPanel { Orientation = Orientation.Horizontal };
        head.Children.Add(Ui.Mascot(64));
        var ht = new StackPanel { Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        ht.Children.Add(Ui.H1("Snap이 트레이에서 기다릴게요"));
        ht.Children.Add(Ui.Sub("HackNyang SCC — 강의용 정지 판서와 캡처", 13));
        head.Children.Add(ht);
        root.Children.Add(head);

        root.Children.Add(new Border { Height = 20 });
        root.Children.Add(Step("1", hotkeyOk ? $"{freeze} 를 누르면" : "트레이의 Snap 아이콘을 클릭하면",
            "마우스가 있는 모니터가 그 자리에서 멈추고 바로 빨간펜으로 그릴 수 있어요. 실제 VM·서버 작업은 계속 돌아갑니다."));
        root.Children.Add(Step("2", "우클릭 → 도구 모음", "형광펜·화살표·번호·텍스트·가리기·확대. Ctrl+C 로 판서 포함 복사."));
        root.Children.Add(Step("3", "Esc 한 번이면 원래 화면", "판서는 최근 장면에 남아서 ← → 로 다시 불러올 수 있어요."));

        var note = Ui.Sub("단축키는 트레이 Snap 아이콘 우클릭 → 설정 → 단축키에서 바꿉니다. 이 안내는 다시 나오지 않아요.", 12.5);
        note.Margin = new Thickness(0, 14, 0, 18);
        root.Children.Add(note);

        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        bar.Children.Add(Ui.Button("단축키 바꾸기", () => { Close(); app.OpenSettings("hotkeys"); }));
        var go = Ui.Button("지금 해보기", () =>
        {
            Close();
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            t.Tick += (_, _) => { t.Stop(); app.Freeze(); };
            t.Start();
        }, primary: true);
        go.IsDefault = true;
        bar.Children.Add(go);
        root.Children.Add(bar);
        Content = root;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    private static UIElement Step(string n, string title, string desc)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        var badge = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(14), VerticalAlignment = VerticalAlignment.Top };
        badge.SetResourceReference(Border.BackgroundProperty, "Scc.AccentSoft");
        var num = new TextBlock { Text = n, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        num.SetResourceReference(TextBlock.ForegroundProperty, "Scc.Accent");
        badge.Child = num;
        g.Children.Add(badge);
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 14.5 });
        sp.Children.Add(Ui.Sub(desc, 13));
        Grid.SetColumn(sp, 1);
        g.Children.Add(sp);
        return g;
    }
}

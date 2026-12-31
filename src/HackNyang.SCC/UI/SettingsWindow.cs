using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Core;
using HackNyang.SCC.Theme;
using Microsoft.Win32;

namespace HackNyang.SCC.UI;

/// <summary>
/// 설정 창. 모든 값은 settings.json 하나에만 저장한다. 바꾸면 바로 저장되고(0.4초 묶음),
/// 시각 설정은 실제 크기 미리보기에 즉시 반영된다.
/// </summary>
public sealed class SettingsWindow : Window
{
    private readonly AppController _app;
    private readonly ContentControl _page = new();
    private readonly Dictionary<string, RadioButton> _nav = new();
    private readonly DispatcherTimer _saveTimer;
    private readonly TextBlock _saveState = new() { VerticalAlignment = VerticalAlignment.Center, FontSize = 12.5 };
    private PreviewCanvas? _preview;
    private string _current = "general";

    private AppSettings S => _app.Settings;

    public SettingsWindow(AppController app, string? page)
    {
        _app = app;
        Title = "설정 — HackNyang SCC";
        ThemeManager.StyleWindow(this);
        Width = 1000; Height = 760; MinWidth = 380; MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); DoSave(); };

        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(232) });
        root.ColumnDefinitions.Add(new ColumnDefinition());

        var side = new DockPanel();
        side.SetResourceReference(BackgroundProperty, "Scc.Side");
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(20, 22, 16, 18) };
        brand.Children.Add(Ui.Mascot(36));
        var bt = new StackPanel { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        bt.Children.Add(new TextBlock { Text = "SCC 설정", FontWeight = FontWeights.SemiBold, FontSize = 16 });
        bt.Children.Add(Ui.Sub(AppInfo.Version));
        brand.Children.Add(bt);
        DockPanel.SetDock(brand, Dock.Top);
        side.Children.Add(brand);
        var navs = new StackPanel { Margin = new Thickness(12, 0, 12, 12) };
        foreach (var (key, label) in new[]
        {
            ("general", "일반"), ("toolbar", "도구 모음"), ("pen", "펜·지우개·도형"), ("number", "번호·텍스트"),
            ("mask", "가리기·시선 유도·확대"), ("hotkeys", "단축키"), ("recall", "기록·저장"), ("live", "실시간 판서"), ("about", "정보·복구"),
        })
        {
            var rb = new RadioButton { Content = label, GroupName = "nav", Style = Ui.St("Scc.NavItem") };
            var k = key;
            rb.Checked += (_, _) => ShowPage(k);
            _nav[key] = rb;
            navs.Children.Add(rb);
        }
        side.Children.Add(new ScrollViewer { Content = navs, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        root.Children.Add(side);

        var main = new DockPanel();
        var footer = new DockPanel { Margin = new Thickness(32, 10, 32, 16) };
        var fl = new WrapPanel();
        fl.Children.Add(Ui.Button("기본값 복원", ResetDefaults));
        fl.Children.Add(Ui.Button("설정 파일 위치", () => OpenFileLocation(_app.Store.FilePath), icon: "folder"));
        fl.Children.Add(Ui.Button("내보내기", ExportSettings, icon: "export"));
        fl.Children.Add(Ui.Button("가져오기", ImportSettings));
        DockPanel.SetDock(fl, Dock.Top);
        footer.Children.Add(fl);
        _saveState.HorizontalAlignment = HorizontalAlignment.Right;
        _saveState.SetResourceReference(TextBlock.ForegroundProperty, "Scc.SubText");
        footer.Children.Add(_saveState);
        DockPanel.SetDock(footer, Dock.Bottom);
        main.Children.Add(footer);
        var scroll = new ScrollViewer { Content = _page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(32, 24, 32, 8) };
        main.Children.Add(scroll);
        Grid.SetColumn(main, 1);
        root.Children.Add(main);
        var layout = new AdaptiveColumns(root, ["설정 목록", "상세 설정"], 1, 860, 610, 360);
        Content = layout;
        foreach (var link in _nav.Values) link.Click += (_, _) => layout.SelectColumn(1);
        ShowPage(page ?? "general");
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && Keyboard.FocusedElement is not HotkeyBox) Close(); };
        Closed += (_, _) => { if (_saveTimer.IsEnabled) { _saveTimer.Stop(); DoSave(); } };
        if (_app.Store.ReadOnlyNewerSchema) _saveState.Text = "더 새 버전 설정이라 저장하지 않음(읽기 전용)";
    }

    public void ShowPage(string? key)
    {
        key ??= _current;
        if (!_nav.ContainsKey(key)) key = "general";
        _current = key;
        if (_nav[key].IsChecked != true) { _nav[key].IsChecked = true; return; }
        _preview = null;
        _page.Content = key switch
        {
            "toolbar" => ToolbarPage(),
            "pen" => PenPage(),
            "number" => NumberPage(),
            "mask" => MaskPage(),
            "hotkeys" => HotkeyPage(),
            "recall" => RecallPage(),
            "live" => LivePage(),
            "about" => AboutPage(),
            _ => GeneralPage(),
        };
    }

    private void Changed()
    {
        _preview?.InvalidateVisual();
        _saveState.Text = "저장 중…";
        _saveTimer.Stop(); _saveTimer.Start();
    }

    private bool DoSave()
    {
        bool saved = _app.Store.Save();
        _saveState.Text = saved ? $"저장됨 · {DateTime.Now:HH:mm:ss}" : "저장 안 됨: " + _app.Store.LastSaveError;
        return saved;
    }

    private static StackPanel Page(string title, string? sub)
    {
        var sp = new StackPanel { MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left };
        sp.Children.Add(Ui.H1(title));
        if (sub != null) sp.Children.Add(Ui.Sub(sub, 13));
        sp.Children.Add(new Border { Height = 14 });
        return sp;
    }

    private static string Dip(double v) => $"{v:0.#}";
    private static string Pct(double v) => $"{v * 100:0}%";

    // ───────────── 페이지 ─────────────

    private UIElement GeneralPage()
    {
        var p = Page("일반", "강의 화면에는 로고·워터마크·버전이 나오지 않습니다.");
        int themeIdx = S.Appearance.Theme switch { "light" => 1, "dark" => 2, _ => 0 };
        p.Children.Add(Ui.Card(Ui.Rows(
            Ui.Row("창 테마", "설정·세션 관리 창에 적용. 판서 도구 모음은 항상 어두운 색입니다.",
                Ui.Segments(new[] { "시스템", "밝게", "어둡게" }, themeIdx, i =>
                {
                    S.Appearance.Theme = i switch { 1 => "light", 2 => "dark", _ => "system" };
                    ThemeManager.Apply(Application.Current, S.Appearance.Theme);
                    Changed();
                })),
            Ui.Row("Windows 로그인 시 자동 시작", "기본은 꺼짐. 켜면 현재 사용자 시작 프로그램에만 등록합니다(관리자 권한 불필요).",
                Ui.Switch(S.General.LaunchAtLogin, v => { S.General.LaunchAtLogin = v; AutoStart.Set(v); Changed(); })),
            Ui.Row("강의 세션 자동 시작", "앱을 켤 때 강의 세션 기록을 바로 시작합니다.",
                Ui.Switch(S.Session.StartOnLaunch, v => { S.Session.StartOnLaunch = v; Changed(); })),
            Ui.Row("판서가 생기면 세션 장면으로 기록", "세션 중 첫 판서가 생긴 화면을 장면 하나로 만들고 이후 획은 같은 장면에 더합니다.",
                Ui.Switch(S.Session.RecordOnFirstStroke, v => { S.Session.RecordOnFirstStroke = v; Changed(); })),
            Ui.Row("첫 실행 안내 다시 보기", null, Ui.Button("열기", () => new WelcomeWindow(_app).Show()))
        )));
        return p;
    }

    private UIElement ToolbarPage()
    {
        var p = Page("도구 모음", "판서 화면에서 우클릭하면 커서 옆에 뜹니다. Tab 으로도 열고 닫습니다.");
        p.Children.Add(Ui.Card(Ui.Rows(
            Ui.Row("배치", null, Ui.Segments(new[] { "가로", "세로" }, S.Toolbar.Layout == "vertical" ? 1 : 0, i => { S.Toolbar.Layout = i == 1 ? "vertical" : "horizontal"; Changed(); })),
            Ui.Row("고정 모드", "켜면 도구를 골라도 도구 모음이 사라지지 않습니다.", Ui.Switch(S.Toolbar.Pinned, v => { S.Toolbar.Pinned = v; Changed(); })),
            Ui.Row("아이콘 크기", null, Ui.Slider(14, 40, S.Toolbar.IconDip, 1, Dip, v => { S.Toolbar.IconDip = v; if (S.Toolbar.HitTargetDip < v + 6) S.Toolbar.HitTargetDip = v + 6; Changed(); })),
            Ui.Row("누르는 영역 크기", "아이콘보다 크게 두면 작은 아이콘도 누르기 쉽습니다.", Ui.Slider(24, 64, S.Toolbar.HitTargetDip, 1, Dip, v => { S.Toolbar.HitTargetDip = v; Changed(); })),
            Ui.Row("투명도", null, Ui.Slider(0.4, 1, S.Toolbar.Opacity, 0.02, Pct, v => { S.Toolbar.Opacity = v; Changed(); })),
            Ui.Row("현재 도구 표시", "판서 화면 왼쪽 아래에 고른 도구와 크기를 보여 줍니다. 복사·저장 결과에는 들어가지 않습니다.", Ui.Switch(S.Toolbar.ShowCurrentTool, v => { S.Toolbar.ShowCurrentTool = v; Changed(); }))
        )));
        p.Children.Add(Ui.H2("도구 순서와 줄 구성"));
        p.Children.Add(Ui.Sub("도구를 선택한 뒤 순서를 바꾸거나 새 줄을 시작하세요. 세로 배치에서는 줄이 열이 됩니다. 숨긴 도구도 단축키로 쓸 수 있습니다."));
        p.Children.Add(ToolbarEditor());
        p.Children.Add(Ui.H2("팔레트 (1~6 키)"));
        var pal = new WrapPanel();
        for (int i = 0; i < S.Toolbar.Palette.Count; i++)
        {
            int idx = i;
            pal.Children.Add(ColorChip(S.Toolbar.Palette[i], hex => { S.Toolbar.Palette[idx] = hex; Changed(); }, $"{i + 1}"));
        }
        p.Children.Add(Ui.Card(pal, new Thickness(14)));
        if (S.Toolbar.RecentColors.Count > 0)
        {
            p.Children.Add(Ui.H2("최근 색상"));
            var rc = new WrapPanel();
            foreach (var c in S.Toolbar.RecentColors) rc.Children.Add(ColorChip(c, null, null));
            var clear = Ui.Button("비우기", () => { S.Toolbar.RecentColors.Clear(); Changed(); ShowPage("toolbar"); });
            clear.VerticalAlignment = VerticalAlignment.Center;
            rc.Children.Add(clear);
            p.Children.Add(Ui.Card(rc, new Thickness(14)));
        }
        return p;
    }

    private UIElement ToolbarEditor()
    {
        var list = new ListBox { Height = 190, Margin = new Thickness(0, 6, 0, 8) };
        System.Windows.Automation.AutomationProperties.SetName(list, "도구 순서와 줄");
        var buttons = new WrapPanel();
        var up = Ui.Button("위로", () => Move(-1));
        var down = Ui.Button("아래로", () => Move(1));
        var split = Ui.Button("새 줄 시작", () => Toggle(false));
        var hide = Ui.Button("숨기기", () => Toggle(true));
        var reset = Ui.Button("구성 기본값 복원", () => { S.Toolbar.Items = ToolbarLayout.Defaults(); Refresh(0); });
        foreach (var b in new[] { up, down, split, hide, reset }) buttons.Children.Add(b);

        void Move(int delta)
        {
            var items = S.Toolbar.Items;
            int i = list.SelectedIndex, j = i + delta;
            if (i < 0 || j < 0 || j >= items.Count) return;
            // 줄 경계는 자리에 남겨 두고 도구만 바꾼다.
            (items[i], items[j]) = (items[j] with { NewRow = items[i].NewRow }, items[i] with { NewRow = items[j].NewRow });
            Refresh(j);
        }
        void Toggle(bool visibility)
        {
            int i = list.SelectedIndex;
            if (i < 0) return;
            var item = S.Toolbar.Items[i];
            S.Toolbar.Items[i] = visibility ? item with { Hidden = !item.Hidden } : item with { NewRow = !item.NewRow };
            Refresh(i);
        }
        void Refresh(int index, bool save = true)
        {
            list.Items.Clear();
            int row = 1;
            foreach (var item in S.Toolbar.Items)
            {
                if (item.NewRow) row++;
                list.Items.Add($"{row}줄   {(item.NewRow ? "┌ " : "   ")}{item.Label}{(item.Hidden ? "   (숨김)" : "")}");
            }
            list.SelectedIndex = index;
            list.ScrollIntoView(list.SelectedItem);
            if (save) Changed();
        }
        list.SelectionChanged += (_, _) =>
        {
            int i = list.SelectedIndex;
            if (i < 0) return;
            var item = S.Toolbar.Items[i];
            up.IsEnabled = split.IsEnabled = i > 0;
            down.IsEnabled = i + 1 < S.Toolbar.Items.Count;
            split.Content = item.NewRow ? "앞줄에 붙이기" : "새 줄 시작";
            hide.Content = item.Hidden ? "표시하기" : "숨기기";
            hide.IsEnabled = item.Hidden || S.Toolbar.Items.Count(x => !x.Hidden) > 1;
        };
        Refresh(0, false);
        return Ui.Card(new StackPanel { Children = { list, buttons } });
    }

    private UIElement PenPage()
    {
        var p = Page("펜·지우개·도형", "굵기는 정지 화면 1:1 기준 DIP. 아래 미리보기는 실제 크기입니다.");
        p.Children.Add(PreviewCard());
        p.Children.Add(Ui.H2("펜"));
        p.Children.Add(Ui.Card(Ui.Rows(
            Ui.Row("색", null, ColorChip(S.Pen.Color, h => { S.Pen.Color = h; Changed(); }, null)),
            Ui.Row("굵기", null, Ui.Slider(1, 16, S.Pen.WidthDip, 0.5, Dip, v => { S.Pen.WidthDip = v; Changed(); })),
            Ui.Row("도형 보정", "손으로 그린 직선·사각형·타원을 반듯하게. 잘못 보정되면 실행 취소 한 번으로 원래 필기.", Ui.Switch(S.Pen.ShapeAssist, v => { S.Pen.ShapeAssist = v; Changed(); })),
            Ui.Row("펜에도 대비 외곽선", null, Ui.Switch(S.Pen.Outline, v => { S.Pen.Outline = v; Changed(); }))
        )));
        p.Children.Add(Ui.H2("지우개"));
        p.Children.Add(Ui.Card(Ui.Rows(
            Ui.Row("크기", "판서 화면에 보이는 원이 곧 지워지는 범위입니다. 판서 중에는 [ ] 키나 Shift+휠로 바로 바꿉니다.",
                Ui.Slider(EraserSettings.Min, EraserSettings.Max, S.Eraser.SizeDip, 2, Dip, v => { S.Eraser.SizeDip = v; Changed(); }))
        )));
        p.Children.Add(Ui.H2("형광펜"));
        p.Children.Add(Ui.Card(Ui.Rows(
            Ui.Row("색", null, ColorChip(S.Highlighter.Color, h => { S.Highlighter.Color = h; Changed(); }, null)),
            Ui.Row("굵기", null, Ui.Slider(6, 48, S.Highlighter.WidthDip, 1, Dip, v => { S.Highlighter.WidthDip = v; Changed(); })),
            Ui.Row("투명도", null, Ui.Slider(0.15, 0.8, S.Highlighter.Opacity, 0.01, Pct, v => { S.Highlighter.Opacity = v; Changed(); }))
        )));
        p.Children.Add(Ui.H2("직선·사각형·타원"));
        p.Children.Add(Ui.Card(Ui.Rows(
            Ui.Row("굵기", null, Ui.Slider(1, 16, S.Shape.WidthDip, 0.5, Dip, v => { S.Shape.WidthDip = v; Changed(); })),
            Ui.Row("대비 외곽선", null, Ui.Switch(S.Shape.Outline, v => { S.Shape.Outline = v; Changed(); }))
        )));
        p.Children.Add(Ui.H2("화살표"));
        p.Children.Add(Ui.Card(Ui.Rows(
            Ui.Row("굵기", null, Ui.Slider(1, 16, S.Arrow.WidthDip, 0.5, Dip, v => { S.Arrow.WidthDip = v; Changed(); })),
            Ui.Row("머리 크기", null, Ui.Slider(8, 48, S.Arrow.HeadDip, 1, Dip, v => { S.Arrow.HeadDip = v; Changed(); })),
            Ui.Row("대비 외곽선", "어두운 터미널과 밝은 서버 관리자 화면에서 모두 읽히게 얇은 흰 테두리.", Ui.Switch(S.Arrow.Outline, v => { S.Arrow.Outline = v; Changed(); }))
        )));
        p.Children.Add(Ui.H2("대비 외곽선 공통"));
        p.Children.Add(Ui.Card(Ui.Rows(
            Ui.Row("색", null, ColorChip(S.Outline.Color, h => { S.Outline.Color = h; Changed(); }, null)),
            Ui.Row("두께", null, Ui.Slider(0.5, 4, S.Outline.WidthDip, 0.25, Dip, v => { S.Outline.WidthDip = v; Changed(); }))
        )));
        return p;
    }

    private UIElement NumberPage()
    {
        var p = Page("번호·텍스트", "번호는 클릭마다 1씩 늘고, 마지막 번호를 실행 취소하면 그 번호부터 다시 이어집니다.");
        p.Children.Add(PreviewCard());
        p.Children.Add(Ui.H2("자동 번호"));
        p.Children.Add(Ui.Card(Ui.Rows(
            Ui.Row("크기", null, Ui.Slider(18, 80, S.Number.DiameterDip, 1, Dip, v => { S.Number.DiameterDip = v; Changed(); })),
            Ui.Row("시작 번호", "번호 초기화(Ctrl+N) 때도 이 번호부터.", Ui.Slider(0, 20, S.Number.Start, 1, v => $"{v:0}", v => { S.Number.Start = (int)v; Changed(); })),
            Ui.Row("바탕색", null, ColorChip(S.Number.Fill, h => { S.Number.Fill = h; Changed(); }, null)),
            Ui.Row("숫자색", null, ColorChip(S.Number.Text, h => { S.Number.Text = h; Changed(); }, null)),
            Ui.Row("대비 외곽선", null, Ui.Switch(S.Number.Outline, v => { S.Number.Outline = v; Changed(); }))
        )));
        p.Children.Add(Ui.H2("텍스트"));
        var fonts = new[] { "Malgun Gothic", "Segoe UI", "Cascadia Mono", "Consolas" };
        p.Children.Add(Ui.Card(Ui.Rows(
            Ui.Row("글자 크기", null, Ui.Slider(12, 72, S.Text.SizeDip, 1, Dip, v => { S.Text.SizeDip = v; Changed(); })),
            Ui.Row("글꼴", null, Ui.Segments(new[] { "맑은 고딕", "Segoe", "Cascadia", "Consolas" }, Math.Max(0, Array.IndexOf(fonts, S.Text.Font)), i => { S.Text.Font = fonts[i]; Changed(); })),
            Ui.Row("굵게", null, Ui.Switch(S.Text.Bold, v => { S.Text.Bold = v; Changed(); })),
            Ui.Row("대비 외곽선", null, Ui.Switch(S.Text.Outline, v => { S.Text.Outline = v; Changed(); })),
            Ui.Row("글자 뒤 배경", "켜면 반투명 어두운 상자 위에 글자를 씁니다.", Ui.Switch(S.Text.Background, v => { S.Text.Background = v; Changed(); }))
        )));
        return p;
    }

    private UIElement MaskPage()
    {
        var p = Page("가리기·시선 유도·확대", null);
        var warn = Ui.Card(new TextBlock
        {
            Text = "개인정보가 있는 학생 배포본에는 [불투명 가리기]를 쓰세요. 모자이크는 정보를 완전히 지운다고 보장하지 않습니다.\n가리기는 복사·저장·내보내기 결과에서 픽셀로 확정됩니다.",
            LineHeight = 20,
        }, new Thickness(16, 12, 16, 12));
        warn.SetResourceReference(Border.BorderBrushProperty, "Scc.Warn");
        p.Children.Add(warn);
        p.Children.Add(Ui.Card(Ui.Rows(
            Ui.Row("불투명 가리기 색", null, ColorChip(S.Mask.RedactColor, h => { S.Mask.RedactColor = ColorUtil.Opaque(h); Changed(); }, null)),
            Ui.Row("모자이크 칸 크기", null, Ui.Slider(4, 40, S.Mask.MosaicBlockDip, 1, Dip, v => { S.Mask.MosaicBlockDip = v; Changed(); })),
            Ui.Row("스포트라이트·한 줄 강조 어둡기", null, Ui.Slider(0.2, 0.9, S.Focus.ShadeOpacity, 0.01, Pct, v => { S.Focus.ShadeOpacity = v; Changed(); })),
            Ui.Row("한 줄 강조 기본 높이", "클릭만 하면 이 높이로 한 줄을 강조합니다. 드래그하면 직접 높이를 정합니다.", Ui.Slider(12, 120, S.Focus.LineHeightDip, 1, Dip, v => { S.Focus.LineHeightDip = v; Changed(); })),
            Ui.Row("휠 확대 단계", null, Ui.Slider(1.05, 1.6, S.Zoom.Step, 0.05, v => $"×{v:0.00}", v => { S.Zoom.Step = v; Changed(); })),
            Ui.Row("최대 확대", null, Ui.Slider(2, 16, S.Zoom.Max, 1, v => $"{v * 100:0}%", v => { S.Zoom.Max = v; Changed(); }))
        )));
        return p;
    }

    private UIElement HotkeyPage()
    {
        var p = Page("단축키", "칸을 클릭하고 원하는 키를 누르세요. Backspace = 해제, Esc = 취소. 중복된 키는 저장하지 않습니다.");
        p.Children.Add(Ui.H2("전역 단축키 (어디서나)"));
        var gl = new List<UIElement>();
        foreach (var (name, label, desc) in new[]
        {
            ("freeze", "정지 판서", "마우스가 있는 모니터를 멈추고 바로 판서"),
            ("region", "영역 캡처", "드래그한 영역만 복사·저장·판서"),
            ("live", "실시간 판서", "화면이 움직이는 동안 위에 그리기·레이저"),
            ("recall", "최근 장면 열기", "새로 캡처하지 않고 마지막 장면 다시 보기"),
        })
        {
            string? cur = name switch { "freeze" => S.Hotkeys.Global.Freeze, "region" => S.Hotkeys.Global.Region, "live" => S.Hotkeys.Global.Live, _ => S.Hotkeys.Global.Recall };
            var err = new TextBlock { FontSize = 12, Foreground = Ui.Res("Scc.Danger"), Text = _app.HotkeyError(name) ?? "" };
            var box = new HotkeyBox(cur, allowClear: true);
            var n = name;
            box.GestureChosen += g =>
            {
                if (g != null && HotkeyGesture.TryParse(g, out var hk) && !hk.IsSuitableGlobal)
                { err.Text = "전역 키에는 Ctrl·Alt·Shift·Win 을 함께 쓰거나 F 키를 쓰세요."; return false; }
                if (!_app.TryChangeGlobalHotkey(n, g, out var e)) { err.Text = (e ?? "등록 실패") + " 기존 키를 유지합니다."; return false; }
                err.Text = "";
                switch (n)
                {
                    case "freeze": S.Hotkeys.Global.Freeze = g; break;
                    case "region": S.Hotkeys.Global.Region = g; break;
                    case "live": S.Hotkeys.Global.Live = g; break;
                    default: S.Hotkeys.Global.Recall = g; break;
                }
                Changed();
                return true;
            };
            var right = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right };
            right.Children.Add(box);
            right.Children.Add(err);
            gl.Add(Ui.Row(label, desc, right));
        }
        p.Children.Add(Ui.Card(Ui.Rows(gl.ToArray())));

        p.Children.Add(Ui.H2("판서 화면 안 단축키"));
        var conflict = new TextBlock { FontSize = 12.5, Foreground = Ui.Res("Scc.Danger"), Margin = new Thickness(0, 0, 0, 6) };
        p.Children.Add(conflict);
        var rows = new List<UIElement>();
        foreach (var action in HotkeyActions.DefaultAnnotation.Keys)
        {
            var a = action;
            var box = new HotkeyBox(S.Hotkeys.Annotation.GetValueOrDefault(a), allowClear: a != "exit");
            box.GestureChosen += g =>
            {
                var trial = new Dictionary<string, string?>(S.Hotkeys.Annotation) { [a] = g };
                var dup = HotkeyConflicts.Find(trial).FirstOrDefault(c => c.Actions.Contains(a));
                if (dup.Actions != null)
                {
                    conflict.Text = $"{dup.Gesture} 는 이미 '{string.Join("', '", dup.Actions.Where(x => x != a).Select(x => HotkeyActions.Labels[x]))}' 에 쓰고 있습니다. 그 키를 먼저 바꾸세요.";
                    return false;
                }
                conflict.Text = "";
                S.Hotkeys.Annotation[a] = g;
                Changed();
                return true;
            };
            rows.Add(Ui.Row(HotkeyActions.Labels[a], null, box));
        }
        p.Children.Add(Ui.Card(Ui.Rows(rows.ToArray())));
        var note = Ui.Sub("텍스트를 입력하는 동안에는 글자 키가 도구 전환으로 해석되지 않습니다(한글 조합 포함). 판서 화면은 키를 원래 앱에 보내지 않습니다.");
        note.Margin = new Thickness(0, 4, 0, 16);
        p.Children.Add(note);
        return p;
    }

    private UIElement RecallPage()
    {
        var p = Page("기록·저장", "임시 기록은 메모리에만 둡니다. 강의 세션을 켜지 않으면 원본을 디스크에 영구 저장하지 않습니다.");
        var mem = Ui.Sub("");
        void UpdateMem() => mem.Text = $"지금 {_app.Recall.Scenes.Count}장 · 약 {_app.Recall.UniqueBytes() / 1024 / 1024} MiB 사용";
        UpdateMem();
        p.Children.Add(Ui.Card(Ui.Rows(
            Ui.Row("최근 장면 임시 기록", "판서가 생긴 장면과 직접 보관한 장면만 남깁니다. 진입 후 그냥 나간 화면은 남기지 않습니다.",
                Ui.Switch(S.Recall.Enabled, v => { S.Recall.Enabled = v; Changed(); })),
            Ui.Row("최대 장수", null, Ui.Slider(1, 60, S.Recall.MaxScenes, 1, v => $"{v:0}장", v => { S.Recall.MaxScenes = (int)v; Changed(); })),
            Ui.Row("메모리 상한", "넘으면 오래된 장면부터 정리합니다. 같은 화면은 비트맵을 공유합니다.", Ui.Slider(32, 1024, S.Recall.CacheMiB, 16, v => $"{v:0} MiB", v => { S.Recall.CacheMiB = (int)v; Changed(); })),
            Ui.Row("종료할 때 임시 기록 비우기", null, Ui.Switch(S.Recall.ClearOnExit, v => { S.Recall.ClearOnExit = v; Changed(); })),
            Ui.Row("지금 전체 비우기", null, Ui.Horizontal(mem, Ui.Button("비우기", () => { _app.Recall.Clear(); UpdateMem(); })))
        )));
        p.Children.Add(Ui.H2("이미지 저장"));
        var folderText = Ui.Sub(_app.SaveFolder);
        var sample = Ui.Sub("");
        void UpdateSample() => sample.Text = "다음 파일 예: " + FileNaming.Expand(S.Save.Pattern, DateTime.Now, 1) + ".png  (같은 이름이 있으면 덮어쓰지 않고 번호를 올립니다)";
        UpdateSample();
        var pattern = Ui.TextBox(S.Save.Pattern, 220, t => { if (!string.IsNullOrWhiteSpace(t)) { S.Save.Pattern = t; UpdateSample(); Changed(); } });
        p.Children.Add(Ui.Card(Ui.Rows(
            Ui.Row("저장 폴더", null, Ui.Horizontal(Ui.Button("바꾸기", () =>
            {
                var d = new OpenFolderDialog { Title = "이미지 저장 폴더", InitialDirectory = Directory.Exists(_app.SaveFolder) ? _app.SaveFolder : null };
                if (d.ShowDialog(this) == true) { S.Save.Folder = d.FolderName; folderText.Text = d.FolderName; Changed(); }
            }), Ui.Button("열기", () => SessionWindow.OpenInExplorer(_app.SaveFolder)))),
            folderText,
            Ui.Row("파일 이름 규칙", "{date} 날짜, {time} 시각, {seq:000} 연번", pattern),
            sample,
            Ui.Row("판서 화면을 닫을 때 자동 저장", "판서가 있는 장면을 판서 포함 PNG 로 저장 폴더에 남깁니다.", Ui.Switch(S.Save.AutoSave, v => { S.Save.AutoSave = v; Changed(); }))
        )));
        p.Children.Add(Ui.H2("강의 세션 프로젝트"));
        var projText = Ui.Sub(_app.ProjectsRoot);
        p.Children.Add(Ui.Card(Ui.Rows(
            Ui.Row("프로젝트 폴더", "원본 PNG 와 순서 있는 판서 JSON 을 보관하는 개인 편집 폴더. 학생용 출력은 따로 새 폴더에 만듭니다.",
                Ui.Horizontal(Ui.Button("바꾸기", () =>
                {
                    var d = new OpenFolderDialog { Title = "강의 세션 프로젝트 폴더" };
                    if (d.ShowDialog(this) == true) { S.Session.ProjectsFolder = d.FolderName; projText.Text = d.FolderName; Changed(); }
                }), Ui.Button("열기", () => SessionWindow.OpenInExplorer(_app.ProjectsRoot)))),
            projText
        )));
        return p;
    }

    private UIElement LivePage()
    {
        var p = Page("실시간 판서", "실제 화면이 계속 바뀌는 동안 위에 그립니다. 판서는 화면에 고정되며 터미널 내용과 함께 움직이지 않습니다.");
        p.Children.Add(Ui.Card(Ui.Rows(
            Ui.Row("레이저 색", null, ColorChip(S.Live.LaserColor, h => { S.Live.LaserColor = h; Changed(); }, null)),
            Ui.Row("레이저 크기", null, Ui.Slider(8, 48, S.Live.LaserSizeDip, 1, Dip, v => { S.Live.LaserSizeDip = v; Changed(); })),
            Ui.Row("사라지는 선 유지 시간", null, Ui.Slider(0.5, 10, S.Live.FadeSeconds, 0.5, v => $"{v:0.#}초", v => { S.Live.FadeSeconds = v; Changed(); })),
            Ui.Row("클릭 강조 기본 켜기", "켜져 있을 때만 마우스 버튼 상태를 확인합니다(키보드 후킹 없음).", Ui.Switch(S.Live.ClickHighlight, v => { S.Live.ClickHighlight = v; Changed(); })),
            Ui.Row("클릭 강조 색", null, ColorChip(S.Live.ClickColor, h => { S.Live.ClickColor = h; Changed(); }, null))
        )));
        var how = Ui.Sub("조작 모드: 클릭·스크롤이 원래 앱으로 갑니다. 다시 그리려면 실시간 도구 모음의 펜을 누르세요.\n끝내기: 도구 모음 ✕, 그리기 중 Esc, 트레이 메뉴, 또는 설정한 전역 키.", 13);
        p.Children.Add(how);
        return p;
    }

    private UIElement AboutPage()
    {
        var p = Page("정보·복구", null);
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
        head.Children.Add(Ui.Mascot(88));
        var ht = new StackPanel { Margin = new Thickness(18, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        ht.Children.Add(new TextBlock { Text = AppInfo.ProductLongName, FontSize = 17, FontWeight = FontWeights.SemiBold });
        ht.Children.Add(Ui.Sub($"마스코트 {AppInfo.MascotName} · 빌드 {AppInfo.Version} · 파일 버전 {AppInfo.FileVersion}", 13));
        ht.Children.Add(Ui.Sub("로컬 전용. 광고·회원가입·업로드·사용 통계·AI·서버 없음.", 13));
        head.Children.Add(ht);
        p.Children.Add(head);
        p.Children.Add(Ui.Card(Ui.Rows(
            Ui.Row("설정 파일", _app.Store.FilePath, Ui.Button("위치 열기", () => OpenFileLocation(_app.Store.FilePath))),
            Ui.Row("진단 로그", AppInfo.LogFile, Ui.Button("위치 열기", () => OpenFileLocation(AppInfo.LogFile))),
            Ui.Row("실행 파일", Environment.ProcessPath ?? "", Ui.Button("위치 열기", () => OpenFileLocation(Environment.ProcessPath ?? "")))
        )));
        p.Children.Add(Ui.H2("이전 빌드로 되돌리기"));
        p.Children.Add(Ui.Card(new TextBlock
        {
            LineHeight = 21, Margin = new Thickness(0, 8, 0, 8),
            Text = "1. 트레이 > 종료로 SCC 를 완전히 끕니다.\n" +
                   "2. 아래 [지금 설정 백업]으로 현재 settings.json 을 따로 복사해 둡니다.\n" +
                   "3. 이전 버전 ZIP 을 다른 폴더에 풀고 그 안의 HackNyang.SCC.exe 를 실행합니다.\n" +
                   "4. 이전 버전이 새 형식 설정을 만나면 덮어쓰지 않고 읽기 전용으로 엽니다. 필요하면 백업해 둔 예전 설정을 가져오기로 복원하세요.",
        }));
        p.Children.Add(Ui.Horizontal(Ui.Button("지금 설정 백업", () =>
        {
            var dest = FileNaming.Unique(Path.Combine(_app.Store.Folder, $"settings.backup-{DateTime.Now:yyyyMMdd-HHmmss}.json"));
            try { _app.Store.Export(dest); _saveState.Text = "백업: " + Path.GetFileName(dest); }
            catch (Exception ex) { _saveState.Text = "백업 실패: " + ex.Message; }
        }, icon: "save")));
        return p;
    }

    // ───────────── 미리보기 ─────────────

    private UIElement PreviewCard()
    {
        _preview = new PreviewCanvas(S) { Height = 190 };
        var b = new Border { CornerRadius = new CornerRadius(12), ClipToBounds = true, Child = _preview, Margin = new Thickness(0, 0, 0, 6) };
        b.SetResourceReference(Border.BorderBrushProperty, "Scc.Border");
        b.BorderThickness = new Thickness(1);
        var sp = new StackPanel();
        sp.Children.Add(b);
        sp.Children.Add(Ui.Sub("실제 크기 미리보기 — 왼쪽은 어두운 터미널, 오른쪽은 밝은 관리 화면"));
        return sp;
    }

    private Border ColorChip(string hex, Action<string>? changed, string? badge)
    {
        var current = hex;
        var swatch = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Background = new SolidColorBrush(ColorUtil.ToColor(hex)), BorderThickness = new Thickness(1) };
        swatch.SetResourceReference(Border.BorderBrushProperty, "Scc.Border");
        var label = new TextBlock { Text = (badge != null ? badge + "  " : "") + hex, Margin = new Thickness(8, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center, FontFamily = new FontFamily("Cascadia Mono, Consolas") };
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(swatch);
        sp.Children.Add(label);
        var chip = new Border { Padding = new Thickness(6, 4, 8, 4), CornerRadius = new CornerRadius(17), Child = sp, Margin = new Thickness(0, 2, 8, 2), Cursor = changed != null ? Cursors.Hand : null };
        chip.SetResourceReference(Border.BackgroundProperty, "Scc.Side");
        if (changed != null)
        {
            chip.ToolTip = "클릭해서 색 바꾸기";
            chip.MouseLeftButtonUp += (_, _) =>
            {
                var picked = ColorPicker.Pick(this, current, S.Toolbar.Palette);
                if (picked == null) return;
                current = picked;
                swatch.Background = new SolidColorBrush(ColorUtil.ToColor(picked));
                label.Text = (badge != null ? badge + "  " : "") + picked;
                changed(picked);
            };
        }
        return chip;
    }

    // ───────────── 동작 ─────────────

    private void ResetDefaults()
    {
        if (SccDialog.Show("기본값으로 되돌릴까요?", "모든 설정을 처음 값으로 바꿉니다. 지금 설정은 settings.before-reset 파일로 따로 보관합니다.", new[] { "되돌리기", "취소" }, 0, warning: true) != 0) return;
        try { _app.Store.Export(FileNaming.Unique(Path.Combine(_app.Store.Folder, $"settings.before-reset-{DateTime.Now:yyyyMMdd-HHmmss}.json"))); }
        catch (Exception ex) { _saveState.Text = "되돌리지 않음. 지금 설정을 보관하지 못했습니다: " + ex.Message; return; }
        var fresh = new AppSettings { General = { FirstRunDone = true } };
        ReplaceSettings(fresh);
    }

    private bool ReplaceSettings(AppSettings next)
    {
        var s = S;
        // 참조를 유지한 채 값을 통째로 교체(열린 판서 창이 같은 객체를 본다).
        var json = System.Text.Json.JsonSerializer.Serialize(next.Normalize(), SettingsStore.JsonOptions);
        var copy = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json, SettingsStore.JsonOptions)!;
        foreach (var prop in typeof(AppSettings).GetProperties().Where(p => p.CanWrite)) prop.SetValue(s, prop.GetValue(copy));
        s.General.LaunchAtLogin = next.General.LaunchAtLogin;
        AutoStart.Set(s.General.LaunchAtLogin);
        ThemeManager.Apply(Application.Current, s.Appearance.Theme);
        bool saved = DoSave();
        _app.RegisterGlobalHotkeys(showProblems: false);
        ShowPage(_current);
        return saved;
    }

    private void ExportSettings()
    {
        var d = new SaveFileDialog { Title = "설정 내보내기", FileName = $"scc-settings-{DateTime.Now:yyyyMMdd}.json", Filter = "JSON|*.json" };
        if (d.ShowDialog(this) != true) return;
        try { _app.Store.Export(d.FileName); _saveState.Text = "내보냄: " + Path.GetFileName(d.FileName); }
        catch (Exception ex) { _saveState.Text = "내보내기 실패: " + ex.Message; }
    }

    private void ImportSettings()
    {
        var d = new OpenFileDialog { Title = "설정 가져오기", Filter = "JSON|*.json" };
        if (d.ShowDialog(this) == true) ImportFrom(d.FileName);
    }

    internal void ImportFrom(string path)
    {
        try
        {
            var imported = SettingsStore.ReadForImport(path);
            var changes = ImportReview.Changes(S, imported);
            if (changes.Count > 0)
            {
                int r = SccDialog.Show("저장 위치나 자동 동작도 바꾸는 설정입니다",
                    "이 파일을 모두 가져오면 다음이 바뀝니다.\n\n" + string.Join("\n", changes) +
                    "\n\n남에게 받은 파일이면 [지금 값 유지]를 고르세요. 도구, 색, 단축키 같은 나머지는 그대로 가져옵니다.",
                    new[] { "지금 값 유지", "모두 가져오기", "취소" }, 0, warning: true);
                if (r is not (0 or 1)) return;
                if (r == 0) imported = ImportReview.KeepLocal(S, imported);
            }
            _app.Store.Export(FileNaming.Unique(Path.Combine(_app.Store.Folder, $"settings.before-import-{DateTime.Now:yyyyMMdd-HHmmss}.json"))); // 보관하지 못하면 가져오지 않는다
            imported.General.FirstRunDone = true;
            if (ReplaceSettings(imported)) _saveState.Text = "가져왔습니다. 이전 설정은 settings.before-import 로 보관.";
        }
        catch (Exception ex)
        {
            SccDialog.Show("가져오지 못했습니다", ex.Message, new[] { "확인" });
        }
    }

    private static void OpenFileLocation(string path)
    {
        try
        {
            if (File.Exists(path)) Process.Start(new ProcessStartInfo(SystemFiles.Explorer, $"/select,\"{path}\"") { UseShellExecute = true });
            else SessionWindow.OpenInExplorer(Path.GetDirectoryName(path) ?? path);
        }
        catch (Exception ex) { Log.Error("위치 열기 실패", ex); }
    }
}

/// <summary>실제 크기 미리보기 — 같은 Renderer 로 펜·형광펜·화살표·번호·텍스트를 그린다.</summary>
public sealed class PreviewCanvas : FrameworkElement
{
    private readonly AppSettings _s;
    public PreviewCanvas(AppSettings s) { _s = s; }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, half = w / 2;
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x0C, 0x0C, 0x0C)), null, new Rect(0, 0, half, h));
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xF3, 0xF3, 0xF3)), null, new Rect(half, 0, half, h));
        var mono = new Typeface("Cascadia Mono, Consolas");
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        void Line(string t, double x, double y, Brush b) =>
            dc.DrawText(new FormattedText(t, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, mono, 13, b, dpi), new Point(x, y));
        var green = new SolidColorBrush(Color.FromRgb(0x5F, 0xD7, 0x87));
        var gray = new SolidColorBrush(Color.FromRgb(0xCC, 0xCC, 0xCC));
        // 왼쪽 견본이 오른쪽으로 넘어가지 않게 반쪽마다 잘라 그린다.
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, half, h)));
        Line("root@ubuntu:~# mount /dev/sdb1 /mnt", 14, 14, green);
        Line("root@ubuntu:~# df -h /mnt", 14, 34, green);
        Line("/dev/sdb1   20G  1.2G   18G   7%", 14, 54, gray);
        dc.Pop();
        var dark = new SolidColorBrush(Color.FromRgb(0x22, 0x22, 0x22));
        Line("서버 관리자  ›  로컬 서버", half + 14, 14, dark);
        Line("컴퓨터 이름     WIN-SRV01", half + 14, 40, dark);
        Line("작업 그룹       WORKGROUP", half + 14, 60, dark);

        foreach (var side in new[] { 0.0, half })
        {
            dc.PushTransform(new TranslateTransform(side, 0));
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, half, h)));
            const double rowA = 106, rowB = 154; // 위 줄: 펜·화살표·지우개, 아래 줄: 텍스트·번호
            Renderer.DrawAnnot(dc, new StrokeAnnot
            {
                Highlighter = true, Color = _s.Highlighter.Color, Width = _s.Highlighter.WidthDip, Opacity = _s.Highlighter.Opacity,
                Points = { new Pt(14, 62), new Pt(half - 40, 62) },
            });
            var pen = new StrokeAnnot { Color = _s.Pen.Color, Width = _s.Pen.WidthDip, Outline = _s.Pen.Outline, OutlineColor = _s.Outline.Color, OutlineWidth = _s.Outline.WidthDip };
            for (int i = 0; i <= 30; i++) pen.Points.Add(new Pt(18 + i * half * 0.012, rowA + Math.Sin(i / 4.0) * 9));
            Renderer.DrawAnnot(dc, pen);
            Renderer.DrawAnnot(dc, new ArrowAnnot
            {
                P1 = new Pt(half * 0.48, rowA + 16), P2 = new Pt(half * 0.48 + 52, rowA - 16), Color = _s.Arrow.Color, Width = _s.Arrow.WidthDip, Head = _s.Arrow.HeadDip,
                Outline = _s.Arrow.Outline, OutlineColor = _s.Outline.Color, OutlineWidth = _s.Outline.WidthDip,
            });
            double step = _s.Number.DiameterDip + 8;
            int count = Math.Clamp((int)((half - 172) / step), 1, 3);
            for (int n = 0; n < count; n++)
                Renderer.DrawAnnot(dc, new NumberAnnot
                {
                    Center = new Pt(half - 16 - _s.Number.DiameterDip / 2 - (count - 1 - n) * step, rowB), Value = _s.Number.Start + n, Diameter = _s.Number.DiameterDip,
                    Color = _s.Number.Fill, TextColor = _s.Number.Text, Outline = _s.Number.Outline, OutlineColor = _s.Outline.Color, OutlineWidth = _s.Outline.WidthDip,
                });
            Renderer.DrawAnnot(dc, new TextAnnot
            {
                Position = new Pt(18, rowB - _s.Text.SizeDip * 0.68), Text = "마운트 경로", FontSize = _s.Text.SizeDip, Font = _s.Text.Font, Bold = _s.Text.Bold,
                Color = _s.Text.Color, Outline = _s.Text.Outline, OutlineColor = _s.Outline.Color, OutlineWidth = _s.Outline.WidthDip,
                BackColor = _s.Text.Background ? _s.Text.BackColor : null,
            });
            var ec = new Point(half - 40, rowA); double er = _s.Eraser.SizeDip / 2;
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(46, 255, 255, 255)), new Pen(new SolidColorBrush(Color.FromArgb(0xE6, 0x12, 0x14, 0x1A)), 4.2), ec, er, er);
            dc.DrawEllipse(null, new Pen(Brushes.White, 1.8), ec, er, er);
            dc.Pop();
            dc.Pop();
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HackNyang.SCC.Core;

/// <summary>
/// settings.json 계약. 모든 사용자 설정은 이 한 파일에만 저장한다.
/// 누락 필드는 기본값으로 채우고, 범위를 벗어난 값은 Normalize()에서 보정한다.
/// </summary>
public sealed class AppSettings
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public AppearanceSettings Appearance { get; set; } = new();
    public GeneralSettings General { get; set; } = new();
    public ToolbarSettings Toolbar { get; set; } = new();
    public PenSettings Pen { get; set; } = new();
    public HighlighterSettings Highlighter { get; set; } = new();
    public EraserSettings Eraser { get; set; } = new();
    public ShapeSettings Shape { get; set; } = new();
    public ArrowSettings Arrow { get; set; } = new();
    public NumberSettings Number { get; set; } = new();
    public TextSettings Text { get; set; } = new();
    public OutlineSettings Outline { get; set; } = new();
    public MaskSettings Mask { get; set; } = new();
    public FocusSettings Focus { get; set; } = new();
    public ZoomSettings Zoom { get; set; } = new();
    public LiveSettings Live { get; set; } = new();
    public HotkeySettings Hotkeys { get; set; } = new();
    public RecallSettings Recall { get; set; } = new();
    public SaveSettings Save { get; set; } = new();
    public SessionSettings Session { get; set; } = new();

    /// <summary>범위·형식 보정과 누락된 하위 항목 채우기. 사용자가 지정한 유효한 값은 바꾸지 않는다.</summary>
    public AppSettings Normalize()
    {
        var d = new AppSettings();
        Appearance ??= d.Appearance; General ??= d.General; Toolbar ??= d.Toolbar; Pen ??= d.Pen;
        Highlighter ??= d.Highlighter; Shape ??= d.Shape; Eraser ??= d.Eraser; Arrow ??= d.Arrow; Number ??= d.Number;
        Text ??= d.Text; Outline ??= d.Outline; Mask ??= d.Mask; Focus ??= d.Focus; Zoom ??= d.Zoom;
        Live ??= d.Live; Hotkeys ??= d.Hotkeys; Recall ??= d.Recall; Save ??= d.Save; Session ??= d.Session;

        Appearance.Theme = Appearance.Theme is "light" or "dark" or "system" ? Appearance.Theme : "system";
        Appearance.Language = string.IsNullOrWhiteSpace(Appearance.Language) ? "ko-KR" : Appearance.Language;

        Toolbar.IconDip = Clamp(Toolbar.IconDip, 14, 48);
        Toolbar.HitTargetDip = Clamp(Toolbar.HitTargetDip, Toolbar.IconDip + 4, 72);
        Toolbar.Opacity = Clamp(Toolbar.Opacity, 0.35, 1.0);
        Toolbar.Items = ToolbarLayout.Normalize(Toolbar.Items);
        Toolbar.Layout = Toolbar.Layout is "vertical" ? "vertical" : "horizontal";
        Toolbar.Palette = CleanColors(Toolbar.Palette, d.Toolbar.Palette, 12);
        Toolbar.RecentColors = CleanColors(Toolbar.RecentColors, new List<string>(), 6);

        Pen.Color = Color(Pen.Color, d.Pen.Color);
        Pen.WidthDip = Clamp(Pen.WidthDip, 1, 40);
        Highlighter.Color = Color(Highlighter.Color, d.Highlighter.Color);
        Highlighter.WidthDip = Clamp(Highlighter.WidthDip, 4, 80);
        Highlighter.Opacity = Clamp(Highlighter.Opacity, 0.1, 0.9);
        Eraser.SizeDip = Clamp(Eraser.SizeDip, EraserSettings.Min, EraserSettings.Max);
        Shape.Color = Color(Shape.Color, d.Shape.Color);
        Shape.WidthDip = Clamp(Shape.WidthDip, 1, 30);
        Arrow.Color = Color(Arrow.Color, d.Arrow.Color);
        Arrow.WidthDip = Clamp(Arrow.WidthDip, 1, 30);
        Arrow.HeadDip = Clamp(Arrow.HeadDip, 6, 80);
        Number.DiameterDip = Clamp(Number.DiameterDip, 16, 120);
        Number.Start = Math.Clamp(Number.Start, 0, 999);
        Number.Fill = Color(Number.Fill, d.Number.Fill);
        Number.Text = Color(Number.Text, d.Number.Text);
        Text.Color = Color(Text.Color, d.Text.Color);
        Text.SizeDip = Clamp(Text.SizeDip, 10, 120);
        Text.Font = FontNames.Clean(Text.Font, d.Text.Font);
        Text.BackColor = Color(Text.BackColor, d.Text.BackColor);
        Outline.Color = Color(Outline.Color, d.Outline.Color);
        Outline.WidthDip = Clamp(Outline.WidthDip, 0.5, 6);
        Mask.RedactColor = ColorUtil.Opaque(Color(Mask.RedactColor, d.Mask.RedactColor));
        Mask.MosaicBlockDip = Clamp(Mask.MosaicBlockDip, 4, 48);
        Focus.ShadeOpacity = Clamp(Focus.ShadeOpacity, 0.1, 0.95);
        Focus.LineHeightDip = Clamp(Focus.LineHeightDip, 8, 400);
        Zoom.Step = Clamp(Zoom.Step, 1.05, 2.0);
        Zoom.Max = Clamp(Zoom.Max, 2, 16);
        Live.LaserColor = Color(Live.LaserColor, d.Live.LaserColor);
        Live.LaserSizeDip = Clamp(Live.LaserSizeDip, 6, 60);
        Live.FadeSeconds = Clamp(Live.FadeSeconds, 0.5, 15);
        Live.ClickColor = Color(Live.ClickColor, d.Live.ClickColor);

        Hotkeys.Global ??= new GlobalHotkeys();
        Hotkeys.Annotation ??= new Dictionary<string, string?>();
        foreach (var kv in HotkeyActions.DefaultAnnotation)
            if (!Hotkeys.Annotation.ContainsKey(kv.Key))
            {
                bool taken = HotkeyActions.Lesson.Contains(kv.Key) && HotkeyGesture.TryParse(kv.Value, out var key)
                    && Hotkeys.Annotation.Values.Any(v => HotkeyGesture.TryParse(v, out var other) && key == other);
                Hotkeys.Annotation[kv.Key] = taken ? null : kv.Value;
            }
        foreach (var key in Hotkeys.Annotation.Keys.ToList())
            if (!HotkeyActions.DefaultAnnotation.ContainsKey(key)) Hotkeys.Annotation.Remove(key);
        foreach (var key in Hotkeys.Annotation.Keys.ToList())
            if (Hotkeys.Annotation[key] is { } g && !HotkeyGesture.TryParse(g, out _)) Hotkeys.Annotation[key] = HotkeyActions.DefaultAnnotation[key];
        Hotkeys.Annotation["exit"] ??= HotkeyActions.DefaultAnnotation["exit"]; // 정지 화면을 나갈 키는 늘 있어야 한다
        Hotkeys.Global.Freeze = ValidOrNull(Hotkeys.Global.Freeze);
        Hotkeys.Global.Region = ValidOrNull(Hotkeys.Global.Region);
        Hotkeys.Global.Live = ValidOrNull(Hotkeys.Global.Live);
        Hotkeys.Global.Recall = ValidOrNull(Hotkeys.Global.Recall);

        Recall.MaxScenes = Math.Clamp(Recall.MaxScenes, 1, 200);
        Recall.CacheMiB = Math.Clamp(Recall.CacheMiB, 32, 4096);
        Save.Pattern = string.IsNullOrWhiteSpace(Save.Pattern) ? d.Save.Pattern : Save.Pattern;
        Save.Format = "png";
        Session.ThumbnailWidth = Session.ThumbnailWidth is 72 or 104 or 152 ? Session.ThumbnailWidth : 104;
        return this;
    }

    private static string? ValidOrNull(string? g) => g != null && HotkeyGesture.TryParse(g, out _) ? g : null;
    private static double Clamp(double v, double min, double max) => double.IsFinite(v) ? Math.Clamp(v, min, max) : min;

    public static bool IsColor(string? s) => ColorUtil.TryParse(s, out _);
    private static string Color(string? s, string fallback) => IsColor(s) ? s!.ToUpperInvariant() : fallback;

    private static List<string> CleanColors(List<string>? list, List<string> fallback, int max)
    {
        if (list == null) return new List<string>(fallback);
        var clean = list.Where(IsColor).Select(c => c.ToUpperInvariant()).Distinct().Take(max).ToList();
        return clean.Count == 0 && fallback.Count > 0 ? new List<string>(fallback) : clean;
    }
}

public sealed class AppearanceSettings
{
    /// <summary>system | light | dark — 설정·관리 창에 적용. 판서 도구 모음은 화면 위 가독성을 위해 항상 어둡다.</summary>
    public string Theme { get; set; } = "system";
    public string Language { get; set; } = "ko-KR";
}

public sealed class GeneralSettings
{
    public bool FirstRunDone { get; set; }
    /// <summary>로그인 시 자동 시작. 기본 해제.</summary>
    public bool LaunchAtLogin { get; set; }
}

public sealed class ToolbarSettings
{
    [JsonConverter(typeof(ToolbarItemsConverter))]
    public List<ToolbarItem> Items { get; set; } = ToolbarLayout.Defaults();
    public double IconDip { get; set; } = 24;
    public double HitTargetDip { get; set; } = 38;
    public double Opacity { get; set; } = 1.0;
    public bool Pinned { get; set; }
    /// <summary>판서 화면 왼쪽 아래에 지금 고른 도구와 크기를 보여 준다. 복사·저장 결과에는 들어가지 않는다.</summary>
    public bool ShowCurrentTool { get; set; } = true;
    /// <summary>horizontal | vertical</summary>
    public string Layout { get; set; } = "horizontal";
    public List<string> Palette { get; set; } = new() { "#FF4040", "#FFD43B", "#3DDC84", "#3B9CFF", "#FFFFFF", "#111111" };
    public List<string> RecentColors { get; set; } = new();
}

public sealed class PenSettings
{
    public string Color { get; set; } = "#FF4040";
    public double WidthDip { get; set; } = 3;
    /// <summary>자유 필기를 직선·사각형·타원으로 보정. 실행 취소 한 번으로 원래 필기 복구.</summary>
    public bool ShapeAssist { get; set; }
    public bool Outline { get; set; }
}

public sealed class HighlighterSettings
{
    public string Color { get; set; } = "#FFE45C";
    public double WidthDip { get; set; } = 18;
    public double Opacity { get; set; } = 0.38;
}

public sealed class EraserSettings
{
    public const double Min = 8, Max = 120;
    /// <summary>지우개 원의 지름. 화면 배율과 관계없이 보이는 원이 곧 지워지는 범위다.</summary>
    public double SizeDip { get; set; } = 28;
}

public sealed class ShapeSettings
{
    public string Color { get; set; } = "#FF4040";
    public double WidthDip { get; set; } = 3;
    public bool Outline { get; set; } = true;
}

public sealed class ArrowSettings
{
    public string Color { get; set; } = "#FF4040";
    public double WidthDip { get; set; } = 3;
    public double HeadDip { get; set; } = 15;
    public bool Outline { get; set; } = true;
}

public sealed class NumberSettings
{
    public double DiameterDip { get; set; } = 36;
    public int Start { get; set; } = 1;
    public string Fill { get; set; } = "#D82830";
    public string Text { get; set; } = "#FFFFFF";
    public bool Outline { get; set; } = true;
}

public sealed class TextSettings
{
    public string Color { get; set; } = "#FF4040";
    public double SizeDip { get; set; } = 26;
    public string Font { get; set; } = "Malgun Gothic";
    public bool Bold { get; set; } = true;
    public bool Outline { get; set; } = true;
    public bool Background { get; set; }
    public string BackColor { get; set; } = "#D9111111";
}

public sealed class OutlineSettings
{
    /// <summary>어두운 터미널과 밝은 관리 화면 모두에서 읽히도록 하는 얇은 대비 외곽선.</summary>
    public string Color { get; set; } = "#FFFFFF";
    public double WidthDip { get; set; } = 1.5;
}

public sealed class MaskSettings
{
    public string RedactColor { get; set; } = "#111111";
    public double MosaicBlockDip { get; set; } = 12;
}

public sealed class FocusSettings
{
    public double ShadeOpacity { get; set; } = 0.62;
    public double LineHeightDip { get; set; } = 30;
}

public sealed class ZoomSettings
{
    public double Step { get; set; } = 1.2;
    public double Max { get; set; } = 8;
}

public sealed class LiveSettings
{
    public string LaserColor { get; set; } = "#FF3030";
    public double LaserSizeDip { get; set; } = 18;
    public double FadeSeconds { get; set; } = 2.5;
    public bool ClickHighlight { get; set; }
    public string ClickColor { get; set; } = "#FFB020";
}

public sealed class GlobalHotkeys
{
    public string? Freeze { get; set; } = "Ctrl+Shift+F2";
    public string? Region { get; set; }
    public string? Live { get; set; }
    public string? Recall { get; set; }
}

public sealed class HotkeySettings
{
    public GlobalHotkeys Global { get; set; } = new();
    /// <summary>판서 화면 내부 키. 값이 null 이면 해제.</summary>
    public Dictionary<string, string?> Annotation { get; set; } = new(HotkeyActions.DefaultAnnotation);
}

public sealed class RecallSettings
{
    public bool Enabled { get; set; } = true;
    public int MaxScenes { get; set; } = 12;
    public int CacheMiB { get; set; } = 128;
    public bool ClearOnExit { get; set; } = true;
}

public sealed class SaveSettings
{
    public bool AutoSave { get; set; }
    /// <summary>null 이면 사진\HackNyang SCC</summary>
    public string? Folder { get; set; }
    public string Pattern { get; set; } = FileNaming.DefaultPattern;
    public string Format { get; set; } = "png";
}

public sealed class SessionSettings
{
    private sealed class WidthConverter : JsonConverter<int>
    {
        public override int Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int width)) return width;
            if (reader.TokenType == JsonTokenType.String && int.TryParse(reader.GetString(), out width)) return width;
            reader.Skip();
            return 104;
        }

        public override void Write(Utf8JsonWriter writer, int value, JsonSerializerOptions options) => writer.WriteNumberValue(value);
    }

    [JsonConverter(typeof(WidthConverter))]
    public int ThumbnailWidth { get; set; } = 104;
    public bool RecordOnFirstStroke { get; set; } = true;
    public bool StartOnLaunch { get; set; }
    /// <summary>null 이면 문서\HackNyang SCC\Projects</summary>
    public string? ProjectsFolder { get; set; }
}

/// <summary>판서 화면 내부 동작 목록과 기본 키.</summary>
public static class HotkeyActions
{
    internal static readonly string[] Lesson = ["lesson", "peek", "hideInk", "baseline", "compareNow", "board", "paper", "collect", "duplicate", "unprotect"];
    public static readonly IReadOnlyDictionary<string, string?> DefaultAnnotation = new Dictionary<string, string?>
    {
        ["exit"] = "Escape",
        ["copy"] = "Ctrl+C",
        ["save"] = "Ctrl+S",
        ["undo"] = "Ctrl+Z",
        ["redo"] = "Ctrl+Y",
        ["previous"] = "Left",
        ["next"] = "Right",
        ["toolbar"] = "Tab",
        ["select"] = "V",
        ["pen"] = "P",
        ["highlighter"] = "H",
        ["line"] = "L",
        ["arrow"] = "A",
        ["rect"] = "R",
        ["ellipse"] = "E",
        ["number"] = "N",
        ["text"] = "T",
        ["eraser"] = "X",
        ["redact"] = "B",
        ["mosaic"] = "M",
        ["crop"] = "C",
        ["spotlight"] = "F",
        ["focusline"] = "G",
        ["regionCopy"] = "Q",
        ["sizeDown"] = "[",
        ["sizeUp"] = "]",
        ["delete"] = "Delete",
        ["clearAll"] = "Ctrl+Delete",
        ["zoomReset"] = "Ctrl+0",
        ["numberReset"] = "Ctrl+N",
        ["keep"] = "Ctrl+K",
        ["recallStrip"] = "Ctrl+R",
        ["color1"] = "1",
        ["color2"] = "2",
        ["color3"] = "3",
        ["color4"] = "4",
        ["color5"] = "5",
        ["color6"] = "6",
        ["lesson"] = "F1",
        ["peek"] = "F3",
        ["hideInk"] = "Shift+F3",
        ["baseline"] = "Ctrl+F4",
        ["compareNow"] = "F4",
        ["board"] = "F6",
        ["paper"] = "Shift+F6",
        ["collect"] = "Ctrl+Enter",
        ["duplicate"] = "Ctrl+Shift+Enter",
        ["unprotect"] = null,
    };

    public static readonly IReadOnlyDictionary<string, string> Labels = new Dictionary<string, string>
    {
        ["exit"] = "판서 종료(원래 화면으로)",
        ["copy"] = "판서 포함 복사",
        ["save"] = "PNG 빠른 저장",
        ["undo"] = "실행 취소",
        ["redo"] = "다시 실행",
        ["previous"] = "이전 장면",
        ["next"] = "다음 장면",
        ["toolbar"] = "도구 모음 열기/닫기",
        ["select"] = "선택·이동",
        ["pen"] = "펜",
        ["highlighter"] = "형광펜",
        ["line"] = "직선",
        ["arrow"] = "화살표",
        ["rect"] = "사각형",
        ["ellipse"] = "타원",
        ["number"] = "자동 번호",
        ["text"] = "텍스트",
        ["eraser"] = "지우개",
        ["redact"] = "불투명 가리기",
        ["mosaic"] = "모자이크",
        ["crop"] = "자르기",
        ["spotlight"] = "스포트라이트",
        ["focusline"] = "한 줄 강조",
        ["regionCopy"] = "선택 영역 복사",
        ["sizeDown"] = "지우개·펜 크기 줄이기",
        ["sizeUp"] = "지우개·펜 크기 키우기",
        ["delete"] = "선택 객체 삭제",
        ["clearAll"] = "설명만 지우기",
        ["lesson"] = "수업 도구",
        ["peek"] = "누르는 동안 설명 숨기기",
        ["hideInk"] = "설명 숨기기 / 다시 표시",
        ["baseline"] = "비교 기준 지정 / 해제",
        ["compareNow"] = "기준과 지금 비교",
        ["board"] = "어두운 칠판 / 복귀",
        ["paper"] = "밝은 칠판 / 복귀",
        ["collect"] = "강의에 담기",
        ["duplicate"] = "별도 장면으로 담기",
        ["unprotect"] = "가리기와 자르기 해제…",
        ["zoomReset"] = "원래 배율",
        ["numberReset"] = "번호 초기화",
        ["keep"] = "이 장면 보관",
        ["recallStrip"] = "최근 장면 목록",
        ["color1"] = "색상 1",
        ["color2"] = "색상 2",
        ["color3"] = "색상 3",
        ["color4"] = "색상 4",
        ["color5"] = "색상 5",
        ["color6"] = "색상 6",
    };
}

public static class ColorUtil
{
    /// <summary>#RRGGBB 또는 #AARRGGBB.</summary>
    public static bool TryParse(string? s, out (byte A, byte R, byte G, byte B) c)
    {
        c = default;
        if (string.IsNullOrWhiteSpace(s) || s[0] != '#') return false;
        var hex = s.Substring(1);
        if (hex.Length != 6 && hex.Length != 8) return false;
        if (!uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) return false;
        if (hex.Length == 6) v |= 0xFF000000;
        c = ((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v);
        return true;
    }

    public static System.Windows.Media.Color ToColor(string? s, System.Windows.Media.Color fallback)
    {
        if (!TryParse(s, out var c)) return fallback;
        return System.Windows.Media.Color.FromArgb(c.A, c.R, c.G, c.B);
    }

    public static System.Windows.Media.Color ToColor(string? s) => ToColor(s, System.Windows.Media.Colors.Red);

    /// <summary>투명도를 뺀 #RRGGBB. 가리기처럼 비치면 안 되는 곳에 쓴다.</summary>
    public static string Opaque(string? s)
    {
        var c = ToColor(s, System.Windows.Media.Colors.Black);
        return $"#{c.R:X2}{c.G:X2}{c.B:X2}";
    }

    public static string ToHex(System.Windows.Media.Color c) =>
        c.A == 255 ? $"#{c.R:X2}{c.G:X2}{c.B:X2}" : $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HackNyang.SCC.Core;

public sealed record ToolbarItem(string Id, bool NewRow = false, bool Hidden = false)
{
    [JsonIgnore]
    public string Label => Id switch
    {
        "recent" => "최근 색상", "picker" => "다른 색 고르기",
        "thin" => "가늘게", "normal" => "보통 굵기", "thick" => "굵게",
        "outline" => "대비 외곽선", "assist" => "도형 보정",
        "original" => "원본 별도 저장", "settings" => "설정", "pin" => "도구 모음 고정",
        _ => HotkeyActions.Labels[Id]
    };
}

internal static class ToolbarLayout
{
    private static readonly string[][] Rows =
    [
        ["select", "pen", "highlighter", "line", "arrow", "rect", "ellipse", "number", "text", "eraser"],
        ["redact", "mosaic", "spotlight", "focusline", "crop", "regionCopy", "undo", "redo", "numberReset", "clearAll"],
        ["color1", "color2", "color3", "color4", "color5", "color6", "recent", "picker"],
        ["thin", "normal", "thick", "outline", "assist", "previous", "recallStrip", "next", "keep", "zoomReset"],
        ["copy", "save", "original", "settings", "pin", "exit"]
    ];

    public static List<ToolbarItem> Defaults() => Rows.SelectMany(row =>
        row.Select((id, index) => new ToolbarItem(id, index == 0 && row != Rows[0])))
        .Concat(HotkeyActions.Lesson.Where(id => id != "peek").Select(id => new ToolbarItem(id, id == "lesson", true))).ToList();

    public static List<ToolbarItem> Normalize(List<ToolbarItem>? items)
    {
        var defaults = Defaults();
        if (items == null) return defaults;
        var missing = defaults.Select(i => i.Id).ToHashSet();
        var result = items.Where(i => i != null && missing.Remove(i.Id)).ToList();
        if (result.All(i => i.Hidden)) return defaults;
        result.AddRange(defaults.Where(i => missing.Contains(i.Id)));
        result[0] = result[0] with { NewRow = false };
        return result;
    }

    public static List<List<string>> VisibleRows(IEnumerable<ToolbarItem> items)
    {
        var rows = new List<List<string>>();
        bool start = true;
        foreach (var item in items)
        {
            start |= item.NewRow;
            if (item.Hidden) continue;
            if (start) rows.Add([]);
            rows[^1].Add(item.Id);
            start = false;
        }
        return rows;
    }
}

// 잘못된 배치 하나 때문에 단축키나 저장 경로까지 초기화하지 않는다.
internal sealed class ToolbarItemsConverter : JsonConverter<List<ToolbarItem>>
{
    public override List<ToolbarItem> Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        using var doc = JsonDocument.ParseValue(ref reader);
        var items = new List<ToolbarItem>();
        if (doc.RootElement.ValueKind == JsonValueKind.Array)
            foreach (var entry in doc.RootElement.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String) continue;
                bool Flag(string name) => entry.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
                items.Add(new(id.GetString()!, Flag("newRow"), Flag("hidden")));
            }
        return ToolbarLayout.Normalize(items);
    }

    public override void Write(Utf8JsonWriter writer, List<ToolbarItem> value, JsonSerializerOptions options)
        => JsonSerializer.Serialize(writer, value, options);
}

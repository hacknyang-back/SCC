using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media.Imaging;
using HackNyang.SCC.Core;

namespace HackNyang.SCC.Annotation;

/// <summary>버전 있는 장면 데이터(판서 객체의 순서·종류·색·두께·점·위치·텍스트·번호·편집 상태).</summary>
public sealed class SceneDocument
{
    public const int CurrentFormat = 1;
    public int FormatVersion { get; set; } = CurrentFormat;
    public string App { get; set; } = "HackNyang SCC " + AppInfo.Version;
    public string Id { get; set; } = "";
    public DateTime CapturedAt { get; set; }
    public string Source { get; set; } = "monitor";
    public int Width { get; set; }
    public int Height { get; set; }
    public int Order { get; set; }
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string Command { get; set; } = "";
    public string Notes { get; set; } = "";
    public bool Excluded { get; set; }
    public bool Kept { get; set; }
    public RectD? Crop { get; set; }
    public int NumberStart { get; set; } = 1;
    public int NumberAfterId { get; set; }
    public List<Annot> Objects { get; set; } = new();
}

public static class SceneSerializer
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        Converters = { new PointsOnOneLine() },
    };

    /// <summary>점은 한 획에 수백 개라 한 줄에 모아 쓴다. 읽는 법은 그대로여서 0.1 버전도 이 파일을 연다.</summary>
    private sealed class PointsOnOneLine : JsonConverter<List<Pt>>
    {
        public override List<Pt>? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => JsonSerializer.Deserialize<Pt[]>(ref reader, options)?.ToList();

        public override void Write(Utf8JsonWriter writer, List<Pt> value, JsonSerializerOptions options)
        {
            using var line = new MemoryStream(value.Count * 48 + 2);
            using (var w = new Utf8JsonWriter(line))
            {
                w.WriteStartArray();
                foreach (var p in value) { w.WriteStartObject(); w.WriteNumber("x", p.X); w.WriteNumber("y", p.Y); w.WriteEndObject(); }
                w.WriteEndArray();
            }
            writer.WriteRawValue(line.GetBuffer().AsSpan(0, (int)line.Length), skipInputValidation: true);
        }
    }

    public static SceneDocument ToDocument(Scene s) => new()
    {
        Id = s.Id, CapturedAt = s.CapturedAt, Source = s.Source, Width = s.PixelWidth, Height = s.PixelHeight,
        Order = s.Order, Title = s.Title, Description = s.Description, Command = s.Command, Notes = s.Notes,
        Excluded = s.Excluded, Kept = s.Kept,
        Crop = s.State.Crop, NumberStart = s.State.NumberStart, NumberAfterId = s.State.NumberAfterId,
        Objects = s.State.Clone().Objects,
    };

    public static string Serialize(Scene s) => JsonSerializer.Serialize(ToDocument(s), Options);

    public static SceneDocument Deserialize(string json)
    {
        var doc = JsonSerializer.Deserialize<SceneDocument>(json, Options) ?? throw new InvalidDataException("장면 데이터가 비어 있습니다.");
        if (doc.FormatVersion > SceneDocument.CurrentFormat)
            throw new InvalidDataException($"더 새 버전 SCC 의 장면 데이터입니다(format {doc.FormatVersion}). 이 버전에서는 열기만 하고 덮어쓰지 않습니다.");
        doc.Objects ??= new List<Annot>();
        doc.Objects.RemoveAll(o => o == null);
        foreach (var t in doc.Objects.OfType<TextAnnot>()) t.Font = FontNames.Clean(t.Font);
        return doc;
    }

    public static Scene FromDocument(SceneDocument d, BitmapSource image, string? folder) =>
        FromDocument(d, new SceneImage(image), Scene.HashPixels(image), folder);

    private static bool IsPlainId(string? id) => !string.IsNullOrEmpty(id) && id.Length <= 64 && id.All(char.IsAsciiLetterOrDigit);

    /// <summary>판서 하나가 망가졌다고 강의 전체를 내보내지 못하는 일이 없게, 그릴 수 없는 값을 그릴 수 있는 값으로 바꾼다.</summary>
    private static List<Annot> Repair(List<Annot> objects)
    {
        foreach (var o in objects)
        {
            if (o is StrokeAnnot s) s.Points ??= new List<Pt>();
            else if (o is TextAnnot t)
            {
                t.Text ??= "";
                if (!(t.FontSize is >= 1 and <= 5000)) t.FontSize = 26;
            }
            else if (o is NumberAnnot n && !(n.Diameter is >= 1 and <= 5000)) n.Diameter = 36;
        }
        return objects;
    }

    private static Scene FromDocument(SceneDocument d, SceneImage pixels, ulong hash, string? folder) => new Scene
    {
        Id = IsPlainId(d.Id) ? d.Id : Guid.NewGuid().ToString("N")[..12], // 폴더 이름에 쓰이므로 경로가 섞인 값은 버린다
        Pixels = pixels, CapturedAt = d.CapturedAt, Source = d.Source, ImageHash = hash,
        Title = d.Title ?? "", Description = d.Description ?? "", Command = d.Command ?? "", Notes = d.Notes ?? "",
        Excluded = d.Excluded, Kept = d.Kept, Order = d.Order, ProjectFolder = folder, EverAnnotated = d.Objects.Count > 0,
        State = new SceneState { Objects = Repair(d.Objects), Crop = d.Crop, NumberStart = d.NumberStart, NumberAfterId = d.NumberAfterId },
    };

    /// <summary>불투명한 그림을 저장한다(투명한 곳은 남기지 않는다).</summary>
    public static void SavePng(BitmapSource bmp, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        SafeFile.Write(path, s => PngWriter.Write(s, bmp, together: true));
    }

    public static BitmapSource LoadPng(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return PixelTools.Decode(fs); // 96 DPI 로 정규화된다(이미지 픽셀 = 렌더 단위).
    }

    /// <summary>개인 프로젝트 장면 폴더: original.png + scene.json.</summary>
    public static void SaveToFolder(Scene s, string folder)
    {
        Directory.CreateDirectory(folder);
        var png = Path.Combine(folder, "original.png");
        bool created = !File.Exists(png);
        if (created) SavePng(s.Image, png);
        s.Pixels.AttachFile(png, created);
        SettingsStore.WriteAtomic(Path.Combine(folder, "scene.json"), Serialize(s));
        s.ProjectFolder = folder;
        s.Dirty = false;
    }

    public static Scene LoadFromFolder(string folder)
    {
        var doc = Deserialize(File.ReadAllText(Path.Combine(folder, "scene.json"), Encoding.UTF8));
        // 픽셀은 볼 때 읽는다. 장면이 많은 강의도 원본을 한꺼번에 메모리에 올리지 않는다.
        var pixels = SceneImage.FromFile(Path.Combine(folder, "original.png"));
        // 보호 좌표를 적용할 수 없는 장면만 건너뛴다. 보호 없는 구판의 크기 교체는 계속 지원한다.
        if ((doc.Crop != null || doc.Objects.Any(o => o.IsMask)) &&
            ((doc.Width > 0 && pixels.Width != doc.Width) || (doc.Height > 0 && pixels.Height != doc.Height)))
            throw new InvalidDataException("원본의 크기와 장면이 일치하지 않습니다.");
        return FromDocument(doc, pixels, 0, folder);
    }
}

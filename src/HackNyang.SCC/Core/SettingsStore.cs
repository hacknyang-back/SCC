using System;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace HackNyang.SCC.Core;

/// <summary>
/// settings.json 의 읽기·쓰기. 임시 파일에 쓴 뒤 교체하고, 손상본과 마이그레이션 전 원본은 이름을 바꿔 보존한다.
/// 보존한 사본은 절대 활성 설정으로 읽지 않는다(이름이 settings.json 이 아니다).
/// </summary>
public sealed class SettingsStore
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DictionaryKeyPolicy = null,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    public string Folder { get; }
    public string FilePath => Path.Combine(Folder, "settings.json");

    public AppSettings Current { get; private set; } = new();

    /// <summary>손상된 파일을 보존하고 기본값으로 시작했을 때 보존 파일 경로.</summary>
    public string? RecoveredCorruptCopy { get; private set; }
    /// <summary>이전 스키마에서 마이그레이션했을 때 원본 사본 경로.</summary>
    public string? MigrationBackup { get; private set; }
    /// <summary>더 새 버전 앱이 쓴 설정이면 덮어쓰지 않는다.</summary>
    public bool ReadOnlyNewerSchema { get; private set; }
    public string? LastSaveError { get; private set; }

    public event Action<AppSettings>? Changed;

    public SettingsStore(string? folder = null)
    {
        Folder = folder ?? AppInfo.DataFolder;
    }

    public AppSettings Load()
    {
        Directory.CreateDirectory(Folder);
        RecoveredCorruptCopy = null; MigrationBackup = null; ReadOnlyNewerSchema = false;
        if (!File.Exists(FilePath))
        {
            Current = new AppSettings().Normalize();
            Save();
            return Current;
        }

        string raw;
        try { raw = File.ReadAllText(FilePath, Encoding.UTF8); }
        catch (Exception ex)
        {
            Log.Error("설정 파일을 읽지 못함", ex);
            Current = new AppSettings().Normalize();
            ReadOnlyNewerSchema = true; // 읽을 수 없는 파일을 덮어쓰지 않는다.
            return Current;
        }

        JsonNode? node;
        int version;
        try
        {
            node = JsonNode.Parse(raw, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (node is not JsonObject top) throw new JsonException("최상위가 객체가 아님");
            version = ReadVersion(top); // 같은 키가 두 번 있으면 여기서 예외가 난다
        }
        catch (Exception ex)
        {
            Log.Warn("설정 JSON 손상: " + ex.Message);
            RecoveredCorruptCopy = PreserveCopy("corrupt");
            Current = new AppSettings().Normalize();
            Save();
            return Current;
        }

        var obj = (JsonObject)node;
        if (version > AppSettings.CurrentSchemaVersion)
        {
            ReadOnlyNewerSchema = true;
            Log.Warn($"설정 스키마 {version} 은 이 버전({AppSettings.CurrentSchemaVersion})보다 새롭다. 덮어쓰지 않음.");
        }
        else if (version < AppSettings.CurrentSchemaVersion) MigrationBackup = PreserveCopy($"v{version}-backup");

        try
        {
            if (version < AppSettings.CurrentSchemaVersion) obj = Migrate(obj, version);
            Current = (obj.Deserialize<AppSettings>(JsonOptions) ?? new AppSettings()).Normalize();
        }
        catch (Exception ex)
        {
            // 형식은 JSON 이지만 값 형식이 맞지 않는 경우 — 원본 보존 후 기본값.
            Log.Warn("설정 값 형식 오류: " + ex.Message);
            RecoveredCorruptCopy ??= PreserveCopy("corrupt");
            Current = new AppSettings().Normalize();
        }
        Current.SchemaVersion = AppSettings.CurrentSchemaVersion;
        if (!ReadOnlyNewerSchema) Save();
        return Current;
    }

    /// <summary>정수가 아닌 버전 표시는 0(표시 없음)으로 본다. 원본은 이전 버전과 같은 방식으로 보존된다.</summary>
    private static int ReadVersion(JsonObject obj) => obj["schemaVersion"] is JsonValue v && v.TryGetValue(out int n) && n >= 0 ? n : 0;

    /// <summary>스키마 이전 버전 → 현재. v0(스키마 표시 없음)은 같은 구조로 본다.</summary>
    internal static JsonObject Migrate(JsonObject obj, int fromVersion)
    {
        if (fromVersion < 1)
        {
            // v0: 초기 시험본은 recall.diskCache 를 가졌다 — 현재 미지원이라 제거.
            if (obj["recall"] is JsonObject r) r.Remove("diskCache");
        }
        obj["schemaVersion"] = AppSettings.CurrentSchemaVersion;
        return obj;
    }

    private string? PreserveCopy(string tag)
    {
        try
        {
            var dest = Path.Combine(Folder, $"settings.{tag}-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            int n = 2;
            while (File.Exists(dest)) dest = Path.Combine(Folder, $"settings.{tag}-{DateTime.Now:yyyyMMdd-HHmmss}-{n++}.json");
            File.Copy(FilePath, dest);
            return dest;
        }
        catch (Exception ex)
        {
            Log.Error("설정 사본 보존 실패", ex);
            return null;
        }
    }

    public bool Save() => Save(Current);

    public bool Save(AppSettings settings)
    {
        LastSaveError = null;
        if (ReadOnlyNewerSchema)
        {
            LastSaveError = "더 새 버전의 SCC가 만든 설정이라 이 버전에서는 저장하지 않습니다.";
            Current = settings;
            Changed?.Invoke(Current);
            return false;
        }
        try
        {
            settings.Normalize();
            settings.SchemaVersion = AppSettings.CurrentSchemaVersion;
            Directory.CreateDirectory(Folder);
            var json = JsonSerializer.Serialize(settings, JsonOptions);
            WriteAtomic(FilePath, json);
            Current = settings;
            Changed?.Invoke(Current);
            return true;
        }
        catch (Exception ex)
        {
            LastSaveError = ex.Message;
            Log.Error("설정 저장 실패", ex);
            return false;
        }
    }

    public static void WriteAtomic(string path, string content)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, content, new UTF8Encoding(false));
        if (File.Exists(path)) File.Replace(tmp, path, null, true);
        else File.Move(tmp, path);
    }

    public static AppSettings Clone(AppSettings s) =>
        JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(s, JsonOptions), JsonOptions)!.Normalize();

    public string Export(string path)
    {
        WriteAtomic(path, JsonSerializer.Serialize(Current, JsonOptions));
        return path;
    }

    /// <summary>가져오기: 파일을 검증·보정해 반환한다(저장은 호출자가 결정).</summary>
    public static AppSettings ReadForImport(string path)
    {
        var node = JsonNode.Parse(File.ReadAllText(path, Encoding.UTF8),
            documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject
            ?? throw new InvalidDataException("설정 파일 형식이 아닙니다.");
        int version = ReadVersion(node);
        if (version > AppSettings.CurrentSchemaVersion) throw new InvalidDataException("더 새 버전의 SCC 설정입니다.");
        if (version < AppSettings.CurrentSchemaVersion) node = Migrate(node, version);
        return (node.Deserialize<AppSettings>(JsonOptions) ?? new AppSettings()).Normalize();
    }
}

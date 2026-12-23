using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace HackNyang.SCC.Core;

/// <summary>저장 파일명 규칙과 충돌 회피. 기존 파일은 절대 덮어쓰지 않는다.</summary>
public static class FileNaming
{
    private static readonly Regex Token = new(@"\{(date|time|seq)(?::([^}]+))?\}", RegexOptions.Compiled);

    /// <summary>
    /// 패턴 예: {date}_{seq:000} → 20261220_001.png. {seq} 는 폴더에서 아직 쓰이지 않은 다음 번호.
    /// 같은 이름이 있으면 _2, _3 … 을 붙인다.
    /// </summary>
    public static string NextPath(string folder, string pattern, string extension, DateTime now)
    {
        extension = extension.StartsWith('.') ? extension : "." + extension;
        bool hasSeq = Expand(pattern, now, 1) != Expand(pattern, now, 2); // 번호가 실제로 바뀔 때만 다음 번호를 찾는다
        if (!hasSeq)
            return Unique(Path.Combine(folder, Sanitize(Expand(pattern, now, 0)) + extension));

        for (int seq = 1; seq < 100000; seq++)
        {
            var candidate = Path.Combine(folder, Sanitize(Expand(pattern, now, seq)) + extension);
            if (!File.Exists(candidate)) return candidate;
        }
        return Unique(Path.Combine(folder, Sanitize(Expand(pattern, now, 0)) + extension));
    }

    public static string Expand(string pattern, DateTime now, int seq) => Token.Replace(pattern, m =>
    {
        var fmt = m.Groups[2].Success ? m.Groups[2].Value : null;
        return m.Groups[1].Value switch
        {
            "date" => Format(now, fmt, "yyyyMMdd"),
            "time" => Format(now, fmt, "HHmmss"),
            "seq" => Format(seq, fmt, "000"),
            _ => m.Value,
        };
    });

    /// <summary>형식을 잘못 적어도 저장은 되어야 한다. 그때는 기본 형식을 쓴다.</summary>
    private static string Format(IFormattable value, string? format, string fallback)
    {
        try { return value.ToString(format ?? fallback, null); }
        catch (FormatException) { return value.ToString(fallback, null); }
    }

    /// <summary>존재하지 않는 경로를 반환한다(name.png → name_2.png …).</summary>
    public static string Unique(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) return path;
        var dir = Path.GetDirectoryName(path) ?? "";
        var name = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        for (int i = 2; ; i++)
        {
            var p = Path.Combine(dir, $"{name}_{i}{ext}");
            if (!File.Exists(p) && !Directory.Exists(p)) return p;
        }
    }

    public static string Sanitize(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (var ch in name) sb.Append(invalid.Contains(ch) ? '_' : ch);
        var s = sb.ToString().Trim().TrimEnd('.');
        return s.Length == 0 ? "capture" : s;
    }
}

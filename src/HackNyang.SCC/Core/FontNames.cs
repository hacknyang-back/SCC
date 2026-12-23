namespace HackNyang.SCC.Core;

/// <summary>파일에서 읽은 글꼴 이름. WPF 는 위치가 적힌 이름도 열어 보므로, 설치된 글꼴의 이름만 받는다.</summary>
public static class FontNames
{
    public static string Clean(string? name, string fallback = "Malgun Gothic") =>
        string.IsNullOrWhiteSpace(name) || name.IndexOfAny(new[] { '\\', '/', ':', '#' }) >= 0 ? fallback : name;
}

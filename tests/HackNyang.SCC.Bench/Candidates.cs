using System.IO;
namespace HackNyang.SCC.Bench;

/// <summary>앱에 넣기 전에 겨뤄 보는 방법들. 진 것도 다시 재 볼 수 있게 남긴다.</summary>
internal static class Candidates
{
    public delegate void Measure(string name, string label, Func<object?>? prepare, Action<object?> run, int inner = 1);
    public static void Run(Measure measure, string temp) { }
}

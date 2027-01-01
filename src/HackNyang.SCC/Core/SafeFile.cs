using System;
using System.IO;
using System.Text;

namespace HackNyang.SCC.Core;

/// <summary>
/// 파일을 통째로 바꿔 쓴다. 새 내용을 옆에 다 쓰고 디스크에 내려간 것을 확인한 다음 이름을 한 번에 바꾼다.
/// 저장 도중에 꺼지거나 실패해도 앞서 저장한 파일이 그대로 남고, 실패는 예외로 알린다.
/// </summary>
internal static class SafeFile
{
    public static void Write(string path, Action<Stream> write)
    {
        var tmp = Path.Combine(Path.GetDirectoryName(path) ?? "", ".scc-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                write(fs);
                fs.Flush(true); // 이름부터 바뀌고 내용은 아직 메모리에만 있는 순간에 전원이 나가면 빈 파일이 남는다
            }
            Swap(tmp, path);
        }
        catch
        {
            try { if (File.Exists(path)) File.Delete(tmp); } catch { } // 앞의 파일이 사라졌다면 방금 쓴 것이 하나뿐인 사본이다
            throw;
        }
    }

    /// <summary>동기화나 백신이 앞의 파일을 읽고 있으면 이름 바꾸기는 거절되지만, 느린 대신 바꿔치기는 된다.</summary>
    private static void Swap(string tmp, string path)
    {
        try { File.Move(tmp, path, true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && File.Exists(path)) { File.Replace(tmp, path, null); }
    }

    public static void WriteText(string path, string content) => Write(path, s => s.Write(new UTF8Encoding(false).GetBytes(content)));
}

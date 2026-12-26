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
        var tmp = path + ".tmp";
        try
        {
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                write(fs);
                fs.Flush(true); // 이름부터 바뀌고 내용은 아직 메모리에만 있는 순간에 전원이 나가면 빈 파일이 남는다
            }
            File.Move(tmp, path, true);
        }
        catch
        {
            try { File.Delete(tmp); } catch { }
            throw;
        }
    }

    public static void WriteText(string path, string content) => Write(path, s => s.Write(new UTF8Encoding(false).GetBytes(content)));
}

using System;
using System.IO;
using System.Text;

namespace HackNyang.SCC.Core;

/// <summary>로컬 진단 로그. 외부로 보내지 않는다. 1MB를 넘으면 한 번 회전한다.</summary>
public static class Log
{
    private static readonly object Gate = new();

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message) => Write("WARN", message);
    public static void Error(string message, Exception? ex = null) =>
        Write("ERROR", ex == null ? message : message + " | " + ex);

    private static void Write(string level, string message)
    {
        try
        {
            lock (Gate)
            {
                var path = AppInfo.LogFile;
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var fi = new FileInfo(path);
                if (fi.Exists && fi.Length > 1024 * 1024)
                {
                    var old = path + ".1";
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(path, old);
                }
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}", Encoding.UTF8);
            }
        }
        catch
        {
            // 로그 실패가 앱을 멈추게 하지 않는다.
        }
    }
}

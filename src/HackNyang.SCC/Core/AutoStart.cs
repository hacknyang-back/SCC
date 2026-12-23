using System;
using System.IO;
using Microsoft.Win32;

namespace HackNyang.SCC.Core;

/// <summary>현재 사용자 시작 프로그램 등록(관리자 권한 불필요).</summary>
public static class AutoStart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    internal static string ValueName => AppInfo.Profile.Length == 0 ? "HackNyang SCC" : "HackNyang SCC " + AppInfo.Profile;

    public static void Set(bool on)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (key == null) return;
            if (on && Environment.ProcessPath is { } exe) key.SetValue(ValueName, Command(exe));
            else key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        catch (Exception ex) { Log.Error("자동 시작 설정 실패", ex); }
    }

    /// <summary>새 버전을 다른 폴더에 풀어 실행하면 자동 시작도 그 실행 파일을 가리키게 고친다.</summary>
    public static void Refresh()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (key?.GetValue(ValueName) is string now && Environment.ProcessPath is { } exe && NeedsUpdate(now, exe, Path.GetTempPath()))
                key.SetValue(ValueName, Command(exe));
        }
        catch (Exception ex) { Log.Error("자동 시작 경로 갱신 실패", ex); }
    }

    /// <summary>ZIP 안에서 바로 실행하면 임시 폴더라 곧 사라진다. 그 경로로는 바꾸지 않는다.</summary>
    internal static bool NeedsUpdate(string registered, string exe, string temp) =>
        !string.Equals(registered, Command(exe), StringComparison.OrdinalIgnoreCase) && !exe.StartsWith(temp, StringComparison.OrdinalIgnoreCase);

    private static string Command(string exe) => $"\"{exe}\"";
}

using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using HackNyang.SCC.Native;

// SCC 가 직접 부르는 DLL 은 모두 Windows 것이다. System32 에서만 찾는다.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace HackNyang.SCC.Core;

/// <summary>
/// Windows 의 파일을 이름만으로 찾지 않게 한다. ZIP 을 다운로드 폴더에 풀어 쓰면 EXE 옆에 다른 곳에서 받은 파일이 함께 놓이는데,
/// .NET 과 Windows 는 기본으로 그 폴더를 System32 보다 먼저 본다.
/// </summary>
internal static class SystemFiles
{
    public static string Explorer { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

    /// <summary>WPF 가 DLL 을 싣기 전에, Main 의 맨 앞에서 한 번 부른다.</summary>
    public static void PreferSystem32()
    {
        NativeMethods.SetDefaultDllDirectories(NativeMethods.LOAD_LIBRARY_SEARCH_SYSTEM32 | NativeMethods.LOAD_LIBRARY_SEARCH_USER_DIRS);
        AppDomain.CurrentDomain.AssemblyLoad += (_, e) => Guard(e.LoadedAssembly);
        foreach (var a in AppDomain.CurrentDomain.GetAssemblies()) Guard(a);
    }

    private static void Guard(Assembly a)
    {
        // CoreLib 은 이 방법을 받지 않고, GdiPlus 는 스스로 같은 것을 등록한다(두 번 등록하면 예외).
        if (a.IsDynamic || a == typeof(object).Assembly || a.GetName().Name == "System.Private.Windows.GdiPlus") return;
        try
        {
            NativeLibrary.SetDllImportResolver(a, (name, asm, _) =>
                NativeLibrary.TryLoad(name, asm, DllImportSearchPath.System32, out var h) ? h : IntPtr.Zero); // 없으면 원래 순서로 찾는다
        }
        catch (InvalidOperationException) { } // 이미 등록된 조립품. 이 때문에 앱이 켜지지 못하면 안 된다
    }
}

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
    public static string Explorer => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

    /// <summary>다른 코드가 DLL 을 찾기 전에, Main 의 맨 앞에서 한 번 부른다.</summary>
    public static void PreferSystem32()
    {
        // 순서가 중요하다. Windows 의 DLL 도 다른 DLL 을 이름만으로 부르므로(예: windows.storage), 찾는 곳부터 바꾸고 부른다.
        NativeMethods.SetDefaultDllDirectories(NativeMethods.LOAD_LIBRARY_SEARCH_SYSTEM32 | NativeMethods.LOAD_LIBRARY_SEARCH_USER_DIRS);
        CoreLibraries.LoadFromSystem32();
        AppDomain.CurrentDomain.AssemblyLoad += (_, e) => Guard(e.LoadedAssembly);
        foreach (var a in AppDomain.CurrentDomain.GetAssemblies()) Guard(a);
    }

    private static void Guard(Assembly a)
    {
        // CoreLib 은 이 방법을 받지 않고, GdiPlus 는 스스로 등록하는 코드가 있어 건드리지 않는다(두 번 등록하면 예외).
        if (a.IsDynamic || a == typeof(object).Assembly || a.GetName().Name == "System.Private.Windows.GdiPlus") return;
        try
        {
            NativeLibrary.SetDllImportResolver(a, (name, asm, _) =>
                NativeLibrary.TryLoad(name, asm, DllImportSearchPath.System32, out var h) ? h : IntPtr.Zero); // 없으면 원래 순서로 찾는다
        }
        catch (InvalidOperationException) { } // 이미 등록된 조립품. 이 때문에 앱이 켜지지 못하면 안 된다
    }

    /// <summary>
    /// .NET 의 CoreLib 이 이름만으로 찾는 Windows DLL. .NET 은 이름으로 한 번 찾은 DLL 을 기억해 두고 모든 조립품에 돌려주므로,
    /// Windows 것을 먼저 기억시키면 CoreLib 도 그것을 쓴다. 불러야 기억하기 때문에, 아무 일도 하지 않는 값으로 한 번씩 부른다.
    /// 기억은 글자까지 같은 이름으로 하므로 CoreLib 이 쓰는 대소문자를 그대로 적는다(SafetyTests 가 빠진 이름이 없는지 본다).
    /// </summary>
    internal static class CoreLibraries
    {
        public static void LoadFromSystem32()
        {
            GetCurrentProcessId();
            RtlNtStatusToDosError(0);
            free(0);
            RegCloseKey(0);
            GetProcessWindowStation();
            CoTaskMemFree(0);
            SysFreeString(0);
            IsUserAnAdmin();
            BCryptGetFipsAlgorithmMode(out _);
            CertFreeCertificateContext(0);
            FreeContextBuffer(0);
            IdnToAscii(0, 0, 0, 0, 0);
        }

        [DllImport("kernel32.dll")] private static extern uint GetCurrentProcessId();
        [DllImport("ntdll.dll")] private static extern uint RtlNtStatusToDosError(uint status);
        [DllImport("ucrtbase.dll")] private static extern void free(nint memory);
        [DllImport("advapi32.dll")] private static extern int RegCloseKey(nint key);
        [DllImport("user32.dll")] private static extern nint GetProcessWindowStation();
        [DllImport("ole32.dll")] private static extern void CoTaskMemFree(nint memory);
        [DllImport("oleaut32.dll")] private static extern void SysFreeString(nint text);
        [DllImport("shell32.dll")] private static extern int IsUserAnAdmin();
        [DllImport("BCrypt.dll")] private static extern int BCryptGetFipsAlgorithmMode(out byte enabled);
        [DllImport("crypt32.dll")] private static extern int CertFreeCertificateContext(nint context);
        [DllImport("secur32.dll")] private static extern int FreeContextBuffer(nint buffer);
        [DllImport("Normaliz.dll")] private static extern int IdnToAscii(uint flags, nint text, int length, nint ascii, int size);
    }
}

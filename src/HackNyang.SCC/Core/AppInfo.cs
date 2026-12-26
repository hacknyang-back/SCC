using System;
using System.IO;
using System.Linq;
using System.Reflection;

namespace HackNyang.SCC.Core;

/// <summary>앱 이름, 빌드 식별자, 사용자 데이터 위치.</summary>
public static class AppInfo
{
    public const string ProductName = "HackNyang SCC";
    public const string ProductLongName = "HackNyang SCC — Screen Capture Center";
    public const string MascotName = "Snap(스냅)";

    public static string Version { get; } =
        typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? "0.0.0-dev";

    public static string FileVersion { get; } =
        typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version ?? "0.0.0.0";

    /// <summary>개발·시험용 프로필 이름(환경 변수 SCC_PROFILE). 비어 있으면 일반 사용. 설정 폴더와 단일 실행 잠금을 분리해 쓰는 중인 앱을 건드리지 않는다.</summary>
    public static string Profile { get; } = new string((Environment.GetEnvironmentVariable("SCC_PROFILE") ?? "").Where(char.IsLetterOrDigit).ToArray());

    /// <summary>%LOCALAPPDATA%\HackNyang\SCC — 사용자 설정의 유일한 위치. 시험과 재기는 켜질 때 임시 폴더로 바꾼다(쓰는 중인 SCC 의 기록에 섞이지 않게).</summary>
    public static string DataFolder { get; internal set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HackNyang", Profile.Length == 0 ? "SCC" : "SCC-" + Profile);

    public static string DefaultPicturesFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "HackNyang SCC");

    public static string DefaultProjectsFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "HackNyang SCC", "Projects");

    public static string DefaultExportsFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "HackNyang SCC", "Exports");

    public static string LogFile => Path.Combine(DataFolder, "logs", "scc.log");
}

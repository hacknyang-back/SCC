using System;
using System.IO;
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

    /// <summary>%LOCALAPPDATA%\HackNyang\SCC — 사용자 설정의 유일한 위치.</summary>
    public static string DataFolder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HackNyang", "SCC");

    public static string DefaultPicturesFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "HackNyang SCC");

    public static string DefaultProjectsFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "HackNyang SCC", "Projects");

    public static string DefaultExportsFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "HackNyang SCC", "Exports");

    public static string LogFile => Path.Combine(DataFolder, "logs", "scc.log");
}

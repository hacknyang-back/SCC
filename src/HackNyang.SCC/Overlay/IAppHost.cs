using System;
using System.Windows.Media.Imaging;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Core;
using HackNyang.SCC.Native;

namespace HackNyang.SCC.Overlay;

/// <summary>판서 화면이 앱 기능(설정·Recall·세션·출력)에 접근하는 통로.</summary>
public interface IAppHost
{
    SettingsStore Store { get; }
    AppSettings Settings { get; }
    RecallStore Recall { get; }
    bool SessionActive { get; }
    string Collect(Scene scene, bool separate);

    /// <summary>장면에 판서가 생기거나 바뀌었다(세션 기록·Recall 대상).</summary>
    void OnSceneChanged(Scene scene);
    /// <summary>장면을 떠나거나 판서 화면을 닫는다.</summary>
    void OnSceneLeft(Scene scene);

    bool CopyImage(BitmapSource bmp, out string? error);
    string? SaveImage(BitmapSource bmp, bool original, out string? error);
    void RememberRecentColor(string hex);

    void OpenSettings(string? page = null);
    void OpenCompare(Scene left, Scene right, MonitorInfo monitor, IntPtr returnTo);
    void AnnotateCapture(BitmapSource image, MonitorInfo monitor, IntPtr returnTo, string source);
}

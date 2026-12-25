using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows;
using HackNyang.SCC.Core;
using HackNyang.SCC.Theme;

namespace HackNyang.SCC;

public static class Program
{
    private static readonly string MutexName = "HackNyang.SCC.SingleInstance" + AppInfo.Profile;
    private static readonly string SignalPrefix = "HackNyang.SCC." + AppInfo.Profile + "Signal.";

    /// <summary>
    /// 명령줄 동작. 바로가기나 다른 프로그램에서 "HackNyang.SCC.exe --settings"처럼 부를 수 있다.
    /// 이미 실행 중이면 실행 중인 앱에 신호만 보내고 끝난다. 인자 없이 다시 실행하면 정지 판서를 연다.
    /// </summary>
    internal static readonly Dictionary<string, Action<AppController>> Commands = new()
    {
        ["freeze"] = c => c.Freeze(),
        ["region"] = c => c.Region(),
        ["window"] = c => c.WindowCapture(),
        ["virtual"] = c => c.VirtualCapture(),
        ["recall"] = c => c.OpenRecall(),
        ["live"] = c => c.ToggleLive(),
        ["settings"] = c => c.OpenSettings(),
        ["sessions"] = c => c.OpenSessionManager(),
        ["welcome"] = c => c.ShowWelcome(),
        ["finish"] = c => c.FinishFreeze(),
        ["exit"] = c => c.Exit(),
    };

    public static int Run(string[] args)
    {
        if (args.Length == 2 && args[0] == "--export-icon")
        {
            IconExport.Write(args[1]);
            return 0;
        }

        if (args.Length == 2 && args[0] == "--export-art")
        {
            IconExport.WriteArt(args[1]);
            return 0;
        }

        string? command = null;
        if (args.Length > 0)
        {
            var name = args[0].TrimStart('-', '/').ToLowerInvariant();
            if (Commands.ContainsKey(name)) command = name;
        }

        // 단일 인스턴스: 두 번째 실행은 기존 앱에 신호만 보내고 끝난다.
        using var mutex = new Mutex(true, MutexName, out bool first);
        if (!first)
        {
            try
            {
                using var ev = EventWaitHandle.OpenExisting(SignalPrefix + (command ?? "freeze"));
                ev.Set();
            }
            catch { }
            return 0;
        }
        if (command == "exit") return 0;

        var names = Commands.Keys.ToArray();
        var signals = names.Select(n => new EventWaitHandle(false, EventResetMode.AutoReset, SignalPrefix + n)).ToArray();

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        ThemeManager.Load(app);
        app.DispatcherUnhandledException += (_, e) =>
        {
            Log.Error("처리되지 않은 오류", e.Exception);
            e.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("치명적 오류", e.ExceptionObject as Exception);

        var controller = new AppController(app);
        app.Startup += (_, _) =>
        {
            try { controller.Start(); }
            catch (Exception ex)
            {
                // 아이콘도 창도 없이 남으면 다시 실행해도 아무 일이 일어나지 않는다. 이유를 알리고 끝낸다.
                Log.Error("시작 실패", ex);
                MessageBox.Show($"SCC를 시작하지 못했습니다.\n\n{ex.Message}\n\n기록: {AppInfo.LogFile}", AppInfo.ProductName, MessageBoxButton.OK, MessageBoxImage.Error);
                app.Shutdown(1);
                return;
            }
            if (command != null) controller.Dispatch(() => Commands[command](controller));
            var t = new Thread(() =>
            {
                while (true)
                {
                    int i = WaitHandle.WaitAny(signals);
                    var run = Commands[names[i]];
                    controller.Dispatch(() => run(controller));
                }
            }) { IsBackground = true, Name = "SCC.Signal" };
            t.Start();
        };
        app.SessionEnding += (_, _) =>
        {
            // 강의 세션을 끝내지 않고 Windows 를 꺼도 판서와 종료 시각을 남긴다.
            controller.ShuttingDown = true;
            try { controller.SaveOpenWork(); }
            catch (Exception ex) { Log.Error("로그오프 저장 실패", ex); }
        };
        app.Exit += (_, _) => controller.Dispose();
        int code = app.Run();
        foreach (var s in signals) s.Dispose();
        return code;
    }
}

/// <summary>
/// .NET 은 메서드에 들어갈 때 그 안에서 쓰는 클래스의 static 값을 먼저 채운다. 그 일이 DLL 을 찾기도 하므로,
/// Main 에는 다른 것을 두지 않고 System32 를 먼저 보게 한 다음에 앱으로 들어간다.
/// </summary>
internal static class EntryPoint
{
    [STAThread]
    public static int Main(string[] args)
    {
        SystemFiles.PreferSystem32();
        return Start(args);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Start(string[] args) => Program.Run(args);
}

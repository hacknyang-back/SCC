using System;
using System.Collections.Generic;
using System.Linq;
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

    [STAThread]
    public static int Main(string[] args)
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
            controller.Start();
            if (command != null)
                app.Dispatcher.BeginInvoke(new Action(() => Commands[command](controller)));
            var t = new Thread(() =>
            {
                while (true)
                {
                    int i = WaitHandle.WaitAny(signals);
                    var run = Commands[names[i]];
                    app.Dispatcher.BeginInvoke(new Action(() => run(controller)));
                }
            }) { IsBackground = true, Name = "SCC.Signal" };
            t.Start();
        };
        app.Exit += (_, _) => controller.Dispose();
        int code = app.Run();
        foreach (var s in signals) s.Dispose();
        return code;
    }
}

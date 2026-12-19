using System;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using HackNyang.SCC.Core;
using HackNyang.SCC.Theme;

namespace HackNyang.SCC;

public static class Program
{
    private const string MutexName = "HackNyang.SCC.SingleInstance";
    private const string SignalName = "HackNyang.SCC.ActivateSignal";

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--export-icon")
        {
            IconExport.Write(args[1]);
            return 0;
        }

        // 단일 인스턴스: 두 번째 실행은 기존 앱에 정지 판서 신호만 보내고 끝낸다.
        using var mutex = new Mutex(true, MutexName, out bool first);
        if (!first)
        {
            try
            {
                using var ev = EventWaitHandle.OpenExisting(SignalName);
                ev.Set();
            }
            catch { }
            return 0;
        }
        using var signal = new EventWaitHandle(false, EventResetMode.AutoReset, SignalName);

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
            var t = new Thread(() =>
            {
                while (signal.WaitOne())
                    app.Dispatcher.BeginInvoke(new Action(controller.Freeze));
            }) { IsBackground = true, Name = "SCC.Signal" };
            t.Start();
        };
        app.Exit += (_, _) => controller.Dispose();
        return app.Run();
    }
}

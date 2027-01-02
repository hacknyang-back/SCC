using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Capture;
using HackNyang.SCC.Core;
using HackNyang.SCC.Native;
using HackNyang.SCC.Overlay;
using HackNyang.SCC.Theme;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace HackNyang.SCC.GuiTests;

internal static class ProfileSetup
{
    /// <summary>AppInfo 가 읽히기 전에 시험용 프로필로 바꾼다. 쓰는 중인 설정을 건드리지 않는다.</summary>
    [ModuleInitializer]
    internal static void Init() => Environment.SetEnvironmentVariable("SCC_PROFILE", "GuiTest");
}

[CollectionDefinition("gui")]
public class GuiCollection : ICollectionFixture<AppFixture> { }

/// <summary>실제 AppController 를 한 번 띄워 두고, 뒤에 단색 "강의 화면" 창을 깐다.</summary>
public sealed class AppFixture : IDisposable
{
    public static readonly Color Backdrop = Color.FromRgb(20, 90, 60);
    public AppController App = null!;
    public Window Target = null!;
    public readonly List<Exception> Errors = new();
    public readonly string Root = Path.Combine(Path.GetTempPath(), "scc-gui-" + Guid.NewGuid().ToString("N")[..8]);
    private Application _wpf = null!;

    public AppFixture()
    {
        if (Directory.Exists(AppInfo.DataFolder)) Directory.Delete(AppInfo.DataFolder, true);
        var store = new SettingsStore();
        store.Load();
        store.Current.General.FirstRunDone = true;
        store.Current.Save.Folder = Path.Combine(Root, "pics");
        store.Current.Session.ProjectsFolder = Path.Combine(Root, "projects");
        store.Save();

        var ready = new ManualResetEventSlim();
        var t = new Thread(() =>
        {
            _wpf = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            ThemeManager.Load(_wpf);
            _wpf.DispatcherUnhandledException += (_, e) => { lock (Errors) Errors.Add(e.Exception); e.Handled = true; };
            _wpf.Startup += (_, _) =>
            {
                Target = new Window { Title = "강의 화면", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, WindowState = WindowState.Maximized, Background = new SolidColorBrush(Backdrop) };
                Target.Show();
                App = new AppController(_wpf);
                App.Start();
                ready.Set();
            };
            _wpf.Run();
        }) { IsBackground = true };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        Assert.True(ready.Wait(30000), "앱이 시작되지 않음");
        Thread.Sleep(500);
    }

    public T Ui<T>(Func<T> f) => _wpf.Dispatcher.Invoke(f);
    public void Ui(Action f) => _wpf.Dispatcher.Invoke(f);

    public FreezeWindow? Freeze => Ui(() => Field<FreezeWindow>(App, "_freeze"));
    public static T? Field<T>(object o, string name) where T : class =>
        o.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(o) as T;
    public static object? Value(object o, string name) =>
        o.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(o);
    public static void Call(object o, string name, params object?[] args) =>
        o.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!.Invoke(o, args);

    public static bool Wait(Func<bool> cond, int ms = 6000)
    {
        for (int i = 0; i < ms / 50; i++) { if (cond()) return true; Thread.Sleep(50); }
        return cond();
    }

    /// <summary>시험 사이에 남은 창과 상태를 치우고 강의 화면을 앞에 둔다.</summary>
    public void Reset()
    {
        Input.Up();
        Ui(() =>
        {
            Field<FreezeWindow>(App, "_freeze")?.Finish();
            if (App.LiveActive) App.ToggleLive();
            App.EndSession();
            foreach (Window w in _wpf.Windows) if (w != Target && w.IsVisible && w.Title.Length > 0) w.Close();
            App.Recall.Clear();
        });
        Thread.Sleep(150);
        FocusTarget();
        lock (Errors) Errors.Clear();
        _logLines = LogLines().Length;
    }

    private int _logLines;
    public static string[] LogLines()
    {
        if (!File.Exists(AppInfo.LogFile)) return Array.Empty<string>();
        using var r = new StreamReader(new FileStream(AppInfo.LogFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        return r.ReadToEnd().Split('\n');
    }

    public void FocusTarget()
    {
        Ui(() => { NativeMethods.ForceForeground(TargetHandle); Target.Activate(); });
        Wait(() => NativeMethods.GetForegroundWindow() == Ui(() => TargetHandle), 1500);
    }

    public IntPtr TargetHandle => new WindowInteropHelper(Target).Handle;

    public FreezeWindow OpenFreeze(Action? how = null)
    {
        Input.Move(400, 400);
        Ui(how ?? App.Freeze);
        Assert.True(Wait(() => Freeze is { } f && Ui(() => f.IsLoaded)), "정지 화면이 뜨지 않음");
        Thread.Sleep(400);
        return Freeze!;
    }

    /// <summary>처리되지 않은 오류뿐 아니라, 앱이 잡아서 기록만 한 오류도 없어야 한다.</summary>
    public void AssertNoErrors()
    {
        lock (Errors) Assert.True(Errors.Count == 0, string.Join("\n", Errors));
        var logged = LogLines().Skip(Math.Max(0, _logLines - 1)).Where(l => l.Contains("[ERROR]")).ToList();
        Assert.True(logged.Count == 0, string.Join("\n", logged));
    }

    public void Post(Action a) => _wpf.Dispatcher.BeginInvoke(a);

    /// <summary>눈으로 볼 화면 그림. SCC_SHOTS 폴더가 있을 때만 남긴다.</summary>
    public void Shot(string name)
    {
        var dir = Environment.GetEnvironmentVariable("SCC_SHOTS");
        if (string.IsNullOrEmpty(dir)) return;
        Ui(() => SceneSerializer.SavePng(ScreenCapturer.CaptureVirtualScreen().Image, Path.Combine(dir, name + ".png")));
    }

    public void Dispose()
    {
        try { Ui(() => App.Exit()); } catch { }
        try { Directory.Delete(Root, true); } catch { }
    }
}

internal static class Input
{
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, int data, IntPtr extra);
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, IntPtr extra);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string? title);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);

    public static void Move(int x, int y) { SetCursorPos(x, y); mouse_event(1, 0, 0, 0, IntPtr.Zero); Thread.Sleep(30); }
    public static void Down() { mouse_event(2, 0, 0, 0, IntPtr.Zero); Thread.Sleep(40); }
    public static void Up() { mouse_event(4, 0, 0, 0, IntPtr.Zero); Thread.Sleep(60); }
    public static void Click(int x, int y) { Move(x, y); Down(); Up(); }
    public static void RightClick(int x, int y) { Move(x, y); mouse_event(8, 0, 0, 0, IntPtr.Zero); Thread.Sleep(40); mouse_event(16, 0, 0, 0, IntPtr.Zero); Thread.Sleep(250); }
    public static void Wheel(int delta) { mouse_event(0x800, 0, 0, delta, IntPtr.Zero); Thread.Sleep(80); }

    public static void Drag(int x0, int y0, int x1, int y1)
    {
        Move(x0, y0); Down();
        for (int i = 1; i <= 8; i++) Move(x0 + (x1 - x0) * i / 8, y0 + (y1 - y0) * i / 8);
        Up();
    }

    public const byte Ctrl = 0x11, Shift = 0x10, Alt = 0x12, Esc = 0x1B, Enter = 0x0D, DownKey = 0x28;

    /// <summary>앞의 키들을 누른 채 마지막 키를 친다.</summary>
    public static void ShiftDownClick()
    {
        keybd_event(0x10, 0, 0, IntPtr.Zero);
        try { Down(); } finally { keybd_event(0x10, 0, 2, IntPtr.Zero); }
    }
    public static void Hold(byte key) => keybd_event(key, 0, 0, IntPtr.Zero);
    public static void Release(byte key) => keybd_event(key, 0, 2, IntPtr.Zero);

    public static void Keys(params byte[] vk)
    {
        foreach (var k in vk) { keybd_event(k, 0, 0, IntPtr.Zero); Thread.Sleep(20); }
        foreach (var k in vk.Reverse()) { keybd_event(k, 0, 2, IntPtr.Zero); Thread.Sleep(20); }
        Thread.Sleep(120);
    }
}

internal static class Px
{
    public static Color At(BitmapSource bmp, int x, int y)
    {
        var c = new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0);
        var b = new byte[4];
        c.CopyPixels(new Int32Rect(x, y, 1, 1), b, 4, 0);
        return Color.FromArgb(b[3], b[2], b[1], b[0]);
    }

    public static bool Near(Color a, Color b, int tol = 6) => Math.Abs(a.R - b.R) <= tol && Math.Abs(a.G - b.G) <= tol && Math.Abs(a.B - b.B) <= tol;
}

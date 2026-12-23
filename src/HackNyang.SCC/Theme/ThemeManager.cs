using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace HackNyang.SCC.Theme;

/// <summary>설정·관리 창의 밝은/어두운 테마.</summary>
public static class ThemeManager
{
    public static bool IsDark { get; private set; }

    public static void Load(Application app)
    {
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/HackNyang.SCC;component/Theme/Styles.xaml", UriKind.Absolute),
        });
    }

    public static void Apply(Application app, string theme)
    {
        IsDark = theme switch
        {
            "dark" => true,
            "light" => false,
            _ => SystemPrefersDark(),
        };
        void Set(string key, string hex) => app.Resources[key] = Freeze(new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)));
        if (IsDark)
        {
            Set("Scc.Bg", "#15171C"); Set("Scc.Side", "#111317"); Set("Scc.Surface", "#20232A"); Set("Scc.Surface2", "#272B33");
            Set("Scc.Border", "#323742"); Set("Scc.Hover", "#2A2E37"); Set("Scc.Text", "#ECEEF2"); Set("Scc.SubText", "#9BA1AC");
            Set("Scc.Accent", "#FF7A4D"); Set("Scc.AccentSoft", "#33FF7A4D"); Set("Scc.Track", "#3A3F4A"); Set("Scc.Danger", "#FF6B6B");
            Set("Scc.Warn", "#FFC048"); Set("Scc.Ok", "#4CD08A"); Set("Scc.Canvas", "#0C0D10");
        }
        else
        {
            Set("Scc.Bg", "#F6F6F8"); Set("Scc.Side", "#EEEFF2"); Set("Scc.Surface", "#FFFFFF"); Set("Scc.Surface2", "#F9F9FB");
            Set("Scc.Border", "#E1E3E8"); Set("Scc.Hover", "#ECEDF1"); Set("Scc.Text", "#17191E"); Set("Scc.SubText", "#5F6571");
            Set("Scc.Accent", "#EC5A2E"); Set("Scc.AccentSoft", "#1FEC5A2E"); Set("Scc.Track", "#D5D8DE"); Set("Scc.Danger", "#D93636");
            Set("Scc.Warn", "#B7791F"); Set("Scc.Ok", "#1E9E5A"); Set("Scc.Canvas", "#2A2D33");
        }
    }

    private static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }

    public static bool SystemPrefersDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return false; }
    }

    /// <summary>창 제목 표시줄을 테마에 맞춘다.</summary>
    public static void StyleWindow(Window w)
    {
        if (w.Style == null && Application.Current.TryFindResource("Scc.Window") is Style s) w.Style = s;
        w.SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(w).Handle;
            Native.NativeMethods.UseDarkTitleBar(hwnd, IsDark);
            FitToScreen(w, hwnd);
        };
    }

    /// <summary>빔프로젝터(1024×768)나 배율이 큰 화면에서 제목 표시줄과 아래 단추가 화면 밖으로 나가지 않게 창을 줄인다.</summary>
    private static void FitToScreen(Window w, IntPtr hwnd)
    {
        const double frame = 7; // Windows 창 테두리의 보이지 않는 여백
        if (Native.Monitors.FromHandle(Native.NativeMethods.MonitorFromWindow(hwnd, Native.NativeMethods.MONITOR_DEFAULTTONEAREST)) is not { } m) return;
        double s = VisualTreeHelper.GetDpi(w).PixelsPerDip;
        double maxW = m.WorkArea.Width / s + frame * 2, maxH = m.WorkArea.Height / s + frame;
        bool wide = w.Width > maxW, tall = w.Height > maxH;
        if (!wide && !tall) return;
        w.MinWidth = Math.Min(w.MinWidth, maxW); w.MinHeight = Math.Min(w.MinHeight, maxH);
        if (wide) { w.Width = maxW; w.Left = m.WorkArea.X / s - frame; }
        if (tall) { w.Height = maxH; w.Top = m.WorkArea.Y / s; }
    }
}

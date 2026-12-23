using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using static HackNyang.SCC.Native.NativeMethods;

namespace HackNyang.SCC.Native;

/// <summary>모니터 한 대. 좌표는 물리 픽셀(가상 화면 기준, 음수 가능).</summary>
public sealed record MonitorInfo(IntPtr Handle, Int32Rect Bounds, Int32Rect WorkArea, string Device, bool IsPrimary, double DpiScale)
{
    public string Label => $"{(IsPrimary ? "주 모니터" : "모니터")} {Bounds.Width}×{Bounds.Height} ({DpiScale * 100:0}%)";
}

public static class Monitors
{
    public static List<MonitorInfo> All()
    {
        var list = new List<MonitorInfo>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr hdc, ref RECT r, IntPtr d) =>
        {
            var m = FromHandle(h);
            if (m != null) list.Add(m);
            return true;
        }, IntPtr.Zero);
        return list.OrderBy(m => m.Bounds.X).ThenBy(m => m.Bounds.Y).ToList();
    }

    public static MonitorInfo? FromHandle(IntPtr h)
    {
        var info = new MONITORINFOEX { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFOEX>() };
        if (!GetMonitorInfo(h, ref info)) return null;
        double scale = 1.0;
        if (GetDpiForMonitor(h, 0, out var dx, out _) == 0 && dx > 0) scale = dx / 96.0;
        return new MonitorInfo(h,
            new Int32Rect(info.rcMonitor.Left, info.rcMonitor.Top, info.rcMonitor.Width, info.rcMonitor.Height),
            new Int32Rect(info.rcWork.Left, info.rcWork.Top, info.rcWork.Width, info.rcWork.Height),
            info.szDevice, (info.dwFlags & MONITORINFOF_PRIMARY) != 0, scale);
    }

    /// <summary>마우스가 있는 모니터.</summary>
    public static MonitorInfo AtCursor()
    {
        GetCursorPos(out var p);
        var h = MonitorFromPoint(p, MONITOR_DEFAULTTONEAREST);
        return FromHandle(h) ?? All().First();
    }

    /// <summary>같은 자리·크기의 모니터가 지금도 있는가.</summary>
    public static bool Exists(Int32Rect bounds) => All().Any(m => m.Bounds.Equals(bounds));

    /// <summary>모든 모니터를 덮는 가상 화면(물리 픽셀).</summary>
    public static Int32Rect VirtualScreen()
    {
        var all = All();
        int l = all.Min(m => m.Bounds.X), t = all.Min(m => m.Bounds.Y);
        int r = all.Max(m => m.Bounds.X + m.Bounds.Width), b = all.Max(m => m.Bounds.Y + m.Bounds.Height);
        return new Int32Rect(l, t, r - l, b - t);
    }
}

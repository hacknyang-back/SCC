using System;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HackNyang.SCC.Native;
using static HackNyang.SCC.Native.NativeMethods;

namespace HackNyang.SCC.UI;

/// <summary>Shell_NotifyIcon 트레이 아이콘(WinForms 의존 없음). 탐색기 재시작 시 다시 등록한다.</summary>
public sealed class TrayIcon : IDisposable
{
    private const uint CallbackMsg = 0x8000 + 77;
    private const uint WM_LBUTTONUP = 0x0202, WM_RBUTTONUP = 0x0205, WM_CONTEXTMENU = 0x007B, NIN_SELECT = 0x0400, NIN_KEYSELECT = 0x0401;
    private readonly HwndSource _source;
    private readonly uint _taskbarCreated;
    private IntPtr _icon;
    private string _tip;
    private bool _added;

    public event Action? LeftClick;
    public event Action? RightClick;

    public IntPtr Handle => _source.Handle;

    public TrayIcon(BitmapSource image, string tip)
    {
        _tip = tip;
        _source = new HwndSource(new HwndSourceParameters("HackNyang.SCC.Tray") { WindowStyle = 0, Width = 0, Height = 0 });
        _source.AddHook(WndProc);
        _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        _icon = CreateHIcon(image);
        Add();
    }

    private NOTIFYICONDATA Data(uint flags) => new()
    {
        cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
        hWnd = _source.Handle,
        uID = 1,
        uFlags = flags,
        uCallbackMessage = CallbackMsg,
        hIcon = _icon,
        szTip = _tip,
        szInfo = "",
        szInfoTitle = "",
    };

    private void Add()
    {
        var d = Data(NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP);
        _added = Shell_NotifyIcon(NIM_ADD, ref d);
        d.uVersion = 4;
        Shell_NotifyIcon(NIM_SETVERSION, ref d);
    }

    public void SetTip(string tip)
    {
        _tip = tip.Length > 120 ? tip[..120] : tip;
        var d = Data(NIF_TIP | NIF_SHOWTIP);
        Shell_NotifyIcon(NIM_MODIFY, ref d);
    }

    public void Balloon(string title, string text, bool warning = false)
    {
        var d = Data(NIF_INFO);
        d.szInfoTitle = title.Length > 60 ? title[..60] : title;
        d.szInfo = text.Length > 250 ? text[..250] : text;
        d.dwInfoFlags = (warning ? NIIF_WARNING : NIIF_INFO) | NIIF_NOSOUND;
        Shell_NotifyIcon(NIM_MODIFY, ref d);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == CallbackMsg)
        {
            uint ev = (uint)(lParam.ToInt64() & 0xFFFF);
            switch (ev)
            {
                case WM_LBUTTONUP: case NIN_SELECT: case NIN_KEYSELECT: LeftClick?.Invoke(); break;
                case WM_RBUTTONUP: case WM_CONTEXTMENU: RightClick?.Invoke(); break;
            }
            handled = true;
        }
        else if (msg == _taskbarCreated)
        {
            Add();
        }
        return IntPtr.Zero;
    }

    /// <summary>BGRA 비트맵으로 HICON 을 만든다.</summary>
    public static IntPtr CreateHIcon(BitmapSource src)
    {
        var bmp = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
        int w = bmp.PixelWidth, h = bmp.PixelHeight, stride = w * 4;
        var bits = new byte[stride * h];
        bmp.CopyPixels(bits, stride, 0);
        var ptr = Marshal.AllocHGlobal(bits.Length);
        try
        {
            Marshal.Copy(bits, 0, ptr, bits.Length);
            var color = CreateBitmap(w, h, 1, 32, ptr);
            var mask = CreateBitmap(w, h, 1, 1, IntPtr.Zero);
            var info = new ICONINFO { fIcon = true, hbmColor = color, hbmMask = mask };
            var icon = CreateIconIndirect(ref info);
            DeleteObject(color);
            DeleteObject(mask);
            return icon;
        }
        finally { Marshal.FreeHGlobal(ptr); }
    }

    public void Dispose()
    {
        if (_added)
        {
            var d = Data(0);
            Shell_NotifyIcon(NIM_DELETE, ref d);
            _added = false;
        }
        if (_icon != IntPtr.Zero) { DestroyIcon(_icon); _icon = IntPtr.Zero; }
        _source.Dispose();
    }
}

using System;
using System.Runtime.InteropServices;
using System.Windows.Interop;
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
    private bool _added, _modern;
    private int _retries;
    private System.Windows.Threading.DispatcherTimer? _retry;

    public event Action? LeftClick;
    public event Action? RightClick;

    public IntPtr Handle => _source.Handle;

    public TrayIcon(string tip)
    {
        _tip = tip;
        _source = new HwndSource(new HwndSourceParameters("HackNyang.SCC.Tray") { WindowStyle = 0, Width = 0, Height = 0 });
        _source.AddHook(WndProc);
        _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        _icon = LoadSnapIcon();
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
        _added = Shell_NotifyIcon(NIM_ADD, ref d) || Shell_NotifyIcon(NIM_MODIFY, ref d); // 이미 있으면 고친다
        d.uVersion = 4;
        _modern = _added && Shell_NotifyIcon(NIM_SETVERSION, ref d);
        if (_added) { _retry?.Stop(); _retries = 0; return; }
        // 로그인 직후에는 작업 표시줄이 바빠 등록이 실패할 수 있다. 아이콘 없이 남지 않게 잠시 뒤 다시 한다.
        if (_retry == null)
        {
            _retry = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _retry.Tick += (_, _) => { if (++_retries > 60) _retry.Stop(); else Add(); };
        }
        _retry.Start();
    }

    public void SetTip(string tip)
    {
        _tip = tip.Length > 120 ? tip[..120] : tip;
        var d = Data(NIF_TIP | NIF_SHOWTIP);
        Shell_NotifyIcon(NIM_MODIFY, ref d);
    }

    /// <summary>마지막으로 알린 제목(시험에서 정말 알렸는지 본다).</summary>
    internal string? LastTitle { get; private set; }

    public void Balloon(string title, string text, bool warning = false)
    {
        LastTitle = title;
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
            // Windows 는 클릭 한 번에 옛 방식(버튼 뗌)과 새 방식(선택·메뉴) 메시지를 모두 보낸다. 한쪽만 받아 두 번 실행하지 않는다.
            uint ev = (uint)(lParam.ToInt64() & 0xFFFF);
            if (_modern ? ev is NIN_SELECT or NIN_KEYSELECT : ev == WM_LBUTTONUP) LeftClick?.Invoke();
            else if (ev == (_modern ? WM_CONTEXTMENU : WM_RBUTTONUP)) RightClick?.Invoke();
            handled = true;
        }
        else if (msg == _taskbarCreated)
        {
            Add();
        }
        return IntPtr.Zero;
    }

    /// <summary>EXE 에 들어 있는 아이콘에서 작업 표시줄 배율에 딱 맞는 크기를 꺼낸다(확대·축소로 흐려지지 않는다).</summary>
    private static IntPtr LoadSnapIcon()
    {
        int px = Math.Clamp(GetSystemMetrics(SM_CXSMICON), 16, 256);
        if (Environment.ProcessPath is { } exe && PrivateExtractIcons(exe, 0, px, px, out var icon, out _, 1, 0) == 1 && icon != IntPtr.Zero) return icon;
        return CreateIconOrCursor(Theme.SnapArt.Bitmap(px));
    }

    public void Dispose()
    {
        _retry?.Stop();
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

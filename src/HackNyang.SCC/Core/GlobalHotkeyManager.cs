using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using HackNyang.SCC.Native;

namespace HackNyang.SCC.Core;

/// <summary>
/// RegisterHotKey 기반 전역 단축키. 키보드 후킹을 쓰지 않는다.
/// 새 키 등록에 실패하면 기존 작동 키를 그대로 유지한다.
/// </summary>
public sealed class GlobalHotkeyManager : IDisposable
{
    private readonly HwndSource _source;
    private readonly Dictionary<string, (int Id, HotkeyGesture Gesture)> _registered = new();
    private readonly Dictionary<int, string> _byId = new();
    private int _nextId = 0x5C00;

    public event Action<string>? Pressed;

    public GlobalHotkeyManager()
    {
        var p = new HwndSourceParameters("HackNyang.SCC.Hotkeys") { WindowStyle = 0, ParentWindow = new IntPtr(-3) /* HWND_MESSAGE */ };
        _source = new HwndSource(p);
        _source.AddHook(WndProc);
    }

    public IReadOnlyDictionary<string, (int Id, HotkeyGesture Gesture)> Registered => _registered;

    /// <summary>이름에 키를 등록·교체한다. 실패하면 기존 키를 유지하고 오류 문장을 돌려준다.</summary>
    public bool TrySet(string name, string? gestureText, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(gestureText))
        {
            Remove(name);
            return true;
        }
        if (!HotkeyGesture.TryParse(gestureText, out var g)) { error = $"'{gestureText}' 는 올바른 키 조합이 아닙니다."; return false; }
        if (!g.IsSuitableGlobal) { error = "전역 단축키에는 Ctrl·Alt·Shift·Win 중 하나를 함께 쓰거나 F키를 사용하세요."; return false; }
        if (_registered.TryGetValue(name, out var cur) && cur.Gesture == g) return true;

        int id = _nextId++;
        uint mods = NativeMethods.MOD_NOREPEAT;
        if (g.Modifiers.HasFlag(ModifierKeys.Control)) mods |= NativeMethods.MOD_CONTROL;
        if (g.Modifiers.HasFlag(ModifierKeys.Shift)) mods |= NativeMethods.MOD_SHIFT;
        if (g.Modifiers.HasFlag(ModifierKeys.Alt)) mods |= NativeMethods.MOD_ALT;
        if (g.Modifiers.HasFlag(ModifierKeys.Windows)) mods |= NativeMethods.MOD_WIN;
        uint vk = (uint)KeyInterop.VirtualKeyFromKey(g.Key);
        if (!NativeMethods.RegisterHotKey(_source.Handle, id, mods, vk))
        {
            int code = Marshal.GetLastWin32Error();
            error = code == 1409
                ? $"{g} 은(는) 다른 프로그램이 이미 쓰고 있습니다."
                : $"{g} 등록 실패: {new Win32Exception(code).Message}";
            Log.Warn($"전역 단축키 {name}={g} 실패({code})");
            return false;
        }
        Remove(name); // 새 키가 성공한 뒤에만 기존 키 해제
        _registered[name] = (id, g);
        _byId[id] = name;
        Log.Info($"전역 단축키 {name}={g}");
        return true;
    }

    public void Remove(string name)
    {
        if (!_registered.TryGetValue(name, out var cur)) return;
        NativeMethods.UnregisterHotKey(_source.Handle, cur.Id);
        _registered.Remove(name);
        _byId.Remove(cur.Id);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY && _byId.TryGetValue(wParam.ToInt32(), out var name))
        {
            handled = true;
            Pressed?.Invoke(name);
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        foreach (var name in new List<string>(_registered.Keys)) Remove(name);
        _source.Dispose();
    }
}

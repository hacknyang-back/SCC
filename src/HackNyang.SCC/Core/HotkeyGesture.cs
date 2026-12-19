using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows.Input;

namespace HackNyang.SCC.Core;

/// <summary>"Ctrl+Shift+F2" 형식의 키 조합.</summary>
public readonly record struct HotkeyGesture(ModifierKeys Modifiers, Key Key)
{
    private static readonly Dictionary<string, Key> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Esc"] = Key.Escape, ["Del"] = Key.Delete, ["Ins"] = Key.Insert, ["Enter"] = Key.Return,
        ["PgUp"] = Key.PageUp, ["PgDn"] = Key.PageDown, ["Plus"] = Key.OemPlus, ["Minus"] = Key.OemMinus,
        ["PrintScreen"] = Key.Snapshot, ["PrtSc"] = Key.Snapshot,
        ["["] = Key.OemOpenBrackets, ["]"] = Key.OemCloseBrackets,
    };

    private static readonly Dictionary<Key, string> Display = new()
    {
        [Key.Escape] = "Escape", [Key.Return] = "Enter", [Key.Snapshot] = "PrintScreen",
        [Key.OemPlus] = "Plus", [Key.OemMinus] = "Minus", [Key.Prior] = "PageUp", [Key.Next] = "PageDown",
        [Key.Back] = "Backspace", [Key.Oem3] = "`",
        [Key.OemOpenBrackets] = "[", [Key.OemCloseBrackets] = "]",
    };

    public static bool TryParse(string? text, out HotkeyGesture gesture)
    {
        gesture = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        if (parts.Any(p => p.Length == 0)) return false;
        var mods = ModifierKeys.None;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            switch (parts[i].ToLowerInvariant())
            {
                case "ctrl": case "control": mods |= ModifierKeys.Control; break;
                case "shift": mods |= ModifierKeys.Shift; break;
                case "alt": mods |= ModifierKeys.Alt; break;
                case "win": case "windows": mods |= ModifierKeys.Windows; break;
                default: return false;
            }
        }
        var keyText = parts[^1];
        Key key;
        if (keyText.Length == 1 && char.IsDigit(keyText[0])) key = Key.D0 + (keyText[0] - '0');
        else if (Aliases.TryGetValue(keyText, out var alias)) key = alias;
        else if (!Enum.TryParse(keyText, true, out key) || int.TryParse(keyText, out _)) return false;
        if (key == Key.None || IsModifierKey(key)) return false;
        gesture = new HotkeyGesture(mods, key);
        return true;
    }

    public static bool IsModifierKey(Key k) => k is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
        or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin or Key.System;

    /// <summary>문자 키 단독(수정자 없음) 여부. 텍스트 입력 중에는 이런 키를 도구 전환으로 해석하지 않는다.</summary>
    public bool IsCharacterKey => (Modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) == 0 &&
        (Key is >= Key.A and <= Key.Z or >= Key.D0 and <= Key.D9 or >= Key.NumPad0 and <= Key.NumPad9
         or Key.Space or >= Key.Oem1 and <= Key.Oem102 or Key.Back or Key.Delete or Key.Left or Key.Right
         or Key.Up or Key.Down or Key.Home or Key.End or Key.Tab or Key.Return);

    public override string ToString()
    {
        var sb = new StringBuilder();
        if (Modifiers.HasFlag(ModifierKeys.Control)) sb.Append("Ctrl+");
        if (Modifiers.HasFlag(ModifierKeys.Shift)) sb.Append("Shift+");
        if (Modifiers.HasFlag(ModifierKeys.Alt)) sb.Append("Alt+");
        if (Modifiers.HasFlag(ModifierKeys.Windows)) sb.Append("Win+");
        if (Key is >= Key.D0 and <= Key.D9) sb.Append((char)('0' + (Key - Key.D0)));
        else if (Display.TryGetValue(Key, out var d)) sb.Append(d);
        else sb.Append(Key.ToString());
        return sb.ToString();
    }

    /// <summary>WPF 키 이벤트의 실제 키(Alt·IME 처리 포함).</summary>
    public static Key RealKey(KeyEventArgs e) => e.Key switch
    {
        Key.System => e.SystemKey,
        Key.ImeProcessed => e.ImeProcessedKey,
        Key.DeadCharProcessed => e.DeadCharProcessedKey,
        _ => e.Key,
    };

    public bool Matches(Key key, ModifierKeys mods) => key == Key && mods == Modifiers;

    public static bool TryFromKeyEvent(Key key, ModifierKeys mods, out HotkeyGesture g)
    {
        g = default;
        if (key == Key.None || IsModifierKey(key)) return false;
        g = new HotkeyGesture(mods, key);
        return true;
    }

    /// <summary>전역 단축키 후보로 적합한지(수정자 없는 문자 키는 다른 앱 입력을 막으므로 금지).</summary>
    public bool IsSuitableGlobal => Modifiers != ModifierKeys.None || Key is >= Key.F1 and <= Key.F24 or Key.Snapshot or Key.Pause;
}

/// <summary>단축키 중복 검사.</summary>
public static class HotkeyConflicts
{
    /// <summary>같은 키를 쓰는 동작 묶음(2개 이상)을 반환한다.</summary>
    public static List<(string Gesture, List<string> Actions)> Find(IEnumerable<KeyValuePair<string, string?>> bindings)
    {
        var map = new Dictionary<HotkeyGesture, List<string>>();
        foreach (var (action, text) in bindings)
        {
            if (!HotkeyGesture.TryParse(text, out var g)) continue;
            if (!map.TryGetValue(g, out var list)) map[g] = list = new List<string>();
            list.Add(action);
        }
        return map.Where(kv => kv.Value.Count > 1).Select(kv => (kv.Key.ToString(), kv.Value)).ToList();
    }
}

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace TexStudio.Services;

public sealed class HotkeyService : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModWin = 0x0008;
    private const uint ModNoRepeat = 0x4000;

    private delegate IntPtr SubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, UIntPtr uIdSubclass, IntPtr dwRefData);

    [DllImport("Comctl32.dll", SetLastError = true)]
    private static extern bool SetWindowSubclass(IntPtr hWnd, SubclassProc pfnSubclass, UIntPtr uIdSubclass, IntPtr dwRefData);
    [DllImport("Comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);
    [DllImport("Comctl32.dll")]
    private static extern bool RemoveWindowSubclass(IntPtr hWnd, SubclassProc pfnSubclass, UIntPtr uIdSubclass);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private IntPtr _hwnd;
    private SubclassProc? _proc;
    private readonly List<int> _registeredIds = new();

    public event Action<string>? HotkeyPressed;
    public event Action<string>? RegistrationFailed;

    public void Attach(IntPtr hwnd)
    {
        if (_hwnd != IntPtr.Zero) return;
        _hwnd = hwnd;
        _proc = SubclassCallback;
        SetWindowSubclass(_hwnd, _proc, new UIntPtr(1), IntPtr.Zero);
    }

    private IntPtr SubclassCallback(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, UIntPtr uIdSubclass, IntPtr dwRefData)
    {
        if (uMsg == WmHotkey)
        {
            var id = wParam.ToInt32();
            if (id == 1) HotkeyPressed?.Invoke("capture");
            else if (id == 2) HotkeyPressed?.Invoke("upload");
            return IntPtr.Zero;
        }
        return DefSubclassProc(hWnd, uMsg, wParam, lParam);
    }

    public void Register(string capture, string upload)
    {
        UnregisterAll();
        TryRegister(1, capture, "截图");
        TryRegister(2, upload, "上传图片");
    }

    private void TryRegister(int id, string shortcut, string name)
    {
        if (_hwnd == IntPtr.Zero) return;
        if (!TryParseShortcut(shortcut, out var mods, out var vk))
        {
            RegistrationFailed?.Invoke($"快捷键格式无效: {name} ({shortcut})");
            return;
        }
        if (!RegisterHotKey(_hwnd, id, mods | ModNoRepeat, vk))
        {
            RegistrationFailed?.Invoke($"快捷键注册失败（可能被其他程序占用）: {name} ({shortcut})");
            return;
        }
        _registeredIds.Add(id);
    }

    public void UnregisterAll()
    {
        if (_hwnd == IntPtr.Zero) return;
        foreach (var id in _registeredIds)
        {
            try { UnregisterHotKey(_hwnd, id); } catch { }
        }
        _registeredIds.Clear();
    }

    public static bool TryParseShortcut(string? text, out uint modifiers, out uint vk)
    {
        modifiers = 0;
        vk = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var tokens = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0) return false;

        for (var i = 0; i < tokens.Length - 1; i++)
        {
            switch (tokens[i].ToLowerInvariant())
            {
                case "alt": modifiers |= ModAlt; break;
                case "ctrl":
                case "control": modifiers |= ModControl; break;
                case "shift": modifiers |= ModShift; break;
                case "win":
                case "windows":
                case "meta": modifiers |= ModWin; break;
                default: return false;
            }
        }

        var key = tokens[^1].Trim();
        if (key.Length == 1)
        {
            var c = char.ToUpperInvariant(key[0]);
            if (c is >= 'A' and <= 'Z') { vk = (uint)c; return true; }
            if (c is >= '0' and <= '9') { vk = (uint)c; return true; }
        }
        if (key.Length >= 2 && key[0] is 'F' or 'f' && int.TryParse(key[1..], out var fn) && fn >= 1 && fn <= 24)
        {
            vk = (uint)(0x70 + fn - 1);
            return true;
        }
        switch (key.ToLowerInvariant())
        {
            case "space": vk = 0x20; return true;
            case "tab": vk = 0x09; return true;
            case "enter":
            case "return": vk = 0x0D; return true;
            case "esc":
            case "escape": vk = 0x1B; return true;
            case "backspace": vk = 0x08; return true;
            case "delete":
            case "del": vk = 0x2E; return true;
            case "insert":
            case "ins": vk = 0x2D; return true;
            case "home": vk = 0x24; return true;
            case "end": vk = 0x23; return true;
            case "pageup":
            case "pgup": vk = 0x21; return true;
            case "pagedown":
            case "pgdn": vk = 0x22; return true;
            case "up": vk = 0x26; return true;
            case "down": vk = 0x28; return true;
            case "left": vk = 0x25; return true;
            case "right": vk = 0x27; return true;
            case "printscreen": vk = 0x2C; return true;
        }
        return false;
    }

    public void Dispose()
    {
        UnregisterAll();
        if (_hwnd != IntPtr.Zero && _proc != null)
        {
            try { RemoveWindowSubclass(_hwnd, _proc, new UIntPtr(1)); } catch { }
            _hwnd = IntPtr.Zero;
            _proc = null;
        }
    }
}

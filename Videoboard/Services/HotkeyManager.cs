using System;
using System.Collections.Generic;
using System.Text;

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace Wimoo.Services;

public class HotkeyManager : IDisposable
{
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    const int WM_HOTKEY = 0x0312;
    const uint MOD_NOREPEAT = 0x4000;

    private readonly IntPtr _hwnd;
    private readonly HwndSource _src;
    private readonly Dictionary<int, Action> _actions = new();

    public HotkeyManager(Window w)
    {
        _hwnd = new WindowInteropHelper(w).Handle;
        _src = HwndSource.FromHwnd(_hwnd);
        _src.AddHook(Hook);
    }

    public bool Register(int id, ModifierKeys mods, Key key, Action action)
    {
        Unregister(id);
        if (key == Key.None) return true;
        uint vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        if (!RegisterHotKey(_hwnd, id, (uint)mods | MOD_NOREPEAT, vk)) return false;
        _actions[id] = action;
        return true;
    }

    public void Unregister(int id)
    {
        if (_actions.Remove(id)) UnregisterHotKey(_hwnd, id);
    }

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && _actions.TryGetValue(wParam.ToInt32(), out var a))
        {
            a();
            handled = true;
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        foreach (var id in _actions.Keys.ToList()) UnregisterHotKey(_hwnd, id);
        _actions.Clear();
        _src.RemoveHook(Hook);
    }
}
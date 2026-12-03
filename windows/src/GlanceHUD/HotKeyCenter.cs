using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using GlanceCore;
using static GlanceHUD.NativeMethods;

namespace GlanceHUD;

/// <summary>
/// System-wide hotkeys through RegisterHotKey on a message-only window. Like the Mac's Carbon hotkeys this needs
/// no special permission and never sees other keystrokes. WM_HOTKEY arrives through the WPF dispatcher, so the
/// actions run on the UI thread.
/// </summary>
internal sealed class HotKeyCenter : IDisposable
{
    private readonly HwndSource _source;
    private readonly Dictionary<int, Action> _actions = [];
    private int _nextId = 1;

    public HotKeyCenter()
    {
        _source = new HwndSource(new HwndSourceParameters("GlanceHUD hotkeys")
        {
            ParentWindow = HWND_MESSAGE,
            WindowStyle = 0,
            Width = 0,
            Height = 0,
        });
        _source.AddHook(WndProc);
    }

    /// <summary>Registers <paramref name="spec"/>; returns 0 or the Win32 error (1409 = hotkey already registered).</summary>
    public int Register(HotKeySpec spec, Action action)
    {
        var id = _nextId++;
        // MOD_NOREPEAT: holding the keys down fires once, not on every auto-repeat.
        if (!RegisterHotKey(_source.Handle, id, (uint)spec.Modifiers | MOD_NOREPEAT, spec.VirtualKey))
        {
            var error = Marshal.GetLastPInvokeError();
            return error != 0 ? error : -1;
        }
        _actions[id] = action;
        return 0;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && _actions.TryGetValue(unchecked((int)wParam.ToInt64()), out var action))
        {
            handled = true;
            try
            {
                action();
            }
            catch (Exception e)
            {
                Log.Error("Hotkey action failed", e);
            }
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        foreach (var id in _actions.Keys) UnregisterHotKey(_source.Handle, id);
        _actions.Clear();
        _source.Dispose();
    }
}

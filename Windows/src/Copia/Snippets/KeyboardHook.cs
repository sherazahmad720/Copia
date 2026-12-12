using System.Runtime.InteropServices;
using Copia.Platform;

namespace Copia.Snippets;

/// One low-level keyboard event (WH_KEYBOARD_LL).
public readonly record struct KeyEvent(uint VkCode, uint ScanCode, uint Flags, nuint ExtraInfo, bool IsKeyDown)
{
    public bool IsInjected => (Flags & NativeMethods.LLKHF_INJECTED) != 0;
    public bool IsExtended => (Flags & NativeMethods.LLKHF_EXTENDED) != 0;
}

/// Global low-level keyboard hook (plus an optional mouse-button hook). Install on the UI thread — the
/// callbacks run on the installing thread's message loop and must return quickly.
public sealed class KeyboardHook : IDisposable
{
    // Delegates are kept in fields so the GC never collects them while Windows still holds the pointers.
    private readonly NativeMethods.HookProc _keyProc;
    private readonly NativeMethods.HookProc _mouseProc;
    private IntPtr _keyHook;
    private IntPtr _mouseHook;

    /// Return false to swallow the key event.
    public Func<KeyEvent, bool>? KeyHandler { get; set; }

    /// Called for left/right/middle mouse-button presses with the screen point (device pixels).
    public Action<int, int>? MouseDown { get; set; }

    public KeyboardHook()
    {
        _keyProc = KeyboardProc;
        _mouseProc = MouseProc;
    }

    public bool IsInstalled => _keyHook != IntPtr.Zero;
    public bool IsMouseInstalled => _mouseHook != IntPtr.Zero;

    public bool Install()
    {
        if (_keyHook != IntPtr.Zero) return true;
        _keyHook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, _keyProc, ModuleHandle(), 0);
        if (_keyHook == IntPtr.Zero)
            System.Diagnostics.Debug.WriteLine($"Copia: keyboard hook failed ({Marshal.GetLastWin32Error()})");
        return _keyHook != IntPtr.Zero;
    }

    public void Uninstall()
    {
        UninstallMouse();
        if (_keyHook == IntPtr.Zero) return;
        NativeMethods.UnhookWindowsHookEx(_keyHook);
        _keyHook = IntPtr.Zero;
    }

    public bool InstallMouse()
    {
        if (_mouseHook != IntPtr.Zero) return true;
        _mouseHook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL, _mouseProc, ModuleHandle(), 0);
        return _mouseHook != IntPtr.Zero;
    }

    public void UninstallMouse()
    {
        if (_mouseHook == IntPtr.Zero) return;
        NativeMethods.UnhookWindowsHookEx(_mouseHook);
        _mouseHook = IntPtr.Zero;
    }

    private static IntPtr ModuleHandle()
    {
        // Low-level hooks don't inject a DLL, but SetWindowsHookEx still wants a module handle.
        var h = NativeMethods.GetModuleHandle(null);
        return h;
    }

    private IntPtr KeyboardProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && KeyHandler is { } handler)
        {
            try
            {
                var msg = wParam.ToInt32();
                var info = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);
                var down = msg == NativeMethods.WM_KEYDOWN || msg == NativeMethods.WM_SYSKEYDOWN;
                var e = new KeyEvent(info.vkCode, info.scanCode, info.flags, info.dwExtraInfo, down);
                if (!handler(e)) return new IntPtr(1);   // swallow
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Copia key hook: {ex}"); }
        }
        return NativeMethods.CallNextHookEx(_keyHook, nCode, wParam, lParam);
    }

    private IntPtr MouseProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && MouseDown is { } handler)
        {
            var msg = wParam.ToInt32();
            if (msg == NativeMethods.WM_LBUTTONDOWN || msg == NativeMethods.WM_RBUTTONDOWN || msg == NativeMethods.WM_MBUTTONDOWN)
            {
                try
                {
                    var info = Marshal.PtrToStructure<NativeMethods.MSLLHOOKSTRUCT>(lParam);
                    handler(info.pt.X, info.pt.Y);
                }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Copia mouse hook: {ex}"); }
            }
        }
        return NativeMethods.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    public void Dispose() => Uninstall();
}

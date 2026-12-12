using System.Windows.Interop;
using Copia.Core;

namespace Copia.Platform;

/// System-wide shortcuts via RegisterHotKey on a hidden message-only window. Create on the UI thread.
public sealed class HotkeyManager : IDisposable
{
    private sealed class Entry
    {
        public required HotkeyCombo Combo { get; init; }
        public required Action Action { get; init; }
        public bool Registered { get; set; }
    }

    private readonly HwndSource _source;
    private readonly Dictionary<int, Entry> _entries = new();
    private bool _suspended;
    private bool _disposed;

    public HotkeyManager()
    {
        var p = new HwndSourceParameters("CopiaHotkeys")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0,
            ParentWindow = NativeMethods.HWND_MESSAGE,
        };
        _source = new HwndSource(p);
        _source.AddHook(WndProc);
    }

    /// While suspended every hotkey is released to the OS (e.g. while the user records a new shortcut).
    public bool Suspended
    {
        get => _suspended;
        set
        {
            if (_suspended == value) return;
            _suspended = value;
            foreach (var (id, e) in _entries)
            {
                if (value) Release(id, e);
                else Acquire(id, e);
            }
        }
    }

    /// Registers (or re-registers) a hotkey. Returns false when Windows refuses it (already taken by another app).
    /// A disabled combo just clears the id and returns true.
    public bool Register(int id, HotkeyCombo combo, Action action)
    {
        if (_disposed) return false;
        Unregister(id);
        if (combo == null || combo.IsDisabled) return true;
        var e = new Entry { Combo = combo.Copy(), Action = action };
        _entries[id] = e;
        if (_suspended) return true;
        return Acquire(id, e);
    }

    public void Unregister(int id)
    {
        if (_entries.Remove(id, out var e)) Release(id, e);
    }

    private bool Acquire(int id, Entry e)
    {
        if (e.Registered) return true;
        var mods = (uint)(e.Combo.Modifiers & 0xF) | NativeMethods.MOD_NOREPEAT;
        e.Registered = NativeMethods.RegisterHotKey(_source.Handle, id, mods, (uint)e.Combo.Key);
        return e.Registered;
    }

    private void Release(int id, Entry e)
    {
        if (!e.Registered) return;
        NativeMethods.UnregisterHotKey(_source.Handle, id);
        e.Registered = false;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY)
        {
            handled = true;
            var id = wParam.ToInt32();
            if (!_suspended && _entries.TryGetValue(id, out var e))
            {
                try { e.Action(); }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Copia hotkey {id} failed: {ex}"); }
            }
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var (id, e) in _entries) Release(id, e);
        _entries.Clear();
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }
}

using System.Runtime.InteropServices;
using System.Windows;
using Copia.Platform;

namespace Copia.Snippets;

/// Finds the text caret of the focused control in the foreground app (Win32 caret via GetGUIThreadInfo),
/// so suggestions appear where the user is typing. All rects are screen coordinates in DEVICE pixels.
public static class CaretLocator
{
    /// Caret rect, or null when the app doesn't expose a Win32 caret (many browsers / Electron apps).
    public static Rect? CaretRect()
    {
        try
        {
            var fg = NativeMethods.GetForegroundWindow();
            if (fg == IntPtr.Zero) return null;
            var thread = NativeMethods.GetWindowThreadProcessId(fg, out _);
            var info = new NativeMethods.GUITHREADINFO { cbSize = Marshal.SizeOf<NativeMethods.GUITHREADINFO>() };
            if (!NativeMethods.GetGUIThreadInfo(thread, ref info) || info.hwndCaret == IntPtr.Zero) return null;

            var rc = info.rcCaret;
            var pt = new NativeMethods.POINT(rc.Left, rc.Top);
            if (!NativeMethods.ClientToScreen(info.hwndCaret, ref pt)) return null;
            var w = Math.Max(1, rc.Right - rc.Left);
            var h = rc.Bottom - rc.Top;
            if (h <= 0) h = 18;
            if (h > 200) return null;   // not a useful anchor
            return new Rect(pt.X, pt.Y, w, h);
        }
        catch { return null; }
    }

    /// Mouse position as a thin caret-sized rect.
    public static Rect CursorRect()
    {
        NativeMethods.GetCursorPos(out var p);
        return new Rect(p.X, p.Y, 1, 18);
    }

    public static Rect CaretOrCursor() => CaretRect() ?? CursorRect();
}

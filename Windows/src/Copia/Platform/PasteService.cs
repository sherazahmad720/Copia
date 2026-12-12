using System.Collections.Specialized;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Copia.Clipboard;
using Copia.Core;
using WinClipboard = System.Windows.Clipboard;

namespace Copia.Platform;

/// Everything that writes to the clipboard or types into other apps goes through here.
/// Create and use on the WPF UI thread.
public sealed class PasteService
{
    public const string InternalFormat = "CopiaInternal";
    private const string ExcludeFormat = "ExcludeClipboardContentFromMonitorProcessing";
    private const string HistoryFormat = "CanIncludeInClipboardHistory";
    private const string CloudFormat = "CanUploadToCloudClipboard";

    /// Synthetic SendInput events carry this dwExtraInfo so Copia's own keyboard hook ignores them.
    public static readonly nuint SyntheticTag = 0x0C0B1A;

    /// Raised after every clipboard write Copia makes (so the monitor can skip it).
    public event Action? InternalWrite;

    private readonly Dispatcher _dispatcher;
    private DispatcherTimer? _clearTimer;
    private IntPtr _target;

    public PasteService()
    {
        _dispatcher = System.Windows.Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
    }

    // ───────────── Clipboard writes ─────────────

    public void Write(ClipItem item, bool plain = false)
    {
        var data = new DataObject();
        switch (item.Kind)
        {
            case ClipKind.Image:
                if (item.ImageFile is string name && ImageStore.Data(name) is byte[] png)
                {
                    data.SetData("PNG", new MemoryStream(png), false);
                    var bmp = DecodePng(png);
                    if (bmp != null) data.SetImage(bmp);
                }
                break;
            case ClipKind.File:
                var files = new StringCollection();
                foreach (var p in item.FilePaths) files.Add(p);
                if (files.Count > 0) data.SetFileDropList(files);
                data.SetText(item.Text ?? "", TextDataFormat.UnicodeText);
                break;
            default:
                data.SetText(item.Text ?? "", TextDataFormat.UnicodeText);
                if (!plain)
                {
                    if (item.Rtf is { Length: > 0 } rtf) data.SetData(DataFormats.Rtf, Encoding.UTF8.GetString(rtf), false);
                    if (!string.IsNullOrEmpty(item.Html)) data.SetData(DataFormats.Html, CfHtml.Wrap(item.Html!), false);
                }
                break;
        }
        Mark(data);
        SetClipboard(data);
        InternalWrite?.Invoke();
    }

    public void WriteText(string text)
    {
        var data = new DataObject();
        data.SetText(text ?? "", TextDataFormat.UnicodeText);
        Mark(data);
        SetClipboard(data);
        InternalWrite?.Invoke();
    }

    /// Copies a secret: hidden from clipboard managers / Windows clipboard history and wiped after N seconds
    /// (only if nothing else has been copied since).
    public void CopySecret(string text, int clearAfterSeconds)
    {
        WriteConcealed(text);
        var seq = NativeMethods.GetClipboardSequenceNumber();
        _clearTimer?.Stop();
        _clearTimer = null;
        if (clearAfterSeconds <= 0) return;
        var t = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher) { Interval = TimeSpan.FromSeconds(clearAfterSeconds) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            if (!ReferenceEquals(_clearTimer, t)) return;
            _clearTimer = null;
            if (NativeMethods.GetClipboardSequenceNumber() != seq) return;
            try { WinClipboard.Clear(); } catch { }
            InternalWrite?.Invoke();
        };
        _clearTimer = t;
        t.Start();
    }

    private void WriteConcealed(string text)
    {
        var data = new DataObject();
        data.SetText(text ?? "", TextDataFormat.UnicodeText);
        Mark(data);
        data.SetData(ExcludeFormat, Dword(0), false);
        data.SetData(HistoryFormat, Dword(0), false);
        data.SetData(CloudFormat, Dword(0), false);
        SetClipboard(data);
        InternalWrite?.Invoke();
    }

    private static MemoryStream Dword(uint value) => new(BitConverter.GetBytes(value));

    private static void Mark(DataObject data) => data.SetData(InternalFormat, Dword(1), false);

    private static bool SetClipboard(IDataObject data)
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                WinClipboard.SetDataObject(data, true);
                return true;
            }
            catch (ExternalException) { Thread.Sleep(30); }
        }
        return false;
    }

    private static BitmapSource? DecodePng(byte[] png)
    {
        try
        {
            using var ms = new MemoryStream(png);
            var dec = BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var f = dec.Frames.Count > 0 ? dec.Frames[0] : null;
            f?.Freeze();
            return f;
        }
        catch { return null; }
    }

    // ───────────── Foreground tracking ─────────────

    /// Remembers the window that is frontmost right now (call before showing a Copia window).
    public void RememberForeground()
    {
        var fg = NativeMethods.GetForegroundWindow();
        if (fg != IntPtr.Zero && !NativeMethods.IsOwnWindow(fg)) _target = fg;
    }

    /// Brings the remembered window back to the front. Returns true when it is the foreground window.
    public bool RestoreForeground()
    {
        var target = _target;
        if (target == IntPtr.Zero || !NativeMethods.IsWindow(target)) return false;
        if (NativeMethods.GetForegroundWindow() == target) return true;
        if (NativeMethods.IsIconic(target)) NativeMethods.ShowWindow(target, NativeMethods.SW_RESTORE);

        if (NativeMethods.SetForegroundWindow(target) && NativeMethods.GetForegroundWindow() == target) return true;

        // Foreground lock: attach our input queue to the current foreground thread and the target's, then retry.
        var fg = NativeMethods.GetForegroundWindow();
        var current = NativeMethods.GetCurrentThreadId();
        var fgThread = fg != IntPtr.Zero ? NativeMethods.GetWindowThreadProcessId(fg, out _) : 0;
        var targetThread = NativeMethods.GetWindowThreadProcessId(target, out _);
        bool attachedFg = false, attachedTarget = false;
        try
        {
            if (fgThread != 0 && fgThread != current) attachedFg = NativeMethods.AttachThreadInput(current, fgThread, true);
            if (targetThread != 0 && targetThread != current && targetThread != fgThread)
                attachedTarget = NativeMethods.AttachThreadInput(current, targetThread, true);
            NativeMethods.BringWindowToTop(target);
            NativeMethods.SetForegroundWindow(target);
        }
        finally
        {
            if (attachedTarget) NativeMethods.AttachThreadInput(current, targetThread, false);
            if (attachedFg) NativeMethods.AttachThreadInput(current, fgThread, false);
        }
        return NativeMethods.GetForegroundWindow() == target;
    }

    // ───────────── Synthetic keys ─────────────

    /// Sends Ctrl+V to the foreground window.
    public void PostPaste() => PostKey(NativeMethods.VK_V, ctrl: true);

    public void PostKey(ushort vk, bool ctrl = false, int count = 1)
    {
        if (count <= 0) return;
        var inputs = new List<NativeMethods.INPUT>();
        // A physically held Shift would turn arrows into selections / Ctrl+V into Ctrl+Shift+V — release it.
        if (NativeMethods.IsKeyDown(NativeMethods.VK_LSHIFT)) inputs.Add(Key(NativeMethods.VK_LSHIFT, up: true));
        if (NativeMethods.IsKeyDown(NativeMethods.VK_RSHIFT)) inputs.Add(Key(NativeMethods.VK_RSHIFT, up: true));
        for (int i = 0; i < count; i++)
        {
            if (ctrl) inputs.Add(Key(NativeMethods.VK_LCONTROL, up: false));
            inputs.Add(Key(vk, up: false));
            inputs.Add(Key(vk, up: true));
            if (ctrl) inputs.Add(Key(NativeMethods.VK_LCONTROL, up: true));
        }
        var arr = inputs.ToArray();
        var sent = NativeMethods.SendInput((uint)arr.Length, arr, NativeMethods.INPUT.Size);
        if (sent != arr.Length)
            System.Diagnostics.Debug.WriteLine($"Copia: SendInput sent {sent}/{arr.Length} (error {Marshal.GetLastWin32Error()})");
    }

    private static NativeMethods.INPUT Key(int vk, bool up)
    {
        uint flags = up ? NativeMethods.KEYEVENTF_KEYUP : 0;
        if (IsExtended(vk)) flags |= NativeMethods.KEYEVENTF_EXTENDEDKEY;
        return new NativeMethods.INPUT
        {
            type = NativeMethods.INPUT_KEYBOARD,
            U = new NativeMethods.InputUnion
            {
                ki = new NativeMethods.KEYBDINPUT
                {
                    wVk = (ushort)vk,
                    wScan = (ushort)NativeMethods.MapVirtualKey((uint)vk, NativeMethods.MAPVK_VK_TO_VSC),
                    dwFlags = flags,
                    time = 0,
                    dwExtraInfo = (IntPtr)(nint)SyntheticTag,
                }
            }
        };
    }

    private static bool IsExtended(int vk) => vk is NativeMethods.VK_LEFT or NativeMethods.VK_RIGHT or NativeMethods.VK_UP
        or NativeMethods.VK_DOWN or NativeMethods.VK_HOME or NativeMethods.VK_END or NativeMethods.VK_PRIOR
        or NativeMethods.VK_NEXT or NativeMethods.VK_INSERT or NativeMethods.VK_DELETE or NativeMethods.VK_RCONTROL
        or NativeMethods.VK_RMENU;

    // ───────────── High-level actions ─────────────

    /// Pastes an item into the window that was frontmost before Copia's panel opened.
    /// Returns false when only the clipboard was set (direct == false).
    public bool Paste(ClipItem item, bool plain, bool direct)
    {
        Write(item, plain);
        if (!direct) return false;
        Run(async () =>
        {
            await Task.Delay(30);
            RestoreForeground();
            await Task.Delay(80);
            PostPaste();
        });
        return true;
    }

    /// Inserts text at the caret, then restores whatever was on the clipboard before.
    /// `deleteBefore` backspaces are sent first (used to erase snippet triggers).
    public void Insert(string text, int deleteBefore = 0, int cursorOffsetFromEnd = 0)
    {
        var saved = Snapshot();
        Run(async () =>
        {
            if (_target != IntPtr.Zero && NativeMethods.GetForegroundWindow() != _target)
            {
                RestoreForeground();
                await Task.Delay(60);
            }
            if (deleteBefore > 0) PostKey(NativeMethods.VK_BACK, count: deleteBefore);
            await Task.Delay(30);
            WriteText(text);
            var ours = NativeMethods.GetClipboardSequenceNumber();
            PostPaste();
            if (cursorOffsetFromEnd > 0)
            {
                await Task.Delay(80);
                PostKey(NativeMethods.VK_LEFT, count: cursorOffsetFromEnd);
            }
            await Task.Delay(cursorOffsetFromEnd > 0 ? 370 : 450);
            if (NativeMethods.GetClipboardSequenceNumber() != ours) return;
            Restore(saved);
        });
    }

    /// Types username ⇥ password into the remembered window (vault "fill").
    public void FillCredentials(string username, string password)
    {
        var saved = Snapshot();
        Run(async () =>
        {
            if (_target != IntPtr.Zero && NativeMethods.GetForegroundWindow() != _target) RestoreForeground();
            await Task.Delay(50);
            if (!string.IsNullOrEmpty(username))
            {
                WriteConcealed(username);
                PostPaste();
                await Task.Delay(120);
                PostKey(NativeMethods.VK_TAB);
                await Task.Delay(120);
            }
            WriteConcealed(password);
            PostPaste();
            await Task.Delay(400);
            Restore(saved);
        });
    }

    /// Runs an async sequence on the UI thread (continuations stay on the dispatcher).
    private void Run(Func<Task> body)
    {
        Func<Task> wrapped = async () =>
        {
            try { await body(); }
            catch (Exception e) { System.Diagnostics.Debug.WriteLine($"Copia paste sequence failed: {e}"); }
        };
        _dispatcher.InvokeAsync(wrapped);
    }

    // ───────────── Snapshot / restore ─────────────

    /// Copies every clipboard format that can be round-tripped (strings, file lists, streams, bitmaps).
    private static DataObject? Snapshot()
    {
        IDataObject? src = null;
        for (int attempt = 0; attempt < 5 && src == null; attempt++)
        {
            try { src = WinClipboard.GetDataObject(); }
            catch (ExternalException) { Thread.Sleep(30); }
        }
        if (src == null) return null;
        string[] formats;
        try { formats = src.GetFormats(false) ?? Array.Empty<string>(); }
        catch { return null; }
        if (formats.Length == 0) return null;

        var copy = new DataObject();
        var any = false;
        foreach (var f in formats)
        {
            if (f == InternalFormat) continue;
            try
            {
                var value = src.GetData(f, false);
                object? stored = value switch
                {
                    string s => s,
                    string[] arr => (string[])arr.Clone(),
                    MemoryStream ms => new MemoryStream(ms.ToArray()),
                    Stream st => CopyStream(st),
                    BitmapSource b => FreezeCopy(b),
                    _ => null,
                };
                if (stored == null) continue;
                copy.SetData(f, stored, false);
                any = true;
            }
            catch { /* format not readable — skip */ }
        }
        return any ? copy : null;
    }

    private static MemoryStream? CopyStream(Stream st)
    {
        try
        {
            var ms = new MemoryStream();
            if (st.CanSeek) st.Position = 0;
            st.CopyTo(ms);
            ms.Position = 0;
            return ms;
        }
        catch { return null; }
    }

    private static BitmapSource FreezeCopy(BitmapSource b)
    {
        var c = b.IsFrozen ? b : b.Clone();
        if (c.CanFreeze && !c.IsFrozen) c.Freeze();
        return c;
    }

    private void Restore(DataObject? snapshot)
    {
        if (snapshot == null)
        {
            try { WinClipboard.Clear(); } catch { }
            InternalWrite?.Invoke();
            return;
        }
        Mark(snapshot);
        SetClipboard(snapshot);
        InternalWrite?.Invoke();
    }
}

/// CF_HTML ("HTML Format") helpers. Copia stores plain HTML (like the Mac app); Windows wants a header with byte offsets.
public static class CfHtml
{
    private const string StartMarker = "<!--StartFragment-->";
    private const string EndMarker = "<!--EndFragment-->";

    /// Strips the CF_HTML header, returning the HTML document (or null).
    public static string? Unwrap(string cfHtml)
    {
        if (string.IsNullOrEmpty(cfHtml)) return null;
        if (!cfHtml.StartsWith("Version:", StringComparison.OrdinalIgnoreCase)) return cfHtml;
        var bytes = Encoding.UTF8.GetBytes(cfHtml);
        int start = Offset(cfHtml, "StartHTML"), end = Offset(cfHtml, "EndHTML");
        if (start < 0 || start >= bytes.Length)
        {
            start = Offset(cfHtml, "StartFragment");
            end = Offset(cfHtml, "EndFragment");
        }
        if (start >= 0 && start < bytes.Length)
        {
            if (end < start || end > bytes.Length) end = bytes.Length;
            return Encoding.UTF8.GetString(bytes, start, end - start).TrimEnd('\0');
        }
        var i = cfHtml.IndexOf('<');
        return i >= 0 ? cfHtml[i..].TrimEnd('\0') : null;
    }

    private static int Offset(string s, string key)
    {
        var m = Regex.Match(s, "^" + key + @":(-?\d+)", RegexOptions.Multiline);
        return m.Success && int.TryParse(m.Groups[1].Value, out var v) ? v : -1;
    }

    /// Builds a CF_HTML string (WPF writes Html as UTF-8, so the offsets are UTF-8 byte offsets).
    public static string Wrap(string html)
    {
        string doc;
        var si = html.IndexOf(StartMarker, StringComparison.OrdinalIgnoreCase);
        var ei = html.IndexOf(EndMarker, StringComparison.OrdinalIgnoreCase);
        if (si >= 0 && ei > si)
        {
            doc = html;
        }
        else
        {
            var bodyOpen = Regex.Match(html, @"<body[^>]*>", RegexOptions.IgnoreCase);
            var bodyClose = html.LastIndexOf("</body", StringComparison.OrdinalIgnoreCase);
            if (bodyOpen.Success && bodyClose > bodyOpen.Index)
            {
                var afterOpen = bodyOpen.Index + bodyOpen.Length;
                doc = html[..afterOpen] + StartMarker + html[afterOpen..bodyClose] + EndMarker + html[bodyClose..];
            }
            else
            {
                doc = "<html><body>" + StartMarker + html + EndMarker + "</body></html>";
            }
        }

        const string headerTemplate = "Version:0.9\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\nStartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\n";
        var headerLength = Encoding.UTF8.GetByteCount(string.Format(headerTemplate, 0, 0, 0, 0));
        var docBytesBeforeStart = Encoding.UTF8.GetByteCount(doc[..(doc.IndexOf(StartMarker, StringComparison.OrdinalIgnoreCase) + StartMarker.Length)]);
        var docBytesBeforeEnd = Encoding.UTF8.GetByteCount(doc[..doc.IndexOf(EndMarker, StringComparison.OrdinalIgnoreCase)]);
        var docBytes = Encoding.UTF8.GetByteCount(doc);

        var startHtml = headerLength;
        var endHtml = headerLength + docBytes;
        var startFragment = headerLength + docBytesBeforeStart;
        var endFragment = headerLength + docBytesBeforeEnd;
        return string.Format(headerTemplate, startHtml, endHtml, startFragment, endFragment) + doc;
    }
}

using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Copia.Clipboard;
using Copia.Core;
using WinClipboard = System.Windows.Clipboard;

namespace Copia.Platform;

/// Watches the system clipboard (AddClipboardFormatListener) and turns each change into a ClipItem.
/// Must be created and started on the WPF UI thread.
public sealed class ClipboardMonitor
{
    private const string InternalFormat = "CopiaInternal";
    private const string ExcludeFormat = "ExcludeClipboardContentFromMonitorProcessing";
    private const string ViewerIgnoreFormat = "Clipboard Viewer Ignore";
    private const string HistoryFormat = "CanIncludeInClipboardHistory";

    private readonly ClipboardStore _store;
    private readonly SettingsStore _settings;
    private HwndSource? _source;
    private DispatcherTimer? _pauseTimer;

    private bool _capturing;
    private bool _pending;
    private uint _skipSeq;
    private DateTime _skipAt = DateTime.MinValue;

    public ClipboardMonitor(ClipboardStore store, SettingsStore settings)
    {
        _store = store;
        _settings = settings;
    }

    public bool IsPaused { get; private set; }

    /// Local time when an automatic resume happens; null = paused indefinitely (or not paused).
    public DateTime? PausedUntil { get; private set; }

    public event Action? PauseChanged;

    public void Start()
    {
        if (_source != null) return;
        var p = new HwndSourceParameters("CopiaClipboardMonitor")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0,
            ParentWindow = NativeMethods.HWND_MESSAGE,   // message-only window
        };
        _source = new HwndSource(p);
        _source.AddHook(WndProc);
        if (!NativeMethods.AddClipboardFormatListener(_source.Handle))
            System.Diagnostics.Debug.WriteLine($"Copia: AddClipboardFormatListener failed ({Marshal.GetLastWin32Error()})");
    }

    public void Pause(int? minutes)
    {
        IsPaused = true;
        PausedUntil = minutes is int m && m > 0 ? DateTime.Now.AddMinutes(m) : null;
        _pauseTimer?.Stop();
        _pauseTimer = null;
        if (minutes is int mins && mins > 0)
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromMinutes(mins) };
            t.Tick += (_, _) => { t.Stop(); if (ReferenceEquals(_pauseTimer, t)) Resume(); };
            _pauseTimer = t;
            t.Start();
        }
        PauseChanged?.Invoke();
    }

    public void Resume()
    {
        _pauseTimer?.Stop();
        _pauseTimer = null;
        IsPaused = false;
        PausedUntil = null;
        PauseChanged?.Invoke();
    }

    /// Call right after (or right before) Copia writes to the clipboard so that change is not captured.
    public void SkipNext()
    {
        _skipSeq = NativeMethods.GetClipboardSequenceNumber();
        _skipAt = DateTime.UtcNow;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_CLIPBOARDUPDATE)
        {
            handled = true;
            OnClipboardUpdate();
        }
        return IntPtr.Zero;
    }

    private void OnClipboardUpdate()
    {
        if (IsPaused && PausedUntil is DateTime until && DateTime.Now >= until) Resume();
        var seq = NativeMethods.GetClipboardSequenceNumber();
        var recent = (DateTime.UtcNow - _skipAt).TotalMilliseconds < 1500;
        if (seq == _skipSeq || (recent && seq == _skipSeq + 1)) return;
        if (IsPaused) return;
        if (_capturing) { _pending = true; return; }
        CaptureLoop();
    }

    private async void CaptureLoop()
    {
        _capturing = true;
        try
        {
            do
            {
                _pending = false;
                // Let the owner finish writing all of its formats.
                await Task.Delay(40);
                if (IsPaused) break;
                try { await CaptureAsync(); }
                catch (Exception e) { System.Diagnostics.Debug.WriteLine($"Copia capture failed: {e}"); }
            } while (_pending);
        }
        finally { _capturing = false; }
    }

    private static async Task<IDataObject?> OpenClipboardAsync()
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try { return WinClipboard.GetDataObject(); }
            catch (COMException) { }
            catch (ExternalException) { }
            await Task.Delay(30);
        }
        return null;
    }

    private async Task CaptureAsync()
    {
        var data = await OpenClipboardAsync();
        if (data == null) return;

        string[] formats;
        try { formats = data.GetFormats(false) ?? Array.Empty<string>(); }
        catch { return; }
        if (formats.Length == 0) return;
        var set = new HashSet<string>(formats, StringComparer.OrdinalIgnoreCase);

        if (set.Contains(InternalFormat) || set.Contains(ExcludeFormat) || set.Contains(ViewerIgnoreFormat)) return;
        if (set.Contains(HistoryFormat) && ReadDword(data, HistoryFormat) == 0) return;

        var s = _settings.Value;
        var fg = NativeMethods.GetForegroundWindow();
        var processName = NativeMethods.ProcessNameOf(fg);
        if (processName != null && s.IgnoredApps.Any(a => string.Equals(a.BundleId, processName, StringComparison.OrdinalIgnoreCase)))
            return;

        ClipItem? item = null;

        // 1. Files from Explorer & co.
        if (s.CaptureFiles && set.Contains(DataFormats.FileDrop))
        {
            var files = Safe(() => data.GetData(DataFormats.FileDrop) as string[]);
            if (files != null && files.Length > 0)
            {
                var joined = string.Join("\n", files);
                item = new ClipItem { Kind = ClipKind.File, Text = joined, Hash = ClipItem.HashOf("file:" + joined) };
            }
        }

        // 2. Images (when there is no meaningful text alongside them)
        string? text = null;
        if (set.Contains(DataFormats.UnicodeText) || set.Contains(DataFormats.Text))
            text = Safe(() => data.GetData(DataFormats.UnicodeText) as string) ?? Safe(() => data.GetData(DataFormats.Text) as string);
        var hasImage = set.Contains("PNG") || set.Contains(DataFormats.Bitmap) || set.Contains(DataFormats.Dib) || set.Contains("DIB");
        var textIsJustUrl = text == null || IsURL(text);
        if (item == null && hasImage && s.CaptureImages && (text == null || textIsJustUrl))
        {
            item = CaptureImage(data, set, (long)s.MaxImageMB * 1_048_576);
            if (item == null && text == null) return;   // too big or unreadable
        }

        // 3. Text
        if (item == null && !string.IsNullOrEmpty(text))
        {
            if (Encoding.UTF8.GetByteCount(text) > 5_000_000) return;
            var trimmed = text.Trim();
            var kind = IsURL(trimmed) ? ClipKind.Link : (IsColor(trimmed) ? ClipKind.Color : ClipKind.Text);
            var t = new ClipItem { Kind = kind, Text = text, Hash = ClipItem.HashOf(text) };
            if (s.CaptureRichText && kind == ClipKind.Text)
            {
                if (set.Contains(DataFormats.Rtf))
                {
                    var rtf = Safe(() => data.GetData(DataFormats.Rtf) as string);
                    if (rtf != null)
                    {
                        var bytes = Encoding.UTF8.GetBytes(rtf);
                        if (bytes.Length < 400_000) t.Rtf = bytes;
                    }
                }
                if (set.Contains(DataFormats.Html))
                {
                    var raw = Safe(() => data.GetData(DataFormats.Html) as string);
                    var html = raw == null ? null : CfHtml.Unwrap(raw);
                    if (html != null && Encoding.UTF8.GetByteCount(html) < 400_000) t.Html = html;
                }
            }
            if (SensitiveDetector.IsSensitive(text))
            {
                switch (s.SensitiveHandling)
                {
                    case SensitiveHandling.Skip:
                        return;
                    case SensitiveHandling.Expire:
                        t.IsSensitive = true;
                        t.ExpiresAt = DateTime.UtcNow.AddSeconds(Math.Max(10, s.SensitiveExpirySeconds));
                        break;
                    case SensitiveHandling.Keep:
                        t.IsSensitive = true;
                        break;
                }
            }
            item = t;
        }

        if (item == null) return;
        item.SourceBundleId = processName;
        item.SourceAppName = NativeMethods.AppDisplayNameOf(fg) ?? processName;
        _store.Insert(item);
    }

    private static ClipItem? CaptureImage(IDataObject data, HashSet<string> formats, long maxBytes)
    {
        BitmapSource? image = null;
        long rawSize = -1;

        // Prefer the "PNG" format (keeps transparency); fall back to the DIB via Clipboard.GetImage.
        if (formats.Contains("PNG"))
        {
            try
            {
                if (data.GetData("PNG") is MemoryStream ms)
                {
                    rawSize = ms.Length;
                    if (rawSize > maxBytes) return null;
                    ms.Position = 0;
                    var decoder = BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                    image = decoder.Frames.Count > 0 ? decoder.Frames[0] : null;
                }
            }
            catch { image = null; }
        }
        if (image == null)
        {
            try { image = WinClipboard.GetImage(); } catch { image = null; }
        }
        if (image == null || image.PixelWidth <= 0 || image.PixelHeight <= 0) return null;

        var id = Guid.NewGuid();
        var saved = ImageStore.Save(image, id);
        if (saved is not { } r) return null;
        if (r.Bytes > maxBytes)
        {
            ImageStore.Delete(r.Name);
            return null;
        }
        return new ClipItem
        {
            Id = id,
            Kind = ClipKind.Image,
            Text = null,
            Hash = ClipItem.HashOf(r.Png),
            ImageFile = r.Name,
            ImageWidth = r.Width,
            ImageHeight = r.Height,
            ImageBytes = r.Bytes,
        };
    }

    /// Reads a 4-byte DWORD clipboard format; -1 when absent/unreadable.
    private static long ReadDword(IDataObject data, string format)
    {
        try
        {
            var obj = data.GetData(format);
            if (obj is MemoryStream ms && ms.Length >= 4)
            {
                var b = ms.ToArray();
                return BitConverter.ToUInt32(b, 0);
            }
            if (obj is byte[] bytes && bytes.Length >= 4) return BitConverter.ToUInt32(bytes, 0);
        }
        catch { }
        return -1;
    }

    private static T? Safe<T>(Func<T?> f) where T : class
    {
        try { return f(); } catch { return null; }
    }

    // ───────────── Detection (same rules as the Mac app) ─────────────

    private static readonly string[] UrlSchemes = { "http", "https", "ftp", "mailto", "file" };

    public static bool IsURL(string s)
    {
        var t = s.Trim();
        if (t.Contains(' ') || t.Contains('\n') || t.Length >= 4000 || t.Length == 0) return false;
        if (!Uri.TryCreate(t, UriKind.Absolute, out var uri)) return false;
        var scheme = uri.Scheme.ToLowerInvariant();
        if (!UrlSchemes.Contains(scheme)) return false;
        // Uri also accepts bare Windows paths ("C:\x") as file URIs — require an explicit scheme like Swift's URL.
        if (!t.StartsWith(scheme + ":", StringComparison.OrdinalIgnoreCase)) return false;
        return !string.IsNullOrEmpty(uri.Host) || scheme == "mailto";
    }

    private static readonly Regex ColorRegex = new("^#(?:[0-9a-fA-F]{3}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$", RegexOptions.Compiled);

    public static bool IsColor(string s) => ColorRegex.IsMatch(s);
}

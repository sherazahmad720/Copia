using System.Globalization;
using System.Windows.Threading;
using Copia.Core;
using Copia.Platform;
using NM = Copia.Platform.NativeMethods;
using WinClipboard = System.Windows.Clipboard;

namespace Copia.Snippets;

/// Watches typing system-wide (WH_KEYBOARD_LL). When the trigger (e.g. `///`) is typed it shows live suggestions
/// at the caret; Tab/Enter inserts the chosen snippet, erasing the trigger and query that were typed.
/// Port of the Mac SnippetEngine. Everything runs on the UI thread; the hook callback only updates state and
/// defers UI work / expansion with the dispatcher.
public sealed class SnippetEngine
{
    private static readonly HashSet<char> Delimiters = new() { ' ', '.', ',', ';', ':', '!', '?', ')' };

    private readonly SnippetStore _store;
    private readonly SettingsStore _settings;
    private readonly PasteService _paste;
    private readonly KeyboardHook _hook = new();
    private readonly Dispatcher _dispatcher;
    private SuggestionWindow? _panel;

    private string _buffer = "";
    private bool _userNavigated;
    private bool _notifyQueued;
    private int _captureGeneration;

    // Foreground app cache (refreshed when the foreground window changes)
    private IntPtr _lastForeground;
    private uint _foregroundThread;
    private string? _foregroundName;
    private bool _foregroundIsSelf;

    public SnippetEngine(SnippetStore store, SettingsStore settings, PasteService paste)
    {
        _store = store;
        _settings = settings;
        _paste = paste;
        _dispatcher = System.Windows.Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
        _hook.KeyHandler = OnKey;
        _hook.MouseDown = OnMouseDown;
    }

    // ───────────── Observable state ─────────────

    public bool IsRunning { get; private set; }
    public string Query { get; private set; } = "";
    public IReadOnlyList<Snippet> Matches { get; private set; } = Array.Empty<Snippet>();
    public int Selected { get; set; }
    public bool IsCapturing { get; private set; }

    /// Raised (on the UI thread, coalesced) whenever query / matches / selection / capture state change.
    public event Action? StateChanged;

    /// Decrypts a protected snippet (may prompt to unlock the vault). Returns null when unavailable.
    public Func<Snippet, Task<string?>>? ResolveProtected { get; set; }

    public string Trigger => _settings.Value.SnippetTrigger ?? "";

    internal AppSettings CurrentSettings => _settings.Value;

    // ───────────── Lifecycle ─────────────

    public void Start()
    {
        if (_hook.IsInstalled || !_settings.Value.SnippetsEnabled) return;
        if (!_hook.Install()) return;
        _lastForeground = IntPtr.Zero;
        IsRunning = true;
        Notify();
    }

    public void Stop()
    {
        Cancel(true);
        _hook.Uninstall();
        IsRunning = false;
        Notify();
    }

    public void Restart()
    {
        Stop();
        Start();
    }

    // ───────────── Hook callbacks (return false to swallow) ─────────────

    private bool OnKey(KeyEvent e)
    {
        if (!e.IsKeyDown) return true;
        if (e.IsInjected && e.ExtraInfo == PasteService.SyntheticTag) return true;   // our own SendInput

        RefreshForeground();
        if (_foregroundIsSelf) return true;
        var name = _foregroundName;
        if (name != null && _settings.Value.SnippetDisabledApps.Any(a => string.Equals(a.BundleId, name, StringComparison.OrdinalIgnoreCase)))
            return true;

        var vk = (int)e.VkCode;
        if (IsModifierKey(vk)) return true;

        var win = NM.IsKeyDown(NM.VK_LWIN) || NM.IsKeyDown(NM.VK_RWIN);
        var ctrl = NM.IsKeyDown(NM.VK_CONTROL);
        var alt = NM.IsKeyDown(NM.VK_MENU) || (e.Flags & NM.LLKHF_ALTDOWN) != 0;

        string? altGrChars = null;
        if (win) { Cancel(true); return true; }
        if (ctrl || alt)
        {
            // AltGr arrives as Ctrl+Alt: allow it when it produces a printable character.
            if (ctrl && alt)
            {
                altGrChars = Characters(e, altGr: true);
                if (string.IsNullOrEmpty(altGrChars)) { Cancel(true); return true; }
            }
            else { Cancel(true); return true; }
        }

        return IsCapturing ? HandleCapturing(vk, e, altGrChars) : HandleIdle(vk, e, altGrChars);
    }

    private void OnMouseDown(int x, int y)
    {
        if (!IsCapturing) { _buffer = ""; return; }
        if (_panel != null && _panel.ContainsScreenPoint(x, y)) return;   // clicking a suggestion row
        Cancel(true);
    }

    private bool HandleIdle(int vk, KeyEvent e, string? altGrChars)
    {
        switch (vk)
        {
            case NM.VK_BACK:
                if (_buffer.Length > 0) _buffer = DropLast(_buffer);
                return true;
            case NM.VK_RETURN: case NM.VK_TAB: case NM.VK_ESCAPE: case NM.VK_LEFT: case NM.VK_RIGHT: case NM.VK_UP:
            case NM.VK_DOWN: case NM.VK_DELETE: case NM.VK_HOME: case NM.VK_END: case NM.VK_PRIOR: case NM.VK_NEXT:
                _buffer = "";
                return true;
        }
        var chars = altGrChars ?? Characters(e, altGr: false);
        if (string.IsNullOrEmpty(chars)) return true;
        _buffer += chars;
        if (_buffer.Length > 64) _buffer = _buffer[^32..];
        var trig = Trigger;
        if (trig.Length > 0 && _buffer.EndsWith(trig, StringComparison.Ordinal)) BeginCapture();
        return true;
    }

    private bool HandleCapturing(int vk, KeyEvent e, string? altGrChars)
    {
        var s = _settings.Value;
        switch (vk)
        {
            case NM.VK_ESCAPE:
                Cancel(true);
                return false;
            case NM.VK_UP:
                if (Matches.Count == 0) { Cancel(true); return true; }
                Selected = (Selected - 1 + Matches.Count) % Matches.Count;
                _userNavigated = true;
                Notify();
                return false;
            case NM.VK_DOWN:
                if (Matches.Count == 0) { Cancel(true); return true; }
                Selected = (Selected + 1) % Matches.Count;
                _userNavigated = true;
                Notify();
                return false;
        }

        if ((vk == NM.VK_TAB && s.AcceptWithTab) || (vk == NM.VK_RETURN && s.AcceptWithReturn))
        {
            if (CanAccept && Selected >= 0 && Selected < Matches.Count)
            {
                var snippet = Matches[Selected];
                var typed = Graphemes(Trigger) + Graphemes(Query);
                Cancel(true);
                Defer(() => Expand(snippet, typed, ""));
                return false;
            }
            Cancel(true);
            return true;
        }

        switch (vk)
        {
            case NM.VK_BACK:
                if (Query.Length == 0)
                {
                    Cancel(false);
                    _buffer = DropLast(Trigger);
                }
                else
                {
                    Query = DropLast(Query);
                    Refresh();
                }
                return true;
            case NM.VK_LEFT: case NM.VK_RIGHT: case NM.VK_DELETE: case NM.VK_HOME: case NM.VK_END: case NM.VK_PRIOR:
            case NM.VK_NEXT: case NM.VK_RETURN: case NM.VK_TAB:
                Cancel(true);
                return true;
        }

        var chars = altGrChars ?? Characters(e, altGr: false);
        if (string.IsNullOrEmpty(chars)) return true;

        // "///mb␣" expands immediately when "mb" is an exact keyword.
        if (s.SnippetExpandMode != SnippetExpandMode.Manual && chars.Length == 1 && Delimiters.Contains(chars[0])
            && Query.Length > 0 && _store.Exact(Query) is { } exact)
        {
            var typed = Graphemes(Trigger) + Graphemes(Query);
            var suffix = chars;
            Cancel(true);
            Defer(() => Expand(exact, typed, suffix));
            return false;
        }

        // "Instantly": ///addr inserts the moment it matches — unless a longer keyword (e.g. "address") could still follow.
        if (s.SnippetExpandMode == SnippetExpandMode.Instant)
        {
            var candidate = Query + chars;
            if (_store.Exact(candidate) is { } hit && !_store.HasLongerKeyword(candidate))
            {
                var typed = Graphemes(Trigger) + Graphemes(Query);
                Cancel(true);
                Defer(() => Expand(hit, typed, ""));
                return false;   // swallow the last keystroke; it is part of the keyword
            }
        }

        Query += chars;
        Refresh();
        if (Query.Length > 48 || (Matches.Count == 0 && chars.EndsWith(' '))) Cancel(true);
        return true;
    }

    private bool CanAccept => Query.Length > 0 || _userNavigated;

    private static bool IsModifierKey(int vk) => vk is NM.VK_SHIFT or NM.VK_CONTROL or NM.VK_MENU or NM.VK_LSHIFT
        or NM.VK_RSHIFT or NM.VK_LCONTROL or NM.VK_RCONTROL or NM.VK_LMENU or NM.VK_RMENU or NM.VK_LWIN or NM.VK_RWIN
        or NM.VK_CAPITAL or NM.VK_NUMLOCK or NM.VK_SCROLL;

    private void RefreshForeground()
    {
        var fg = NM.GetForegroundWindow();
        if (fg == _lastForeground) return;
        _lastForeground = fg;
        uint pid = 0;
        _foregroundThread = fg == IntPtr.Zero ? 0 : NM.GetWindowThreadProcessId(fg, out pid);
        _foregroundIsSelf = fg != IntPtr.Zero && pid == (uint)Environment.ProcessId;
        _foregroundName = fg == IntPtr.Zero ? null : NM.ProcessNameOf(fg);
        Cancel(true);   // like NSWorkspace.didActivateApplication
    }

    /// The characters a key produces in the foreground app's keyboard layout, or null (dead keys, control chars).
    private string? Characters(KeyEvent e, bool altGr)
    {
        if (e.VkCode == NM.VK_PACKET)   // SendInput KEYEVENTF_UNICODE: the character is in the scan code
        {
            var c = (char)e.ScanCode;
            return char.IsControl(c) ? null : c.ToString();
        }
        var state = new byte[256];
        if (NM.IsKeyDown(NM.VK_SHIFT))
        {
            state[NM.VK_SHIFT] = 0x80;
            state[NM.IsKeyDown(NM.VK_RSHIFT) ? NM.VK_RSHIFT : NM.VK_LSHIFT] = 0x80;
        }
        if ((NM.GetKeyState(NM.VK_CAPITAL) & 0x0001) != 0) state[NM.VK_CAPITAL] = 0x01;
        if (altGr)
        {
            state[NM.VK_CONTROL] = 0x80;
            state[NM.VK_LCONTROL] = 0x80;
            state[NM.VK_MENU] = 0x80;
            state[NM.VK_RMENU] = 0x80;
        }
        var layout = NM.GetKeyboardLayout(_foregroundThread);
        var buf = new char[8];
        var n = NM.ToUnicodeEx(e.VkCode, e.ScanCode, state, buf, buf.Length, 0x4, layout);
        if (n <= 0) return null;   // -1 = dead key, 0 = nothing
        var s = new string(buf, 0, Math.Min(n, buf.Length));
        foreach (var ch in s) if (char.IsControl(ch)) return null;
        return s;
    }

    // ───────────── Capture state ─────────────

    private void BeginCapture()
    {
        IsCapturing = true;
        Query = "";
        Selected = 0;
        _userNavigated = false;
        Refresh();
        Defer(() => { if (IsCapturing) _hook.InstallMouse(); });   // not from inside the key hook callback
        var generation = ++_captureGeneration;
        // Locate the caret after this keystroke has been delivered.
        var t = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher) { Interval = TimeSpan.FromMilliseconds(30) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            if (!IsCapturing || generation != _captureGeneration) return;
            try
            {
                _panel ??= new SuggestionWindow(this);
                _panel.ShowNear(CaretLocator.CaretOrCursor());
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Copia suggestions: {ex}"); }
        };
        t.Start();
    }

    private void Refresh()
    {
        Matches = _store.Search(Query, 7);
        if (Selected >= Matches.Count) Selected = 0;
        if (Query.Length > 0 && !_userNavigated) Selected = 0;
        Notify();
    }

    public void Cancel(bool resetBuffer)
    {
        if (IsCapturing)
        {
            IsCapturing = false;
            _captureGeneration++;
            // Never unhook / touch windows inside a hook callback — defer.
            Defer(() =>
            {
                if (IsCapturing) return;
                _hook.UninstallMouse();
                _panel?.Hide();
            });
        }
        Query = "";
        Matches = Array.Empty<Snippet>();
        _userNavigated = false;
        if (resetBuffer) _buffer = "";
        Notify();
    }

    /// Clicking a suggestion row.
    public void Accept(Snippet snippet)
    {
        var typed = Graphemes(Trigger) + Graphemes(Query);
        Cancel(true);
        Defer(() => Expand(snippet, typed, ""));
    }

    private void Notify()
    {
        if (_notifyQueued) return;
        _notifyQueued = true;
        _dispatcher.InvokeAsync(() =>
        {
            _notifyQueued = false;
            try { _panel?.Refresh(); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
            StateChanged?.Invoke();
        });
    }

    private void Defer(Action action) => _dispatcher.InvokeAsync(() =>
    {
        try { action(); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Copia snippet engine: {ex}"); }
    });

    // ───────────── Expansion ─────────────

    private async void Expand(Snippet snippet, int erase, string suffix)
    {
        try
        {
            // Remember the app being typed into: a vault prompt for a protected snippet may take focus.
            _paste.RememberForeground();
            string? content;
            if (snippet.NeedsVault)
            {
                if (ResolveProtected == null) return;
                try { content = await ResolveProtected(snippet); }
                catch { content = null; }
                if (content == null) return;   // the resolver shows why
            }
            else
            {
                content = snippet.Content;
            }
            InsertContent(content, snippet, erase, suffix);
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Copia expand failed: {ex}"); }
    }

    private void InsertContent(string content, Snippet snippet, int erase, string suffix)
    {
        string? clip = null;
        try { if (WinClipboard.ContainsText()) clip = WinClipboard.GetText(); } catch { }
        var (text, offset) = Placeholders.ExpandFor(snippet, content, clip);
        _paste.Insert(text + suffix, erase, offset > 0 ? offset + Graphemes(suffix) : 0);
        _store.MarkUsed(snippet.Id);
    }

    // ───────────── Text helpers ─────────────

    private static int Graphemes(string s) => string.IsNullOrEmpty(s) ? 0 : new StringInfo(s).LengthInTextElements;

    private static string DropLast(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var si = new StringInfo(s);
        return si.LengthInTextElements <= 1 ? "" : si.SubstringByTextElements(0, si.LengthInTextElements - 1);
    }
}

using System.Diagnostics;
using System.IO;
using System.Windows;
using Copia.Backup;
using Copia.Bridge;
using Copia.Clipboard;
using Copia.Core;
using Copia.Platform;
using Copia.Snippets;
using Copia.Vault;

namespace Copia.UI;

public enum Section { Clipboard, Snippets, Vault, Settings }

/// Owns every service and the actions shared by the tray, quick panel and main window.
public sealed class AppServices
{
    public static AppServices Current { get; private set; } = null!;

    public SettingsStore Settings { get; }
    public ClipboardStore Clipboard { get; }
    public ClipboardMonitor Monitor { get; }
    public PasteService Paste { get; }
    public SnippetStore Snippets { get; }
    public SnippetEngine Engine { get; }
    public VaultStore Vault { get; }
    public BackupService Backup { get; }
    public BridgeHandler BridgeHandler { get; }
    public HotkeyManager Hotkeys { get; }
    private BridgeServer? _bridgeServer;

    public QuickPanel Panel { get; private set; } = null!;
    public MainWindow? Main { get; private set; }
    public TrayIcon Tray { get; private set; } = null!;

    // navigation state shared by the main window pages
    public Section Section = Section.Clipboard;
    public Guid? SelectedClip, SelectedSnippet, SelectedVault;
    public Snippet? SnippetDraft;
    public VaultItem? VaultDraft;
    public string SettingsTab = "general";
    public CopiaBackup? PendingRestore;

    public AppServices()
    {
        Current = this;
        Settings = new SettingsStore();
        Clipboard = new ClipboardStore();
        Paste = new PasteService();
        Monitor = new ClipboardMonitor(Clipboard, Settings);
        Snippets = new SnippetStore();
        Engine = new SnippetEngine(Snippets, Settings, Paste);
        Vault = new VaultStore(Settings);
        Backup = new BackupService(Settings, Clipboard, Snippets, Vault);
        BridgeHandler = new BridgeHandler(Vault, Paste, Settings);
        Hotkeys = new HotkeyManager();
    }

    public void Start(bool background)
    {
        ThemeManager.Init(Settings.Value.Theme, () => { Main?.Rebuild(); Panel?.Rebuild(); });
        Clipboard.LimitProvider = () => Settings.Value.HistoryLimit;
        Clipboard.PinnedOnTopProvider = () => Settings.Value.PinnedOnTop;
        Clipboard.ApplyLimit();
        Paste.InternalWrite += () => Monitor.SkipNext();
        Engine.ResolveProtected = ResolveProtectedAsync;
        BridgeHandler.ShowUnlockUI = () => Panel.Show(PanelMode.Vault);
        Vault.LockChanged += locked =>
        {
            if (locked) VaultDraft = null;
            if (!locked) Application.Current.Dispatcher.BeginInvoke(OfferQuickUnlock, System.Windows.Threading.DispatcherPriority.Background);
        };
        Settings.Changed += SettingsChanged;

        Panel = new QuickPanel(this);
        Tray = new TrayIcon(this);

        Vault.AutoUnlockIfKept();
        Vault.ResumeAfterQuickRestart();
        Monitor.Start();
        Engine.Start();
        ApplyHotkeys();

        _bridgeServer = new BridgeServer(msg => BridgeHandler.Handle(msg));
        _bridgeServer.Start();
        if (Settings.Value.BrowserIntegrationEnabled)
        {
            try { NativeHostInstaller.InstallAll(); NativeHostInstaller.ExportExtension(); } catch (Exception e) { Debug.WriteLine(e); }
        }
        if (Settings.Value.LaunchAtLogin && !Autostart.IsEnabled) Autostart.Set(true);
        Backup.StartSchedule();

        if (!Settings.Value.OnboardingDone) OpenMain(Section.Clipboard, onboarding: true);
        else if (!background) OpenMain();
    }

    public void Shutdown()
    {
        if (Settings.Value.ClearUnpinnedOnQuit) Clipboard.Clear(keepPinned: true);
        Clipboard.Flush(); Snippets.Flush(); Settings.Flush();
        Vault.RememberForQuickRestart();
        Vault.Lock();
        _bridgeServer?.Stop();
        Engine.Stop();
        Hotkeys.Dispose();
        Tray.Dispose();
    }

    private void SettingsChanged(AppSettings old, AppSettings now)
    {
        if (old.Theme != now.Theme) { ThemeManager.Apply(now.Theme); Main?.Rebuild(); Panel.Rebuild(); }
        if (!old.WinHotkeyClipboard.SameAs(now.WinHotkeyClipboard) || !old.WinHotkeySnippets.SameAs(now.WinHotkeySnippets)
            || !old.WinHotkeyVault.SameAs(now.WinHotkeyVault) || !old.WinHotkeyCodes.SameAs(now.WinHotkeyCodes)) ApplyHotkeys();
        if (old.HistoryLimit != now.HistoryLimit || old.PinnedOnTop != now.PinnedOnTop) Clipboard.ApplyLimit();
        if (old.SnippetsEnabled != now.SnippetsEnabled) { if (now.SnippetsEnabled) Engine.Start(); else Engine.Stop(); }
        if (old.SnippetTrigger != now.SnippetTrigger) Engine.Cancel(true);
        if (old.LaunchAtLogin != now.LaunchAtLogin) Autostart.Set(now.LaunchAtLogin);
        if (old.BrowserIntegrationEnabled != now.BrowserIntegrationEnabled)
        {
            if (now.BrowserIntegrationEnabled) NativeHostInstaller.InstallAll(); else NativeHostInstaller.UninstallAll();
        }
        if (old.QuickUnlockEnabled != now.QuickUnlockEnabled || old.KeepVaultUnlocked != now.KeepVaultUnlocked)
        {
            if (now.QuickUnlockEnabled || now.KeepVaultUnlocked) Vault.StoreKeyForQuickAccess(); else Vault.ForgetQuickAccessKey();
        }
    }

    public void ApplyHotkeys()
    {
        var s = Settings.Value;
        bool ok = true;
        ok &= Hotkeys.Register(1, s.WinHotkeyClipboard, () => Panel.Toggle(PanelMode.Clipboard));
        ok &= Hotkeys.Register(2, s.WinHotkeySnippets, () => Panel.Toggle(PanelMode.Snippets));
        ok &= Hotkeys.Register(3, s.WinHotkeyVault, () => Panel.Toggle(PanelMode.Vault));
        ok &= Hotkeys.Register(4, s.WinHotkeyCodes, () => Panel.Toggle(PanelMode.Codes));
        if (!ok) Toast.Show("A shortcut is already used by another app — change it in Settings", Ui.G.Warn, 3);
    }

    // ── Navigation ──

    public void OpenMain(Section? section = null, bool onboarding = false)
    {
        if (section is Section s) Section = s;
        Main ??= new MainWindow(this);
        Main.ShowAndActivate();
        Main.Rebuild();
        if (onboarding) Main.ShowOnboarding();
    }

    public void OpenSettings(string tab = "general") { SettingsTab = tab; OpenMain(Section.Settings); }

    // ── Clipboard actions ──

    public void Copy(ClipItem item, bool plain = false)
    {
        Paste.Write(item, plain);
        Clipboard.MarkUsed(item.Id);
    }

    /// From the panel or tray: paste into the app that was in front before Copia showed up.
    public void PasteItem(ClipItem item, bool plain)
    {
        var direct = Settings.Value.PasteDirectly;
        var pasted = Paste.Paste(item, plain, direct);
        Clipboard.MarkUsed(item.Id);
        if (!direct) Toast.Show("Copied");
        else if (!pasted) Toast.Show("Copied — press Ctrl+V", Ui.G.Copy, 2.2);
    }

    public void PasteText(string text)
    {
        Paste.WriteText(text);
        if (Settings.Value.PasteDirectly && Paste.RestoreForeground()) Paste.PostPaste(); else Toast.Show("Copied");
    }

    public void SaveAsSnippet(ClipItem item)
    {
        SnippetDraft = new Snippet { Title = item.DisplayTitle.Length > 40 ? item.DisplayTitle[..40] : item.DisplayTitle, Content = item.Text ?? "" };
        SelectedSnippet = null;
        OpenMain(Section.Snippets);
    }

    /// Turns a vault field into a snippet typed anywhere with the trigger (e.g. ///github-pw).
    /// The snippet is *linked*: it stores no copy and always types the field's current value from the vault.
    public void SaveVaultFieldAsSnippet(VaultItem item, string field)
    {
        if (string.IsNullOrEmpty(item.ValueOf(field))) return;
        var label = item.LabelOf(field);
        SnippetDraft = new Snippet
        {
            Keyword = Snippet.SuggestedKeyword(item.Title, label, k => Snippets.IsKeywordTaken(k, null)),
            Title = $"{item.Title} · {label}", Folder = "Vault",
            VaultLink = new VaultLink { ItemId = item.Id, Field = field }
        };
        SelectedSnippet = null;
        OpenMain(Section.Snippets);
    }

    public void MoveToVault(ClipItem item)
    {
        VaultDraft = new VaultItem { Kind = VaultItemKind.Note, Title = item.DisplayTitle.Length > 40 ? item.DisplayTitle[..40] : item.DisplayTitle, Notes = item.Text ?? "" };
        SelectedVault = null;
        OpenMain(Section.Vault);
    }

    public async void RecognizeText(ClipItem item)
    {
        if (item.ImageFile == null) return;
        var text = await Ocr.RecognizeAsync(ImageStore.PathOf(item.ImageFile));
        if (string.IsNullOrWhiteSpace(text)) { Toast.Show("No text found in image", Ui.G.Warn); return; }
        Clipboard.Insert(new ClipItem { Kind = ClipKind.Text, Text = text, Hash = ClipItem.HashOf(text), SourceAppName = "Text from image", SourceBundleId = "Copia" });
        Paste.WriteText(text);
        Toast.Show("Text extracted and copied", Ui.G.Text);
    }

    // ── Vault actions ──

    public void CopySecret(string value, string label)
    {
        if (string.IsNullOrEmpty(value)) return;
        var secs = Settings.Value.ClipboardClearSeconds;
        Paste.CopySecret(value, secs);
        Vault.Touch();
        Toast.Show(secs > 0 ? $"{label} copied · clears in {secs}s" : $"{label} copied", Ui.G.Key);
    }

    /// Content for a snippet: plain, protected (sealed) or linked (read live from the vault).
    /// Unlocks with Windows Hello when it can; shows a toast and returns null when it can't.
    public async Task<string?> ResolveSnippetAsync(Snippet s)
    {
        if (!s.NeedsVault) return s.Content;
        if (Vault.IsUnlocked) return VaultContent(s);
        if (Vault.CanQuickUnlock && await Vault.QuickUnlockAsync()) return VaultContent(s);
        Toast.Show("Unlock the vault to use this snippet", Ui.G.Lock);
        Panel.Show(PanelMode.Vault);
        return null;
    }

    private Task<string?> ResolveProtectedAsync(Snippet s) => ResolveSnippetAsync(s);

    private string? VaultContent(Snippet s)
    {
        if (s.VaultLink is { } link)
        {
            var item = Vault.Items.FirstOrDefault(i => i.Id == link.ItemId);
            if (item == null) { Toast.Show("The vault item this snippet links to was deleted", Ui.G.Warn); return null; }
            var v = item.ValueOf(link.Field);
            if (string.IsNullOrEmpty(v)) { Toast.Show($"“{item.Title}” has no {item.LabelOf(link.Field).ToLowerInvariant()} now", Ui.G.Warn); return null; }
            Vault.MarkUsed(item.Id);
            return v;
        }
        if (s.SealedContent != null && Vault.OpenString(s.SealedContent) is { } plain) return plain;
        Toast.Show("Couldn't open this protected snippet", Ui.G.Warn);
        return null;
    }

    /// "GitHub · Password" for a linked snippet (needs the vault unlocked; item names are encrypted).
    public string? LinkDescription(VaultLink link)
    {
        if (!Vault.IsUnlocked) return null;
        var item = Vault.Items.FirstOrDefault(i => i.Id == link.ItemId);
        return item == null ? "Deleted vault item" : $"{item.Title} · {item.LabelOf(link.Field)}";
    }

    /// After the first password unlock, offer the faster ways in — once.
    private async void OfferQuickUnlock()
    {
        var s = Settings.Value;
        if (!Vault.IsUnlocked || s.QuickUnlockOffered || s.QuickUnlockEnabled || s.KeepVaultUnlocked) return;
        var hello = await VaultStore.IsQuickUnlockAvailableAsync();
        Settings.Update(x => x.QuickUnlockOffered = true);
        var msg = (hello
                ? "Quick Unlock opens your vault with Windows Hello — fingerprint, face or your Windows PIN — like a passkey, instead of the master password.\n\n"
                : "")
            + "Or keep the vault unlocked whenever you're signed in to Windows.";
        var choice = Dialogs.Choose(Main, "Unlock faster next time?", msg,
            hello ? new[] { "Use Windows Hello", "Keep vault unlocked", "Not now" } : new[] { "Keep vault unlocked", "Not now" });
        var picked = choice < 0 ? "" : (hello ? new[] { "hello", "keep", "" } : new[] { "keep", "" })[choice];
        if (picked == "hello") { Settings.Update(x => { x.QuickUnlockEnabled = true; x.RequirePasswordOnLaunch = false; }); Toast.Show("Quick Unlock is on", Ui.G.Hello); }
        else if (picked == "keep") { Settings.Update(x => x.KeepVaultUnlocked = true); Toast.Show("Vault stays unlocked while you're signed in", Ui.G.Unlock); }
    }

    public static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url.Contains("://") ? url : "https://" + url) { UseShellExecute = true }); } catch { }
    }

    public static void Reveal(string path)
    {
        try
        {
            if (Directory.Exists(path)) Process.Start("explorer.exe", $"\"{path}\"");
            else Process.Start("explorer.exe", $"/select,\"{path}\"");
        }
        catch { }
    }
}

/// On-device OCR via Windows.Media.Ocr.
public static class Ocr
{
    public static async Task<string?> RecognizeAsync(string imagePath)
    {
        try
        {
            var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(imagePath);
            using var stream = await file.OpenAsync(Windows.Storage.FileAccessMode.Read);
            var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream);
            using var bitmap = await decoder.GetSoftwareBitmapAsync(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied);
            var engine = Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages();
            if (engine == null) return null;
            var result = await engine.RecognizeAsync(bitmap);
            return string.Join("\n", result.Lines.Select(l => l.Text));
        }
        catch { return null; }
    }
}

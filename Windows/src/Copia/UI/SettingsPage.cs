using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Copia.Backup;
using Copia.Bridge;
using Copia.Core;
using Copia.Platform;
using Copia.Vault;

namespace Copia.UI;

public sealed class SettingsPage : Page
{
    public SettingsPage(AppServices s) : base(s) { }

    private AppSettings V => S.Settings.Value;
    private void Set(Action<AppSettings> a) => S.Settings.Update(a);

    protected override void Render()
    {
        var root = new DockPanel();
        var header = MainWindow.Header("Settings", "");
        DockPanel.SetDock(header, Dock.Top); root.Children.Add(header);
        var tabs = new WrapPanel { Margin = new Thickness(22, 0, 22, 12) };
        foreach (var (id, label) in new[] { ("general", "General"), ("clipboard", "Clipboard"), ("snippets", "Snippets"), ("vault", "Vault"), ("browser", "Browser"), ("backup", "Backup"), ("about", "About") })
        { var ii = id; tabs.Children.Add(Ui.Pill(label, S.SettingsTab == id, () => { S.SettingsTab = ii; Render(); })); }
        DockPanel.SetDock(tabs, Dock.Top); root.Children.Add(tabs);
        var body = new StackPanel { Margin = new Thickness(22, 4, 22, 30), MaxWidth = 780, HorizontalAlignment = HorizontalAlignment.Left };
        switch (S.SettingsTab)
        {
            case "clipboard": Clipboard(body); break;
            case "snippets": Snippets(body); break;
            case "vault": Vault(body); break;
            case "browser": Browser(body); break;
            case "backup": Backup(body); break;
            case "about": About(body); break;
            default: General(body); break;
        }
        var wrap = new Border { Child = Ui.Scroll(body) };
        wrap.SetResourceReference(Border.BorderBrushProperty, "Border");
        wrap.BorderThickness = new Thickness(0, 1, 0, 0);
        root.Children.Add(wrap);
        Content = root;
    }

    private static FrameworkElement Card(params UIElement[] rows)
    {
        var col = new StackPanel();
        for (var i = 0; i < rows.Length; i++)
        {
            if (i > 0) { var d = Ui.Divider(); d.Margin = new Thickness(0, 2, 0, 2); col.Children.Add(d); }
            col.Children.Add(rows[i]);
        }
        var c = Ui.Card(col, 14);
        c.Margin = new Thickness(0, 0, 0, 14);
        return c;
    }

    private static Ui.Switch Toggle(bool on, Action<bool> changed) { var s = new Ui.Switch(on); s.Toggled += changed; return s; }

    // ── General ──
    private void General(StackPanel b)
    {
        b.Children.Add(Ui.SectionTitle("Appearance"));
        var themes = new WrapPanel { Margin = new Thickness(0, 0, 0, 14) };
        foreach (var id in ThemeCards.Ids) themes.Children.Add(ThemeCards.Card(id, V.Theme, 196, x => Set(v => v.Theme = x)));
        b.Children.Add(themes);

        b.Children.Add(Ui.SectionTitle("Shortcuts"));
        b.Children.Add(Card(
            Ui.SettingRow("Clipboard history", "Open the quick panel anywhere", new HotkeyRecorder(S, V.WinHotkeyClipboard, c => Set(x => x.WinHotkeyClipboard = c))),
            Ui.SettingRow("Snippets", "Search and insert snippets", new HotkeyRecorder(S, V.WinHotkeySnippets, c => Set(x => x.WinHotkeySnippets = c))),
            Ui.SettingRow("2FA codes (Authenticator)", "Type a one-time code into the app you're using", new HotkeyRecorder(S, V.WinHotkeyCodes, c => Set(x => x.WinHotkeyCodes = c))),
            Ui.SettingRow("Vault", "Find a password, copy a 2FA code, fill a login", new HotkeyRecorder(S, V.WinHotkeyVault, c => Set(x => x.WinHotkeyVault = c)))));

        b.Children.Add(Ui.SectionTitle("Behaviour"));
        b.Children.Add(Card(
            Ui.SettingRow("Start with Windows", "Copia waits in the notification area", Toggle(V.LaunchAtLogin, on => Set(x => x.LaunchAtLogin = on))),
            Ui.SettingRow("Quick panel position", null, Ui.Choice(new[] { (PanelPosition.Cursor, "Near mouse pointer"), (PanelPosition.Center, "Center of screen"), (PanelPosition.LastPosition, "Where I last left it") }, V.PanelPosition, v => Set(x => x.PanelPosition = v), 200))));

        b.Children.Add(Ui.SectionTitle("Tip"));
        b.Children.Add(Card(Ui.Text("Windows has its own clipboard history on Win+V. Copia keeps far more, adds images, tags, snippets and a vault — and its shortcut (Ctrl+Alt+V by default) doesn't clash with Win+V.", 12, null, "TextSecondary", wrap: true)));
    }

    // ── Clipboard ──
    private void Clipboard(StackPanel b)
    {
        b.Children.Add(Ui.SectionTitle("History"));
        var presets = AppSettings.HistoryPresets.Union(new[] { V.HistoryLimit }).OrderBy(x => x).Select(x => (x, x.ToString()));
        b.Children.Add(Card(
            Ui.SettingRow("Items to keep", "Pinned items don't count and are never removed.", Ui.Choice(presets, V.HistoryLimit, v => Set(x => x.HistoryLimit = v), 100)),
            Ui.SettingRow("Items shown in the tray menu", "Click the tray icon to see them; 1–9 pastes, Shift pastes plain text.",
                Ui.Choice(new[] { 10, 15, 20, 30, 40, 50 }.Select(x => (x, x.ToString())), V.MenuItemCount, v => Set(x => x.MenuItemCount = v), 80)),
            Ui.SettingRow("Keep pinned items on top", null, Toggle(V.PinnedOnTop, on => Set(x => x.PinnedOnTop = on))),
            Ui.SettingRow("Paste directly into the active app", "Otherwise items are only copied and you press Ctrl+V.", Toggle(V.PasteDirectly, on => Set(x => x.PasteDirectly = on))),
            Ui.SettingRow("Clear unpinned history when quitting", null, Toggle(V.ClearUnpinnedOnQuit, on => Set(x => x.ClearUnpinnedOnQuit = on)))));

        b.Children.Add(Ui.SectionTitle("What to capture"));
        b.Children.Add(Card(
            Ui.SettingRow("Images", $"Screenshots and copied pictures · currently {Ui.Bytes(S.Clipboard.ImageBytes)}", Toggle(V.CaptureImages, on => Set(x => x.CaptureImages = on))),
            Ui.SettingRow("Skip images larger than", null, Ui.Choice(new[] { 2, 5, 10, 25, 50 }.Select(x => (x, $"{x} MB")), V.MaxImageMB, v => Set(x => x.MaxImageMB = v), 90)),
            Ui.SettingRow("Files from Explorer", null, Toggle(V.CaptureFiles, on => Set(x => x.CaptureFiles = on))),
            Ui.SettingRow("Keep formatting (rich text)", "Shift+Enter always pastes plain text.", Toggle(V.CaptureRichText, on => Set(x => x.CaptureRichText = on)))));

        b.Children.Add(Ui.SectionTitle("Privacy"));
        var apps = new StackPanel();
        void drawApps()
        {
            apps.Children.Clear();
            foreach (var a in V.IgnoredApps.ToList())
            {
                var aa = a;
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                var rm = Ui.IconButton(Ui.G.Delete, () => { Set(x => x.IgnoredApps.RemoveAll(i => i.BundleId == aa.BundleId)); drawApps(); }, "Remove", "TextTertiary", 11);
                DockPanel.SetDock(rm, Dock.Right); row.Children.Add(rm);
                row.Children.Add(Ui.Row(Ui.Text(a.Name, 12.5), new Border { Width = 8 }, Ui.Text(a.BundleId + ".exe", 10.5, null, "TextTertiary")));
                apps.Children.Add(row);
            }
            var add = Ui.Button("Add app…", () =>
            {
                if (Dialogs.OpenFile("Programs (*.exe)|*.exe", Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)) is { } exe)
                {
                    var name = System.IO.Path.GetFileNameWithoutExtension(exe);
                    var desc = System.Diagnostics.FileVersionInfo.GetVersionInfo(exe).FileDescription;
                    Set(x => { if (!x.IgnoredApps.Any(i => i.BundleId.Equals(name, StringComparison.OrdinalIgnoreCase))) x.IgnoredApps.Add(new AppRef { BundleId = name, Name = string.IsNullOrWhiteSpace(desc) ? name : desc! }); });
                    drawApps();
                }
            }, glyph: Ui.G.Add);
            add.HorizontalAlignment = HorizontalAlignment.Left; add.Margin = new Thickness(0, 6, 0, 0);
            apps.Children.Add(add);
        }
        drawApps();
        b.Children.Add(Card(
            Ui.SettingRow("Sensitive data", "Card numbers, API keys, tokens and private keys are detected automatically. Passwords copied from password managers are never saved.",
                Ui.Choice(new[] { (SensitiveHandling.Keep, "Keep like any other item"), (SensitiveHandling.Expire, "Keep briefly, then delete"), (SensitiveHandling.Skip, "Never save") }, V.SensitiveHandling, v => Set(x => x.SensitiveHandling = v), 210)),
            Ui.SettingRow("Delete sensitive items after", null, Ui.Choice(new[] { 30, 60, 120, 300, 900, 3600 }.Select(x => (x, x < 60 ? $"{x} sec" : $"{x / 60} min")), V.SensitiveExpirySeconds, v => Set(x => x.SensitiveExpirySeconds = v), 100)),
            Ui.Col(6, Ui.Text("Never capture from these apps", 13, FontWeights.Medium), apps)));
        var clear = Ui.Button("Clear history…", () => { if (Dialogs.Confirm(Owner, "Clear all unpinned clipboard items?", "This can't be undone.", "Clear")) S.Clipboard.Clear(true); }, Ui.Kind.Danger);
        clear.HorizontalAlignment = HorizontalAlignment.Left;
        b.Children.Add(clear);
    }

    // ── Snippets ──
    private void Snippets(StackPanel b)
    {
        var trigger = V.SnippetTrigger;
        var (field, get, set) = Ui.Field("Trigger", trigger, null, "///", mono: true);
        field.Width = 120;
        var presets = Ui.Choice(new[] { "///", "@@@", "--", ";;", ",,", "::", @"\\" }.Select(p => (p, p)), trigger, p => set(p), 90);
        var apply = Ui.Button("Apply", () =>
        {
            var t = get().Trim();
            if (t.Length is < 2 or > 6) { Toast.Show("Trigger must be 2–6 characters", Ui.G.Warn); return; }
            Set(x => x.SnippetTrigger = t);
            Toast.Show($"Trigger set to {t}");
        });
        b.Children.Add(Ui.SectionTitle("Expansion"));
        b.Children.Add(Card(
            Ui.SettingRow("Expand snippets while typing", "Works in every app.", Toggle(V.SnippetsEnabled, on => Set(x => x.SnippetsEnabled = on))),
            Ui.SettingRow("Trigger", "Characters you type before a keyword. Pick something you never type by accident.", Ui.Row(field, new Border { Width = 8 }, presets, new Border { Width = 8 }, apply)),
            Ui.SettingRow("Insert the snippet", $"e.g. {V.SnippetTrigger}addr — “Instantly” inserts the moment the keyword matches (when no longer keyword starts the same way).",
                Ui.Choice(new[] { (SnippetExpandMode.Instant, "Instantly when the keyword matches"), (SnippetExpandMode.Delimiter, "After a space or punctuation"), (SnippetExpandMode.Manual, "Only when I press Tab or Enter") }, V.SnippetExpandMode, v => Set(x => x.SnippetExpandMode = v), 260)),
            Ui.SettingRow("Accept suggestion with Tab", null, Toggle(V.AcceptWithTab, on => Set(x => x.AcceptWithTab = on))),
            Ui.SettingRow("Accept suggestion with Enter", null, Toggle(V.AcceptWithReturn, on => Set(x => x.AcceptWithReturn = on)))));
        b.Children.Add(Card(Ui.SettingRow("Status", null, Ui.Text(S.Engine.IsRunning ? $"Listening for {V.SnippetTrigger}" : "Not running", 12.5, FontWeights.Medium, S.Engine.IsRunning ? "Success" : "Warning"))));
    }

    // ── Vault ──
    private async void Vault(StackPanel b)
    {
        var hello = await VaultStore.IsQuickUnlockAvailableAsync();
        b.Children.Add(Ui.SectionTitle("Unlocking"));
        var quick = Toggle(V.QuickUnlockEnabled, on =>
        {
            if (on && !S.Vault.IsUnlocked) { Toast.Show("Unlock the vault first", Ui.G.Lock); Render(); return; }
            if (on && !S.Vault.StoreKeyForQuickAccess()) { Toast.Show("Couldn't store the key", Ui.G.Warn); Render(); return; }
            Set(x => x.QuickUnlockEnabled = on); Render();
        });
        var keep = Toggle(V.KeepVaultUnlocked, on =>
        {
            if (on && !S.Vault.IsUnlocked) { Toast.Show("Unlock the vault first", Ui.G.Lock); Render(); return; }
            if (on) S.Vault.StoreKeyForQuickAccess();
            Set(x => x.KeepVaultUnlocked = on); Render();
        });
        var rows = new List<UIElement>
        {
            Ui.SettingRow("Quick Unlock (Windows Hello)", hello ? "Like a passkey: open the vault with your fingerprint, face or Windows PIN instead of the master password." : "Set up Windows Hello (Settings → Accounts → Sign-in options) to use this.", quick),
        };
        if (V.QuickUnlockEnabled) rows.Add(Ui.SettingRow("Ask for the master password once after each restart", "Extra safety; Quick Unlock works after that.", Toggle(V.RequirePasswordOnLaunch, on => Set(x => x.RequirePasswordOnLaunch = on))));
        rows.Add(Ui.SettingRow("Keep vault unlocked", "Never lock while you're signed in to Windows. Convenient, but anyone using your Windows account can open your passwords.", keep));
        if (!V.KeepVaultUnlocked)
        {
            rows.Add(Ui.SettingRow("Auto-lock after inactivity", null, Ui.Choice(new[] { 1, 5, 15, 30, 60, 240, 0 }.Select(m => (m, m == 0 ? "Never" : m < 60 ? $"{m} min" : $"{m / 60} h")), V.AutoLockMinutes, v => Set(x => x.AutoLockMinutes = v), 110)));
            rows.Add(Ui.SettingRow("Lock when the PC sleeps or locks", null, Toggle(V.LockOnSleep, on => Set(x => x.LockOnSleep = on))));
        }
        rows.Add(Ui.SettingRow("Clear copied passwords after", null, Ui.Choice(new[] { 10, 20, 30, 60, 90, 0 }.Select(x => (x, x == 0 ? "Never" : $"{x} sec")), V.ClipboardClearSeconds, v => Set(x => x.ClipboardClearSeconds = v), 100)));
        b.Children.Add(Card(rows.ToArray()));
        if (!quick.IsEnabled) { }
        if (!hello) quick.IsEnabled = V.QuickUnlockEnabled;

        if (S.Vault.IsUnlocked)
        {
            b.Children.Add(Ui.SectionTitle("Change master password"));
            string cur = "", nw = "", conf = "";
            var meter = new StrengthMeter();
            var msg = Ui.Text("", 11.5, null, "TextSecondary");
            var (f1, _, _) = Ui.Field("Current", "", v => cur = v, secret: true);
            var (f2, _, _) = Ui.Field("New", "", v => { nw = v; meter.Update(v); }, secret: true);
            var (f3, _, _) = Ui.Field("Confirm new", "", v => conf = v, secret: true);
            var change = Ui.Button("Change password", async () =>
            {
                if (nw.Length < 10 || nw != conf) { msg.Text = "New password must be 10+ characters and match."; return; }
                try { await S.Vault.ChangePasswordAsync(cur, nw); if (V.QuickUnlockEnabled || V.KeepVaultUnlocked) S.Vault.StoreKeyForQuickAccess(); msg.Text = "Master password changed."; }
                catch (Exception e) { msg.Text = e.Message; }
            }, Ui.Kind.Primary);
            var row = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
            DockPanel.SetDock(change, Dock.Right); row.Children.Add(change); row.Children.Add(msg);
            b.Children.Add(Card(Ui.Col(10, f1, f2, meter, f3, row)));

            b.Children.Add(Ui.SectionTitle("Import & export"));
            b.Children.Add(Card(Ui.Col(10,
                Ui.Text("Bring in passwords from Google, Chrome, Edge, Firefox, Apple, Bitwarden, 1Password, LastPass — and 2FA codes from Google Authenticator.", 12, null, "TextSecondary", wrap: true),
                Ui.Row(Ui.Button("Import passwords…", () => ImportSheet.Show(S, Owner, 0), glyph: Ui.G.Import), new Border { Width = 8 },
                       Ui.Button("Import 2FA codes…", () => ImportSheet.Show(S, Owner, 1), glyph: Ui.G.Qr), new Border { Width = 8 },
                       Ui.Button("2FA backup as QR…", () => QrBackupWindow.Show(S, Owner), glyph: Ui.G.Qr)),
                Ui.Row(Ui.Button("Export unencrypted JSON…", ExportPlain, Ui.Kind.Danger, Ui.G.Warn)),
                Ui.Text("Tip: the encrypted vault is already included in every backup — see the Backup tab.", 11, null, "TextTertiary"))));
        }
        else
        {
            b.Children.Add(Card(Ui.Text(S.Vault.State == VaultState.Missing ? "Create a vault on the Vault screen to unlock more options." : "Unlock the vault to change your master password or import passwords.", 12, null, "TextSecondary", wrap: true)));
        }
    }

    private async void ExportPlain()
    {
        if (Dialogs.AskPassword(Owner, "Export an unencrypted copy?", "Anyone who opens the file can read every password. Enter your master password to continue.") is not { } pw) return;
        if (!await S.Vault.VerifyAsync(pw)) { Toast.Show("Wrong master password", Ui.G.Warn); return; }
        if (Dialogs.SaveFile("JSON (*.json)|*.json", "copia-vault-UNENCRYPTED.json") is not { } path) return;
        try { S.Backup.ExportPlainVault(path); Toast.Show("Exported — keep it safe and delete it after use", Ui.G.Check, 3); AppServices.Reveal(path); }
        catch (Exception e) { Toast.Show(e.Message, Ui.G.Warn); }
    }

    // ── Browser ──
    private void Browser(StackPanel b)
    {
        b.Children.Add(Ui.SectionTitle("Browser extension"));
        var steps = Ui.Col(6,
            Ui.Text("1. Click “Prepare extension” — the folder opens in Explorer.", 12, null, "TextSecondary", wrap: true),
            Ui.Text("2. In Chrome or Edge open chrome://extensions (edge://extensions) and turn on Developer mode.", 12, null, "TextSecondary", wrap: true),
            Ui.Text("3. Click “Load unpacked” and choose the ChromeExtension folder.", 12, null, "TextSecondary", wrap: true),
            Ui.Text("4. Pin Copia in the toolbar. Ctrl+Shift+L fills a login, Alt+Shift+O fills the 2FA code.", 12, null, "TextSecondary", wrap: true));
        b.Children.Add(Card(
            Ui.SettingRow("Allow the browser extension to use the vault", "The extension talks only to this app through a private local channel. Nothing goes to the internet.",
                Toggle(V.BrowserIntegrationEnabled, on => Set(x => x.BrowserIntegrationEnabled = on))),
            Ui.Col(10, Ui.Text("Install (one time)", 13, FontWeights.SemiBold), steps,
                Ui.Row(Ui.Button("Prepare extension", () =>
                {
                    NativeHostInstaller.InstallAll();
                    if (NativeHostInstaller.ExportExtension() is { } dir) AppServices.Reveal(dir); else Toast.Show("Extension files are missing next to Copia.exe", Ui.G.Warn);
                }, Ui.Kind.Primary, Ui.G.Folder), new Border { Width = 8 },
                Ui.Button("Open chrome://extensions", () =>
                {
                    try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("chrome", "chrome://extensions") { UseShellExecute = true }); }
                    catch { Toast.Show("Open chrome://extensions in your browser", Ui.G.Info); }
                }, glyph: Ui.G.Globe)))));

        b.Children.Add(Ui.SectionTitle("Connected browsers"));
        var list = new StackPanel();
        foreach (var br in NativeHostInstaller.Browsers.Where(NativeHostInstaller.IsInstalled))
        {
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var ok = NativeHostInstaller.IsConnected(br);
            var st = Ui.Text(ok ? "Ready" : "Not set up", 11.5, FontWeights.Medium, ok ? "Success" : "TextTertiary");
            DockPanel.SetDock(st, Dock.Right); row.Children.Add(st);
            row.Children.Add(Ui.Text(br.Name, 12.5));
            list.Children.Add(row);
        }
        if (list.Children.Count == 0) list.Children.Add(Ui.Text("No Chromium browser found.", 12, null, "TextSecondary"));
        var repair = Ui.Button("Repair connection", () =>
        {
            var done = NativeHostInstaller.InstallAll();
            Toast.Show(done.Count == 0 ? "No browsers found" : "Connected: " + string.Join(", ", done));
            Render();
        });
        repair.HorizontalAlignment = HorizontalAlignment.Left; repair.Margin = new Thickness(0, 8, 0, 0);
        list.Children.Add(repair);
        b.Children.Add(Card(list));
    }

    // ── Backup ──
    private void Backup(StackPanel b)
    {
        var last = V.LastBackupAt is DateTime d ? $"Last backup {Ui.Relative(d)} ago" : "No backup yet";
        b.Children.Add(Ui.SectionTitle("Automatic backups"));
        b.Children.Add(Card(
            Ui.SettingRow("Back up automatically", last, Toggle(V.AutoBackupEnabled, on => Set(x => x.AutoBackupEnabled = on))),
            Ui.SettingRow("How often", null, Ui.Choice(new[] { (BackupFrequency.Daily, "Daily"), (BackupFrequency.Weekly, "Weekly") }, V.BackupFrequency, v => Set(x => x.BackupFrequency = v), 110)),
            Ui.SettingRow("Format", "Plain JSON files you can read, version and move — the same format as Copia for Mac.",
                Ui.Choice(new[] { (BackupMode.Combined, "One combined file"), (BackupMode.Separate, "Separate file per section") }, V.BackupMode, v => Set(x => x.BackupMode = v), 210)),
            Ui.SettingRow("Keep the last", null, Ui.Choice(new[] { 3, 5, 10, 30, 90 }.Select(x => (x, $"{x} backups")), V.BackupKeepCount, v => Set(x => x.BackupKeepCount = v), 120)),
            Ui.SettingRow("Also save a QR backup (PDF)", "Numbered QR codes next to each JSON file — print it or keep it as photos. Holds snippets, settings, pinned clips and the vault (still encrypted).",
                Toggle(V.QrBackupEnabled, on => Set(x => x.QrBackupEnabled = on))),
            Ui.SettingRow("Include clipboard images", "Makes backups much larger.", Toggle(V.IncludeImagesInBackup, on => Set(x => x.IncludeImagesInBackup = on))),
            Ui.SettingRow("Folder", V.BackupFolder, Ui.Row(
                Ui.Button("Change…", () => { if (Dialogs.PickFolder(V.BackupFolder) is { } f) { Set(x => x.BackupFolderPath = f); Render(); } }), new Border { Width = 8 },
                Ui.Button("Show", () => { System.IO.Directory.CreateDirectory(V.BackupFolder); AppServices.Reveal(V.BackupFolder); })))));
        b.Children.Add(Ui.Text("Your vault is stored encrypted inside backups. Sensitive clipboard items are never backed up. A Mac backup restores here, and a Windows backup restores on the Mac.", 11.5, null, "TextTertiary", wrap: true));

        var result = Ui.Text("", 12, null, "TextSecondary", wrap: true);
        b.Children.Add(Ui.SectionTitle("Manual"));
        b.Children.Add(Card(Ui.Col(8, new WrapPanel
        {
            Children =
            {
                Ui.Button("Back up now", () => { try { var p = S.Backup.RunBackup(); result.Text = "Saved " + System.IO.Path.GetFileName(p); AppServices.Reveal(p); Render(); } catch (Exception e) { result.Text = "Backup failed: " + e.Message; } }, Ui.Kind.Primary, Ui.G.Save),
                Spacer(),
                Ui.Button("Export to…", () => { if (Dialogs.PickFolder() is { } f) { try { var p = S.Backup.RunBackup(f); result.Text = "Exported " + System.IO.Path.GetFileName(p); AppServices.Reveal(p); } catch (Exception e) { result.Text = "Export failed: " + e.Message; } } }, glyph: Ui.G.Export),
                Spacer(),
                Ui.Button("Restore from file…", () =>
                {
                    if (Dialogs.OpenFile("Copia backup (*.json)|*.json", V.BackupFolder) is not { } path) return;
                    try { S.PendingRestore = S.Backup.Read(path); Render(); } catch { result.Text = "That doesn't look like a Copia backup."; }
                }, glyph: Ui.G.Refresh),
                Spacer(),
                Ui.Button("Restore from QR backup…", () => QrRestoreWindow.Show(S, Owner, () => Render()), glyph: Ui.G.Qr),
            }
        }, result)));

        if (S.PendingRestore is { } pending)
        {
            var o = new RestoreOptions();
            var vaultPw = "";
            var (pwField, _, _) = Ui.Field("Master password of the backed-up vault", "", v => vaultPw = v, secret: true);
            var checks = new WrapPanel();
            CheckBox chk(string label, bool on, Action<bool> set) { var c = new CheckBox { Content = Ui.Text(label, 12.5), IsChecked = on, Margin = new Thickness(0, 0, 16, 0) }; c.Checked += (_, _) => set(true); c.Unchecked += (_, _) => set(false); return c; }
            if (pending.Clipboard != null) checks.Children.Add(chk("Clipboard", o.Clipboard, v => o.Clipboard = v));
            if (pending.Snippets != null) checks.Children.Add(chk("Snippets", o.Snippets, v => o.Snippets = v));
            if (pending.Vault != null) checks.Children.Add(chk("Vault", o.Vault, v => o.Vault = v));
            if (pending.Settings != null) checks.Children.Add(chk("Settings", o.Settings, v => o.Settings = v));
            var replace = Ui.Choice(new[] { (false, "Merge with what I have"), (true, "Replace what I have") }, false, v => o.Replace = v, 220);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            actions.Children.Add(Ui.Button("Cancel", () => { S.PendingRestore = null; Render(); }));
            var go = Ui.Button("Restore", async () =>
            {
                o.VaultPassword = vaultPw;
                try { result.Text = await S.Backup.RestoreAsync(pending, o); S.PendingRestore = null; Toast.Show("Restored", Ui.G.Check); Render(); }
                catch (Exception e) { result.Text = e.Message; }
            }, Ui.Kind.Primary);
            go.Margin = new Thickness(8, 0, 0, 0); actions.Children.Add(go);
            b.Children.Add(Ui.SectionTitle("Restore"));
            var parts = new List<UIElement>
            {
                Ui.Text($"Backup from {pending.CreatedAt.ToLocalTime():d MMM yyyy, HH:mm} contains: {string.Join(", ", pending.Sections)}", 12.5, null, "Text", wrap: true),
                checks, replace,
            };
            if (pending.Vault != null && S.Vault.State != VaultState.Missing) parts.Add(pwField);
            parts.Add(actions);
            b.Children.Add(Card(Ui.Col(10, parts.ToArray())));
        }
    }

    private static Border Spacer() => new() { Width = 8, Height = 8 };

    // ── About ──
    private void About(StackPanel b)
    {
        var logo = new System.Windows.Controls.Image { Width = 72, Height = 72, Margin = new Thickness(0, 0, 16, 0) };
        try { logo.Source = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/copia.png")); } catch { }
        var version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";
        b.Children.Add(Ui.Row(logo, Ui.Col(2, Ui.Display("Copia", 24), Ui.Text($"Version {version} for Windows", 12, null, "TextSecondary"),
            Ui.Text("Clipboard history, snippets and a password vault — 100% local.", 12, null, "TextSecondary"))));
        var dataRow = Ui.Col(6, Ui.Text("Your data", 13, FontWeights.SemiBold), Ui.Mono(AppPaths.Root, 11.5, null, "TextSecondary"),
            Ui.Text("Storage used: " + Ui.Bytes(AppPaths.DirectorySize(AppPaths.Root)), 11.5, null, "TextTertiary"),
            Ui.Row(Ui.Button("Show in Explorer", () => AppServices.Reveal(AppPaths.Root))));
        var c1 = Card(dataRow); c1.Margin = new Thickness(0, 18, 0, 14);
        b.Children.Add(c1);
        var s = V;
        var cheat = new StackPanel();
        foreach (var (k, v) in new[]
        {
            (s.WinHotkeyClipboard.ToString(), "Clipboard history"), (s.WinHotkeySnippets.ToString(), "Snippets"),
            (s.WinHotkeyCodes.ToString(), "2FA codes"), (s.WinHotkeyVault.ToString(), "Vault"),
            ("Enter / Shift+Enter", "Paste / paste plain text"), ("Ctrl+1 … Ctrl+9", "Paste item 1–9"), ("Ctrl+P · Ctrl+Del", "Pin · delete"),
            ("Ctrl+K", "All actions (transforms, OCR, …)"), ("Tab", "Switch Clipboard / Snippets / Codes / Vault"), ($"{s.SnippetTrigger}keyword Tab", "Expand a snippet anywhere"),
        })
        {
            var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var kt = Ui.Mono(k, 12, null, "Accent"); Grid.SetColumn(kt, 0); row.Children.Add(kt);
            var vt = Ui.Text(v, 12, null, "TextSecondary"); Grid.SetColumn(vt, 1); row.Children.Add(vt);
            cheat.Children.Add(row);
        }
        b.Children.Add(Card(Ui.Col(6, Ui.Text("Keyboard cheatsheet", 13, FontWeights.SemiBold), cheat)));
        var tour = Ui.Button("Show welcome tour again", () => new Onboarding(S, Owner).ShowDialog());
        tour.HorizontalAlignment = HorizontalAlignment.Left;
        b.Children.Add(tour);
    }
}

/// Click, press a key combination, done. Backspace clears, Esc cancels.
public sealed class HotkeyRecorder : Border
{
    private readonly AppServices _s;
    private HotkeyCombo _combo;
    private readonly Action<HotkeyCombo> _changed;
    private readonly TextBlock _text;
    private bool _recording;

    public HotkeyRecorder(AppServices s, HotkeyCombo combo, Action<HotkeyCombo> changed)
    {
        _s = s; _combo = combo.Copy(); _changed = changed;
        _text = Ui.Text(combo.ToString(), 12.5, FontWeights.SemiBold, combo.IsDisabled ? "TextTertiary" : "Text");
        _text.HorizontalAlignment = HorizontalAlignment.Center;
        Child = _text;
        MinWidth = 130; Padding = new Thickness(10, 6, 10, 6); Cursor = Cursors.Hand; Focusable = true;
        SetResourceReference(BackgroundProperty, "Elevated");
        SetResourceReference(BorderBrushProperty, "Border");
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(ThemeSpec.ButtonRadius);
        MouseLeftButtonUp += (_, _) => Start();
        PreviewKeyDown += OnKey;
        LostKeyboardFocus += (_, _) => Stop();
    }

    private void Start()
    {
        _recording = true;
        _s.Hotkeys.Suspended = true;
        _text.Text = "Press shortcut…";
        _text.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        SetResourceReference(BorderBrushProperty, "Accent");
        Focus(); Keyboard.Focus(this);
    }

    private void Stop()
    {
        if (!_recording) return;
        _recording = false;
        _s.Hotkeys.Suspended = false;
        _text.Text = _combo.ToString();
        _text.SetResourceReference(TextBlock.ForegroundProperty, _combo.IsDisabled ? "TextTertiary" : "Text");
        SetResourceReference(BorderBrushProperty, "Border");
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (!_recording) return;
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape) { Stop(); return; }
        if (key is Key.Back or Key.Delete) { _combo = HotkeyCombo.Disabled; _changed(_combo); Stop(); return; }
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
        var m = 0;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) m |= HotkeyCombo.Ctrl;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) m |= HotkeyCombo.Alt;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) m |= HotkeyCombo.Shift;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Windows)) m |= HotkeyCombo.Win;
        var isF = key >= Key.F1 && key <= Key.F24;
        if ((m & (HotkeyCombo.Ctrl | HotkeyCombo.Alt | HotkeyCombo.Win)) == 0 && !isF) { System.Media.SystemSounds.Beep.Play(); return; }
        _combo = new HotkeyCombo(KeyInterop.VirtualKeyFromKey(key), m);
        _changed(_combo);
        Stop();
    }
}

/// Automatic, day and night, each shown as a small picture of the app.
public static class ThemeCards
{
    public static readonly string[] Ids = { "system", "day", "night" };

    public static FrameworkElement Card(string id, string current, double width, Action<string> pick)
    {
        var selected = ThemeSpec.Normalize(current) == id;
        var height = Math.Round(width * 0.54);
        var preview = new Grid { Width = width, Height = height, Clip = new RectangleGeometry(new Rect(0, 0, width, height), 9, 9) };
        preview.Children.Add(Picture(id == "night" ? ThemeSpec.Night : ThemeSpec.Day, width, height));
        if (id == "system")
        {
            var night = Picture(ThemeSpec.Night, width, height);
            night.Clip = Geometry.Parse(FormattableString.Invariant($"M {width * 0.62},0 L {width},0 L {width},{height} L {width * 0.38},{height} Z"));
            preview.Children.Add(night);
        }
        var frame = new Border { Child = preview, CornerRadius = new CornerRadius(11), Padding = new Thickness(selected ? 1 : 2), BorderThickness = new Thickness(selected ? 2 : 1), HorizontalAlignment = HorizontalAlignment.Left };
        frame.SetResourceReference(Border.BorderBrushProperty, selected ? "Accent" : "Border");
        var (label, blurb) = id switch { "day" => ("Day", "Clear sky and dark ink"), "night" => ("Night", "Moonlight, easy on the eyes"), _ => ("Automatic", "Follows Windows") };
        var name = Ui.Text(label + (selected ? "  ✓" : ""), 12.5, FontWeights.SemiBold); name.Margin = new Thickness(0, 7, 0, 0);
        var col = new StackPanel { Margin = new Thickness(0, 0, 14, 14), Cursor = Cursors.Hand, Background = Brushes.Transparent, Children = { frame, name, Ui.Text(blurb, 11, null, "TextTertiary") } };
        col.MouseLeftButtonUp += (_, _) => pick(id);
        return col;
    }

    private static FrameworkElement Picture(ThemeSpec t, double width, double height)
    {
        var side = new Grid { Width = Math.Round(width * 0.27), HorizontalAlignment = HorizontalAlignment.Left, Background = new SolidColorBrush(t.Sidebar), ClipToBounds = true };
        var hills = Art.Hills(t, width * 0.36); hills.VerticalAlignment = VerticalAlignment.Bottom; hills.HorizontalAlignment = HorizontalAlignment.Left;
        side.Children.Add(hills);
        var col = new StackPanel { Margin = new Thickness(side.Width + 9, 7, 8, 0) };
        TextBlock text(string s, double size, FontWeight weight) => new() { Text = s, FontFamily = new FontFamily(ThemeSpec.BodyFont), FontSize = size, FontWeight = weight, Foreground = new SolidColorBrush(t.Text), VerticalAlignment = VerticalAlignment.Center };
        col.Children.Add(text("Clipboard", 12, FontWeights.Bold));
        foreach (var (s, kind, on) in new[] { ("Bank details", 0, true), ("example.com", 1, false), ("Holiday.png", 2, false) })
        {
            var dot = new Border { Width = 9, Height = 9, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 5, 0), Background = new SolidColorBrush(t.Kinds[kind]) };
            col.Children.Add(new Border { Child = Ui.Row(dot, text(s, 9, FontWeights.Medium)), Padding = new Thickness(5, 3, 5, 3), Margin = new Thickness(0, 3, 0, 0), CornerRadius = new CornerRadius(5), Background = on ? new SolidColorBrush(t.Selection) : null });
        }
        return new Grid { Width = width, Height = height, Background = new SolidColorBrush(t.Background), Children = { side, col } };
    }
}

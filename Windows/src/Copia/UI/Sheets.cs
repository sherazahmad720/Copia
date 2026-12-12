using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Copia.Backup;
using Copia.Core;
using Copia.Vault;

namespace Copia.UI;

/// Vault → Import: passwords exported from Google / Chrome / Edge / Firefox / Apple / other managers,
/// and 2FA codes from Google Authenticator (export QR) or otpauth:// links.
public static class ImportSheet
{
    private sealed record Source(string Id, string Name, string Steps, string? OpenUrl, string OpenLabel);

    private static readonly Source[] Sources =
    {
        new("google", "Google Password Manager", "1. Click “Open Google Passwords” (sign in if asked).\n2. Click Export passwords → Export, and confirm with your Google password.\n3. A file “Google Passwords.csv” is downloaded — drop it below.", "https://passwords.google.com/options", "Open Google Passwords"),
        new("chrome", "Chrome", "1. Open chrome://password-manager/settings in Chrome.\n2. Under Export passwords, click Download file and confirm with your Windows PIN.\n3. Drop the downloaded .csv below.", null, ""),
        new("edge", "Microsoft Edge", "1. Open edge://wallet/passwords in Edge.\n2. Click ⋯ → Export passwords.\n3. Drop the .csv below.", null, ""),
        new("firefox", "Firefox", "1. Open about:logins in Firefox.\n2. Click ⋯ → Export Passwords…\n3. Drop the .csv below.", null, ""),
        new("apple", "Apple Passwords / iCloud", "On a Mac: Passwords app → File → Export All Passwords to File…  On Windows with iCloud Passwords: export from the iCloud Passwords app. Then drop the .csv below.", null, ""),
        new("other", "Bitwarden · 1Password · LastPass · KeePass", "Export your vault as CSV from the app's settings (Bitwarden: Tools → Export vault → .csv · 1Password: File → Export → CSV · LastPass: Advanced → Export · KeePass: File → Export → CSV), then drop it below.", null, ""),
    };

    public static void Show(AppServices s, Window? owner, int tab)
    {
        var w = Dialogs.Sheet(owner, "Import into Copia", 760, 600);
        var body = new ContentControl();
        var tabs = new StackPanel { Orientation = Orientation.Horizontal };
        void draw()
        {
            tabs.Children.Clear();
            tabs.Children.Add(Ui.Pill("Passwords", tab == 0, () => { tab = 0; draw(); }));
            tabs.Children.Add(Ui.Pill("2FA codes", tab == 1, () => { tab = 1; draw(); }));
            body.Content = !s.Vault.IsUnlocked
                ? Ui.EmptyState(Ui.G.Lock, s.Vault.State == VaultState.Missing ? "Create your vault first" : "Unlock your vault first", "Imported items are encrypted into your vault.")
                : tab == 0 ? Passwords(s) : Authenticator(s);
        }
        var head = new DockPanel { Margin = new Thickness(20) };
        DockPanel.SetDock(tabs, Dock.Right); head.Children.Add(tabs);
        head.Children.Add(Ui.Display("Import into Copia", 20));
        var foot = new DockPanel { Margin = new Thickness(16) };
        var done = Ui.Button("Done", () => w.Close(), Ui.Kind.Primary);
        DockPanel.SetDock(done, Dock.Right); foot.Children.Add(done);
        foot.Children.Add(Ui.Text("Everything stays on this PC.", 11.5, null, "TextTertiary"));
        var root = new DockPanel();
        DockPanel.SetDock(head, Dock.Top); root.Children.Add(head);
        DockPanel.SetDock(foot, Dock.Bottom); root.Children.Add(foot);
        root.Children.Add(body);
        w.Content = root;
        draw();
        w.ShowDialog();
    }

    private static FrameworkElement Passwords(AppServices s)
    {
        var selected = Sources[0];
        List<VaultItem> found = new();
        string? file = null;
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var list = new StackPanel { Margin = new Thickness(10) };
        var detail = new StackPanel { Margin = new Thickness(18) };
        var result = Ui.Text("", 12, null, "TextSecondary", wrap: true);

        void load(string path)
        {
            file = path; result.Text = "";
            try { found = s.Backup.ImportPlainVault(path); } catch { found = new(); }
            if (found.Count == 0) result.Text = $"No logins found in {Path.GetFileName(path)}. Make sure it's the exported .csv file.";
            drawDetail();
        }
        void drawList()
        {
            list.Children.Clear();
            foreach (var src in Sources)
            {
                var ss = src;
                var row = Ui.RowChrome(Ui.Text(src.Name, 12.5, src == selected ? FontWeights.SemiBold : FontWeights.Normal), src == selected);
                row.Cursor = Cursors.Hand;
                row.MouseLeftButtonUp += (_, _) => { selected = ss; drawList(); drawDetail(); };
                list.Children.Add(row);
            }
        }
        void drawDetail()
        {
            detail.Children.Clear();
            detail.Children.Add(Ui.Display(selected.Name, 16));
            var steps = Ui.Text(selected.Steps, 12.5, null, "TextSecondary", wrap: true); steps.Margin = new Thickness(0, 8, 0, 10); steps.LineHeight = 20;
            detail.Children.Add(steps);
            if (selected.OpenUrl != null) { var b = Ui.Button(selected.OpenLabel, () => AppServices.OpenUrl(selected.OpenUrl), glyph: Ui.G.Globe); b.HorizontalAlignment = HorizontalAlignment.Left; detail.Children.Add(b); }
            var drop = new Border { Padding = new Thickness(20), Margin = new Thickness(0, 14, 0, 0), AllowDrop = true, BorderThickness = new Thickness(1.5) };
            drop.SetResourceReference(Border.BorderBrushProperty, "Border");
            drop.SetResourceReference(Border.CornerRadiusProperty, "RadiusCard");
            drop.SetResourceReference(Border.BackgroundProperty, "Surface");
            var dz = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            var icon = Ui.Glyph(Ui.G.Import, 26, "Accent"); dz.Children.Add(icon);
            var t = Ui.Text("Drop the exported .csv here", 13, FontWeights.Medium); t.Margin = new Thickness(0, 6, 0, 8); t.HorizontalAlignment = HorizontalAlignment.Center; dz.Children.Add(t);
            var choose = Ui.Button("Choose file…", () =>
            {
                var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
                if (Dialogs.OpenFile("Password export (*.csv;*.json)|*.csv;*.json|All files|*.*", downloads) is { } p) load(p);
            });
            choose.HorizontalAlignment = HorizontalAlignment.Center;
            dz.Children.Add(choose);
            drop.Child = dz;
            drop.Drop += (_, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files) load(files[0]); };
            detail.Children.Add(drop);
            if (found.Count > 0)
            {
                var row = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
                var imp = Ui.Button($"Import {found.Count}", () =>
                {
                    var n = s.Vault.ImportItems(found, replace: false);
                    result.Text = $"Imported {n} new item{(n == 1 ? "" : "s")} (duplicates skipped). The exported file isn't encrypted — delete it now.";
                    found = new();
                    drawDetail();
                }, Ui.Kind.Primary);
                DockPanel.SetDock(imp, Dock.Right); row.Children.Add(imp);
                row.Children.Add(Ui.Text($"Found {found.Count} logins in {Path.GetFileName(file)}", 12.5, FontWeights.SemiBold));
                detail.Children.Add(row);
            }
            result.Margin = new Thickness(0, 10, 0, 0);
            detail.Children.Add(result);
            if (file != null && File.Exists(file) && found.Count == 0 && result.Text.StartsWith("Imported"))
            {
                var trash = Ui.Button("Move the exported file to the Recycle Bin", () =>
                {
                    try { Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(file, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin); result.Text = "Moved to the Recycle Bin."; file = null; drawDetail(); }
                    catch (Exception e) { result.Text = e.Message; }
                }, glyph: Ui.G.Delete);
                trash.HorizontalAlignment = HorizontalAlignment.Left; trash.Margin = new Thickness(0, 8, 0, 0);
                detail.Children.Add(trash);
            }
        }
        drawList(); drawDetail();
        Grid.SetColumn(list, 0); grid.Children.Add(Ui.Scroll(list));
        var right = Ui.Scroll(detail); Grid.SetColumn(right, 1); grid.Children.Add(right);
        return grid;
    }

    private static FrameworkElement Authenticator(AppServices s)
    {
        var accounts = new List<OtpAccount>();
        var picked = new HashSet<Guid>();
        var message = Ui.Text("", 11.5, null, "Warning", wrap: true);
        var listHost = new StackPanel();
        var header = Ui.Text("Accounts", 12.5, FontWeights.SemiBold);
        var importBtn = new ContentControl();

        void drawList()
        {
            listHost.Children.Clear();
            header.Text = accounts.Count == 0 ? "Accounts" : $"{accounts.Count} accounts found";
            importBtn.Content = accounts.Count == 0 ? null : Ui.Button($"Import {picked.Count}", () =>
            {
                var n = s.Vault.ImportOtp(accounts.Where(a => picked.Contains(a.Id)));
                message.Text = $"Imported {n} code{(n == 1 ? "" : "s")} into Vault → Authenticator. Press {s.Settings.Value.WinHotkeyCodes} anywhere to type one.";
                accounts.RemoveAll(a => picked.Contains(a.Id)); picked.Clear(); drawList();
            }, Ui.Kind.Primary);
            if (accounts.Count == 0) { listHost.Children.Add(Ui.EmptyState(Ui.G.Qr, "Add an export QR", "Accounts appear here before anything is saved.")); return; }
            foreach (var a in accounts)
            {
                var aa = a;
                var check = Ui.Glyph(picked.Contains(a.Id) ? "" : "", 14, picked.Contains(a.Id) ? "Accent" : "TextTertiary");
                check.Margin = new Thickness(0, 0, 10, 0);
                var names = Ui.Col(0, Ui.Text(a.Issuer.Length > 0 ? a.Issuer : a.Name, 12.5, FontWeights.Medium),
                    Ui.Text(a.IsHotp ? a.Name + " · counter-based (HOTP) — not supported" : a.Name, 10.5, null, a.IsHotp ? "Warning" : "TextTertiary"));
                var row = Ui.RowChrome(Ui.Row(check, names), false);
                row.Cursor = Cursors.Hand;
                row.MouseLeftButtonUp += (_, _) => { if (aa.IsHotp) return; if (!picked.Remove(aa.Id)) picked.Add(aa.Id); drawList(); };
                listHost.Children.Add(row);
            }
        }
        void addText(string text)
        {
            var parsed = OtpMigration.Parse(text);
            if (parsed.Count == 0) { if (text.Trim().Length > 0) message.Text = "That QR / link isn't a 2FA export."; return; }
            var added = 0;
            foreach (var a in parsed.Where(p => !accounts.Any(x => x.SameAs(p)))) { accounts.Add(a); if (!a.IsHotp) picked.Add(a.Id); added++; }
            message.Text = added > 0 ? $"Added {added} account{(added == 1 ? "" : "s")}. Add the next QR if Authenticator shows more." : "Already added.";
            drawList();
        }

        var left = new StackPanel { Margin = new Thickness(18) };
        left.Children.Add(Ui.Display("From Google Authenticator", 16));
        var steps = Ui.Text("1. On your phone open Google Authenticator.\n2. Tap ☰ (Android) or ⋯ (iPhone) → Transfer accounts → Export accounts.\n3. Select the accounts → Next. A QR code appears (several if you have many).\n4. Photograph it with another device, or (iPhone) take a screenshot, and get the picture onto this PC — then choose it below. You can also snip it from Phone Link with Win+Shift+S and click Paste.",
            12, null, "TextSecondary", wrap: true);
        steps.Margin = new Thickness(0, 8, 0, 12); steps.LineHeight = 19;
        left.Children.Add(steps);
        left.Children.Add(Ui.Row(
            Ui.Button("Choose image(s)…", async () =>
            {
                if (Dialogs.OpenFiles("Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp|PDF|*.pdf") is not { } files) return;
                foreach (var f in files) foreach (var p in await QrCodes.DecodeFileAsync(f)) addText(p);
                if (accounts.Count == 0) message.Text = "No 2FA QR code found in those images.";
            }, Ui.Kind.Primary, ""),
            new Border { Width = 8 },
            Ui.Button("Paste", () =>
            {
                try
                {
                    if (System.Windows.Clipboard.ContainsText() && System.Windows.Clipboard.GetText() is { } t && t.Contains("otpauth")) { addText(t); return; }
                    if (System.Windows.Clipboard.ContainsImage() && System.Windows.Clipboard.GetImage() is { } img) { foreach (var p in QrCodes.Decode(img)) addText(p); if (accounts.Count == 0) message.Text = "No QR code found in the copied image."; return; }
                }
                catch { }
                message.Text = "Copy a QR image or an otpauth:// link first.";
            }, glyph: Ui.G.Clipboard)));
        var other = Ui.Text("Other apps (2FAS, Aegis, websites): paste otpauth:// links here", 11, null, "TextTertiary", wrap: true);
        other.Margin = new Thickness(0, 14, 0, 4);
        left.Children.Add(other);
        var linkBox = Ui.StyledTextBox(mono: true);
        var add = Ui.Button("Add", () => { addText(linkBox.Text); linkBox.Text = ""; });
        linkBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { addText(linkBox.Text); linkBox.Text = ""; } };
        var linkRow = new DockPanel();
        DockPanel.SetDock(add, Dock.Right); add.Margin = new Thickness(8, 0, 0, 0); linkRow.Children.Add(add);
        linkRow.Children.Add(Ui.FieldFrame(linkBox));
        left.Children.Add(linkRow);
        message.Margin = new Thickness(0, 10, 0, 0);
        left.Children.Add(message);

        var right = new DockPanel { Margin = new Thickness(18) };
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(importBtn, Dock.Right); head.Children.Add(importBtn); head.Children.Add(header);
        DockPanel.SetDock(head, Dock.Top); right.Children.Add(head);
        right.Children.Add(Ui.Scroll(listHost));

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(380) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var l = Ui.Scroll(left); Grid.SetColumn(l, 0); grid.Children.Add(l);
        Grid.SetColumn(right, 1); grid.Children.Add(right);
        drawList();
        return grid;
    }
}

/// 2FA accounts as Google-Authenticator-compatible transfer QR codes (scan into a phone, or print a paper backup).
public static class QrBackupWindow
{
    public static async void Show(AppServices s, Window? owner)
    {
        if (!s.Vault.IsUnlocked) { Toast.Show("Unlock your vault first", Ui.G.Lock); return; }
        if (Dialogs.AskPassword(owner, "2FA backup as QR", "These QR codes contain your 2FA secrets. Anyone who scans them can generate your codes. Confirm your master password to show them.") is not { } pw) return;
        if (!await s.Vault.VerifyAsync(pw)) { Toast.Show("Wrong master password", Ui.G.Warn); return; }

        var accounts = s.Vault.Items.Where(i => i.HasTotp).Select(item =>
        {
            var parsed = OtpMigration.Parse(item.TotpSecret).FirstOrDefault();
            if (parsed != null)
            {
                if (parsed.Issuer.Length == 0) parsed.Issuer = item.Title;
                if (parsed.Name.Length == 0) parsed.Name = item.Username.Length > 0 ? item.Username : item.Title;
                return parsed;
            }
            var cfg = TotpConfig.Parse(item.TotpSecret);
            return cfg == null ? null : new OtpAccount { Issuer = item.Title, Name = item.Username.Length > 0 ? item.Username : item.Title, Secret = cfg.Secret, Algorithm = cfg.Algorithm, Digits = cfg.Digits, Period = cfg.Period };
        }).Where(a => a != null).Cast<OtpAccount>().ToList();
        if (accounts.Count == 0) { Toast.Show("No 2FA codes to back up", Ui.G.Info); return; }
        var payloads = OtpMigration.MigrationUris(accounts, 8);
        var page = 0;
        var w = Dialogs.Sheet(owner, "2FA backup as QR", 520, 620);
        var img = new System.Windows.Controls.Image { Width = 300, Height = 300 };
        System.Windows.Media.RenderOptions.SetBitmapScalingMode(img, System.Windows.Media.BitmapScalingMode.NearestNeighbor);
        var label = Ui.Text("", 12.5, FontWeights.SemiBold, "TextSecondary"); label.HorizontalAlignment = HorizontalAlignment.Center;
        void draw() { img.Source = QrCodes.Render(payloads[page], 6); label.Text = $"{accounts.Count} accounts · QR {page + 1} of {payloads.Count}"; }
        var qrFrame = new Border { Child = img, Padding = new Thickness(12), Background = System.Windows.Media.Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 12, 0, 12) };
        var nav = Ui.Row(
            Ui.Button("", () => { page = Math.Max(0, page - 1); draw(); }, glyph: ""), new Border { Width = 8 },
            Ui.Button("", () => { page = Math.Min(payloads.Count - 1, page + 1); draw(); }, glyph: ""), new Border { Width = 20 },
            Ui.Button("Save PDF…", () =>
            {
                if (Dialogs.SaveFile("PDF|*.pdf", "Copia 2FA backup.pdf") is not { } path) return;
                try { QrBackup.WritePdf(payloads, path, $"Copia 2FA backup · {accounts.Count} accounts · {DateTime.Now:d MMM yyyy}"); AppServices.Reveal(path); }
                catch (Exception e) { Toast.Show(e.Message, Ui.G.Warn); }
            }, glyph: Ui.G.Print));
        nav.HorizontalAlignment = HorizontalAlignment.Center;
        var hint = Ui.Text("To move to your phone: Google Authenticator → + → Scan a QR code (or Transfer accounts → Import accounts).", 11, null, "TextTertiary", wrap: true);
        hint.TextAlignment = TextAlignment.Center; hint.Margin = new Thickness(0, 14, 0, 0);
        var col = new StackPanel { Margin = new Thickness(22) };
        col.Children.Add(Ui.Display("2FA backup as QR", 20));
        col.Children.Add(qrFrame); col.Children.Add(label); col.Children.Add(nav); col.Children.Add(hint);
        w.Content = col;
        draw();
        w.ShowDialog();
    }
}

/// Rebuilds a backup from its QR codes: the saved PDF or photos of the printed pages (any order).
public static class QrRestoreWindow
{
    public static void Show(AppServices s, Window? owner, Action onReady)
    {
        var w = Dialogs.Sheet(owner, "Restore from QR backup", 560, 380);
        var asm = new QrBackup.Assembler();
        var status = Ui.Text("No codes scanned yet", 14, FontWeights.SemiBold);
        var bar = new ProgressBar { Height = 6, Minimum = 0, Maximum = 1, Value = 0, Margin = new Thickness(0, 8, 0, 0) };
        bar.SetResourceReference(Control.ForegroundProperty, "Accent");
        var msg = Ui.Text("", 11.5, null, "TextSecondary", wrap: true);
        var cont = new ContentControl();
        void update(int accepted, int foreign, bool any)
        {
            status.Text = asm.Total == 0 ? "No codes scanned yet" : $"{asm.Have} of {asm.Total} codes";
            bar.Maximum = Math.Max(1, asm.Total); bar.Value = asm.Have;
            msg.Text = foreign > 0 ? $"Skipped {foreign} code(s) from a different backup."
                : accepted == 0 && any ? "That isn't a Copia QR backup code."
                : asm.IsComplete ? "All codes found." : asm.Total > 0 ? $"Keep going — {asm.Total - asm.Have} more." : "";
            cont.Content = Ui.Button("Continue to restore…", () =>
            {
                try { s.PendingRestore = asm.Build(); w.Close(); onReady(); }
                catch (Exception e) { msg.Text = e.Message; }
            }, Ui.Kind.Primary);
            ((FrameworkElement)cont.Content).IsEnabled = asm.IsComplete;
            ((FrameworkElement)cont.Content).Opacity = asm.IsComplete ? 1 : 0.45;
        }
        void add(IEnumerable<string> payloads)
        {
            int accepted = 0, foreign = 0; var any = false;
            foreach (var p in payloads) { any = true; if (asm.Add(p)) accepted++; else if (p.StartsWith(QrBackup.Prefix)) foreign++; }
            update(accepted, foreign, any);
        }
        var choose = Ui.Button("Choose PDF or photos…", async () =>
        {
            if (Dialogs.OpenFiles("QR backup|*.pdf;*.png;*.jpg;*.jpeg;*.bmp|All files|*.*", s.Settings.Value.BackupFolder) is not { } files) return;
            msg.Text = "Reading…";
            foreach (var f in files) add(await QrBackup.ReadPayloadsAsync(f));
            if (asm.Total == 0) msg.Text = "No Copia QR codes found in that file.";
        }, Ui.Kind.Primary, Ui.G.Doc);
        var col = new StackPanel { Margin = new Thickness(22) };
        col.Children.Add(Ui.Display("Restore from QR backup", 20));
        var intro = Ui.Text("Choose the QR backup PDF, or photos of the printed pages. Codes can be in any order and across several files.", 12.5, null, "TextSecondary", wrap: true);
        intro.Margin = new Thickness(0, 8, 0, 14);
        col.Children.Add(intro);
        choose.HorizontalAlignment = HorizontalAlignment.Left;
        col.Children.Add(choose);
        var card = Ui.Card(Ui.Col(4, status, bar, msg), 14); card.Margin = new Thickness(0, 16, 0, 16);
        col.Children.Add(card);
        cont.HorizontalAlignment = HorizontalAlignment.Right;
        col.Children.Add(cont);
        update(0, 0, false);
        w.Content = col;
        w.ShowDialog();
    }
}

/// First-run tour.
public sealed class Onboarding : Window
{
    private readonly AppServices _s;
    private int _step;

    public Onboarding(AppServices s, Window? owner)
    {
        _s = s;
        Title = "Welcome to Copia";
        Width = 620; Height = 480; ResizeMode = ResizeMode.NoResize;
        Owner = owner?.IsVisible == true ? owner : null;
        WindowStartupLocation = Owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen;
        SetResourceReference(BackgroundProperty, "BackdropBrush");
        Draw();
        Closed += (_, _) => s.Settings.Update(x => x.OnboardingDone = true);
    }

    private void Draw()
    {
        var st = _s.Settings.Value;
        var body = new StackPanel { Margin = new Thickness(30), VerticalAlignment = VerticalAlignment.Center };
        void center(FrameworkElement e) { e.HorizontalAlignment = HorizontalAlignment.Center; body.Children.Add(e); }
        switch (_step)
        {
            case 0:
                var logo = new System.Windows.Controls.Image { Width = 84, Height = 84 };
                try { logo.Source = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/copia.png")); } catch { }
                center(logo);
                var t = Ui.Display("Welcome to Copia", 26); t.Margin = new Thickness(0, 14, 0, 6); center(t);
                var sub = Ui.Text("Everything you copy, type often, or need to keep secret — one shortcut away, and never leaving your PC.", 13, null, "TextSecondary", wrap: true);
                sub.TextAlignment = TextAlignment.Center; sub.MaxWidth = 440; center(sub);
                var feats = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 22, 0, 0) };
                foreach (var (g, n, d) in new[] { (Ui.G.Clipboard, "Clipboard", "Text, images, files. Pin, tag, search."), (Ui.G.Snippet, "Snippets", $"Type {st.SnippetTrigger} + keyword anywhere."), (Ui.G.Shield, "Vault", "Passwords, 2FA codes, cards. AES-256.") })
                {
                    var c = Ui.Col(6, Ui.IconTile(g, 36), Ui.Text(n, 13, FontWeights.SemiBold), Ui.Text(d, 11, null, "TextSecondary", wrap: true));
                    c.Width = 150;
                    var card = Ui.Card(c, 12); card.Margin = new Thickness(6);
                    feats.Children.Add(card);
                }
                center(feats);
                break;
            case 1:
                var tt = Ui.Display("Remember these", 22); tt.Margin = new Thickness(0, 0, 0, 14); body.Children.Add(tt);
                foreach (var (k, v) in new[]
                {
                    (st.WinHotkeyClipboard.ToString(), "Clipboard history — Enter pastes, Shift+Enter plain text, Ctrl+1–9 quick paste"),
                    (st.WinHotkeySnippets.ToString(), "Search snippets"),
                    (st.WinHotkeyCodes.ToString(), "2FA codes — Enter types the code into your app"),
                    (st.WinHotkeyVault.ToString(), "Vault — copy a password or fill a login"),
                    ($"{st.SnippetTrigger}addr Tab", "Expand a snippet anywhere (trigger is changeable)"),
                    ("Tray icon", "Click it for your recent copies"),
                })
                {
                    var row = new Grid { Margin = new Thickness(0, 4, 0, 4) };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    var kb = new Border { Child = Ui.Mono(k, 12, FontWeights.SemiBold, "Accent"), Padding = new Thickness(8, 4, 8, 4), HorizontalAlignment = HorizontalAlignment.Left };
                    kb.SetResourceReference(Border.BackgroundProperty, "AccentSoft");
                    kb.SetResourceReference(Border.CornerRadiusProperty, "RadiusButton");
                    Grid.SetColumn(kb, 0); row.Children.Add(kb);
                    var vt = Ui.Text(v, 12.5, null, "Text", wrap: true); vt.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(vt, 1); row.Children.Add(vt);
                    body.Children.Add(row);
                }
                break;
            default:
                var tp = Ui.Display("Pick a look", 22); tp.Margin = new Thickness(0, 0, 0, 14); center(tp);
                var themes = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
                foreach (var id in new[] { "system", "aurora", "folio", "phosphor", "riso" })
                {
                    var ii = id;
                    var spec = ThemeSpec.Resolve(id, false);
                    var sw = new Border { Width = 92, Height = 60, CornerRadius = new CornerRadius(10), Background = ThemeManager.Backdrop(spec), BorderThickness = new Thickness(st.Theme == id ? 2.5 : 1), Margin = new Thickness(5), Cursor = Cursors.Hand };
                    sw.SetResourceReference(Border.BorderBrushProperty, st.Theme == id ? "Accent" : "Border");
                    sw.Child = new System.Windows.Shapes.Ellipse { Width = 16, Height = 16, Fill = new System.Windows.Media.SolidColorBrush(spec.Accent) };
                    var c = Ui.Col(2, sw, Ui.Text(id == "system" ? "Automatic" : spec.Label, 11.5, FontWeights.Medium));
                    c.MouseLeftButtonUp += (_, _) => { _s.Settings.Update(x => x.Theme = ii); Draw(); };
                    themes.Children.Add(c);
                }
                center(themes);
                var note = Ui.Text("Copia lives in the notification area (bottom-right). Your first backup goes to Documents\\Copia Backups.", 12, null, "TextSecondary", wrap: true);
                note.TextAlignment = TextAlignment.Center; note.Margin = new Thickness(0, 18, 0, 0); center(note);
                break;
        }
        var foot = new DockPanel { Margin = new Thickness(20, 12, 20, 16) };
        var next = Ui.Button(_step == 2 ? "Start using Copia" : "Continue", () => { if (_step == 2) Close(); else { _step++; Draw(); } }, Ui.Kind.Primary);
        DockPanel.SetDock(next, Dock.Right); foot.Children.Add(next);
        if (_step > 0) { var back = Ui.Button("Back", () => { _step--; Draw(); }); back.Margin = new Thickness(0, 0, 8, 0); DockPanel.SetDock(back, Dock.Right); foot.Children.Add(back); }
        var dots = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        for (var i = 0; i < 3; i++)
        {
            var d = new Border { Width = i == _step ? 18 : 6, Height = 6, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 5, 0) };
            d.SetResourceReference(Border.BackgroundProperty, i == _step ? "Accent" : "Border");
            dots.Children.Add(d);
        }
        foot.Children.Add(dots);
        var root = new DockPanel();
        DockPanel.SetDock(foot, Dock.Bottom); root.Children.Add(foot);
        root.Children.Add(body);
        Content = root;
    }
}

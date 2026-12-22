using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Copia.Core;
using Copia.Vault;

namespace Copia.UI;

public sealed class VaultPage : Page
{
    private string _category = "all";      // all | fav | codes | login | note | card | otp | health | tag:<name>
    private string _query = "";
    private readonly ListBox _list = new();
    private readonly ContentControl _detail = new();
    private bool _editing;
    private TextBox? _searchBox;

    public VaultPage(AppServices s) : base(s)
    {
        Watch(h => s.Vault.Changed += h, h => s.Vault.Changed -= h);
        PageLists.Setup(_list, typeof(VaultListRow));
        _list.SelectionChanged += (_, _) =>
        {
            if (_list.SelectedItem is VaultItem v && S.VaultDraft == null) { S.SelectedVault = v.Id; _editing = false; _detail.Content = DetailOrEditor(); }
        };
        _list.ContextMenuOpening += (_, e) =>
        {
            if (_list.SelectedItem is VaultItem v) _list.ContextMenu = RowMenu(v); else e.Handled = true;
        };
    }

    protected override void Render()
    {
        var focus = PageLists.RememberFocus(_searchBox, _list);
        _searchBox = null;
        Content = S.Vault.State switch
        {
            VaultState.Missing => Setup(),
            VaultState.Locked => LockScreen(),
            _ => Unlocked(),
        };
        focus(_searchBox);
    }

    // ───────────── Setup ─────────────

    private FrameworkElement Setup()
    {
        var pw = ""; var confirm = ""; var ack = false;
        var col = new StackPanel { Width = 460, Margin = new Thickness(0, 30, 0, 30) };
        col.Children.Add(new Magpie(Pose.Key, 110) { HorizontalAlignment = HorizontalAlignment.Center });
        var t = Ui.Display("Create your vault", 24); t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 14, 0, 4); col.Children.Add(t);
        var sub = Ui.Text("Passwords, 2FA codes, cards and secure notes — encrypted with AES-256 and stored only on this PC. The same vault file works in Copia for Mac.", 12.5, null, "TextSecondary", wrap: true);
        sub.TextAlignment = TextAlignment.Center; sub.Margin = new Thickness(0, 0, 0, 18); col.Children.Add(sub);
        var meter = new StrengthMeter();
        var error = Ui.Text("", 11.5, null, "Danger");
        var (f1, _, set1) = Ui.Field("Master password", "", v => { pw = v; meter.Update(v); }, "At least 10 characters", secret: true);
        var (f2, _, _) = Ui.Field("Confirm", "", v => confirm = v, "Type it again", secret: true);
        var ackBox = new CheckBox { Content = Ui.Text("I understand Copia cannot recover this password. If I forget it, the vault is lost.", 12, null, "TextSecondary", wrap: true) };
        ackBox.Checked += (_, _) => ack = true; ackBox.Unchecked += (_, _) => ack = false;
        var create = Ui.Button("Create vault", async () =>
        {
            error.Text = "";
            if (pw.Length < 10) { error.Text = "Use at least 10 characters."; return; }
            if (pw != confirm) { error.Text = "Passwords don't match."; return; }
            if (PasswordStrength.Evaluate(pw).Score < 2) { error.Text = "Choose a stronger password (try the passphrase suggestion)."; return; }
            if (!ack) { error.Text = "Please tick the checkbox."; return; }
            try { await S.Vault.CreateAsync(pw); } catch (Exception e) { error.Text = e.Message; }
        }, Ui.Kind.Primary, Ui.G.Shield);
        var suggest = Ui.Button("Suggest a passphrase", () =>
        {
            var o = new GeneratorOptions { Mode = "passphrase", Words = 5 };
            set1(PasswordGenerator.Generate(o));
            Toast.Show("Click the eye to see it, write it down, then type it in Confirm", Ui.G.Edit, 3.5);
        });
        var actions = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
        DockPanel.SetDock(create, Dock.Right); actions.Children.Add(create); actions.Children.Add(Ui.Row(suggest));
        var card = Ui.Card(Ui.Col(12, f1, meter, f2, ackBox, actions, error), 20);
        col.Children.Add(card);
        var tip = Ui.Text("Already have a vault on your Mac? Create any vault, then Settings → Backup → Restore and choose your Mac backup.", 11.5, null, "TextTertiary", wrap: true);
        tip.Margin = new Thickness(0, 14, 0, 0); tip.TextAlignment = TextAlignment.Center;
        col.Children.Add(tip);
        return Ui.Scroll(new Grid { Children = { col } });
    }

    // ───────────── Lock screen ─────────────

    private FrameworkElement LockScreen()
    {
        var col = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        col.Children.Add(new Magpie(Pose.Sleep, 110) { HorizontalAlignment = HorizontalAlignment.Center });
        var title = Ui.Display("Vault locked", 22); title.HorizontalAlignment = HorizontalAlignment.Center; title.Margin = new Thickness(0, 16, 0, 14); col.Children.Add(title);
        var box = new PasswordBox { Width = 280, Background = Brushes.Transparent, BorderThickness = new Thickness(0), FontSize = 14 };
        box.SetResourceReference(Control.ForegroundProperty, "Text");
        box.SetResourceReference(PasswordBox.CaretBrushProperty, "Accent");
        var error = Ui.Text("", 12, null, "Danger"); error.HorizontalAlignment = HorizontalAlignment.Center; error.Margin = new Thickness(0, 10, 0, 0);
        async Task unlock()
        {
            if (box.Password.Length == 0) return;
            try { await S.Vault.UnlockAsync(box.Password); }
            catch (Exception e) { error.Text = e.Message; box.SelectAll(); }
        }
        box.KeyDown += async (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; await unlock(); } };
        var row = Ui.Row(Ui.FieldFrame(box), new Border { Width = 8 }, Ui.Button("", () => _ = unlock(), Ui.Kind.Primary, ""));
        row.HorizontalAlignment = HorizontalAlignment.Center;
        col.Children.Add(row);
        col.Children.Add(error);
        // Always offer a Windows Hello way in (fingerprint, face or PIN — passkey-style), or one click to set it up.
        var quick = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 0) };
        col.Children.Add(quick);
        void hint(string t) { var h = Ui.Text(t, 11, null, "TextTertiary", wrap: true); h.MaxWidth = 380; h.TextAlignment = TextAlignment.Center; h.Margin = new Thickness(0, 6, 0, 0); quick.Children.Add(h); }
        var st = S.Settings.Value;
        if (S.Vault.CanQuickUnlock)
        {
            quick.Children.Add(Ui.Button("Unlock with Windows Hello", async () => await S.Vault.QuickUnlockAsync(), Ui.Kind.Primary, Ui.G.Hello));
            Dispatcher.BeginInvoke(async () => await S.Vault.QuickUnlockAsync(), DispatcherPriority.Background);
        }
        else if (st.QuickUnlockEnabled && System.IO.File.Exists(AppPaths.QuickUnlockFile) && st.RequirePasswordOnLaunch)
        {
            // Blocked only by "Require master password after restart".
            quick.Children.Add(Ui.Button("Unlock with Windows Hello", async () =>
            {
                S.Settings.Update(x => x.RequirePasswordOnLaunch = false);
                await S.Vault.QuickUnlockAsync();
            }, Ui.Kind.Primary, Ui.G.Hello));
            hint("Copia restarted, and your settings ask for the master password once after a restart. Unlocking with Windows Hello turns that off.");
        }
        else if (st.QuickUnlockEnabled)
            hint("Enter your master password once more to set up Windows Hello again.");
        else
        {
            var setup = Ui.Button("Turn on Windows Hello unlock", () => { S.Settings.Update(x => x.QuickUnlockEnabled = true); box.Focus(); }, glyph: Ui.G.Hello);
            setup.ToolTip = "Enter your master password once — after that, Windows Hello unlocks the vault";
            setup.Visibility = Visibility.Collapsed;
            quick.Children.Add(setup);
            _ = VaultStore.IsQuickUnlockAvailableAsync().ContinueWith(t => Dispatcher.BeginInvoke(() => { if (t.Result) setup.Visibility = Visibility.Visible; }));
        }
        var keep = Ui.Text("Don't want to unlock every time? Keep the vault unlocked…", 11.5, FontWeights.Medium, "Accent");
        keep.Cursor = Cursors.Hand; keep.HorizontalAlignment = HorizontalAlignment.Center; keep.Margin = new Thickness(0, 18, 0, 0);
        keep.MouseLeftButtonUp += (_, _) => S.OpenSettings("vault");
        col.Children.Add(keep);
        Loaded += (_, _) => box.Focus();
        Dispatcher.BeginInvoke(() => box.Focus(), DispatcherPriority.Input);
        var land = Art.Landscape(150, faded: true); land.VerticalAlignment = VerticalAlignment.Bottom;
        col.Margin = new Thickness(0, 0, 0, 90);   // clear of the hills
        return new Grid { Children = { land, col } };
    }

    // ───────────── Unlocked ─────────────

    private FrameworkElement Unlocked()
    {
        var root = new DockPanel();
        var header = MainWindow.Header("Vault", $"{S.Vault.Items.Count} items · encrypted on this PC",
            Ui.Button("Generator", () => GeneratorWindow.Show(S, Owner, null), glyph: Ui.G.Dice),
            Ui.Button("New item", () =>
            {
                var menu = new ContextMenu();
                foreach (var k in Enum.GetValues<VaultItemKind>())
                {
                    var kk = k;
                    var mi = new MenuItem { Header = "New " + k.Label() };
                    mi.Click += (_, _) => NewItem(kk);
                    menu.Items.Add(mi);
                }
                menu.IsOpen = true;
            }, Ui.Kind.Primary, Ui.G.Add),
            Ui.Button("Import", () => ImportSheet.Show(S, Owner, 0), glyph: Ui.G.Import),
            S.Settings.Value.KeepVaultUnlocked ? new Border() : Ui.IconButton(Ui.G.Lock, () => S.Vault.Lock(), "Lock now"));
        DockPanel.SetDock(header, Dock.Top); root.Children.Add(header);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var cats = Categories(); Grid.SetColumn(cats, 0); grid.Children.Add(cats);
        var d1 = Ui.Divider(true); Grid.SetColumn(d1, 1); grid.Children.Add(d1);
        FrameworkElement main;
        if (_category == "codes") main = Authenticator();
        else
        {
            var inner = new Grid();
            inner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
            inner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            inner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var listCol = new DockPanel();
            var (search, box) = Ui.SearchBox("Search vault or #tag");
            search.Margin = new Thickness(10);
            box.Text = _query;
            box.TextChanged += (_, _) => { _query = box.Text; FillList(); };
            _searchBox = box;
            PageLists.DownMovesTo(box, _list);
            DockPanel.SetDock(search, Dock.Top); listCol.Children.Add(search);
            if (_category == "health") { var hs = HealthSummary(); DockPanel.SetDock(hs, Dock.Top); listCol.Children.Add(hs); }
            listCol.Children.Add(Ui.Detach(_list));
            Grid.SetColumn(listCol, 0); inner.Children.Add(listCol);
            var d2 = Ui.Divider(true); Grid.SetColumn(d2, 1); inner.Children.Add(d2);
            Grid.SetColumn(_detail, 2); inner.Children.Add(Ui.Detach(_detail));
            main = inner;
            FillList();
        }
        Grid.SetColumn(main, 2); grid.Children.Add(main);
        var gwrap = new Border { Child = grid };
        gwrap.SetResourceReference(Border.BorderBrushProperty, "Border");
        gwrap.BorderThickness = new Thickness(0, 1, 0, 0);
        root.Children.Add(gwrap);
        return root;
    }

    private void NewItem(VaultItemKind k)
    {
        S.SelectedVault = null;
        var item = new VaultItem { Kind = k };
        if (k == VaultItemKind.Login) item.Password = PasswordGenerator.Generate(S.Settings.Value.Generator);
        S.VaultDraft = item;
        if (_category == "codes") _category = "all";
        Render();
    }

    private IEnumerable<VaultItem> Filtered()
    {
        var items = S.Vault.Items.AsEnumerable();
        items = _category switch
        {
            "fav" => items.Where(i => i.Favorite),
            "login" => items.Where(i => i.Kind == VaultItemKind.Login),
            "note" => items.Where(i => i.Kind == VaultItemKind.Note),
            "card" => items.Where(i => i.Kind == VaultItemKind.Card),
            "health" => S.Vault.Health is var h ? h.Weak.Concat(h.Reused).Concat(h.Old).DistinctBy(i => i.Id) : items,
            var c when c.StartsWith("tag:") => items.Where(i => i.Tags.Contains(c[4..])),
            _ => items,
        };
        return items.Where(i => i.Matches(_query)).OrderBy(i => i.Title, StringComparer.OrdinalIgnoreCase);
    }

    private void FillList()
    {
        var items = Filtered().ToList();
        _list.SetValue(SelectableRow.QueryProperty, _query);
        _list.ItemsSource = items;
        if (S.VaultDraft != null) { _list.SelectedItem = null; _detail.Content = Editor(S.VaultDraft, isNew: true); return; }
        var sel = items.FirstOrDefault(i => i.Id == S.SelectedVault) ?? items.FirstOrDefault();
        _list.SelectedItem = sel;
        _detail.Content = sel != null ? DetailOrEditor()
            : _query.Length > 0 ? Ui.EmptyState(Pose.Search, "No matches")
            : _category == "health" ? Ui.EmptyState(Pose.Key, "All passwords look healthy")
            : Ui.EmptyState(Pose.Key, "Nothing here yet", "Add an item, import from Google / Chrome / another manager, or save logins from the browser extension.");
    }

    private FrameworkElement DetailOrEditor()
    {
        if (S.SelectedVault is not Guid id || S.Vault.Item(id) is not { } item) return new Border();
        return _editing ? Editor(item.Clone(), isNew: false) : Detail(item);
    }

    private FrameworkElement Categories()
    {
        var col = new StackPanel { Margin = new Thickness(8) };
        var h = S.Vault.Health;
        void cat(string id, string label, string glyph, int count, bool warn = false)
        {
            var on = _category == id;
            var g = Ui.Glyph(glyph, 13, on ? "Accent" : "TextSecondary"); g.Width = 18; g.Margin = new Thickness(0, 0, 8, 0);
            var n = Ui.Text(count.ToString(), 11, null, warn && count > 0 ? "Warning" : "TextTertiary");
            var dock = new DockPanel();
            DockPanel.SetDock(n, Dock.Right); dock.Children.Add(n);
            DockPanel.SetDock(g, Dock.Left); dock.Children.Add(g);
            dock.Children.Add(Ui.Text(label, 12.5, on ? FontWeights.SemiBold : FontWeights.Normal));
            var b = Ui.RowChrome(dock, on);
            b.Cursor = Cursors.Hand;
            b.MouseLeftButtonUp += (_, _) => { _category = id; _editing = false; S.VaultDraft = null; Render(); };
            if (id.StartsWith("tag:"))
            {
                var tag = id[4..];
                var m = new ContextMenu();
                var rename = new MenuItem { Header = $"Rename “{tag}”…" };
                rename.Click += (_, _) =>
                {
                    if (Ui.Prompt(Owner, "Rename tag", $"Every item tagged “{tag}” is updated.", tag) is { } nt)
                    { S.Vault.RenameTag(tag, nt); if (_category == id) _category = "tag:" + VaultStore.NormalizeTag(nt); }
                };
                var del = new MenuItem { Header = "Delete tag (items stay)" };
                del.Click += (_, _) => { if (_category == id) _category = "all"; S.Vault.DeleteTag(tag); };
                m.Items.Add(rename); m.Items.Add(del);
                b.ContextMenu = m;
            }
            col.Children.Add(b);
        }
        var items = S.Vault.Items;
        cat("all", "All items", "", items.Count);
        cat("fav", "Favorites", Ui.G.Star, items.Count(i => i.Favorite));
        cat("codes", "Authenticator", Ui.G.Clock, items.Count(i => i.HasTotp));
        cat("login", "Logins", Ui.G.Key, items.Count(i => i.Kind == VaultItemKind.Login));
        cat("note", "Secure Notes", Ui.G.Note, items.Count(i => i.Kind == VaultItemKind.Note));
        cat("card", "Cards", Ui.G.Card, items.Count(i => i.Kind == VaultItemKind.Card));
        cat("health", "Password health", Ui.G.Health, h.Total, warn: true);

        var tagHead = new DockPanel { Margin = new Thickness(6, 14, 0, 2) };
        var plus = Ui.IconButton(Ui.G.Add, () =>
        {
            if (S.SelectedVault is not Guid id) { Toast.Show("Select an item first, or add tags in the item editor", Ui.G.Tag); return; }
            if (Ui.Prompt(Owner, "Add a tag", "e.g. work, bank, family, social") is { } t) S.Vault.AddTag(t, new[] { id });
        }, "Tag the selected item", "TextSecondary", 11);
        DockPanel.SetDock(plus, Dock.Right); tagHead.Children.Add(plus);
        tagHead.Children.Add(Ui.SectionTitle("Tags"));
        col.Children.Add(tagHead);
        var tags = S.Vault.TagCounts;
        if (tags.Count == 0) col.Children.Add(Ui.Text("Add tags like work, bank or family to any item, then filter here.", 11, null, "TextTertiary", wrap: true));
        foreach (var (tag, count) in tags) cat("tag:" + tag, tag, Ui.G.Tag, count);
        var wrap = new Border { Child = Ui.Scroll(col) };
        wrap.SetResourceReference(Border.BackgroundProperty, "Sidebar");
        wrap.Opacity = 1;
        return wrap;
    }

    private FrameworkElement HealthSummary()
    {
        var h = S.Vault.Health;
        var g = new UniformGrid { Columns = 3, Margin = new Thickness(10, 0, 10, 8) };
        void badge(int n, string label, string brush)
        {
            var c = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            var num = Ui.Text(n.ToString(), 15, FontWeights.Bold, brush); num.HorizontalAlignment = HorizontalAlignment.Center;
            var l = Ui.Text(label, 10, null, "TextTertiary"); l.HorizontalAlignment = HorizontalAlignment.Center;
            c.Children.Add(num); c.Children.Add(l);
            var card = Ui.Card(c, 6); card.Margin = new Thickness(2);
            g.Children.Add(card);
        }
        badge(h.Weak.Count, "weak", "Danger"); badge(h.Reused.Count, "reused", "Warning"); badge(h.Old.Count, "1y+ old", "TextSecondary");
        return g;
    }

    private ContextMenu RowMenu(VaultItem v)
    {
        var m = new ContextMenu();
        var add = new MenuItem { Header = "Add tag" };
        foreach (var (tag, _) in S.Vault.TagCounts.Where(t => !v.Tags.Contains(t.Tag)))
        { var tt = tag; var mi = new MenuItem { Header = tt }; mi.Click += (_, _) => S.Vault.AddTag(tt, new[] { v.Id }); add.Items.Add(mi); }
        var newTag = new MenuItem { Header = "New tag…" };
        newTag.Click += (_, _) => { if (Ui.Prompt(Owner, "Add a tag", "e.g. work, bank, family, social") is { } t) S.Vault.AddTag(t, new[] { v.Id }); };
        add.Items.Add(newTag);
        m.Items.Add(add);
        if (v.Tags.Count > 0)
        {
            var rem = new MenuItem { Header = "Remove tag" };
            foreach (var t in v.Tags) { var tt = t; var mi = new MenuItem { Header = tt }; mi.Click += (_, _) => S.Vault.RemoveTag(tt, new[] { v.Id }); rem.Items.Add(mi); }
            m.Items.Add(rem);
        }
        m.Items.Add(new Separator());
        var fav = new MenuItem { Header = v.Favorite ? "Remove from favorites" : "Add to favorites" };
        fav.Click += (_, _) => S.Vault.ToggleFavorite(v.Id);
        m.Items.Add(fav);
        return m;
    }

    // ───────────── Detail ─────────────

    private FrameworkElement Detail(VaultItem item)
    {
        var col = new StackPanel { Margin = new Thickness(22) };
        var head = new DockPanel();
        var right = Ui.Row(
            Ui.IconButton(item.Favorite ? Ui.G.StarFill : Ui.G.Star, () => S.Vault.ToggleFavorite(item.Id), "Favorite", item.Favorite ? "Warning" : "TextSecondary"),
            Ui.Button("Edit", () => { _editing = true; _detail.Content = DetailOrEditor(); }, glyph: Ui.G.Edit));
        DockPanel.SetDock(right, Dock.Right); head.Children.Add(right);
        var av = Rows.Avatar(item, 48); av.Margin = new Thickness(0, 0, 14, 0); DockPanel.SetDock(av, Dock.Left); head.Children.Add(av);
        head.Children.Add(Ui.Col(2, Ui.Display(item.Title, 20), Ui.Text(item.Kind.Label(), 12, null, "TextTertiary")));
        col.Children.Add(head);

        var fields = new StackPanel();
        switch (item.Kind)
        {
            case VaultItemKind.Login:
                fields.Children.Add(FieldRow("Username", item.Username, false, item, "username"));
                fields.Children.Add(FieldRow("Password", item.Password, true, item, "password", strength: true));
                if (item.HasTotp) fields.Children.Add(TotpRow(item));
                else fields.Children.Add(LinkRow(item));
                for (var ui = 0; ui < item.Urls.Count; ui++)
                {
                    var u = item.Urls[ui]; var uu = u; var urlKey = $"url:{ui}";
                    var site = Ui.SettingRow("WEBSITE", null, Ui.Row(Ui.Text(u, 13, null, "Accent"), Ui.IconButton("", () => AppServices.OpenUrl(uu), "Open")));
                    site.ContextMenu = FieldMenu("Website", uu, () => { S.Paste.WriteText(uu); Toast.Show("Website copied"); }, () => S.SaveVaultFieldAsSnippet(item, urlKey));
                    fields.Children.Add(site);
                }
                break;
            case VaultItemKind.Otp:
                fields.Children.Add(FieldRow("Account", item.Username, false, item, "username"));
                fields.Children.Add(TotpRow(item));
                for (var ui = 0; ui < item.Urls.Count; ui++) fields.Children.Add(FieldRow("Website", item.Urls[ui], false, item, $"url:{ui}"));
                break;
            case VaultItemKind.Card:
                fields.Children.Add(FieldRow("Cardholder", item.Cardholder, false, item, "cardholder"));
                fields.Children.Add(FieldRow("Number", item.CardNumber, true, item, "cardNumber"));
                fields.Children.Add(FieldRow("Expiry", item.CardExpiry, false, item, "cardExpiry"));
                fields.Children.Add(FieldRow("Security code", item.CardCvv, true, item, "cardCVV"));
                if (item.CardPin.Length > 0) fields.Children.Add(FieldRow("PIN", item.CardPin, true, item, "cardPIN"));
                break;
        }
        foreach (var f in item.CustomFields) fields.Children.Add(FieldRow(f.Name, f.Value, f.Hidden, item, VaultItem.CustomKey(f)));
        if (fields.Children.Count > 0) { var card = Ui.Card(fields, 6); card.Margin = new Thickness(0, 18, 0, 0); col.Children.Add(card); }

        if (item.Notes.Length > 0)
        {
            col.Children.Add(Ui.SectionTitle(item.Kind == VaultItemKind.Note ? "Note" : "Notes"));
            var notes = new TextBox { Text = item.Notes, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Background = Brushes.Transparent, BorderThickness = new Thickness(0), FontSize = 13 };
            notes.SetResourceReference(Control.ForegroundProperty, "Text");
            notes.SetResourceReference(Control.FontFamilyProperty, "FontBody");
            col.Children.Add(Ui.Card(notes, 12));
            var copy = Ui.Button("Copy note", () => S.CopySecret(item.Notes, "Note"), glyph: Ui.G.Copy);
            var snip = Ui.Button("Save as snippet", () => S.SaveVaultFieldAsSnippet(item, "notes"), glyph: Ui.G.Snippet);
            snip.ToolTip = $"Type it anywhere with {S.Settings.Value.SnippetTrigger}keyword — stays linked, so edits here show up there";
            var noteActs = Ui.Row(copy, new Border { Width = 8 }, snip); noteActs.Margin = new Thickness(0, 8, 0, 0); noteActs.HorizontalAlignment = HorizontalAlignment.Left;
            col.Children.Add(noteActs);
        }
        if (item.Tags.Count > 0)
        {
            var wrap = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
            foreach (var t in item.Tags) { var tt = t; var chip = Ui.TagChip(t, () => { _category = "tag:" + tt; Render(); }); chip.ToolTip = $"Show all items tagged {t}"; wrap.Children.Add(chip); }
            col.Children.Add(wrap);
        }
        if (item.PasswordHistory.Count > 0)
        {
            var exp = new Expander { Header = Ui.Text($"Password history ({item.PasswordHistory.Count})", 12, null, "TextSecondary"), Margin = new Thickness(0, 12, 0, 0) };
            var hist = new StackPanel();
            foreach (var h in item.PasswordHistory)
            {
                var hh = h;
                var row = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
                var c = Ui.IconButton(Ui.G.Copy, () => S.CopySecret(hh.Password, "Old password"), "Copy old password", "TextSecondary", 11);
                DockPanel.SetDock(c, Dock.Right); row.Children.Add(c);
                row.Children.Add(Ui.Text($"••••••••••   {h.ChangedAt.ToLocalTime():d MMM yyyy}", 12, null, "TextTertiary"));
                hist.Children.Add(row);
            }
            exp.Content = hist;
            col.Children.Add(exp);
        }
        var foot = new DockPanel { Margin = new Thickness(0, 20, 0, 0) };
        var del = Ui.Button("Delete", () =>
        {
            if (Dialogs.Confirm(Owner, $"Delete “{item.Title}”?", "This can't be undone (unless you restore a backup).", "Delete permanently"))
            { S.Vault.Delete(item.Id); S.SelectedVault = null; }
        }, Ui.Kind.Danger);
        DockPanel.SetDock(del, Dock.Right); foot.Children.Add(del);
        foot.Children.Add(Ui.Text($"Created {item.CreatedAt.ToLocalTime():d MMM yyyy} · updated {Ui.Relative(item.UpdatedAt)} ago", 11, null, "TextTertiary"));
        col.Children.Add(foot);
        return Ui.Scroll(col);
    }

    private FrameworkElement FieldRow(string label, string value, bool secret, VaultItem item, string key, bool strength = false)
    {
        var shown = false;
        var text = secret ? Ui.Mono(Mask(value), 13.5) : Ui.Text(value.Length == 0 ? "—" : value, 13.5);
        text.TextWrapping = TextWrapping.Wrap;
        var left = new StackPanel();
        left.Children.Add(text);
        if (strength && value.Length > 0) { var m = new StrengthMeter(); m.Update(value); m.Margin = new Thickness(0, 4, 0, 0); left.Children.Add(m); }
        var acts = new StackPanel { Orientation = Orientation.Horizontal };
        void copy()
        {
            if (secret) S.CopySecret(value, label); else { S.Paste.WriteText(value); Toast.Show($"{label} copied"); }
            S.Vault.MarkUsed(item.Id);
        }
        void makeSnippet() => S.SaveVaultFieldAsSnippet(item, key);
        FrameworkElement? snipBtn = null;
        if (value.Length > 0)
        {
            // Shown on hover only, so the detail view stays clean.
            snipBtn = Ui.IconButton(Ui.G.Snippet, makeSnippet, "Save as snippet");
            snipBtn.Visibility = Visibility.Hidden;
            acts.Children.Add(snipBtn);
            if (secret) acts.Children.Add(Ui.IconButton(Ui.G.Eye, () => { shown = !shown; text.Text = shown ? value : Mask(value); }, "Show / hide"));
            acts.Children.Add(Ui.IconButton(Ui.G.Copy, copy, "Copy"));
        }
        var grid = new Grid { Margin = new Thickness(10, 8, 6, 8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var l = Ui.Text(label.ToUpperInvariant(), 10, FontWeights.Bold, "TextTertiary"); l.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(l, 0); grid.Children.Add(l);
        Grid.SetColumn(left, 1); grid.Children.Add(left);
        Grid.SetColumn(acts, 2); grid.Children.Add(acts);
        var wrap = new Border { Child = grid, Background = Brushes.Transparent };
        wrap.SetResourceReference(Border.BorderBrushProperty, "Border");
        wrap.BorderThickness = new Thickness(0, 0, 0, 1);
        if (snipBtn != null)
        {
            wrap.MouseEnter += (_, _) => snipBtn.Visibility = Visibility.Visible;
            wrap.MouseLeave += (_, _) => snipBtn.Visibility = Visibility.Hidden;
            wrap.ContextMenu = FieldMenu(label, value, copy, makeSnippet);
        }
        return wrap;
    }

    private static ContextMenu FieldMenu(string label, string value, Action copy, Action makeSnippet)
    {
        var m = new ContextMenu();
        var c = new MenuItem { Header = $"Copy {label}" }; c.Click += (_, _) => copy(); m.Items.Add(c);
        var s = new MenuItem { Header = "Save as snippet…" }; s.Click += (_, _) => makeSnippet(); m.Items.Add(s);
        return m;
    }

    private static string Mask(string v) => v.Length == 0 ? "—" : new string('•', Math.Clamp(v.Length, 8, 18));

    private FrameworkElement TotpRow(VaultItem item) =>
        Ui.SettingRow("ONE-TIME CODE", null, Previews.TotpView(item.TotpSecret, code => { S.CopySecret(code, "One-time code"); S.Vault.MarkUsed(item.Id); }));

    /// "Two-factor: not linked" row with a smart suggestion and a picker.
    private FrameworkElement LinkRow(VaultItem login)
    {
        var best = S.Vault.OtpCandidates(login).FirstOrDefault(c => c.Suggested);
        UIElement left = best.Item != null
            ? Ui.Button($"Link “{best.Item.Title}”", () => { S.Vault.Link(best.Item.Id, login.Id, true); Toast.Show("2FA linked — the browser fills the code too", Ui.G.Link); }, Ui.Kind.Ghost, Ui.G.Sparkle)
            : Ui.Text("Not linked", 13, null, "TextTertiary");
        var pick = Ui.Button("Link 2FA code…", () => LinkPicker.Show(S, Owner, login, (otp, remove) =>
        {
            S.Vault.Link(otp.Id, login.Id, remove);
            Toast.Show("2FA linked — the browser fills the code too", Ui.G.Link);
        }), glyph: Ui.G.Link);
        return Ui.SettingRow("TWO-FACTOR", null, Ui.Row(left, new Border { Width = 8 }, pick));
    }

    // ───────────── Editor ─────────────

    private FrameworkElement Editor(VaultItem item, bool isNew)
    {
        var col = new StackPanel { Margin = new Thickness(22) };
        Guid? removeLinked = null;
        col.Children.Add(Ui.Display((isNew ? "New " : "Edit ") + item.Kind.Label(), 18));
        var (title, _, _) = Ui.Field("Title", item.Title, v => item.Title = v, item.Kind == VaultItemKind.Login ? "e.g. My bank" : "Title");
        col.Children.Add(Spaced(title));
        var urlsText = string.Join("\n", item.Urls);

        if (item.Kind is VaultItemKind.Login or VaultItemKind.Otp)
        {
            var (user, _, _) = Ui.Field(item.Kind == VaultItemKind.Otp ? "Account" : "Username / email", item.Username, v => item.Username = v, "you@example.com");
            col.Children.Add(Spaced(user));
        }
        if (item.Kind == VaultItemKind.Login)
        {
            var meter = new StrengthMeter(); meter.Update(item.Password);
            var (pw, _, setPw) = Ui.Field("Password", item.Password, v => { item.Password = v; meter.Update(v); }, secret: true, mono: true);
            var pwRow = new DockPanel();
            var gen = Ui.Row(Ui.IconButton(Ui.G.Refresh, () => setPw(PasswordGenerator.Generate(S.Settings.Value.Generator)), "Generate new password"),
                             Ui.IconButton(Ui.G.Settings, () => GeneratorWindow.Show(S, Owner, p => setPw(p)), "Generator options"));
            gen.VerticalAlignment = VerticalAlignment.Bottom;
            DockPanel.SetDock(gen, Dock.Right); pwRow.Children.Add(gen); pwRow.Children.Add(pw);
            col.Children.Add(Spaced(pwRow));
            col.Children.Add(meter);
        }
        if (item.Kind is VaultItemKind.Login or VaultItemKind.Otp)
        {
            var (urls, _, _) = Ui.Field("Websites (one per line)", urlsText, v => urlsText = v, multiline: true, minHeight: 40);
            col.Children.Add(Spaced(urls));
            var preview = new ContentControl();
            void showTotp() => preview.Content = item.TotpSecret.Length == 0 ? null
                : TotpConfig.Parse(item.TotpSecret) != null ? Previews.TotpView(item.TotpSecret) : Ui.Text("Not a valid secret", 11, null, "Danger");
            var (totp, _, setTotp) = Ui.Field(item.Kind == VaultItemKind.Otp ? "Secret key or otpauth:// link" : "Two-factor secret (TOTP)", item.TotpSecret,
                v => { item.TotpSecret = v; showTotp(); }, "Base32 secret or otpauth:// link", mono: true);
            var totpRow = new DockPanel();
            var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom };
            if (item.Kind == VaultItemKind.Login)
                tools.Children.Add(Ui.Button("Link 2FA code…", () => LinkPicker.Show(S, Owner, WithUrls(item, urlsText), (otp, remove) =>
                {
                    setTotp(otp.TotpSecret);
                    removeLinked = remove ? otp.Id : null;
                }), glyph: Ui.G.Link));
            tools.Children.Add(Ui.IconButton(Ui.G.Qr, async () =>
            {
                var img = System.Windows.Clipboard.ContainsImage() ? System.Windows.Clipboard.GetImage() : null;
                if (img == null) { Toast.Show("Copy a QR code image first (Win+Shift+S)", Ui.G.Qr, 2.5); return; }
                await Task.Yield(); var found = QrCodes.Decode(img);
                var payload = found.FirstOrDefault(p => TotpConfig.Parse(p) != null);
                if (payload != null) { setTotp(payload); Toast.Show("Two-factor code added", Ui.G.Check); }
                else Toast.Show("No 2FA QR code found", Ui.G.Warn);
            }, "Read a 2FA QR code image from the clipboard"));
            DockPanel.SetDock(tools, Dock.Right); totpRow.Children.Add(tools); totpRow.Children.Add(totp);
            col.Children.Add(Spaced(totpRow));
            if (item.Kind == VaultItemKind.Login && item.TotpSecret.Length == 0)
            {
                var best = S.Vault.OtpCandidates(WithUrls(item, urlsText)).FirstOrDefault(c => c.Suggested);
                if (best.Item != null)
                {
                    var sug = Ui.Button($"Suggested: link “{best.Item.Title}”{(best.Item.Username.Length > 0 ? " · " + best.Item.Username : "")}",
                        () => { setTotp(best.Item.TotpSecret); removeLinked = best.Item.Id; }, Ui.Kind.Ghost, Ui.G.Sparkle);
                    sug.HorizontalAlignment = HorizontalAlignment.Left;
                    col.Children.Add(sug);
                }
            }
            col.Children.Add(preview);
            showTotp();
        }
        if (item.Kind == VaultItemKind.Card)
        {
            var (holder, _, _) = Ui.Field("Cardholder", item.Cardholder, v => item.Cardholder = v);
            var (num, _, _) = Ui.Field("Card number", item.CardNumber, v => item.CardNumber = v, secret: true, mono: true);
            var (exp, _, _) = Ui.Field("Expiry (MM/YY)", item.CardExpiry, v => item.CardExpiry = v, "08/29");
            var (cvv, _, _) = Ui.Field("Security code", item.CardCvv, v => item.CardCvv = v, secret: true, mono: true);
            var (pin, _, _) = Ui.Field("PIN", item.CardPin, v => item.CardPin = v, secret: true, mono: true);
            col.Children.Add(Spaced(holder)); col.Children.Add(Spaced(num));
            var g = new UniformGrid { Columns = 3 };
            exp.Margin = new Thickness(0, 0, 8, 0); cvv.Margin = new Thickness(0, 0, 8, 0);
            g.Children.Add(exp); g.Children.Add(cvv); g.Children.Add(pin);
            col.Children.Add(Spaced(g));
        }
        var (notes, _, _) = Ui.Field(item.Kind == VaultItemKind.Note ? "Note" : "Notes", item.Notes, v => item.Notes = v, multiline: true, minHeight: item.Kind == VaultItemKind.Note ? 220 : 70);
        col.Children.Add(Spaced(notes));

        col.Children.Add(Ui.SectionTitle("Custom fields"));
        var fieldsPanel = new StackPanel();
        void drawFields()
        {
            fieldsPanel.Children.Clear();
            foreach (var f in item.CustomFields)
            {
                var ff = f;
                var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var name = Ui.StyledTextBox(f.Name); name.TextChanged += (_, _) => ff.Name = name.Text;
                var val = Ui.StyledTextBox(f.Value); val.TextChanged += (_, _) => ff.Value = val.Text;
                var nb = Ui.FieldFrame(name); nb.Margin = new Thickness(0, 0, 6, 0);
                Grid.SetColumn(nb, 0); row.Children.Add(nb);
                var vb = Ui.FieldFrame(val); Grid.SetColumn(vb, 1); row.Children.Add(vb);
                var hidden = new CheckBox { Content = Ui.Text("Hidden", 11, null, "TextSecondary"), IsChecked = f.Hidden, Margin = new Thickness(8, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
                hidden.Checked += (_, _) => ff.Hidden = true; hidden.Unchecked += (_, _) => ff.Hidden = false;
                var rm = Ui.IconButton(Ui.G.Delete, () => { item.CustomFields.Remove(ff); drawFields(); }, "Remove", "TextTertiary", 11);
                var r = Ui.Row(hidden, rm); Grid.SetColumn(r, 2); row.Children.Add(r);
                fieldsPanel.Children.Add(row);
            }
        }
        drawFields();
        col.Children.Add(fieldsPanel);
        var addField = Ui.Button("Add field", () => { item.CustomFields.Add(new CustomField()); drawFields(); }, glyph: Ui.G.Add);
        addField.HorizontalAlignment = HorizontalAlignment.Left;
        col.Children.Add(addField);

        col.Children.Add(Ui.SectionTitle("Tags"));
        var tagHost = new ContentControl();
        void drawTags() => tagHost.Content = TagEditor.Build(item.Tags, S.Vault.TagCounts.Select(t => t.Tag), tags => { item.Tags = tags; drawTags(); });
        drawTags();
        col.Children.Add(tagHost);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        actions.Children.Add(Ui.Button("Cancel", () => { if (isNew) S.VaultDraft = null; _editing = false; Render(); }));
        var save = Ui.Button(isNew ? "Add to vault" : "Save", () =>
        {
            item.Title = item.Title.Trim();
            if (item.Title.Length == 0) { Toast.Show("Add a title", Ui.G.Warn); return; }
            item.Urls = urlsText.Split('\n').Select(u => u.Trim()).Where(u => u.Length > 0).ToList();
            item.CustomFields = item.CustomFields.Where(f => f.Name.Length > 0 || f.Value.Length > 0).ToList();
            S.Vault.Upsert(item);
            if (removeLinked is Guid rid && rid != item.Id && item.TotpSecret.Length > 0) S.Vault.Delete(rid);
            S.VaultDraft = null; S.SelectedVault = item.Id; _editing = false;
            Toast.Show(isNew ? "Added to vault" : "Saved", Ui.G.Lock);
        }, Ui.Kind.Primary, Ui.G.Save);
        save.Margin = new Thickness(8, 0, 0, 0);
        actions.Children.Add(save);
        col.Children.Add(actions);
        return Ui.Scroll(col);
    }

    private static VaultItem WithUrls(VaultItem item, string urlsText)
    {
        var copy = item.Clone();
        copy.Urls = urlsText.Split('\n').Select(u => u.Trim()).Where(u => u.Length > 0).ToList();
        return copy;
    }

    private static FrameworkElement Spaced(FrameworkElement el) { el.Margin = new Thickness(0, 12, 0, 0); return el; }

    // ───────────── Authenticator ─────────────

    private FrameworkElement Authenticator()
    {
        var root = new DockPanel();
        var bar = new DockPanel { Margin = new Thickness(14) };
        var (search, box) = Ui.SearchBox("Search 2FA codes");
        search.Width = 260;
        box.Text = _query;
        var grid = new WrapPanel { Margin = new Thickness(10) };
        void fill()
        {
            grid.Children.Clear();
            var items = S.Vault.Items.Where(i => i.HasTotp && i.Matches(_query)).OrderBy(i => i.Title, StringComparer.OrdinalIgnoreCase).ToList();
            if (items.Count == 0)
            {
                grid.Children.Add(new Border { Width = 600, Height = 300, Child = Ui.EmptyState(_query.Length > 0 ? Pose.Search : Pose.Key, _query.Length > 0 ? "No matches" : "No 2FA codes yet", _query.Length > 0 ? "" :
                    $"Import everything from Google Authenticator in one go, or add a secret key. Then press {S.Settings.Value.WinHotkeyCodes} anywhere to type a code.") });
                return;
            }
            foreach (var v in items) grid.Children.Add(CodeCard(v));
        }
        box.TextChanged += (_, _) => { _query = box.Text; fill(); };
        var buttons = Ui.Row(
            Ui.Button("Import from Google Authenticator", () => ImportSheet.Show(S, Owner, 1), glyph: Ui.G.Qr),
            new Border { Width = 8 },
            Ui.Button("Back up as QR", () => QrBackupWindow.Show(S, Owner), glyph: Ui.G.Qr),
            new Border { Width = 8 },
            Ui.Button("Add code", () => NewItem(VaultItemKind.Otp), Ui.Kind.Primary, Ui.G.Add));
        DockPanel.SetDock(buttons, Dock.Right); bar.Children.Add(buttons);
        bar.Children.Add(Ui.Row(search));
        DockPanel.SetDock(bar, Dock.Top); root.Children.Add(bar);
        root.Children.Add(Ui.Scroll(grid));
        fill();
        return root;
    }

    private FrameworkElement CodeCard(VaultItem v)
    {
        var col = new StackPanel { Width = 210 };
        var head = new DockPanel();
        var edit = Ui.IconButton(Ui.G.Edit, () => { S.SelectedVault = v.Id; _category = "all"; _editing = false; Render(); }, "Open", "TextTertiary", 11);
        DockPanel.SetDock(edit, Dock.Right); head.Children.Add(edit);
        var av = Rows.Avatar(v, 26); av.Margin = new Thickness(0, 0, 8, 0); DockPanel.SetDock(av, Dock.Left); head.Children.Add(av);
        head.Children.Add(Ui.Col(0, Ui.Text(v.Title, 12.5, FontWeights.SemiBold), Ui.Text(v.Username, 10.5, null, "TextTertiary")));
        col.Children.Add(head);
        var code = Previews.TotpView(v.TotpSecret, null, 26);
        code.Margin = new Thickness(0, 10, 0, 4);
        col.Children.Add(code);
        col.Children.Add(Ui.Text("Click to copy", 10.5, null, "TextTertiary"));
        var card = Ui.Card(col, 14);
        card.Margin = new Thickness(6);
        card.Cursor = Cursors.Hand;
        card.MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && IsInside(d, edit)) return;
            if (TotpConfig.Parse(v.TotpSecret) is { } cfg) { S.CopySecret(cfg.Code(), $"{v.Title} code"); S.Vault.MarkUsed(v.Id); }
        };
        return card;
    }

    private static bool IsInside(DependencyObject d, DependencyObject container)
    {
        while (d != null) { if (d == container) return true; d = VisualTreeHelper.GetParent(d); }
        return false;
    }
}

/// Visual strength bar + label.
public sealed class StrengthMeter : StackPanel
{
    private readonly Border[] _bars = new Border[4];
    private readonly TextBlock _label = Ui.Text("", 11, null, "TextSecondary");

    public StrengthMeter()
    {
        Orientation = Orientation.Horizontal;
        Margin = new Thickness(0, 6, 0, 0);
        for (var i = 0; i < 4; i++)
        {
            _bars[i] = new Border { Width = 28, Height = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 3, 0), VerticalAlignment = VerticalAlignment.Center };
            _bars[i].SetResourceReference(Border.BackgroundProperty, "Border");
            Children.Add(_bars[i]);
        }
        _label.Margin = new Thickness(8, 0, 0, 0);
        Children.Add(_label);
    }

    public void Update(string pw)
    {
        var s = PasswordStrength.Evaluate(pw);
        var key = s.Score <= 1 ? "Danger" : s.Score == 2 ? "Warning" : "Success";
        for (var i = 0; i < 4; i++)
            _bars[i].SetResourceReference(Border.BackgroundProperty, pw.Length > 0 && i < Math.Max(1, s.Score) ? key : "Border");
        _label.Text = pw.Length == 0 ? "" : $"{s.Label} · {(int)s.Bits} bits";
    }
}

/// Password generator window (random / passphrase / PIN).
public static class GeneratorWindow
{
    public static void Show(AppServices s, Window? owner, Action<string>? onUse)
    {
        var w = Dialogs.Sheet(owner, "Password generator", 420, 460);
        w.SizeToContent = SizeToContent.Height; w.ResizeMode = ResizeMode.NoResize;
        var o = s.Settings.Value.Generator;
        var output = Ui.Mono("", 15, FontWeights.Medium);
        output.TextWrapping = TextWrapping.Wrap;
        var meter = new StrengthMeter();
        var options = new StackPanel();
        string result = "";
        void regen() { result = PasswordGenerator.Generate(o); output.Text = result; meter.Update(result); s.Settings.Update(x => x.Generator = o); }
        void drawOptions()
        {
            options.Children.Clear();
            switch (o.Mode)
            {
                case "random":
                    var slider = new Slider { Minimum = 8, Maximum = 64, Value = o.Length, IsSnapToTickEnabled = true, TickFrequency = 1, Width = 220 };
                    var len = Ui.Text($"Length {o.Length}", 12.5);
                    slider.ValueChanged += (_, e) => { o.Length = (int)e.NewValue; len.Text = $"Length {o.Length}"; regen(); };
                    options.Children.Add(Ui.SettingRow("", null, Ui.Row(len, new Border { Width = 10 }, slider)));
                    options.Children.Add(Check("A–Z", o.Uppercase, v => o.Uppercase = v));
                    options.Children.Add(Check("a–z", o.Lowercase, v => o.Lowercase = v));
                    options.Children.Add(Check("0–9", o.Digits, v => o.Digits = v));
                    options.Children.Add(Check("Symbols !@#", o.Symbols, v => o.Symbols = v));
                    options.Children.Add(Check("Avoid look-alike characters (l, 1, O, 0)", o.AvoidAmbiguous, v => o.AvoidAmbiguous = v));
                    break;
                case "passphrase":
                    options.Children.Add(Ui.SettingRow("Words", null, Ui.Choice(Enumerable.Range(3, 8).Select(n => (n, n.ToString())), o.Words, v => { o.Words = v; regen(); }, 80)));
                    options.Children.Add(Ui.SettingRow("Separator", null, Ui.Choice(new[] { ("-", "-"), (".", "."), ("_", "_"), (" ", "space"), (",", ",") }, o.Separator, v => { o.Separator = v; regen(); }, 90)));
                    options.Children.Add(Check("Capitalize", o.CapitalizeWords, v => o.CapitalizeWords = v));
                    options.Children.Add(Check("Include a number", o.IncludeNumber, v => o.IncludeNumber = v));
                    break;
                default:
                    options.Children.Add(Ui.SettingRow("Digits", null, Ui.Choice(Enumerable.Range(4, 9).Select(n => (n, n.ToString())), o.PinLength, v => { o.PinLength = v; regen(); }, 80)));
                    break;
            }
        }
        FrameworkElement Check(string label, bool value, Action<bool> set)
        {
            var c = new CheckBox { Content = Ui.Text(label, 12.5), IsChecked = value, Margin = new Thickness(0, 4, 0, 0) };
            c.Checked += (_, _) => { set(true); regen(); };
            c.Unchecked += (_, _) => { set(false); regen(); };
            return c;
        }
        var modes = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 8) };
        void drawModes()
        {
            modes.Children.Clear();
            foreach (var (id, label) in new[] { ("random", "Random"), ("passphrase", "Passphrase"), ("pin", "PIN") })
            { var ii = id; modes.Children.Add(Ui.Pill(label, o.Mode == id, () => { o.Mode = ii; drawModes(); drawOptions(); regen(); })); }
        }
        drawModes(); drawOptions(); regen();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        buttons.Children.Add(Ui.Button("Regenerate", regen, glyph: Ui.G.Refresh));
        var copy = Ui.Button("Copy", () => s.CopySecret(result, "Password"), glyph: Ui.G.Copy); copy.Margin = new Thickness(8, 0, 0, 0);
        buttons.Children.Add(copy);
        if (onUse != null) { var use = Ui.Button("Use", () => { onUse(result); w.Close(); }, Ui.Kind.Primary); use.Margin = new Thickness(8, 0, 0, 0); buttons.Children.Add(use); }
        var col = new StackPanel { Margin = new Thickness(20) };
        col.Children.Add(Ui.Display("Password generator", 16));
        var outCard = Ui.Card(output, 12, elevated: true); outCard.Margin = new Thickness(0, 12, 0, 0);
        col.Children.Add(outCard); col.Children.Add(meter); col.Children.Add(modes); col.Children.Add(options); col.Children.Add(buttons);
        w.Content = col;
        w.ShowDialog();
    }
}

/// Searchable list of separate 2FA entries (suggestions first) for linking to a login.
public static class LinkPicker
{
    public static void Show(AppServices s, Window? owner, VaultItem login, Action<VaultItem, bool> onPick)
    {
        var w = Dialogs.Sheet(owner, "Link a 2FA code", 440, 520);
        var remove = true;
        var all = s.Vault.OtpCandidates(login);
        var list = new StackPanel();
        var (search, box) = Ui.SearchBox("Search your Authenticator codes");
        void fill()
        {
            list.Children.Clear();
            var items = box.Text.Length == 0 ? all : all.Where(c => c.Item.Matches(box.Text)).ToList();
            if (items.Count == 0)
            {
                list.Children.Add(Ui.Text(all.Count == 0 ? "No separate 2FA codes yet — import them from Google Authenticator (Vault → Import)." : "No matches.", 12, null, "TextSecondary", wrap: true));
                return;
            }
            foreach (var (item, suggested) in items)
            {
                var it = item;
                var dock = new DockPanel();
                var code = Ui.Mono(TotpConfig.Parse(item.TotpSecret)?.Code() ?? "", 13, FontWeights.SemiBold, "TextSecondary");
                DockPanel.SetDock(code, Dock.Right); dock.Children.Add(code);
                var av = Rows.Avatar(item, 26); av.Margin = new Thickness(0, 0, 10, 0); DockPanel.SetDock(av, Dock.Left); dock.Children.Add(av);
                var names = new StackPanel();
                var titleRow = Ui.Row(Ui.Text(item.Title, 12.5, FontWeights.Medium));
                if (suggested)
                {
                    var tag = new Border { Child = Ui.Text("Suggested", 9.5, FontWeights.Bold, "AccentText"), Padding = new Thickness(5, 1, 5, 1), Margin = new Thickness(6, 0, 0, 0) };
                    tag.SetResourceReference(Border.BackgroundProperty, "Accent");
                    titleRow.Children.Add(tag);
                }
                names.Children.Add(titleRow);
                names.Children.Add(Ui.Text(item.Username, 10.5, null, "TextTertiary"));
                dock.Children.Add(names);
                var row = Ui.RowChrome(dock, false);
                row.Cursor = Cursors.Hand;
                row.MouseLeftButtonUp += (_, _) => { onPick(it, remove); w.Close(); };
                list.Children.Add(row);
            }
        }
        box.TextChanged += (_, _) => fill();
        var merge = new CheckBox { Content = Ui.Text("Merge: remove the separate Authenticator entry", 11.5, null, "TextSecondary"), IsChecked = true };
        merge.Checked += (_, _) => remove = true; merge.Unchecked += (_, _) => remove = false;
        var root = new DockPanel { Margin = new Thickness(16) };
        var top = Ui.Col(10, Ui.Text($"Link a 2FA code to “{(login.Title.Length == 0 ? "this login" : login.Title)}”", 13, FontWeights.SemiBold), search);
        top.Margin = new Thickness(0, 0, 0, 10);
        DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
        merge.Margin = new Thickness(0, 10, 0, 0);
        DockPanel.SetDock(merge, Dock.Bottom); root.Children.Add(merge);
        root.Children.Add(Ui.Scroll(list));
        w.Content = root;
        fill();
        w.ShowDialog();
    }
}

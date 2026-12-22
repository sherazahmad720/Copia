using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Copia.Core;

namespace Copia.UI;

public sealed class SnippetsPage : Page
{
    private string _query = "";
    private string? _folder;
    private readonly ListBox _list = new();
    private readonly ContentControl _editor = new();
    private TextBox? _searchBox;

    public SnippetsPage(AppServices s) : base(s)
    {
        Watch(h => s.Snippets.Changed += h, h => s.Snippets.Changed -= h);
        PageLists.Setup(_list, typeof(SnippetListRow));
        _list.SelectionChanged += (_, _) =>
        {
            if (_list.SelectedItem is Snippet sn && S.SnippetDraft == null) { S.SelectedSnippet = sn.Id; _editor.Content = Editor(sn.Clone(), isNew: false); }
        };
    }

    protected override void Render()
    {
        var focus = PageLists.RememberFocus(_searchBox, _list);
        var st = S.Settings.Value;
        var root = new DockPanel();
        var header = MainWindow.Header("Snippets", $"Type {st.SnippetTrigger} anywhere, then a keyword — Tab inserts the suggestion.",
            Ui.Button($"Trigger: {st.SnippetTrigger}", () => S.OpenSettings("snippets"), glyph: Ui.G.Keyboard),
            Ui.Button("New snippet", () => { S.SelectedSnippet = null; S.SnippetDraft = new Snippet { Folder = _folder ?? "" }; Render(); }, Ui.Kind.Primary, Ui.G.Add));
        DockPanel.SetDock(header, Dock.Top); root.Children.Add(header);

        if (!st.SnippetsEnabled || !S.Engine.IsRunning)
        {
            var banner = new DockPanel { Margin = new Thickness(22, 0, 22, 12) };
            var btn = st.SnippetsEnabled ? Ui.Button("Restart", () => { S.Engine.Restart(); Render(); }, Ui.Kind.Primary)
                                         : Ui.Button("Turn on", () => S.Settings.Update(x => x.SnippetsEnabled = true), Ui.Kind.Primary);
            DockPanel.SetDock(btn, Dock.Right); banner.Children.Add(btn);
            banner.Children.Add(Ui.Text(st.SnippetsEnabled ? "Snippet expansion isn't running." : "Snippet expansion is turned off.", 12.5, null, "Warning"));
            DockPanel.SetDock(banner, Dock.Top); root.Children.Add(banner);
        }

        var bar = new DockPanel { Margin = new Thickness(22, 0, 22, 12) };
        var (search, box) = Ui.SearchBox("Search snippets");
        search.Width = 300; search.Margin = new Thickness(0, 0, 12, 0);
        box.Text = _query;
        _searchBox = box;
        PageLists.DownMovesTo(box, _list);
        box.TextChanged += (_, _) => { _query = box.Text; Fill(); };
        DockPanel.SetDock(search, Dock.Left); bar.Children.Add(search);
        var pills = new StackPanel { Orientation = Orientation.Horizontal };
        pills.Children.Add(Ui.Pill("All", _folder == null, () => { _folder = null; Render(); }));
        foreach (var f in S.Snippets.Folders) { var ff = f; pills.Children.Add(Ui.Pill(f, _folder == f, () => { _folder = ff; Render(); })); }
        bar.Children.Add(pills);
        DockPanel.SetDock(bar, Dock.Top); root.Children.Add(bar);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(_list, 0); grid.Children.Add(Ui.Detach(_list));
        var d = Ui.Divider(true); Grid.SetColumn(d, 1); grid.Children.Add(d);
        Grid.SetColumn(_editor, 2); grid.Children.Add(Ui.Detach(_editor));
        var gwrap = new Border { Child = grid };
        gwrap.SetResourceReference(Border.BorderBrushProperty, "Border");
        gwrap.BorderThickness = new Thickness(0, 1, 0, 0);
        root.Children.Add(gwrap);
        Content = root;
        Fill();
        focus(_searchBox);
    }

    private void Fill()
    {
        var items = (_query.Length == 0 ? S.Snippets.Snippets.OrderByDescending(x => x.UpdatedAt).ToList() : S.Snippets.Search(_query, 500))
            .Where(x => _folder == null || x.Folder == _folder).ToList();
        _list.SetValue(SelectableRow.QueryProperty, _query);
        _list.ItemsSource = items;
        if (S.SnippetDraft != null) { _list.SelectedItem = null; _editor.Content = Editor(S.SnippetDraft, isNew: true); return; }
        var sel = items.FirstOrDefault(x => x.Id == S.SelectedSnippet) ?? items.FirstOrDefault();
        _list.SelectedItem = sel;
        _editor.Content = sel != null ? Editor(sel.Clone(), false)
            : _query.Length > 0 ? Ui.EmptyState(Pose.Search, "No matches")
            : Ui.EmptyState(Pose.Carry, "No snippets yet", $"Save text you type often — bank details, addresses, replies — and insert it with {S.Settings.Value.SnippetTrigger}keyword.");
    }

    private FrameworkElement Editor(Snippet draft, bool isNew)
    {
        var content = draft.Content;
        var locked = false;
        if (draft.IsProtected && draft.SealedContent != null)
        {
            if (S.Vault.OpenString(draft.SealedContent) is { } plain) content = plain; else locked = true;
        }
        var col = new StackPanel { Margin = new Thickness(22) };
        var error = Ui.Text("", 10.5, null, "Danger");
        var hint = Ui.Mono("", 10.5, null, "Accent");
        string? validate(string k)
        {
            k = k.Trim();
            if (k.Length == 0) return "Add a keyword";
            if (k.Any(char.IsWhiteSpace)) return "No spaces — use - or _";
            if (S.Snippets.IsKeywordTaken(k, draft.Id)) return "Already used by another snippet";
            return null;
        }
        void syncHint() { var e = validate(draft.Keyword); error.Text = e ?? ""; hint.Text = e == null ? $"Type {S.Settings.Value.SnippetTrigger}{draft.Keyword.Trim()}" : ""; }

        var (kw, _, _) = Ui.Field("Keyword", draft.Keyword, v => { draft.Keyword = v; syncHint(); }, "e.g. mb", mono: true);
        var (title, _, _) = Ui.Field("Title", draft.Title, v => draft.Title = v, "e.g. Bank account");
        var (folder, _, _) = Ui.Field("Folder", draft.Folder, v => draft.Folder = v, "Optional");
        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        var kwCol = Ui.Col(3, kw, error, hint);
        kwCol.Margin = new Thickness(0, 0, 12, 0);
        Grid.SetColumn(kwCol, 0); top.Children.Add(kwCol);
        title.Margin = new Thickness(0, 0, 12, 0); Grid.SetColumn(title, 1); top.Children.Add(title);
        Grid.SetColumn(folder, 2); top.Children.Add(folder);
        col.Children.Add(top);
        syncHint();

        Func<string> getContent = () => content;
        if (draft.VaultLink is { } link)
        {
            // A linked snippet has no content of its own — it types the vault field's current value.
            var item = S.Vault.Items.FirstOrDefault(i => i.Id == link.ItemId);
            var value = item?.ValueOf(link.Field) ?? "";
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            if (item != null)
            {
                buttons.Children.Add(Ui.Button("Open in vault", () => { S.SelectedVault = link.ItemId; (Window.GetWindow(this) as MainWindow)?.Go(Section.Vault); }));
                var copy = Ui.Button("Use a copy instead", () =>
                {
                    draft.VaultLink = null; draft.IsProtected = item.IsSecretField(link.Field); draft.Content = value; draft.SealedContent = null;
                    if (isNew) S.SnippetDraft = draft;
                    _editor.Content = Editor(draft, isNew);
                });
                copy.Margin = new Thickness(8, 0, 0, 0); copy.IsEnabled = value.Length > 0;
                copy.ToolTip = "Stop following the vault and keep the value as this snippet's own content";
                buttons.Children.Add(copy);
            }
            else if (!S.Vault.IsUnlocked)
                buttons.Children.Add(Ui.Button("Unlock vault", () => (Window.GetWindow(this) as MainWindow)?.Go(Section.Vault), Ui.Kind.Primary));
            var linkCard = Ui.Card(Ui.Col(4,
                Ui.Text(S.LinkDescription(link) is { } d ? $"Linked to {d}" : "Linked to a vault item", 13, FontWeights.SemiBold),
                Ui.Text(S.Vault.IsUnlocked && item == null
                    ? "That vault item was deleted. Delete this snippet or link it again from the vault."
                    : "Always types the current value — change it in the vault and this snippet follows. Nothing is copied into snippets.", 12, null, "TextSecondary", wrap: true),
                buttons));
            linkCard.Margin = new Thickness(0, 16, 0, 0);
            col.Children.Add(linkCard);
        }
        else if (locked)
        {
            var c = Ui.Card(Ui.Col(6,
                Ui.Text("Protected snippet", 13, FontWeights.SemiBold),
                Ui.Text("Unlock the vault to view or edit its content.", 12, null, "TextSecondary"),
                Ui.Button("Unlock vault", () => (Window.GetWindow(this) as MainWindow)?.Go(Section.Vault), Ui.Kind.Primary)));
            c.Margin = new Thickness(0, 16, 0, 0);
            col.Children.Add(c);
        }
        else
        {
            var (body, get, set) = Ui.Field("Content", content, v => content = v, multiline: true, minHeight: 200);
            body.Margin = new Thickness(0, 16, 0, 0);
            col.Children.Add(body);
            getContent = get;
            col.Children.Add(Ui.SectionTitle("Insert placeholder"));
            var ph = new WrapPanel();
            foreach (var (token, help) in Copia.Snippets.Placeholders.Help)
            {
                var b = Ui.TagChip(token.Trim('{', '}'), () => set(get() + token));
                b.ToolTip = help;
                ph.Children.Add(b);
            }
            col.Children.Add(ph);
        }

        var protect = new Ui.Switch(draft.IsProtected);
        protect.Toggled += on =>
        {
            if (on && !S.Vault.IsUnlocked) { Toast.Show("Unlock your vault to protect snippets", Ui.G.Lock); protect.IsOn = false; return; }
            draft.IsProtected = on;
        };
        var protectCard = Ui.Card(Ui.SettingRow("Protect with vault", "Encrypted with your vault key; expanding it needs the vault unlocked (Windows Hello works).", protect));
        protectCard.Margin = new Thickness(0, 16, 0, 0);
        if (draft.VaultLink == null) col.Children.Add(protectCard);

        var actions = new DockPanel { Margin = new Thickness(0, 18, 0, 0) };
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        if (isNew) right.Children.Add(Ui.Button("Cancel", () => { S.SnippetDraft = null; Fill(); }));
        void commit()
        {
            if (validate(draft.Keyword) is { } err) { Toast.Show(err, Ui.G.Warn); return; }
            draft.Keyword = draft.Keyword.Trim();
            var text = getContent();
            if (draft.VaultLink != null) { draft.Content = ""; draft.SealedContent = null; draft.IsProtected = false; }
            else if (draft.IsProtected)
            {
                if (S.Vault.SealString(text) is not { } sealedText) { Toast.Show("Unlock your vault first", Ui.G.Lock); return; }
                draft.SealedContent = sealedText; draft.Content = "";
            }
            else { draft.Content = text; draft.SealedContent = null; }
            S.Snippets.Upsert(draft);
            S.SnippetDraft = null;
            S.SelectedSnippet = draft.Id;
            Toast.Show(isNew ? "Snippet created" : "Snippet saved");
        }
        var save = Ui.Button(isNew ? "Create snippet" : "Save", commit, Ui.Kind.Primary, Ui.G.Save, "Ctrl+S");
        save.Margin = new Thickness(8, 0, 0, 0);
        right.Children.Add(save);
        DockPanel.SetDock(right, Dock.Right); actions.Children.Add(right);
        if (!isNew)
        {
            actions.Children.Add(Ui.Row(Ui.Button("Delete", () =>
            {
                if (Dialogs.Confirm(Owner, $"Delete “{draft.DisplayTitle}”?", "This can't be undone.", "Delete")) S.Snippets.Delete(draft.Id);
            }, Ui.Kind.Danger), new Border { Width = 10 }, Ui.Text($"Used {draft.UseCount}×", 11, null, "TextTertiary")));
        }
        col.Children.Add(actions);
        col.PreviewKeyDown += (_, e) => { if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; commit(); } };
        return Ui.Scroll(col);
    }
}

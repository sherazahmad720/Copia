using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Copia.Clipboard;
using Copia.Core;

namespace Copia.UI;

/// The Copia window: sidebar (Clipboard · Snippets · Vault · Settings) + the selected page.
public sealed class MainWindow : Window
{
    private readonly AppServices _s;
    private readonly ContentControl _page = new();
    private readonly ContentControl _sidebar = new();
    private readonly Magpie _bird = new(Pose.Alert, 88) { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(30, 0, 0, 58) };
    private readonly System.Windows.Threading.DispatcherTimer _caught = new() { Interval = TimeSpan.FromSeconds(2.4) };

    public MainWindow(AppServices s)
    {
        _s = s;
        Title = "Copia";
        Width = 1100; Height = 720; MinWidth = 940; MinHeight = 600;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        try { Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/copia.png")); } catch { }
        SetResourceReference(BackgroundProperty, "Bg");
        TitleBar.Follow(this);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(_sidebar, 0); grid.Children.Add(_sidebar);
        var div = Ui.Divider(true); Grid.SetColumn(div, 1); grid.Children.Add(div);
        Grid.SetColumn(_page, 2); grid.Children.Add(_page);
        Content = grid;
        Closing += (_, e) => { e.Cancel = true; Hide(); };   // stays in the tray
        // It shows you what it just picked up.
        _caught.Tick += (_, _) => { _caught.Stop(); SetPose(); };
        s.Clipboard.Caught += () => { if (IsVisible) { _caught.Stop(); _caught.Start(); SetPose(); } };
        s.Clipboard.Changed += () => { if (IsVisible) RenderSidebar(); };
        s.Vault.Changed += () => { if (IsVisible) RenderSidebar(); };
        s.Monitor.PauseChanged += () => { if (IsVisible) RenderSidebar(); };
    }

    public void ShowAndActivate()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true; Topmost = false;
    }

    public void Rebuild()
    {
        RenderSidebar();
        _page.Content = _s.Section switch
        {
            Section.Clipboard => new ClipboardPage(_s),
            Section.Snippets => new SnippetsPage(_s),
            Section.Vault => new VaultPage(_s),
            _ => new SettingsPage(_s),
        };
    }

    public void Go(Section s) { _s.Section = s; Rebuild(); }

    public void ShowOnboarding() => Dispatcher.BeginInvoke(() => new Onboarding(_s, this).ShowDialog(), System.Windows.Threading.DispatcherPriority.Background);

    private void SetPose() => _bird.Pose = _s.Monitor.IsPaused ? Pose.Sleep
        : _caught.IsEnabled ? Pose.Carry
        : _s.Section == Section.Vault && _s.Vault.State != Copia.Vault.VaultState.Missing ? (_s.Vault.IsUnlocked ? Pose.Key : Pose.Sleep)
        : Pose.Alert;

    private void RenderSidebar()
    {
        var col = new DockPanel { Margin = new Thickness(10, 16, 10, 12) };

        var logo = new Image { Width = 32, Height = 32, Margin = new Thickness(4, 0, 10, 0) };
        try { logo.Source = new BitmapImage(new Uri("pack://application:,,,/Assets/copia.png")); } catch { }
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(Ui.Display("Copia", 17));
        names.Children.Add(Ui.Text("Private & local", 10.5, null, "TextTertiary"));
        var head = Ui.Row(logo, names);
        head.Margin = new Thickness(4, 0, 0, 18);
        DockPanel.SetDock(head, Dock.Top);
        col.Children.Add(head);

        var nav = new StackPanel();
        foreach (var (sec, label, glyph, badge) in new[]
        {
            (Section.Clipboard, "Clipboard", Ui.G.Clipboard, _s.Clipboard.Items.Count.ToString()),
            (Section.Snippets, "Snippets", Ui.G.Snippet, _s.Snippets.Snippets.Count.ToString()),
            (Section.Vault, "Vault", Ui.G.Shield, _s.Vault.State switch { Copia.Vault.VaultState.Unlocked => _s.Vault.Items.Count.ToString(), Copia.Vault.VaultState.Missing => "new", _ => "" }),
            (Section.Settings, "Settings", Ui.G.Settings, ""),
        })
        {
            var on = _s.Section == sec;
            var icon = Ui.Glyph(glyph, 14, on ? "Accent" : "TextSecondary");
            icon.Width = 20; icon.Margin = new Thickness(2, 0, 10, 0);
            var b = Ui.Text(badge, 10.5, FontWeights.SemiBold, "TextTertiary"); b.VerticalAlignment = VerticalAlignment.Center;
            var dock = new DockPanel();
            DockPanel.SetDock(b, Dock.Right);
            dock.Children.Add(b);
            DockPanel.SetDock(icon, Dock.Left);
            dock.Children.Add(icon);
            dock.Children.Add(Ui.Text(label, 13, on ? FontWeights.SemiBold : FontWeights.Medium, on ? "Text" : "TextSecondary"));
            var item = new Border { Child = dock, Padding = new Thickness(8, 8, 10, 8), Margin = new Thickness(0, 0, 0, 3), Cursor = Cursors.Hand, Background = Brushes.Transparent };
            item.SetResourceReference(Border.CornerRadiusProperty, "RadiusRow");
            if (on) item.SetResourceReference(Border.BackgroundProperty, ThemeManager.Current.IsDark ? "Selection" : "Elevated");
            var target = sec;
            item.MouseLeftButtonUp += (_, _) => Go(target);
            nav.Children.Add(item);
        }
        DockPanel.SetDock(nav, Dock.Top);
        col.Children.Add(nav);

        // Hills at the bottom with the magpie on them; the status rows are written on the hill, so always light on dark.
        var hills = Art.Hills(ThemeManager.Current, 256);
        hills.Margin = new Thickness(-18, 0, -18, 0); hills.VerticalAlignment = VerticalAlignment.Bottom;
        var status = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(16, 0, 10, 10) };
        var paused = _s.Monitor.IsPaused;
        status.Children.Add(StatusRow(paused ? Ui.G.Pause : null, paused ? "Capture paused" : "Capturing", paused ? "Resume" : "Pause",
            () => { if (_s.Monitor.IsPaused) _s.Monitor.Resume(); else _s.Monitor.Pause(null); RenderSidebar(); }));
        var open = _s.Vault.IsUnlocked;
        status.Children.Add(StatusRow(open ? Ui.G.Unlock : Ui.G.Lock, open ? "Vault unlocked" : "Vault locked", open && !_s.Settings.Value.KeepVaultUnlocked ? "Lock" : null, () => _s.Vault.Lock()));

        var wrap = new Grid { ClipToBounds = true, Children = { hills, Ui.Detach(_bird), col, status } };
        wrap.SetResourceReference(Panel.BackgroundProperty, "Sidebar");
        _sidebar.Content = wrap;
        SetPose();
    }

    private static FrameworkElement StatusRow(string? glyph, string label, string? action, Action run)
    {
        FrameworkElement mark = new System.Windows.Shapes.Ellipse { Width = 6, Height = 6, Fill = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        if (glyph != null) { var g = Ui.Glyph(glyph, 10); g.Foreground = Brushes.White; mark = g; }
        mark = new Border { Width = 14, Margin = new Thickness(0, 0, 6, 0), Child = mark };
        var text = Ui.Text(label, 11.5, FontWeights.Medium); text.Foreground = Brushes.White; text.VerticalAlignment = VerticalAlignment.Center;
        var row = new DockPanel { Height = 24, Margin = new Thickness(0, 2, 0, 0) };
        if (action != null)
        {
            var t = Ui.Text(action, 11, FontWeights.SemiBold); t.Foreground = Brushes.White;
            var normal = new SolidColorBrush(Color.FromArgb(90, 0, 0, 0)); var hover = new SolidColorBrush(Color.FromArgb(140, 0, 0, 0));
            var b = new Border { Child = t, Padding = new Thickness(9, 3, 9, 3), CornerRadius = new CornerRadius(11), Background = normal, Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center };
            b.MouseEnter += (_, _) => b.Background = hover; b.MouseLeave += (_, _) => b.Background = normal;
            b.MouseLeftButtonUp += (_, e) => { e.Handled = true; run(); };
            DockPanel.SetDock(b, Dock.Right); row.Children.Add(b);
        }
        DockPanel.SetDock(mark, Dock.Left); row.Children.Add(mark); row.Children.Add(text);
        return row;
    }

    public static FrameworkElement Header(string title, string subtitle, params UIElement[] trailing)
    {
        var dock = new DockPanel { Margin = new Thickness(22, 18, 22, 14) };
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var t in trailing) { if (t is FrameworkElement fe) fe.Margin = new Thickness(8, 0, 0, 0); right.Children.Add(t); }
        DockPanel.SetDock(right, Dock.Right);
        dock.Children.Add(right);
        var left = new StackPanel();
        left.Children.Add(Ui.Display(title, 21));
        if (subtitle.Length > 0) left.Children.Add(Ui.Text(subtitle, 12, null, "TextSecondary"));
        dock.Children.Add(left);
        return dock;
    }
}

/// A page that re-renders when the data it shows changes, and unsubscribes when closed.
public abstract class Page : ContentControl
{
    protected readonly AppServices S;
    private readonly List<Action> _unsubscribe = new();
    private bool _dirty;

    protected Page(AppServices s)
    {
        S = s;
        Loaded += (_, _) => Render();
        Unloaded += (_, _) => { foreach (var u in _unsubscribe) u(); _unsubscribe.Clear(); };
    }

    protected void Watch(Action<Action> subscribe, Action<Action> unsubscribe)
    {
        Action handler = () => RequestRender();
        subscribe(handler);
        _unsubscribe.Add(() => unsubscribe(handler));
    }

    /// Re-render once per dispatcher turn even if several stores change at once.
    public void RequestRender()
    {
        if (_dirty) return;
        _dirty = true;
        Dispatcher.BeginInvoke(() => { _dirty = false; Render(); }, System.Windows.Threading.DispatcherPriority.Background);
    }

    protected abstract void Render();
    protected Window? Owner => Window.GetWindow(this);
}

// ───────────────────────────── Clipboard page ─────────────────────────────

public sealed class ClipboardPage : Page
{
    private string _query = "";
    private ClipFilter _filter = new ClipFilter.All();
    private readonly ListBox _list = new();
    private readonly ContentControl _detail = new();
    private TextBox? _searchBox;

    public ClipboardPage(AppServices s) : base(s)
    {
        Watch(h => s.Clipboard.Changed += h, h => s.Clipboard.Changed -= h);
        PageLists.Setup(_list, typeof(ClipListRow));
        _list.SelectionChanged += (_, _) =>
        {
            if (Selected is { } c) { S.SelectedClip = c.Id; _detail.Content = Detail(c); }
        };
        _list.MouseDoubleClick += (_, _) => CopySelected();
        PreviewKeyDown += OnKey;
    }

    private ClipItem? Selected => (_list.SelectedItem as ClipEntry)?.Item;
    private void CopySelected() { if (Selected is { } c) { S.Copy(c); Toast.Show("Copied"); } }

    private void DeleteItem(ClipItem c)
    {
        // Keep the place in the list.
        var next = _list.Items.OfType<ClipEntry>().SkipWhile(e => e.Item.Id != c.Id).Skip(1).FirstOrDefault() ?? _list.Items.OfType<ClipEntry>().LastOrDefault(e => e.Item.Id != c.Id);
        S.SelectedClip = next?.Item.Id;
        S.Clipboard.DeleteWithUndo(new[] { c.Id });
        Toast.Show("Deleted — Ctrl+Z to undo", Ui.G.Delete, 2.2);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        var typing = Keyboard.FocusedElement is TextBox { IsReadOnly: false } box && box != _searchBox;
        var ctrl = Keyboard.Modifiers == ModifierKeys.Control;
        if (ctrl && e.Key == Key.F) { _searchBox?.Focus(); _searchBox?.SelectAll(); e.Handled = true; }
        else if (typing) return;
        else if (ctrl && e.Key == Key.Z && _query.Length == 0 && S.Clipboard.CanUndoDelete) { if (S.Clipboard.UndoDelete() is Guid id) S.SelectedClip = id; e.Handled = true; }
        else if (_list.IsKeyboardFocusWithin && Keyboard.Modifiers == ModifierKeys.None && Selected is { } c)
        {
            if (e.Key == Key.Delete) { DeleteItem(c); e.Handled = true; }
            else if (e.Key == Key.Enter) { CopySelected(); e.Handled = true; }
        }
    }

    protected override void Render()
    {
        var focus = PageLists.RememberFocus(_searchBox, _list);
        if (!S.Clipboard.UsedFilters().Contains(_filter)) _filter = new ClipFilter.All();   // its last item is gone
        var root = new DockPanel();
        var st = S.Settings.Value;
        var pinned = S.Clipboard.Items.Count(i => i.IsPinned);
        var header = MainWindow.Header("Clipboard",
            $"{S.Clipboard.Items.Count} of {st.HistoryLimit} items" + (pinned > 0 ? $" · {pinned} pinned" : "") + (S.Clipboard.ImageBytes > 0 ? $" · {Ui.Bytes(S.Clipboard.ImageBytes)} of images" : ""),
            Ui.Button($"Quick panel  {st.WinHotkeyClipboard}", () => S.Panel.Show(PanelMode.Clipboard), glyph: Ui.G.Search),
            Ui.Button("Clear…", () =>
            {
                if (Dialogs.Confirm(Owner, "Clear clipboard history?", "Pinned items are kept. This can't be undone.", "Clear unpinned"))
                { S.Clipboard.Clear(true); S.SelectedClip = null; }
            }, glyph: Ui.G.Delete));
        DockPanel.SetDock(header, Dock.Top); root.Children.Add(header);

        var bar = new DockPanel { Margin = new Thickness(22, 0, 22, 12) };
        var (search, box) = Ui.SearchBox("Search text, apps, #tags");
        search.Width = 300; search.Margin = new Thickness(0, 0, 12, 0);
        box.Text = _query;
        box.TextChanged += (_, _) => { _query = box.Text; FillList(); };
        _searchBox = box;
        PageLists.DownMovesTo(box, _list);
        DockPanel.SetDock(search, Dock.Left); bar.Children.Add(search);
        var pills = new StackPanel { Orientation = Orientation.Horizontal };
        var filters = S.Clipboard.UsedFilters();
        foreach (var f in filters) { var ff = f; pills.Children.Add(Ui.Pill(f.Label, f == _filter, () => { _filter = ff; Render(); })); }
        bar.Children.Add(new ScrollViewer { Content = pills, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled });
        DockPanel.SetDock(bar, Dock.Top); root.Children.Add(bar);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(390) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(_list, 0); grid.Children.Add(Ui.Detach(_list));
        var d = Ui.Divider(true); Grid.SetColumn(d, 1); grid.Children.Add(d);
        Grid.SetColumn(_detail, 2); grid.Children.Add(Ui.Detach(_detail));
        var gwrap = new Border { Child = grid };
        gwrap.SetResourceReference(Border.BorderBrushProperty, "Border");
        gwrap.BorderThickness = new Thickness(0, 1, 0, 0);
        root.Children.Add(gwrap);
        Content = root;
        FillList();
        focus(_searchBox);
    }

    /// Pinned, Today, Yesterday… Search results stay one plain list.
    private List<ClipEntry> Entries()
    {
        var today = DateTime.Today;
        string? last = null;
        return S.Clipboard.Filtered(_query, _filter).Select(c =>
        {
            if (_query.Length > 0) return new ClipEntry(c, null, _query);
            var day = c.CopiedAt.ToLocalTime().Date;
            var title = c.IsPinned && S.Settings.Value.PinnedOnTop ? "Pinned" : day >= today ? "Today" : day == today.AddDays(-1) ? "Yesterday"
                : day > today.AddDays(-7) ? day.ToString("dddd") : day.ToString("d MMMM yyyy");
            var entry = new ClipEntry(c, title == last ? null : title, "");
            last = title;
            return entry;
        }).ToList();
    }

    private void FillList()
    {
        var items = Entries();
        _list.ItemsSource = items;
        var sel = items.FirstOrDefault(i => i.Item.Id == S.SelectedClip) ?? items.FirstOrDefault();
        _list.SelectedItem = sel;
        if (sel != null) { _list.ScrollIntoView(sel); _detail.Content = Detail(sel.Item); }
        else _detail.Content = _query.Length > 0 ? Ui.EmptyState(Pose.Search, "No matches")
            : Ui.EmptyState(Pose.Alert, "Your history is empty", $"Copy something anywhere. Press {S.Settings.Value.WinHotkeyClipboard} to bring it back.");
    }

    private FrameworkElement Detail(ClipItem c)
    {
        var dock = new DockPanel();
        // header
        var head = new DockPanel { Margin = new Thickness(16) };
        var acts = Ui.Row(
            Ui.IconButton(c.IsPinned ? Ui.G.Unpin : Ui.G.Pin, () => S.Clipboard.TogglePin(c.Id), c.IsPinned ? "Unpin" : "Pin", c.IsPinned ? "Treasure" : "TextSecondary"),
            Ui.IconButton(Ui.G.Delete, () => DeleteItem(c), "Delete (Del)", "Danger"));
        DockPanel.SetDock(acts, Dock.Right); head.Children.Add(acts);
        var thumb = Rows.Thumb(c, 34); thumb.Margin = new Thickness(0, 0, 10, 0); DockPanel.SetDock(thumb, Dock.Left); head.Children.Add(thumb);
        var titleCol = new StackPanel();
        var titleBox = Ui.StyledTextBox(c.Title ?? "");
        titleBox.FontWeight = FontWeights.SemiBold; titleBox.FontSize = 14;
        titleBox.ToolTip = "Name this item (optional) — press Enter";
        titleBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { var t = titleBox.Text.Trim(); S.Clipboard.Update(c.Id, i => i.Title = t.Length == 0 ? null : t); } };
        var naming = Ui.Text("Add a name", 14, FontWeights.SemiBold, "TextTertiary"); naming.IsHitTestVisible = false; naming.Margin = new Thickness(4, 3, 0, 0);
        naming.Visibility = titleBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        titleBox.TextChanged += (_, _) => naming.Visibility = titleBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        titleCol.Children.Add(new Grid { Children = { titleBox, naming } });
        var about = Ui.Text(string.Join(" · ", new[] { c.SourceAppName ?? "", Ui.Ago(c.CopiedAt), c.Stats }.Where(x => x.Length > 0)), 11, null, "TextTertiary");
        about.Margin = new Thickness(4, 0, 0, 0);
        titleCol.Children.Add(about);
        if (Previews.Sensitive(c) is { } note) { note.Margin = new Thickness(4, 2, 0, 0); titleCol.Children.Add(note); }
        head.Children.Add(titleCol);
        DockPanel.SetDock(head, Dock.Top); dock.Children.Add(head);

        // footer: tags + actions
        var foot = new StackPanel { Margin = new Thickness(16) };
        foot.Children.Add(TagEditor.Build(c.Tags, S.Clipboard.AllTags, tags => S.Clipboard.SetTags(c.Id, tags)));
        var buttons = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        void add(FrameworkElement b) { b.Margin = new Thickness(0, 0, 8, 8); buttons.Children.Add(b); }
        add(Ui.Button("Copy", () => { S.Copy(c); Toast.Show("Copied"); }, Ui.Kind.Primary, Ui.G.Copy));
        if (c.Kind is ClipKind.Text or ClipKind.Link && c.Text is { } text)
        {
            add(Ui.Button("Transform", () =>
            {
                var menu = new ContextMenu();
                foreach (var tr in Enum.GetValues<TextTransform>())
                {
                    var mi = new MenuItem { Header = TextTransforms.Label(tr) };
                    mi.Click += (_, _) =>
                    {
                        if (TextTransforms.Apply(tr, text) is not { } output) { Toast.Show($"Couldn't apply {TextTransforms.Label(tr)}", Ui.G.Warn); return; }
                        S.Paste.WriteText(output);
                        S.Clipboard.Insert(new ClipItem { Kind = ClipKind.Text, Text = output, Hash = ClipItem.HashOf(output), SourceAppName = "Copia · " + TextTransforms.Label(tr), SourceBundleId = "Copia" });
                        Toast.Show($"{TextTransforms.Label(tr)} copied", Ui.G.Wand);
                    };
                    menu.Items.Add(mi);
                }
                menu.IsOpen = true;
            }, glyph: Ui.G.Wand));
            add(Ui.Button("Snippet", () => S.SaveAsSnippet(c), glyph: Ui.G.Snippet));
            add(Ui.Button("To vault", () => S.MoveToVault(c), glyph: Ui.G.Lock));
        }
        if (c.Kind == ClipKind.Image) add(Ui.Button("Extract text", () => S.RecognizeText(c), glyph: Ui.G.Text));
        if (c.Kind == ClipKind.File && c.FilePaths.Length > 0) add(Ui.Button("Show in Explorer", () => AppServices.Reveal(c.FilePaths[0]), glyph: Ui.G.Folder));
        if (c.Kind == ClipKind.Link && c.Text != null) add(Ui.Button("Open", () => AppServices.OpenUrl(c.Text.Trim()), glyph: Ui.G.Globe));
        foot.Children.Add(buttons);
        var footWrap = new Border { Child = foot };
        footWrap.SetResourceReference(Border.BorderBrushProperty, "Border");
        footWrap.BorderThickness = new Thickness(0, 1, 0, 0);
        DockPanel.SetDock(footWrap, Dock.Bottom); dock.Children.Add(footWrap);

        var preview = Previews.Clip(c, compact: false, _query);
        var pwrap = new Border { Child = preview };
        pwrap.SetResourceReference(Border.BorderBrushProperty, "Border");
        pwrap.BorderThickness = new Thickness(0, 1, 0, 0);
        dock.Children.Add(pwrap);
        return dock;
    }
}

/// List plumbing shared by the main-window pages (virtualized, theme-drawn rows).
public static class PageLists
{
    public static void Setup(ListBox list, Type rowType)
    {
        list.BorderThickness = new Thickness(0);
        list.Background = Brushes.Transparent;
        list.Padding = new Thickness(8);
        list.SetValue(VirtualizingPanel.IsVirtualizingProperty, true);
        list.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
        var style = new Style(typeof(ListBoxItem));
        style.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(ListBoxItem)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) }));
        style.Setters.Add(new Setter(Control.FocusVisualStyleProperty, null));
        list.ItemContainerStyle = style;
        list.ItemTemplate = new DataTemplate { VisualTree = new FrameworkElementFactory(rowType) };
    }

    /// ↓ in the search field goes to the list.
    public static void DownMovesTo(TextBox box, ListBox list) => box.PreviewKeyDown += (_, e) =>
    {
        if (e.Key != Key.Down || list.Items.Count == 0) return;
        FocusSelected(list);
        e.Handled = true;
    };

    public static void FocusSelected(ListBox list) => list.Dispatcher.BeginInvoke(() =>
    {
        if (list.SelectedItem == null) return;
        list.ScrollIntoView(list.SelectedItem); list.UpdateLayout();
        (list.ItemContainerGenerator.ContainerFromItem(list.SelectedItem) as ListBoxItem)?.Focus();
    }, System.Windows.Threading.DispatcherPriority.Input);

    /// A page redraws when its data changes. Call this first, then the result with the new search field, and the keyboard stays where it was.
    public static Action<TextBox?> RememberFocus(TextBox? box, ListBox list)
    {
        var inList = list.IsKeyboardFocusWithin; var inBox = box?.IsKeyboardFocused == true; var caret = box?.CaretIndex ?? 0;
        return now =>
        {
            if (inList) FocusSelected(list);
            else if (inBox && now != null) now.Dispatcher.BeginInvoke(() => { now.Focus(); now.CaretIndex = Math.Min(caret, now.Text.Length); }, System.Windows.Threading.DispatcherPriority.Input);
        };
    }
}

/// Base for list rows that redraw on (de)selection.
public abstract class SelectableRow : ContentControl
{
    private ListBoxItem? _container;
    private static readonly System.ComponentModel.DependencyPropertyDescriptor Desc =
        System.ComponentModel.DependencyPropertyDescriptor.FromProperty(ListBoxItem.IsSelectedProperty, typeof(ListBoxItem));

    protected SelectableRow()
    {
        DataContextChanged += (_, _) => Draw();
        Loaded += (_, _) =>
        {
            DependencyObject? d = this;
            while (d != null && d is not ListBoxItem) d = VisualTreeHelper.GetParent(d);
            _container = d as ListBoxItem;
            if (_container != null) Desc.AddValueChanged(_container, Changed);
            Draw();
        };
        Unloaded += (_, _) => { if (_container != null) Desc.RemoveValueChanged(_container, Changed); };
    }

    private void Changed(object? sender, EventArgs e) => Draw();
    /// WPF briefly gives recycled rows a placeholder DataContext ({DisconnectedItem}); only draw real items.
    private void Draw()
    {
        if (Body(DataContext) is not { } body) { Content = null; return; }
        var row = Ui.RowChrome(body, _container?.IsSelected ?? false);
        if (Heading(DataContext) is not { } heading) { Content = row; return; }
        var title = Ui.SectionTitle(heading); title.Margin = new Thickness(10, 10, 0, 6);
        Content = new StackPanel { Children = { title, row } };
    }
    protected abstract FrameworkElement? Body(object? item);
    /// Shown above the first row of a group.
    protected virtual string? Heading(object? item) => null;

    /// What the list's page is searching for; rows highlight it.
    public static readonly DependencyProperty QueryProperty = DependencyProperty.RegisterAttached("Query", typeof(string), typeof(SelectableRow),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.Inherits));
    protected string Query => (string)GetValue(QueryProperty) ?? "";
}

/// A clipboard row, with the group heading to show above it (if it starts a group).
public sealed record ClipEntry(ClipItem Item, string? Heading, string Query);

public sealed class ClipListRow : SelectableRow
{
    protected override FrameworkElement? Body(object? item) => item is ClipEntry e ? Rows.Clip(e.Item, 99, e.Query, showShortcut: false) : null;
    protected override string? Heading(object? item) => (item as ClipEntry)?.Heading;
}
public sealed class SnippetListRow : SelectableRow { protected override FrameworkElement? Body(object? item) => item is Snippet s ? Rows.Snippet(s, Query) : null; }
public sealed class VaultListRow : SelectableRow { protected override FrameworkElement? Body(object? item) => item is Copia.Core.VaultItem v ? Rows.Vault(v, Query) : null; }

/// Tag chips + "Add tag…" box.
public static class TagEditor
{
    public static FrameworkElement Build(List<string> tags, IEnumerable<string> suggestions, Action<List<string>> onChange)
    {
        var col = new StackPanel();
        var wrap = new WrapPanel();
        foreach (var t in tags) { var tt = t; wrap.Children.Add(Ui.TagChip(t, onRemove: () => onChange(tags.Where(x => x != tt).ToList()))); }
        var box = Ui.StyledTextBox();
        box.Width = 110; box.FontSize = 11.5;
        var ph = Ui.Text("Add tag…", 11.5, null, "TextTertiary"); ph.IsHitTestVisible = false;
        box.TextChanged += (_, _) => ph.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        void commit()
        {
            var t = box.Text.Trim().Trim(',', '#', ' ').ToLowerInvariant();
            box.Text = "";
            if (t.Length > 0 && !tags.Contains(t)) onChange(tags.Append(t).ToList());
        }
        box.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.OemComma or Key.Space) { e.Handled = true; commit(); } };
        var g = new Grid(); g.Children.Add(box); g.Children.Add(ph);
        wrap.Children.Add(g);
        col.Children.Add(wrap);
        var unused = suggestions.Where(s => !tags.Contains(s)).Take(8).ToList();
        if (unused.Count > 0)
        {
            var sp = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            foreach (var s in unused)
            {
                var ss = s;
                var tb = Ui.Text("+ " + s, 10.5, null, "TextSecondary"); tb.Cursor = Cursors.Hand; tb.Margin = new Thickness(0, 0, 10, 0);
                tb.MouseLeftButtonUp += (_, _) => onChange(tags.Append(ss).ToList());
                sp.Children.Add(tb);
            }
            col.Children.Add(sp);
        }
        return col;
    }
}

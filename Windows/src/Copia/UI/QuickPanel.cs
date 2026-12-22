using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Copia.Clipboard;
using Copia.Core;
using Copia.Vault;

namespace Copia.UI;

public enum PanelMode { Clipboard, Snippets, Codes, Vault }

/// The pop-up opened by the global shortcuts. ↑↓ select, Enter acts, Tab switches tabs, Ctrl+K shows all actions.
public sealed class QuickPanel : Window
{
    private readonly AppServices _s;
    private PanelMode _mode = PanelMode.Clipboard;
    private ClipFilter _filter = new ClipFilter.All();
    private readonly ListBox _list = new();
    private TextBox _search = new();
    private readonly ContentControl _preview = new();
    private readonly ContentControl _body = new();
    private bool _showPreview;
    private PasswordBox? _unlockBox;
    private TextBlock? _unlockError;
    private readonly Magpie _bird = new(Pose.Alert, 46);
    private readonly ContentControl _hints = new();
    private readonly ContentControl _actionHost = new() { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 26, 56) };
    private ColumnDefinition _listCol = new(), _previewCol = new();
    private FrameworkElement? _divider;
    private StackPanel _pills = new();

    public QuickPanel(AppServices s)
    {
        _s = s;
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        Topmost = true; ShowInTaskbar = false; ResizeMode = ResizeMode.NoResize;
        Width = 800; Height = 520;
        _showPreview = s.Settings.Value.ShowPreviewPane;

        _list.BorderThickness = new Thickness(0);
        _list.Background = Brushes.Transparent;
        _list.Focusable = false;
        _list.SetValue(VirtualizingPanel.IsVirtualizingProperty, true);
        _list.SetValue(VirtualizingPanel.VirtualizationModeProperty, VirtualizationMode.Recycling);
        _list.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
        var container = new Style(typeof(ListBoxItem));
        var tpl = new ControlTemplate(typeof(ListBoxItem)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
        container.Setters.Add(new Setter(Control.TemplateProperty, tpl));
        container.Setters.Add(new Setter(Control.FocusableProperty, false));
        _list.ItemContainerStyle = container;
        _list.ItemTemplate = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(PanelRow)) };
        _list.SelectionChanged += (_, _) => UpdatePreview();
        _list.MouseDoubleClick += (_, _) => Primary(false, false, false, false);

        Deactivated += (_, _) => { if (IsVisible) Hide(); };
        PreviewKeyDown += OnKey;
        s.Clipboard.Changed += () =>
        {
            if (!IsVisible || _mode != PanelMode.Clipboard) return;
            if (!Filters().Contains(_filter)) _filter = new ClipFilter.All();   // its last item is gone
            FillPills();
            Refresh(keepSelection: true);
        };
        s.Vault.Changed += () => { if (IsVisible && _mode is (PanelMode.Vault or PanelMode.Codes)) Rebuild(); };
        Rebuild();
    }

    public PanelMode Mode => _mode;
    public static bool ModeNeedsVault(PanelMode m) => m is PanelMode.Codes or PanelMode.Vault;

    public void Toggle(PanelMode mode)
    {
        if (IsVisible && _mode == mode) Hide(); else Show(mode);
    }

    public void Show(PanelMode mode)
    {
        if (!IsVisible) _s.Paste.RememberForeground();
        _mode = mode;
        if (mode == PanelMode.Clipboard) _filter = new ClipFilter.All();
        Rebuild();
        Width = _showPreview ? 800 : 500;
        Position();
        base.Show();
        Activate();
        FocusInput();
        if (ModeNeedsVault(mode) && _s.Vault.State == VaultState.Locked && _s.Vault.CanQuickUnlock) _ = QuickUnlock();
    }

    public new void Hide()
    {
        CloseActions();
        if (_s.Settings.Value.PanelPosition == PanelPosition.LastPosition) _s.Settings.Update(x => x.LastPanelOrigin = new[] { Left, Top });
        base.Hide();
    }

    private void Position()
    {
        var area = SystemParameters.WorkArea;
        double x, y;
        switch (_s.Settings.Value.PanelPosition)
        {
            case PanelPosition.Center:
                x = area.Left + (area.Width - Width) / 2; y = area.Top + (area.Height - Height) / 2 - area.Height * 0.08; break;
            case PanelPosition.LastPosition when _s.Settings.Value.LastPanelOrigin is { Length: 2 } o:
                x = o[0]; y = o[1]; break;
            default:
                var p = System.Windows.Forms.Control.MousePosition;
                var dpi = VisualTreeHelper.GetDpi(Application.Current.MainWindow ?? this);
                x = p.X / dpi.DpiScaleX - 40; y = p.Y / dpi.DpiScaleY - 20; break;
        }
        Left = Math.Clamp(x, area.Left + 8, area.Right - Width - 8);
        Top = Math.Clamp(y, area.Top + 8, area.Bottom - Height - 8);
    }

    private void FocusInput() => Dispatcher.BeginInvoke(() =>
    {
        if (ModeNeedsVault(_mode) && !_s.Vault.IsUnlocked) _unlockBox?.Focus(); else { _search.Focus(); Keyboard.Focus(_search); }
    }, DispatcherPriority.Input);

    // ───────────── Layout ─────────────

    public void Rebuild()
    {
        CloseActions();
        var root = new DockPanel();

        // header tabs
        var tabs = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var m in Enum.GetValues<PanelMode>())
        {
            var (label, glyph) = m switch
            {
                PanelMode.Clipboard => ("Clipboard", Ui.G.Clipboard), PanelMode.Snippets => ("Snippets", Ui.G.Snippet),
                PanelMode.Codes => ("Codes", Ui.G.Clock), _ => ("Vault", Ui.G.Shield)
            };
            var on = m == _mode;
            var g = Ui.Glyph(glyph, 12, on ? "Text" : "TextSecondary"); g.Margin = new Thickness(0, 0, 6, 0);
            var tab = new Border { Child = Ui.Row(g, Ui.Text(label, 12, FontWeights.SemiBold, on ? "Text" : "TextSecondary")), Padding = new Thickness(10, 5, 10, 5), Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 4, 0) };
            tab.SetResourceReference(Border.CornerRadiusProperty, "RadiusButton");
            if (on) { tab.SetResourceReference(Border.BackgroundProperty, "Surface"); tab.SetResourceReference(Border.BorderBrushProperty, "Border"); tab.BorderThickness = new Thickness(1); }
            var mm = m;
            tab.MouseLeftButtonUp += (_, _) => { _mode = mm; Rebuild(); FocusInput(); };
            tabs.Children.Add(tab);
        }
        var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        if (_mode == PanelMode.Clipboard && _s.Monitor.IsPaused) { var paused = Ui.Text("Paused", 11, FontWeights.Medium, "Warning"); paused.VerticalAlignment = VerticalAlignment.Center; right.Children.Add(paused); }
        if (ModeNeedsVault(_mode) && _s.Vault.IsUnlocked && !_s.Settings.Value.KeepVaultUnlocked)
            right.Children.Add(Ui.IconButton(Ui.G.Unlock, () => _s.Vault.Lock(), "Lock vault (Ctrl+L)", "Success", 12));
        right.Children.Add(Ui.IconButton(_showPreview ? Ui.G.Window : Ui.G.Doc, TogglePreview, "Toggle preview (Ctrl+Y)", "TextSecondary", 12));
        right.Children.Add(Ui.IconButton(Ui.G.Window, () => { Hide(); _s.OpenMain(); }, "Open Copia (Ctrl+O)", "TextSecondary", 12));
        var header = new DockPanel { Margin = new Thickness(10, 10, 10, 6) };
        DockPanel.SetDock(right, Dock.Right);
        header.Children.Add(right); header.Children.Add(tabs);
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);

        // search
        var placeholder = _mode switch
        {
            PanelMode.Clipboard => "Search " + Words.Counted(_s.Clipboard.Items.Count, "clipboard item"),
            PanelMode.Snippets => "Search snippets",
            PanelMode.Codes => _s.Vault.IsUnlocked ? "Search 2FA codes" : "Vault is locked",
            _ => _s.Vault.IsUnlocked ? "Search vault or #tag" : "Vault is locked",
        };
        var (searchView, box) = Ui.SearchBox(placeholder, large: true);
        _search = box;
        _search.IsEnabled = !(ModeNeedsVault(_mode) && !_s.Vault.IsUnlocked);
        _search.TextChanged += (_, _) => Refresh(keepSelection: false);
        // The magpie perches on the search field.
        Ui.Detach(_bird);
        _bird.HorizontalAlignment = HorizontalAlignment.Right; _bird.VerticalAlignment = VerticalAlignment.Top;
        _bird.Margin = new Thickness(0, -46, 104, 0);
        var sky = Art.SkyLight(17);
        sky.HorizontalAlignment = HorizontalAlignment.Right; sky.VerticalAlignment = VerticalAlignment.Top;
        sky.Margin = new Thickness(0, -66, 126, 0);
        sky.SetBinding(VisibilityProperty, new System.Windows.Data.Binding(nameof(Visibility)) { Source = _bird });
        var searchRow = new Grid { Margin = new Thickness(12, 0, 12, 10), Children = { searchView, sky, _bird } };
        DockPanel.SetDock(searchRow, Dock.Top);
        root.Children.Add(searchRow);

        if (_mode == PanelMode.Clipboard)
        {
            _pills = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 12, 8) };
            FillPills();
            var sv = new ScrollViewer { Content = _pills, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
            DockPanel.SetDock(sv, Dock.Top);
            root.Children.Add(sv);
        }

        // footer
        var footer = new DockPanel { Margin = new Thickness(14, 7, 14, 7) };
        var rightHints = Locked ? Ui.Row(Ui.KeyHint("Tab", "Switch")) : Ui.Row(Ui.KeyHint("Ctrl+K", "Actions"), Ui.KeyHint("Tab", "Switch"));
        DockPanel.SetDock(rightHints, Dock.Right);
        footer.Children.Add(rightHints); footer.Children.Add(Ui.Detach(_hints));
        var footerWrap = new Border { Child = footer, CornerRadius = new CornerRadius(0, 0, ThemeSpec.CardRadius - 1, ThemeSpec.CardRadius - 1) };
        footerWrap.SetResourceReference(Border.BackgroundProperty, "Footer");
        footerWrap.SetResourceReference(Border.BorderBrushProperty, "Border");
        footerWrap.BorderThickness = new Thickness(0, 1, 0, 0);
        DockPanel.SetDock(footerWrap, Dock.Bottom);
        root.Children.Add(footerWrap);

        // body: list + preview
        var grid = new Grid();
        _listCol = new ColumnDefinition(); _previewCol = new ColumnDefinition();
        grid.ColumnDefinitions.Add(_listCol); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); grid.ColumnDefinitions.Add(_previewCol);
        _body.Content = ModeNeedsVault(_mode) && !_s.Vault.IsUnlocked ? LockView() : Ui.Detach(_list);
        _list.Padding = new Thickness(6);
        Grid.SetColumn(_body, 0);
        grid.Children.Add(Ui.Detach(_body));
        _divider = Ui.Divider(true); Grid.SetColumn(_divider, 1); grid.Children.Add(_divider);
        Grid.SetColumn(_preview, 2); grid.Children.Add(Ui.Detach(_preview));
        var bodyWrap = new Border { Child = grid };
        bodyWrap.SetResourceReference(Border.BorderBrushProperty, "Border");
        bodyWrap.BorderThickness = new Thickness(0, 1, 0, 0);
        root.Children.Add(bodyWrap);

        // Sky at the top, clearing into the page.
        var backdrop = new Border { Height = 170, VerticalAlignment = VerticalAlignment.Top, CornerRadius = new CornerRadius(ThemeSpec.CardRadius - 1, ThemeSpec.CardRadius - 1, 0, 0) };
        backdrop.SetResourceReference(Border.BackgroundProperty, "Sky");
        var frame = new Border { Child = new Grid { Children = { backdrop, root } }, Margin = new Thickness(12), BorderThickness = new Thickness(1) };
        frame.SetResourceReference(Border.BackgroundProperty, "Bg");
        frame.SetResourceReference(Border.BorderBrushProperty, "Border");
        frame.SetResourceReference(Border.CornerRadiusProperty, "RadiusCard");
        frame.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 6, Opacity = 0.35, Direction = 270 };
        Content = new Grid { Children = { frame, Ui.Detach(_actionHost) } };
        Refresh(keepSelection: false);
    }

    private bool Locked => ModeNeedsVault(_mode) && !_s.Vault.IsUnlocked;

    private List<ClipFilter> Filters() => _s.Clipboard.UsedFilters(maxTags: 6);

    private void FillPills()
    {
        _pills.Children.Clear();
        foreach (var f in Filters()) { var ff = f; _pills.Children.Add(Ui.Pill(f.Label, f == _filter, () => SetFilter(ff))); }
    }

    private void SetFilter(ClipFilter f)
    {
        _filter = f;
        FillPills();
        Refresh(keepSelection: false);
        if (Filters().IndexOf(f) is var i && i >= 0) (_pills.Children[i] as FrameworkElement)?.BringIntoView();
        FocusInput();
    }

    private void FillHints()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (k, l) in _mode switch
        {
            _ when Locked => new[] { ("↵", "Unlock") },
            PanelMode.Clipboard => new[] { ("↵", "Paste"), ("Shift+↵", "Plain"), ("Ctrl+P", (Selected?.Item as ClipItem)?.IsPinned == true ? "Unpin" : "Pin"),
                _s.Clipboard.CanUndoDelete && _search.Text.Length == 0 ? ("Ctrl+Z", "Undo delete") : ("Ctrl+Del", "Delete") },
            PanelMode.Snippets => new[] { ("↵", "Insert"), ("Ctrl+C", "Copy") },
            PanelMode.Codes => new[] { ("↵", "Type code"), ("Ctrl+C", "Copy"), ("Ctrl+1–9", "Quick") },
            _ => new[] { ("↵", "Password"), ("Shift+↵", "User"), ("Alt+↵", "Code"), ("Ctrl+↵", "Fill") },
        }) row.Children.Add(Ui.KeyHint(k, l));
        _hints.Content = row;
    }

    private void TogglePreview()
    {
        _showPreview = !_showPreview;
        _s.Settings.Update(x => x.ShowPreviewPane = _showPreview);
        Width = _showPreview ? 800 : 500;
        Rebuild();
        FocusInput();
    }

    private void Refresh(bool keepSelection)
    {
        var q = _search.Text ?? "";
        IEnumerable<object> items = _mode switch
        {
            PanelMode.Clipboard => _s.Clipboard.Filtered(q, _filter),
            PanelMode.Snippets => _s.Snippets.Search(q, 300),
            PanelMode.Codes => _s.Vault.IsUnlocked
                ? _s.Vault.Items.Where(i => i.HasTotp && i.Matches(q)).OrderByDescending(i => i.Favorite).ThenByDescending(i => i.LastUsedAt ?? DateTime.MinValue)
                : Enumerable.Empty<VaultItem>(),
            _ => _s.Vault.IsUnlocked
                ? _s.Vault.Items.Where(i => i.Matches(q)).OrderByDescending(i => i.Favorite).ThenByDescending(i => i.LastUsedAt ?? i.UpdatedAt)
                : Enumerable.Empty<VaultItem>(),
        };
        var list = items.Select((x, i) => (object)new RowData(x, i, _mode, q)).ToList();
        var old = _list.SelectedIndex;
        _list.ItemsSource = list;
        _list.SelectedIndex = list.Count == 0 ? -1 : (keepSelection ? Math.Clamp(old, 0, list.Count - 1) : 0);
        if (list.Count == 0 && !Locked)
        {
            _body.Content = q.Length > 0 ? Ui.EmptyState(Pose.Search, "No matches") : _mode switch
            {
                PanelMode.Clipboard => Ui.EmptyState(Pose.Alert, "Nothing copied yet", "Copy anything — text, links, images, files — and it shows up here."),
                PanelMode.Snippets => Ui.EmptyState(Pose.Carry, "No snippets", $"Create snippets in Copia, then type {_s.Settings.Value.SnippetTrigger}keyword anywhere."),
                PanelMode.Codes => Ui.EmptyState(Pose.Key, "No 2FA codes yet", "Import from Google Authenticator in Copia → Vault → Import."),
                _ => Ui.EmptyState(Pose.Key, "Vault is empty", "Add logins in Copia or save them from Chrome."),
            };
        }
        else if (!Locked && !ReferenceEquals(_body.Content, _list)) _body.Content = Ui.Detach(_list);

        // With nothing to preview, the message gets the whole width and the bird stands there instead.
        var split = _showPreview && !Locked && list.Count > 0;
        _listCol.Width = split ? new GridLength(360) : new GridLength(1, GridUnitType.Star);
        _previewCol.Width = split ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        if (_divider != null) _divider.Visibility = split ? Visibility.Visible : Visibility.Collapsed;
        _bird.Visibility = split ? Visibility.Visible : Visibility.Collapsed;
        _bird.Pose = q.Length > 0 ? Pose.Search : ModeNeedsVault(_mode) ? Pose.Key : _s.Monitor.IsPaused ? Pose.Sleep : Pose.Alert;
        UpdatePreview();
    }

    private RowData? Selected => _list.SelectedItem as RowData;

    private void UpdatePreview()
    {
        FillHints();
        if (Selected != null) _list.ScrollIntoView(Selected);
        if (_showPreview) _preview.Content = Selected is RowData r ? Previews.For(_s, r.Item, compact: true, r.Query) : null;
    }

    private FrameworkElement LockView()
    {
        var col = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        col.Children.Add(new Magpie(_s.Vault.State == VaultState.Missing ? Pose.Key : Pose.Sleep, 96) { HorizontalAlignment = HorizontalAlignment.Center });
        if (_s.Vault.State == VaultState.Missing)
        {
            var t = Ui.Text("No vault yet", 15, FontWeights.SemiBold, font: "FontDisplay"); t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 12, 0, 10); col.Children.Add(t);
            col.Children.Add(Ui.Button("Create your vault…", () => { Hide(); _s.OpenMain(Section.Vault); }, Ui.Kind.Primary));
            return col;
        }
        var title = Ui.Text("Vault locked", 15, FontWeights.SemiBold, font: "FontDisplay"); title.HorizontalAlignment = HorizontalAlignment.Center; title.Margin = new Thickness(0, 12, 0, 10);
        col.Children.Add(title);
        _unlockBox = new PasswordBox { Width = 240, Background = Brushes.Transparent, BorderThickness = new Thickness(0), FontSize = 13 };
        _unlockBox.SetResourceReference(Control.ForegroundProperty, "Text");
        _unlockBox.SetResourceReference(PasswordBox.CaretBrushProperty, "Accent");
        _unlockBox.KeyDown += async (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; await UnlockWithPassword(); } };
        var row = Ui.Row(Ui.FieldFrame(_unlockBox));
        row.HorizontalAlignment = HorizontalAlignment.Center;
        if (_s.Vault.CanQuickUnlock) { var hb = Ui.IconButton(Ui.G.Hello, () => _ = QuickUnlock(), "Unlock with Windows Hello", "Accent", 16); hb.Margin = new Thickness(6, 0, 0, 0); row.Children.Add(hb); }
        col.Children.Add(row);
        _unlockError = Ui.Text("", 11.5, null, "Danger"); _unlockError.HorizontalAlignment = HorizontalAlignment.Center; _unlockError.Margin = new Thickness(0, 8, 0, 0);
        col.Children.Add(_unlockError);
        return col;
    }

    private async Task UnlockWithPassword()
    {
        if (_unlockBox == null || _unlockBox.Password.Length == 0) return;
        try { await _s.Vault.UnlockAsync(_unlockBox.Password); Rebuild(); FocusInput(); }
        catch (Exception e) { if (_unlockError != null) _unlockError.Text = e.Message; }
    }

    private async Task QuickUnlock()
    {
        if (await _s.Vault.QuickUnlockAsync()) { Rebuild(); Activate(); FocusInput(); }
    }

    // ───────────── Keyboard ─────────────

    private void OnKey(object sender, KeyEventArgs e)
    {
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        var shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        var alt = Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var locked = Locked;
        var n = _list.Items.Count;
        if (_actions != null) { ActionKey(key, ctrl, e); return; }

        switch (key)
        {
            case Key.Escape:
                if (_search.Text.Length > 0) _search.Text = ""; else Hide();
                e.Handled = true; return;
            case Key.Down when n > 0: _list.SelectedIndex = Math.Min(n - 1, _list.SelectedIndex + 1); e.Handled = true; return;
            case Key.Up when n > 0: _list.SelectedIndex = Math.Max(0, _list.SelectedIndex - 1); e.Handled = true; return;
            case Key.PageDown when n > 0: _list.SelectedIndex = Math.Min(n - 1, _list.SelectedIndex + 8); e.Handled = true; return;
            case Key.PageUp when n > 0: _list.SelectedIndex = Math.Max(0, _list.SelectedIndex - 8); e.Handled = true; return;
            case Key.Left or Key.Right when _mode == PanelMode.Clipboard && _search.Text.Length == 0 && Keyboard.Modifiers == ModifierKeys.None:
                var filters = Filters();
                SetFilter(filters[(filters.IndexOf(_filter) + (key == Key.Left ? -1 : 1) + filters.Count) % filters.Count]);
                e.Handled = true; return;
            case Key.Tab when !ctrl:
                var modes = Enum.GetValues<PanelMode>();
                _mode = modes[(Array.IndexOf(modes, _mode) + (shift ? -1 : 1) + modes.Length) % modes.Length];
                Rebuild(); FocusInput();
                if (ModeNeedsVault(_mode) && _s.Vault.State == VaultState.Locked && _s.Vault.CanQuickUnlock) _ = QuickUnlock();
                e.Handled = true; return;
            case Key.Enter when !locked:
                Primary(shift, alt, ctrl, false); e.Handled = true; return;
        }
        if (!ctrl || locked) return;
        if (key >= Key.D1 && key <= Key.D9)
        {
            var i = key - Key.D1;
            if (i < n) { _list.SelectedIndex = i; Primary(shift, false, false, false); }
            e.Handled = true; return;
        }
        switch (key)
        {
            case Key.K: ShowActions(); e.Handled = true; break;
            case Key.Z when _mode == PanelMode.Clipboard && _search.Text.Length == 0 && _s.Clipboard.CanUndoDelete:
                if (_s.Clipboard.UndoDelete() is Guid back) Select(back);
                e.Handled = true; break;
            case Key.P when Selected?.Item is ClipItem c: _s.Clipboard.TogglePin(c.Id); e.Handled = true; break;
            // While searching, Ctrl+Backspace still deletes a word.
            case Key.Delete or Key.Back when (key == Key.Delete || _search.Text.Length == 0) && Selected?.Item is ClipItem c: _s.Clipboard.DeleteWithUndo(new[] { c.Id }); e.Handled = true; break;
            case Key.C when _search.SelectionLength == 0 && Selected != null: CopySelected(); e.Handled = true; break;
            case Key.O: Hide(); OpenSelectedInMain(); e.Handled = true; break;
            case Key.Y: TogglePreview(); e.Handled = true; break;
            case Key.L when ModeNeedsVault(_mode): _s.Vault.Lock(); Rebuild(); e.Handled = true; break;
            case Key.OemComma: Hide(); _s.OpenSettings(); e.Handled = true; break;
        }
    }

    private void Select(Guid clip) => _list.SelectedItem = _list.Items.OfType<RowData>().FirstOrDefault(r => r.Item is ClipItem c && c.Id == clip) ?? _list.SelectedItem;

    private void Primary(bool shift, bool alt, bool ctrl, bool _)
    {
        if (Selected?.Item is not { } item) return;
        switch (item)
        {
            case ClipItem c: Hide(); _s.PasteItem(c, plain: shift); break;
            case Snippet sn: InsertSnippet(sn); break;
            case VaultItem v when _mode == PanelMode.Codes:
                if (ctrl || alt) CopyCode(v); else TypeCode(v); break;
            case VaultItem v:
                if (ctrl && v.Kind == VaultItemKind.Login) Fill(v);
                else if (alt) CopyCode(v);
                else if (shift) { Hide(); _s.Paste.WriteText(v.Username); Toast.Show("Username copied", Ui.G.User); }
                else VaultPrimary(v);
                break;
        }
    }

    private void CopySelected()
    {
        switch (Selected?.Item)
        {
            case ClipItem c: _s.Copy(c); Hide(); Toast.Show("Copied"); break;
            case Snippet sn: Hide(); _ = CopySnippet(sn); break;
            case VaultItem v when _mode == PanelMode.Codes: CopyCode(v); break;
            case VaultItem v: VaultPrimary(v); break;
        }
    }

    private void OpenSelectedInMain()
    {
        switch (Selected?.Item)
        {
            case ClipItem c: _s.SelectedClip = c.Id; _s.OpenMain(Section.Clipboard); break;
            case Snippet sn: _s.SelectedSnippet = sn.Id; _s.SnippetDraft = null; _s.OpenMain(Section.Snippets); break;
            case VaultItem v: _s.SelectedVault = v.Id; _s.VaultDraft = null; _s.OpenMain(Section.Vault); break;
            default: _s.OpenMain(); break;
        }
    }

    // ───────────── Actions ─────────────

    private Task<string?> Resolve(Snippet sn) => _s.ResolveSnippetAsync(sn);

    public async void InsertSnippet(Snippet sn)
    {
        Hide();
        var content = await Resolve(sn);
        if (content == null) return;
        var (text, offset) = Copia.Snippets.Placeholders.ExpandFor(sn, content, SafeClipboardText());
        _s.Paste.RestoreForeground();
        await Task.Delay(60);
        _s.Paste.Insert(text, 0, offset);
        _s.Snippets.MarkUsed(sn.Id);
    }

    private async Task CopySnippet(Snippet sn)
    {
        var content = await Resolve(sn);
        if (content == null) return;
        var text = Copia.Snippets.Placeholders.ExpandFor(sn, content, SafeClipboardText()).Text;
        if (sn.VaultLink != null) _s.CopySecret(text, "Snippet");
        else { _s.Paste.WriteText(text); Toast.Show("Snippet copied"); }
    }

    private static string? SafeClipboardText()
    {
        try { return System.Windows.Clipboard.ContainsText() ? System.Windows.Clipboard.GetText() : null; } catch { return null; }
    }

    public void VaultPrimary(VaultItem v)
    {
        Hide();
        _s.Vault.MarkUsed(v.Id);
        switch (v.Kind)
        {
            case VaultItemKind.Login: _s.CopySecret(v.Password, "Password"); break;
            case VaultItemKind.Otp: TypeCode(v); break;
            case VaultItemKind.Card: _s.CopySecret(v.CardDigits, "Card number"); break;
            default: _s.CopySecret(v.Notes, "Note"); break;
        }
    }

    public void CopyCode(VaultItem v)
    {
        Hide();
        if (TotpConfig.Parse(v.TotpSecret) is { } cfg) { _s.CopySecret(cfg.Code(), "One-time code"); _s.Vault.MarkUsed(v.Id); }
    }

    public async void TypeCode(VaultItem v)
    {
        Hide();
        if (TotpConfig.Parse(v.TotpSecret) is not { } cfg) return;
        _s.Vault.MarkUsed(v.Id);
        var code = cfg.Code();
        if (_s.Paste.RestoreForeground())
        {
            await Task.Delay(60);
            _s.Paste.Insert(code);
            Toast.Show($"Code {code} entered", Ui.G.Clock);
        }
        else _s.CopySecret(code, "One-time code");
    }

    public async void Fill(VaultItem v)
    {
        Hide();
        _s.Vault.MarkUsed(v.Id);
        _s.Paste.RestoreForeground();
        await Task.Delay(60);
        _s.Paste.FillCredentials(v.Username, v.Password);
    }

    private sealed record PanelAction(string Title, string Key, Action Run);
    private List<PanelAction>? _actions;       // non-null while the action menu is open
    private List<PanelAction> _shownActions = new();
    private int _actionIndex;
    private readonly StackPanel _actionRows = new();
    private TextBox? _actionSearch;

    /// Everything you can do with the selected item, searchable by typing.
    private void ShowActions()
    {
        if (Selected?.Item is not { } item) return;
        _actions = ActionsFor(item);
        var (view, box) = Ui.SearchBox("Search actions");
        _actionSearch = box;
        box.TextChanged += (_, _) => { _actionIndex = 0; FillActions(); };
        view.Margin = new Thickness(0, 0, 0, 6);
        var scroll = Ui.Scroll(Ui.Detach(_actionRows));
        scroll.MaxHeight = 290;
        var card = Ui.Card(new StackPanel { Children = { view, scroll } }, 8, elevated: true);
        card.Width = 330;
        _actionHost.Content = card;
        _actionIndex = 0;
        FillActions();
        Dispatcher.BeginInvoke(() => Keyboard.Focus(box), DispatcherPriority.Input);
    }

    private void CloseActions()
    {
        if (_actions == null) return;
        _actions = null; _actionSearch = null;
        _actionHost.Content = null;
        FocusInput();
    }

    private void FillActions()
    {
        if (_actions == null) return;
        var q = _actionSearch?.Text ?? "";
        _shownActions = _actions.Where(a => SearchQuery.Matches(q, Array.Empty<string>(), a.Title)).ToList();
        _actionRows.Children.Clear();
        for (var i = 0; i < _shownActions.Count; i++)
        {
            var a = _shownActions[i];
            var dock = new DockPanel();
            var key = Ui.Text(a.Key, 10.5, null, "TextTertiary"); key.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(key, Dock.Right);
            dock.Children.Add(key);
            dock.Children.Add(Ui.Marked(a.Title, q, 12.5, FontWeights.Medium, a.Title == "Delete" ? "Danger" : "Text"));
            var row = Ui.RowChrome(dock, i == _actionIndex);
            row.Cursor = Cursors.Hand;
            row.MouseLeftButtonUp += (_, e) => { e.Handled = true; RunAction(a); };
            _actionRows.Children.Add(row);
        }
        if (_shownActions.Count == 0) { var none = Ui.Text("No matching actions", 12, null, "TextTertiary"); none.Margin = new Thickness(10); _actionRows.Children.Add(none); }
        else (_actionRows.Children[_actionIndex] as FrameworkElement)?.BringIntoView();
    }

    private void RunAction(PanelAction a) { CloseActions(); a.Run(); }

    private void ActionKey(Key key, bool ctrl, KeyEventArgs e)
    {
        var n = _shownActions.Count;
        switch (key)
        {
            case Key.Escape: CloseActions(); break;
            case Key.K when ctrl: CloseActions(); break;
            case Key.Down when n > 0: _actionIndex = (_actionIndex + 1) % n; FillActions(); break;
            case Key.Up when n > 0: _actionIndex = (_actionIndex - 1 + n) % n; FillActions(); break;
            case Key.Enter when n > 0: RunAction(_shownActions[_actionIndex]); break;
            case Key.Tab or Key.Enter: break;
            default: return;   // typing goes to the search field
        }
        e.Handled = true;
    }

    private List<PanelAction> ActionsFor(object item)
    {
        var list = new List<PanelAction>();
        void Add(string title, Action run, string key = "") => list.Add(new PanelAction(title, key, run));
        switch (item)
        {
            case ClipItem c:
                Add("Paste", () => { Hide(); _s.PasteItem(c, false); }, "Enter");
                if (c.Kind is ClipKind.Text or ClipKind.Link or ClipKind.Color) Add("Paste as plain text", () => { Hide(); _s.PasteItem(c, true); }, "Shift+Enter");
                Add("Copy", () => { _s.Copy(c); Hide(); Toast.Show("Copied"); }, "Ctrl+C");
                Add(c.IsPinned ? "Unpin" : "Pin", () => _s.Clipboard.TogglePin(c.Id), "Ctrl+P");
                if (c.Kind == ClipKind.Link && c.Text != null) Add("Open link", () => { Hide(); AppServices.OpenUrl(c.Text.Trim()); });
                if (c.Kind == ClipKind.File && c.FilePaths.Length > 0) Add("Show in Explorer", () => { Hide(); AppServices.Reveal(c.FilePaths[0]); });
                if (c.Kind == ClipKind.Image) Add("Extract text (OCR)", () => { Hide(); _s.RecognizeText(c); });
                if (c.Text != null && c.Kind is ClipKind.Text or ClipKind.Link)
                {
                    Add("Save as snippet…", () => { Hide(); _s.SaveAsSnippet(c); });
                    Add("Move to vault as secure note…", () => { Hide(); _s.MoveToVault(c); });
                }
                Add("Edit in Copia…", () => { Hide(); OpenSelectedInMain(); }, "Ctrl+O");
                Add("Delete", () => _s.Clipboard.DeleteWithUndo(new[] { c.Id }), "Ctrl+Del");
                if (c.Text is { } text && c.Kind is ClipKind.Text or ClipKind.Link)
                    foreach (var tr in Enum.GetValues<TextTransform>())
                        if (TextTransforms.Apply(tr, c.Text!) is { } output && output != c.Text) Add("Paste as " + TextTransforms.Label(tr), () => { Hide(); _s.PasteText(output); });
                break;
            case Snippet sn:
                Add("Insert", () => InsertSnippet(sn), "Enter");
                Add("Copy", () => { Hide(); _ = CopySnippet(sn); }, "Ctrl+C");
                Add("Edit in Copia…", () => { Hide(); OpenSelectedInMain(); }, "Ctrl+O");
                break;
            case VaultItem v:
                if (v.Kind == VaultItemKind.Login)
                {
                    Add("Copy password", () => VaultPrimary(v), "Enter");
                    Add("Copy username", () => { Hide(); _s.Paste.WriteText(v.Username); Toast.Show("Username copied", Ui.G.User); }, "Shift+Enter");
                    if (v.HasTotp) { Add("Type one-time code", () => TypeCode(v)); Add("Copy one-time code", () => CopyCode(v), "Alt+Enter"); }
                    Add("Fill username & password", () => Fill(v), "Ctrl+Enter");
                    if (v.Urls.Count > 0) Add("Open website", () => { Hide(); AppServices.OpenUrl(v.Urls[0]); });
                }
                else if (v.HasTotp) { Add("Type code into app", () => TypeCode(v), "Enter"); Add("Copy code", () => CopyCode(v)); }
                else if (v.Kind == VaultItemKind.Card)
                {
                    Add("Copy card number", () => VaultPrimary(v), "Enter");
                    Add("Copy security code", () => { Hide(); _s.CopySecret(v.CardCvv, "Security code"); });
                    Add("Copy expiry", () => { Hide(); _s.Paste.WriteText(v.CardExpiry); Toast.Show("Expiry copied"); });
                }
                else Add("Copy note", () => VaultPrimary(v), "Enter");
                Add("Open in Copia…", () => { Hide(); OpenSelectedInMain(); }, "Ctrl+O");
                break;
        }
        return list;
    }
}

/// One list row's data (item + position + panel mode + what is being searched for).
public sealed record RowData(object Item, int Index, PanelMode Mode, string Query);

/// Builds the visuals for a quick-panel row; re-renders when its ListBoxItem is (de)selected.
public sealed class PanelRow : ContentControl
{
    private ListBoxItem? _container;
    private DispatcherTimer? _ticker;
    private static readonly DependencyPropertyDescriptor SelectedDesc =
        DependencyPropertyDescriptor.FromProperty(ListBoxItem.IsSelectedProperty, typeof(ListBoxItem));

    public PanelRow()
    {
        DataContextChanged += (_, _) => Render();
        Loaded += (_, _) =>
        {
            _container = FindContainer();
            if (_container != null) SelectedDesc.AddValueChanged(_container, OnSelected);
            Render();
        };
        Unloaded += (_, _) =>
        {
            if (_container != null) SelectedDesc.RemoveValueChanged(_container, OnSelected);
            _ticker?.Stop();
        };
    }

    private ListBoxItem? FindContainer()
    {
        DependencyObject? d = this;
        while (d != null && d is not ListBoxItem) d = VisualTreeHelper.GetParent(d);
        return d as ListBoxItem;
    }

    private void OnSelected(object? sender, EventArgs e) => Render();

    private void Render()
    {
        if (DataContext is not RowData r) { Content = null; return; }
        var selected = _container?.IsSelected ?? FindContainer()?.IsSelected ?? false;
        _ticker?.Stop();
        FrameworkElement inner = r.Item switch
        {
            ClipItem c => Rows.Clip(c, r.Index, r.Query),
            Snippet s => Rows.Snippet(s, r.Query),
            VaultItem v when r.Mode == PanelMode.Codes => CodeRow(v, r.Index, r.Query),
            VaultItem v => Rows.Vault(v, r.Query),
            _ => new Border()
        };
        Content = Ui.RowChrome(inner, selected);
    }

    private FrameworkElement CodeRow(VaultItem v, int index, string query)
    {
        var codeText = Ui.Mono("", 19, FontWeights.SemiBold);
        var secs = Ui.Text("", 9.5, FontWeights.Bold, "TextSecondary");
        void tick()
        {
            if (TotpConfig.Parse(v.TotpSecret) is not { } cfg) return;
            var code = cfg.Code();
            codeText.Text = code.Length == 6 ? code[..3] + " " + code[3..] : code;
            var rem = cfg.SecondsRemaining();
            secs.Text = rem + "s";
            codeText.SetResourceReference(TextBlock.ForegroundProperty, rem <= 5 ? "Danger" : "Text");
        }
        tick();
        _ticker = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _ticker.Tick += (_, _) => tick();
        _ticker.Start();
        var info = new StackPanel { Margin = new Thickness(10, 0, 0, 0) };
        info.Children.Add(Ui.Marked(v.Title, query, 12, FontWeights.Medium, "TextSecondary"));
        info.Children.Add(codeText);
        var dock = new DockPanel();
        var right = Ui.Row(secs);
        if (index < 9) { var h = Ui.Text($"Ctrl+{index + 1}", 10, null, "TextTertiary"); h.Margin = new Thickness(10, 0, 0, 0); right.Children.Add(h); }
        right.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(right, Dock.Right);
        var avatar = Rows.Avatar(v, 30);
        DockPanel.SetDock(avatar, Dock.Left);
        dock.Children.Add(right); dock.Children.Add(avatar); dock.Children.Add(info);
        return dock;
    }
}

/// Row bodies shared by the quick panel and the main window lists.
public static class Rows
{
    public static FrameworkElement Clip(ClipItem c, int index, string query = "", bool showShortcut = true)
    {
        var dock = new DockPanel();
        var lead = Thumb(c, 30);
        lead.Margin = new Thickness(0, 0, 10, 0);
        lead.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(lead, Dock.Left);

        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (c.IsSensitive) { var g = Ui.Glyph(Ui.G.EyeOff, 10, "Warning"); g.ToolTip = "Sensitive — deletes automatically"; g.Margin = new Thickness(4, 0, 0, 0); right.Children.Add(g); }
        if (c.IsPinned) { var g = Ui.Glyph(Ui.G.Pin, 10, "Treasure"); g.Margin = new Thickness(4, 0, 0, 0); right.Children.Add(g); }
        if (showShortcut && index < 9) { var h = Ui.Text($"Ctrl+{index + 1}", 10, null, "TextTertiary"); h.Margin = new Thickness(8, 0, 0, 0); right.Children.Add(h); }
        DockPanel.SetDock(right, Dock.Right);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = c.LooksLikeCode && string.IsNullOrEmpty(c.Title)
            ? Ui.Marked(c.LabelFor(query), query, 12, font: "FontMono")
            : Ui.Marked(c.LabelFor(query), query, 12.5, FontWeights.Medium);
        if (c.Kind == ClipKind.Text) { title.TextWrapping = TextWrapping.Wrap; title.MaxHeight = 36; }
        text.Children.Add(title);
        var meta = new List<string>();
        if (c.SourceAppName != null) meta.Add(c.SourceAppName);
        meta.Add(Ui.Relative(c.CopiedAt));
        if (c.Tags.Count > 0) meta.Add(string.Join(" ", c.Tags.Select(x => "#" + x)));
        text.Children.Add(Ui.Marked(string.Join(" · ", meta), query, 10.5, null, "TextTertiary"));

        dock.Children.Add(lead); dock.Children.Add(right); dock.Children.Add(text);
        return dock;
    }

    public static Color? ParseColor(string? text)
    {
        try { return text == null ? null : (Color)ColorConverter.ConvertFromString(text.Trim()); } catch { return null; }
    }

    public static FrameworkElement Thumb(ClipItem c, double size)
    {
        var radius = new CornerRadius(size * 0.28);
        if (c.Kind == ClipKind.Image && c.ImageFile != null && ImageStore.Load(c.ImageFile, thumbnail: true) is { } img)
            return new Border { Width = size, Height = size, CornerRadius = radius, Background = new ImageBrush(img) { Stretch = Stretch.UniformToFill } };
        if (c.Kind == ClipKind.Color && ParseColor(c.Text) is { } color)
        {
            var b = new Border { Width = size, Height = size, CornerRadius = radius, Background = new SolidColorBrush(color), BorderThickness = new Thickness(1) };
            b.SetResourceReference(Border.BorderBrushProperty, "Border");
            return b;
        }
        var glyph = c.Kind switch { ClipKind.Link => Ui.G.Link, ClipKind.Image => Ui.G.Picture, ClipKind.File => Ui.G.Folder, ClipKind.Color => Ui.G.Palette, _ => Ui.G.Text };
        return Ui.IconTile(glyph, size, ThemeManager.KindKey(c.Kind));
    }

    public static FrameworkElement Snippet(Snippet s, string query = "")
    {
        var dock = new DockPanel();
        // On the right, so titles line up whatever the keyword's length.
        if (s.Keyword.Length > 0) { var chip = Ui.KeywordChip(s.Keyword); chip.Margin = new Thickness(8, 0, 0, 0); DockPanel.SetDock(chip, Dock.Right); dock.Children.Add(chip); }
        if (s.NeedsVault) { var g = s.VaultLink != null ? Ui.Glyph(Ui.G.Link, 10, "Accent") : Ui.Glyph(Ui.G.Lock, 10, "Warning"); g.Margin = new Thickness(8, 0, 0, 0); DockPanel.SetDock(g, Dock.Right); dock.Children.Add(g); }
        var col = new StackPanel();
        col.Children.Add(Ui.Marked(s.DisplayTitle, query, 12.5, FontWeights.Medium));
        col.Children.Add(Ui.Marked(s.Preview, query, 11, null, "TextTertiary"));
        dock.Children.Add(col);
        return dock;
    }

    /// White lettering is readable on every one of these.
    private static readonly uint[] Palette = { 0x0D6E80, 0x2A62B8, 0x6450BE, 0x1F7A5A, 0xA84A28, 0x9E3A6C, 0x7D5C0E, 0x4A6272 };

    public static FrameworkElement Avatar(VaultItem v, double size)
    {
        var key = v.Urls.FirstOrDefault() ?? v.Title;
        var hex = Palette[Math.Abs(key.Sum(ch => (int)ch)) % Palette.Length];
        var content = v.Kind is VaultItemKind.Login or VaultItemKind.Otp
            ? Ui.Text(v.Title.Length > 0 ? v.Title[..1].ToUpperInvariant() : "?", size * 0.45, FontWeights.Bold, "Text", "FontDisplay")
            : Ui.Glyph(v.Kind == VaultItemKind.Card ? Ui.G.Card : Ui.G.Note, size * 0.42);
        content.Foreground = Brushes.White;
        content.HorizontalAlignment = HorizontalAlignment.Center; content.VerticalAlignment = VerticalAlignment.Center;
        return new Border { Width = size, Height = size, Child = content, CornerRadius = new CornerRadius(size * 0.28), Background = new SolidColorBrush(Color.FromRgb((byte)(hex >> 16), (byte)(hex >> 8), (byte)hex)) };
    }

    public static FrameworkElement Vault(VaultItem v, string query = "")
    {
        var dock = new DockPanel();
        var av = Avatar(v, 30); av.Margin = new Thickness(0, 0, 10, 0); DockPanel.SetDock(av, Dock.Left); dock.Children.Add(av);
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (v.HasTotp) right.Children.Add(Ui.Glyph(Ui.G.Clock, 10, "TextTertiary"));
        if (v.Favorite) { var s = Ui.Glyph(Ui.G.StarFill, 10, "Treasure"); s.Margin = new Thickness(5, 0, 0, 0); right.Children.Add(s); }
        DockPanel.SetDock(right, Dock.Right); dock.Children.Add(right);
        var col = new StackPanel();
        col.Children.Add(Ui.Marked(v.Title, query, 12.5, FontWeights.Medium));
        col.Children.Add(Ui.Marked(v.Subtitle, query, 11, null, "TextTertiary"));
        dock.Children.Add(col);
        return dock;
    }
}

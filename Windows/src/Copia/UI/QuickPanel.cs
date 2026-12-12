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
        s.Clipboard.Changed += () => { if (IsVisible && _mode == PanelMode.Clipboard) Refresh(keepSelection: true); };
        s.Vault.Changed += () => { if (IsVisible && _mode is PanelMode.Vault or PanelMode.Codes) Rebuild(); };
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
        var t = ThemeManager.Current;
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
            var g = Ui.Glyph(glyph, 12, on ? "Text" : "TextTertiary"); g.Margin = new Thickness(0, 0, 6, 0);
            var tab = new Border { Child = Ui.Row(g, Ui.Text(label, 12, FontWeights.SemiBold, on ? "Text" : "TextTertiary")), Padding = new Thickness(10, 5, 10, 5), Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 4, 0) };
            tab.SetResourceReference(Border.CornerRadiusProperty, "RadiusButton");
            if (on) { tab.SetResourceReference(Border.BackgroundProperty, t.KindTags ? "Warning" : "Surface"); if (t.KindTags) tab.Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xE1, 0x4D)); tab.SetResourceReference(Border.BorderBrushProperty, "Border"); tab.BorderThickness = new Thickness(t.Id == "riso" ? 2 : 1); }
            var mm = m;
            tab.MouseLeftButtonUp += (_, _) => { _mode = mm; Rebuild(); FocusInput(); };
            tabs.Children.Add(tab);
        }
        var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        if (_mode == PanelMode.Clipboard && _s.Monitor.IsPaused) right.Children.Add(Ui.Text("Paused", 11, FontWeights.Medium, "Warning"));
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
            PanelMode.Clipboard => $"Search {_s.Clipboard.Items.Count} clipboard items",
            PanelMode.Snippets => "Search snippets",
            PanelMode.Codes => _s.Vault.IsUnlocked ? "Search 2FA codes" : "Vault is locked",
            _ => _s.Vault.IsUnlocked ? "Search vault or #tag" : "Vault is locked",
        };
        var (searchView, box) = Ui.SearchBox(placeholder, large: true);
        _search = box;
        _search.IsEnabled = !(ModeNeedsVault(_mode) && !_s.Vault.IsUnlocked);
        _search.TextChanged += (_, _) => Refresh(keepSelection: false);
        searchView.Margin = new Thickness(12, 0, 12, 8);
        DockPanel.SetDock(searchView, Dock.Top);
        root.Children.Add(searchView);

        if (_mode == PanelMode.Clipboard)
        {
            var pills = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 12, 8) };
            var filters = new List<ClipFilter> { new ClipFilter.All(), new ClipFilter.Pinned(), new ClipFilter.OfKind(ClipKind.Text), new ClipFilter.OfKind(ClipKind.Link), new ClipFilter.OfKind(ClipKind.Image), new ClipFilter.OfKind(ClipKind.File), new ClipFilter.OfKind(ClipKind.Color) };
            filters.AddRange(_s.Clipboard.AllTags.Take(6).Select(x => (ClipFilter)new ClipFilter.Tag(x)));
            foreach (var f in filters) { var ff = f; pills.Children.Add(Ui.Pill(f.Label, f == _filter, () => { _filter = ff; Rebuild(); FocusInput(); })); }
            var sv = new ScrollViewer { Content = pills, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
            DockPanel.SetDock(sv, Dock.Top);
            root.Children.Add(sv);
        }

        // footer
        var footer = new DockPanel { Margin = new Thickness(14, 7, 14, 7) };
        var hints = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (k, l) in _mode switch
        {
            PanelMode.Clipboard => new[] { ("↵", "Paste"), ("Shift+↵", "Plain"), ("Ctrl+P", "Pin"), ("Ctrl+Del", "Delete") },
            PanelMode.Snippets => new[] { ("↵", "Insert"), ("Ctrl+C", "Copy") },
            PanelMode.Codes => new[] { ("↵", "Type code"), ("Ctrl+C", "Copy"), ("Ctrl+1–9", "Quick") },
            _ => new[] { ("↵", "Password"), ("Shift+↵", "User"), ("Alt+↵", "Code"), ("Ctrl+↵", "Fill") },
        }) hints.Children.Add(Ui.KeyHint(k, l));
        var rightHints = Ui.Row(Ui.KeyHint("Ctrl+K", "Actions"), Ui.KeyHint("Tab", "Switch"));
        DockPanel.SetDock(rightHints, Dock.Right);
        footer.Children.Add(rightHints); footer.Children.Add(hints);
        var footerWrap = new Border { Child = footer };
        footerWrap.SetResourceReference(Border.BorderBrushProperty, "Border");
        footerWrap.BorderThickness = new Thickness(0, 1, 0, 0);
        DockPanel.SetDock(footerWrap, Dock.Bottom);
        root.Children.Add(footerWrap);

        // body: list + preview
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = _showPreview ? new GridLength(360) : new GridLength(1, GridUnitType.Star) });
        if (_showPreview) { grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); }
        _body.Content = ModeNeedsVault(_mode) && !_s.Vault.IsUnlocked ? LockView() : Ui.Detach(_list);
        _list.Padding = new Thickness(6);
        Grid.SetColumn(_body, 0);
        grid.Children.Add(Ui.Detach(_body));
        if (_showPreview)
        {
            var div = Ui.Divider(true); Grid.SetColumn(div, 1); grid.Children.Add(div);
            Grid.SetColumn(_preview, 2); grid.Children.Add(Ui.Detach(_preview));
        }
        var bodyWrap = new Border { Child = grid };
        bodyWrap.SetResourceReference(Border.BorderBrushProperty, "Border");
        bodyWrap.BorderThickness = new Thickness(0, 1, 0, 0);
        root.Children.Add(bodyWrap);

        var frame = new Border { Child = root, Margin = new Thickness(12) };
        frame.SetResourceReference(Border.BackgroundProperty, "BackdropBrush");
        frame.SetResourceReference(Border.BorderBrushProperty, "Border");
        frame.BorderThickness = new Thickness(t.Id == "riso" ? 2.5 : 1);
        frame.CornerRadius = new CornerRadius(Math.Max(t.CardRadius, t.Id == "riso" ? 0 : 12));
        frame.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 6, Opacity = 0.35, Direction = 270 };
        Content = frame;
        Refresh(keepSelection: false);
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
        var list = items.Select((x, i) => (object)new RowData(x, i, _mode)).ToList();
        var old = _list.SelectedIndex;
        _list.ItemsSource = list;
        _list.SelectedIndex = list.Count == 0 ? -1 : (keepSelection ? Math.Clamp(old, 0, list.Count - 1) : 0);
        if (list.Count == 0 && !(ModeNeedsVault(_mode) && !_s.Vault.IsUnlocked))
        {
            _body.Content = Ui.EmptyState(_mode switch { PanelMode.Clipboard => Ui.G.Clipboard, PanelMode.Snippets => Ui.G.Snippet, PanelMode.Codes => Ui.G.Clock, _ => Ui.G.Key },
                q.Length > 0 ? "No matches" : _mode switch
                {
                    PanelMode.Clipboard => "Nothing copied yet", PanelMode.Snippets => "No snippets", PanelMode.Codes => "No 2FA codes yet", _ => "Vault is empty"
                },
                q.Length > 0 ? "" : _mode switch
                {
                    PanelMode.Clipboard => "Copy anything — text, links, images, files — and it shows up here.",
                    PanelMode.Snippets => $"Create snippets in Copia, then type {_s.Settings.Value.SnippetTrigger}keyword anywhere.",
                    PanelMode.Codes => "Import from Google Authenticator in Copia → Vault → Import.",
                    _ => "Add logins in Copia or save them from Chrome."
                });
        }
        else if (!(ModeNeedsVault(_mode) && !_s.Vault.IsUnlocked) && !ReferenceEquals(_body.Content, _list)) _body.Content = Ui.Detach(_list);
        UpdatePreview();
    }

    private RowData? Selected => _list.SelectedItem as RowData;

    private void UpdatePreview()
    {
        if (!_showPreview) return;
        _preview.Content = Selected is RowData r ? Previews.For(_s, r.Item, compact: true) : null;
        if (Selected != null) _list.ScrollIntoView(Selected);
    }

    private FrameworkElement LockView()
    {
        var col = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var icon = Ui.IconTile(Ui.G.Shield, 56); icon.HorizontalAlignment = HorizontalAlignment.Center; col.Children.Add(icon);
        if (_s.Vault.State == VaultState.Missing)
        {
            var t = Ui.Text("No vault yet", 14, FontWeights.SemiBold); t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 12, 0, 10); col.Children.Add(t);
            col.Children.Add(Ui.Button("Create your vault…", () => { Hide(); _s.OpenMain(Section.Vault); }, Ui.Kind.Primary));
            return col;
        }
        var title = Ui.Text("Vault locked", 14, FontWeights.SemiBold); title.HorizontalAlignment = HorizontalAlignment.Center; title.Margin = new Thickness(0, 12, 0, 10);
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
        var locked = ModeNeedsVault(_mode) && !_s.Vault.IsUnlocked;
        var n = _list.Items.Count;

        switch (key)
        {
            case Key.Escape:
                if (_search.Text.Length > 0) _search.Text = ""; else Hide();
                e.Handled = true; return;
            case Key.Down when n > 0: _list.SelectedIndex = Math.Min(n - 1, _list.SelectedIndex + 1); e.Handled = true; return;
            case Key.Up when n > 0: _list.SelectedIndex = Math.Max(0, _list.SelectedIndex - 1); e.Handled = true; return;
            case Key.PageDown when n > 0: _list.SelectedIndex = Math.Min(n - 1, _list.SelectedIndex + 8); e.Handled = true; return;
            case Key.PageUp when n > 0: _list.SelectedIndex = Math.Max(0, _list.SelectedIndex - 8); e.Handled = true; return;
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
            case Key.P when Selected?.Item is ClipItem c: _s.Clipboard.TogglePin(c.Id); e.Handled = true; break;
            case Key.Delete or Key.Back when Selected?.Item is ClipItem c: _s.Clipboard.Delete(new[] { c.Id }); e.Handled = true; break;
            case Key.C when _search.SelectionLength == 0 && Selected != null: CopySelected(); e.Handled = true; break;
            case Key.O: Hide(); OpenSelectedInMain(); e.Handled = true; break;
            case Key.Y: TogglePreview(); e.Handled = true; break;
            case Key.L when ModeNeedsVault(_mode): _s.Vault.Lock(); Rebuild(); e.Handled = true; break;
            case Key.OemComma: Hide(); _s.OpenSettings(); e.Handled = true; break;
        }
    }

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

    private void ShowActions()
    {
        if (Selected?.Item is not { } item) return;
        var menu = new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.Center, PlacementTarget = this };
        void Add(string label, Action a) { var mi = new MenuItem { Header = label }; mi.Click += (_, _) => a(); menu.Items.Add(mi); }
        switch (item)
        {
            case ClipItem c:
                Add("Paste\tEnter", () => { Hide(); _s.PasteItem(c, false); });
                if (c.Kind is ClipKind.Text or ClipKind.Link or ClipKind.Color) Add("Paste as plain text\tShift+Enter", () => { Hide(); _s.PasteItem(c, true); });
                Add("Copy\tCtrl+C", () => { _s.Copy(c); Hide(); Toast.Show("Copied"); });
                Add(c.IsPinned ? "Unpin\tCtrl+P" : "Pin\tCtrl+P", () => _s.Clipboard.TogglePin(c.Id));
                if (c.Text is { } text && c.Kind is ClipKind.Text or ClipKind.Link)
                {
                    var sub = new MenuItem { Header = "Paste as…" };
                    foreach (var tr in Enum.GetValues<TextTransform>())
                    {
                        if (TextTransforms.Apply(tr, text) is { } outText && outText != text)
                        { var mi = new MenuItem { Header = TextTransforms.Label(tr) }; mi.Click += (_, _) => { Hide(); _s.PasteText(outText); }; sub.Items.Add(mi); }
                    }
                    if (sub.Items.Count > 0) menu.Items.Add(sub);
                    Add("Save as snippet…", () => { Hide(); _s.SaveAsSnippet(c); });
                    Add("Move to vault as secure note…", () => { Hide(); _s.MoveToVault(c); });
                }
                if (c.Kind == ClipKind.Image) Add("Extract text (OCR)", () => { Hide(); _s.RecognizeText(c); });
                if (c.Kind == ClipKind.Link && c.Text != null) Add("Open link", () => { Hide(); AppServices.OpenUrl(c.Text.Trim()); });
                if (c.Kind == ClipKind.File && c.FilePaths.Length > 0) Add("Show in Explorer", () => { Hide(); AppServices.Reveal(c.FilePaths[0]); });
                Add("Edit in Copia…\tCtrl+O", () => { Hide(); OpenSelectedInMain(); });
                menu.Items.Add(new Separator());
                Add("Delete\tCtrl+Del", () => _s.Clipboard.Delete(new[] { c.Id }));
                break;
            case Snippet sn:
                Add("Insert\tEnter", () => InsertSnippet(sn));
                Add("Copy\tCtrl+C", () => { Hide(); _ = CopySnippet(sn); });
                Add("Edit in Copia…\tCtrl+O", () => { Hide(); OpenSelectedInMain(); });
                break;
            case VaultItem v:
                if (v.Kind == VaultItemKind.Login)
                {
                    Add("Copy password\tEnter", () => VaultPrimary(v));
                    Add("Copy username\tShift+Enter", () => { Hide(); _s.Paste.WriteText(v.Username); });
                    if (v.HasTotp) { Add("Type one-time code", () => TypeCode(v)); Add("Copy one-time code\tAlt+Enter", () => CopyCode(v)); }
                    Add("Fill username & password\tCtrl+Enter", () => Fill(v));
                    if (v.Urls.Count > 0) Add("Open website", () => { Hide(); AppServices.OpenUrl(v.Urls[0]); });
                }
                else if (v.HasTotp) { Add("Type code into app\tEnter", () => TypeCode(v)); Add("Copy code", () => CopyCode(v)); }
                else if (v.Kind == VaultItemKind.Card)
                {
                    Add("Copy card number\tEnter", () => VaultPrimary(v));
                    Add("Copy security code", () => { Hide(); _s.CopySecret(v.CardCvv, "Security code"); });
                    Add("Copy expiry", () => { Hide(); _s.Paste.WriteText(v.CardExpiry); });
                }
                else Add("Copy note\tEnter", () => VaultPrimary(v));
                Add("Open in Copia…\tCtrl+O", () => { Hide(); OpenSelectedInMain(); });
                break;
        }
        menu.IsOpen = true;
    }
}

/// One list row's data (item + position + panel mode).
public sealed record RowData(object Item, int Index, PanelMode Mode);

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
            ClipItem c => Rows.Clip(c, r.Index),
            Snippet s => Rows.Snippet(s),
            VaultItem v when r.Mode == PanelMode.Codes => CodeRow(v, r.Index),
            VaultItem v => Rows.Vault(v),
            _ => new Border()
        };
        var chrome = Ui.RowChrome(inner, selected);
        if (selected && ThemeManager.Current.BlinkingCursor)
        {
            var grid = new Grid();
            var cur = Ui.Mono("▍", 13, null, "Accent"); cur.HorizontalAlignment = HorizontalAlignment.Right; cur.VerticalAlignment = VerticalAlignment.Center;
            cur.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(550)) { AutoReverse = true, RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever });
            grid.Children.Add(chrome); grid.Children.Add(cur);
            Content = grid;
        }
        else Content = chrome;
    }

    private FrameworkElement CodeRow(VaultItem v, int index)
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
        info.Children.Add(Ui.Text(v.Title, 12, FontWeights.Medium, "TextSecondary"));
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
    public static FrameworkElement Clip(ClipItem c, int index, bool showShortcut = true)
    {
        var t = ThemeManager.Current;
        var dock = new DockPanel();
        FrameworkElement lead;
        if (t.DropCapPinned && c.IsPinned && c.Kind is ClipKind.Text or ClipKind.Link)
        {
            lead = Ui.Text(c.DisplayTitle.Length > 0 ? c.DisplayTitle[..1] : "•", 26, FontWeights.Bold, "Accent", "FontDisplay");
            lead.Width = 30;
        }
        else lead = Thumb(c, 30);
        lead.Margin = new Thickness(0, 0, 10, 0);
        lead.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(lead, Dock.Left);

        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (c.IsSensitive) { var g = Ui.Glyph(Ui.G.EyeOff, 10, "Warning"); g.ToolTip = "Sensitive — deletes automatically"; g.Margin = new Thickness(4, 0, 0, 0); right.Children.Add(g); }
        if (c.IsPinned) { var g = Ui.Glyph(Ui.G.Pin, 10, "Accent"); g.Margin = new Thickness(4, 0, 0, 0); right.Children.Add(g); }
        if (showShortcut && index < 9) { var h = Ui.Text($"Ctrl+{index + 1}", 10, null, "TextTertiary"); h.Margin = new Thickness(8, 0, 0, 0); right.Children.Add(h); }
        DockPanel.SetDock(right, Dock.Right);

        var text = new StackPanel();
        var title = Ui.Text(c.DisplayTitle, 12.5, FontWeights.Medium);
        if (c.Kind == ClipKind.Text) { title.TextWrapping = TextWrapping.Wrap; title.MaxHeight = 36; }
        text.Children.Add(title);
        var meta = new List<string>();
        if (c.SourceAppName != null) meta.Add(c.SourceAppName);
        meta.Add(Ui.Relative(c.CopiedAt));
        if (c.Tags.Count > 0) meta.Add(string.Join(" ", c.Tags.Select(x => "#" + x)));
        text.Children.Add(Ui.Text(string.Join(" · ", meta), 10.5, null, "TextTertiary"));

        dock.Children.Add(lead); dock.Children.Add(right); dock.Children.Add(text);
        return dock;
    }

    public static FrameworkElement Thumb(ClipItem c, double size)
    {
        var t = ThemeManager.Current;
        if (c.Kind == ClipKind.Image && c.ImageFile != null && ImageStore.Load(c.ImageFile, thumbnail: true) is { } img)
        {
            var b = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(Math.Min(t.RowRadius + 2, 7)), Background = new ImageBrush(img) { Stretch = Stretch.UniformToFill } };
            if (t.Id == "riso") { b.SetResourceReference(Border.BorderBrushProperty, "Border"); b.BorderThickness = new Thickness(2); }
            return b;
        }
        if (c.Kind == ClipKind.Color && c.Text != null)
        {
            try
            {
                var col = (Color)ColorConverter.ConvertFromString(c.Text.Trim());
                return new Border { Width = size, Height = size, CornerRadius = new CornerRadius(5), Background = new SolidColorBrush(col), BorderBrush = new SolidColorBrush(Color.FromArgb(40, 0, 0, 0)), BorderThickness = new Thickness(1) };
            }
            catch { }
        }
        var glyph = c.Kind switch { ClipKind.Link => Ui.G.Link, ClipKind.Image => Ui.G.Picture, ClipKind.File => Ui.G.Folder, ClipKind.Color => Ui.G.Palette, _ => Ui.G.Text };
        return Ui.IconTile(glyph, size, "Accent", t.KindTags ? ThemeManager.KindColor(c.Kind) : null);
    }

    public static FrameworkElement Snippet(Snippet s)
    {
        var dock = new DockPanel();
        var badge = new Border { Child = Ui.Mono(s.Keyword.Length > 0 ? s.Keyword : "—", 11, FontWeights.SemiBold, "Accent"), Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        badge.SetResourceReference(Border.BackgroundProperty, "AccentSoft");
        badge.CornerRadius = new CornerRadius(Math.Min(ThemeManager.Current.PillRadius, 6));
        if (ThemeManager.Current.Id == "riso") { badge.SetResourceReference(Border.BorderBrushProperty, "Border"); badge.BorderThickness = new Thickness(1.5); }
        DockPanel.SetDock(badge, Dock.Left);
        dock.Children.Add(badge);
        if (s.VaultLink != null) { var g = Ui.Glyph(Ui.G.Link, 10, "Accent"); DockPanel.SetDock(g, Dock.Right); dock.Children.Add(g); }
        else if (s.IsProtected) { var g = Ui.Glyph(Ui.G.Lock, 10, "Warning"); DockPanel.SetDock(g, Dock.Right); dock.Children.Add(g); }
        var col = new StackPanel();
        col.Children.Add(Ui.Text(s.DisplayTitle, 12.5, FontWeights.Medium));
        col.Children.Add(Ui.Text(s.Preview, 11, null, "TextTertiary"));
        dock.Children.Add(col);
        return dock;
    }

    private static readonly uint[] Palette = { 0x6C5CE7, 0x0984E3, 0x00B894, 0xE17055, 0xD63031, 0xE84393, 0x00CEC9, 0xFDCB6E };

    public static FrameworkElement Avatar(VaultItem v, double size)
    {
        var t = ThemeManager.Current;
        var key = v.Urls.FirstOrDefault() ?? v.Title;
        var hex = Palette[Math.Abs(key.Sum(ch => (int)ch)) % Palette.Length];
        var color = Color.FromRgb((byte)(hex >> 16), (byte)(hex >> 8), (byte)hex);
        FrameworkElement content = v.Kind == VaultItemKind.Login || v.Kind == VaultItemKind.Otp
            ? Ui.Text(v.Title.Length > 0 ? v.Title[..1].ToUpperInvariant() : "?", size * 0.45, FontWeights.Bold, "Text", "FontDisplay")
            : Ui.Glyph(v.Kind == VaultItemKind.Card ? Ui.G.Card : Ui.G.Note, size * 0.42);
        content.HorizontalAlignment = HorizontalAlignment.Center; content.VerticalAlignment = VerticalAlignment.Center;
        var b = new Border { Width = size, Height = size, Child = content };
        switch (t.Id)
        {
            case "phosphor": b.SetResourceReference(Border.BorderBrushProperty, "Accent"); b.BorderThickness = new Thickness(1); b.CornerRadius = new CornerRadius(2); SetFg(content, "Accent"); break;
            case "folio": b.SetResourceReference(Border.BackgroundProperty, "AccentSoft"); b.CornerRadius = new CornerRadius(4); SetFg(content, "Accent"); break;
            case "riso": b.Background = new SolidColorBrush(color); b.SetResourceReference(Border.BorderBrushProperty, "Border"); b.BorderThickness = new Thickness(2); SetFg(content, null); break;
            default:
                b.Background = new LinearGradientBrush(color, Color.FromArgb(255, (byte)Math.Max(0, color.R - 40), (byte)Math.Max(0, color.G - 40), (byte)Math.Max(0, color.B - 40)), 45);
                b.CornerRadius = new CornerRadius(t.IconsInCircle ? size / 2 : 8); SetFg(content, null); break;
        }
        return b;
    }

    private static void SetFg(FrameworkElement el, string? key)
    {
        if (el is TextBlock tb) { if (key != null) tb.SetResourceReference(TextBlock.ForegroundProperty, key); else tb.Foreground = Brushes.White; }
    }

    public static FrameworkElement Vault(VaultItem v)
    {
        var dock = new DockPanel();
        var av = Avatar(v, 30); av.Margin = new Thickness(0, 0, 10, 0); DockPanel.SetDock(av, Dock.Left); dock.Children.Add(av);
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (v.HasTotp) right.Children.Add(Ui.Glyph(Ui.G.Clock, 10, "TextTertiary"));
        if (v.Favorite) { var s = Ui.Glyph(Ui.G.StarFill, 10, "Warning"); s.Margin = new Thickness(5, 0, 0, 0); right.Children.Add(s); }
        DockPanel.SetDock(right, Dock.Right); dock.Children.Add(right);
        var col = new StackPanel();
        col.Children.Add(Ui.Text(v.Title, 12.5, FontWeights.Medium));
        col.Children.Add(Ui.Text(v.Subtitle, 11, null, "TextTertiary"));
        dock.Children.Add(col);
        return dock;
    }
}

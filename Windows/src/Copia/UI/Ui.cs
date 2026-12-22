using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Copia.Core;

namespace Copia.UI;

/// Small code-first UI kit. Every colour, font and radius is a theme resource reference, so day and night switch live.
public static class Ui
{
    public static ThemeSpec T => ThemeManager.Current;

    /// Removes an element from whatever layout currently holds it, so a long-lived control
    /// (a list, a detail pane) can be placed into a freshly rebuilt layout.
    public static T Detach<T>(T el) where T : FrameworkElement
    {
        var parent = LogicalTreeHelper.GetParent(el) ?? VisualTreeHelper.GetParent(el);
        switch (parent)
        {
            case Panel p: p.Children.Remove(el); break;
            case ContentControl cc when ReferenceEquals(cc.Content, el): cc.Content = null; break;
            case ContentPresenter cp when ReferenceEquals(cp.Content, el): cp.Content = null; break;
            case Decorator d when ReferenceEquals(d.Child, el): d.Child = null; break;
            case ItemsControl ic: ic.Items.Remove(el); break;
        }
        return el;
    }

    // ── Glyphs (Segoe Fluent Icons / MDL2) ──
    public static class G
    {
        public const string Clipboard = "", Copy = "", Snippet = "", Shield = "", Lock = "",
            Unlock = "", Settings = "", Search = "", Pin = "", Unpin = "", Delete = "",
            Add = "", Key = "", Clock = "", Tag = "", Link = "", Picture = "", Doc = "",
            Globe = "", Folder = "", Edit = "", Star = "", StarFill = "", Camera = "",
            Qr = "", Import = "", Export = "", Refresh = "", Eye = "", EyeOff = "",
            Down = "", Check = "", Warn = "", Info = "", Palette = "", Text = "",
            Card = "", Note = "", Heart = "", Power = "", Pause = "", Play = "",
            Window = "", Keyboard = "", Dice = "", More = "", Close = "", User = "",
            Hello = "", Print = "", Save = "", Wand = "", Sparkle = "", Health = "";
    }

    // ── Text ──
    public static TextBlock Text(string text, double size = 13, FontWeight? weight = null, string brush = "Text", string font = "FontBody", bool wrap = false)
    {
        var tb = new TextBlock { Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis };
        if (wrap) { tb.TextWrapping = TextWrapping.Wrap; tb.TextTrimming = TextTrimming.None; }
        tb.SetResourceReference(TextBlock.ForegroundProperty, brush);
        tb.SetResourceReference(TextBlock.FontFamilyProperty, font);
        return tb;
    }

    public static TextBlock Display(string text, double size = 20, string brush = "Text") => Text(text, size, FontWeights.Bold, brush, "FontDisplay");

    /// Text that marks the words being searched for.
    public static TextBlock Marked(string text, string? query, double size = 13, FontWeight? weight = null, string brush = "Text", string font = "FontBody")
    {
        var tb = Text(text, size, weight, brush, font);
        if (string.IsNullOrWhiteSpace(query)) return tb;
        tb.Text = "";
        tb.Inlines.AddRange(Runs(text, query));
        return tb;
    }

    public static IEnumerable<Run> Runs(string text, string? query)
    {
        foreach (var (part, hit) in SearchQuery.Pieces(text, query))
        {
            var run = new Run(part);
            if (hit) { run.SetResourceReference(TextElement.BackgroundProperty, "Match"); run.SetResourceReference(TextElement.ForegroundProperty, "Text"); }
            yield return run;
        }
    }

    public static TextBlock Mono(string text, double size = 12.5, FontWeight? weight = null, string brush = "Text") =>
        Text(text, size, weight, brush, "FontMono");

    public static TextBlock Glyph(string code, double size = 14, string brush = "TextSecondary")
    {
        var tb = new TextBlock { Text = code, FontSize = size, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        tb.SetResourceReference(TextBlock.FontFamilyProperty, "FontIcon");
        tb.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return tb;
    }

    /// An icon on a soft tile of its own colour. `tint` is any colour that has a "…Soft" partner in ThemeManager.
    public static FrameworkElement IconTile(string glyph, double size = 28, string tint = "Accent")
    {
        var b = new Border { Width = size, Height = size, Child = Glyph(glyph, size * 0.46, tint), CornerRadius = new CornerRadius(size * 0.28) };
        b.SetResourceReference(Border.BackgroundProperty, tint + "Soft");
        return b;
    }

    public static TextBlock SectionTitle(string title)
    {
        var tb = Text(title, 12.5, FontWeights.SemiBold, "TextSecondary");
        tb.Margin = new Thickness(0, 6, 0, 4);
        return tb;
    }

    // ── Containers ──
    public static FrameworkElement Card(UIElement child, double padding = 16, bool elevated = false)
    {
        var b = new Border { Child = child, Padding = new Thickness(padding) };
        b.SetResourceReference(Border.BackgroundProperty, elevated ? "Elevated" : "Surface");
        b.SetResourceReference(Border.BorderBrushProperty, "Border");
        b.SetResourceReference(Border.BorderThicknessProperty, "BorderThickness");
        b.SetResourceReference(Border.CornerRadiusProperty, "RadiusCard");
        return elevated ? Floating(b) : b;
    }

    /// Only things that float (menus, toasts) cast a shadow.
    public static FrameworkElement Floating(FrameworkElement el)
    {
        el.Effect = new DropShadowEffect { BlurRadius = 22, ShadowDepth = 5, Opacity = T.IsDark ? 0.45 : 0.16, Direction = 270 };
        return el;
    }

    public static StackPanel Row(params UIElement[] children)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var c in children) p.Children.Add(c);
        return p;
    }

    public static StackPanel Col(double spacing, params UIElement[] children)
    {
        var p = new StackPanel();
        foreach (var c in children) { if (c is FrameworkElement fe && p.Children.Count > 0) fe.Margin = new Thickness(fe.Margin.Left, fe.Margin.Top + spacing, fe.Margin.Right, fe.Margin.Bottom); p.Children.Add(c); }
        return p;
    }

    public static Border Divider(bool vertical = false)
    {
        var b = vertical ? new Border { Width = 1 } : new Border { Height = 1 };
        b.SetResourceReference(Border.BackgroundProperty, "Border");
        return b;
    }

    public static ScrollViewer Scroll(UIElement content) => new()
    {
        Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        Focusable = false
    };

    // ── Buttons ──
    public enum Kind { Primary, Secondary, Ghost, Danger }

    public static FrameworkElement Button(string label, Action onClick, Kind kind = Kind.Secondary, string? glyph = null, string? tooltip = null)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        var fg = kind switch { Kind.Primary => "AccentText", Kind.Danger => "Danger", _ => "Text" };
        if (glyph != null) { var g = Glyph(glyph, 12, kind == Kind.Primary ? "AccentText" : (kind == Kind.Danger ? "Danger" : "TextSecondary")); g.Margin = new Thickness(0, 0, label.Length > 0 ? 7 : 0, 0); content.Children.Add(g); }
        if (label.Length > 0) content.Children.Add(Text(label, 12.5, FontWeights.SemiBold, fg));
        var b = new Border { Child = content, Padding = new Thickness(label.Length > 0 ? 13 : 8, 7, label.Length > 0 ? 13 : 8, 7), Cursor = Cursors.Hand, ToolTip = tooltip };
        b.SetResourceReference(Border.CornerRadiusProperty, "RadiusButton");
        string bg = kind == Kind.Primary ? "Sheen" : (kind == Kind.Ghost ? "" : "Surface");
        if (bg.Length > 0) b.SetResourceReference(Border.BackgroundProperty, bg); else b.Background = Brushes.Transparent;
        if (kind is Kind.Secondary or Kind.Danger)
        {
            b.SetResourceReference(Border.BorderBrushProperty, "Border");
            b.BorderThickness = new Thickness(1);
        }
        b.MouseEnter += (_, _) => { if (kind != Kind.Primary) b.SetResourceReference(Border.BackgroundProperty, "SurfaceHover"); else b.Opacity = 0.9; };
        b.MouseLeave += (_, _) => { if (kind != Kind.Primary) { if (bg.Length > 0) b.SetResourceReference(Border.BackgroundProperty, bg); else b.Background = Brushes.Transparent; } else b.Opacity = 1; };
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; onClick(); };
        return b;
    }

    public static FrameworkElement IconButton(string glyph, Action onClick, string tooltip, string brush = "TextSecondary", double size = 13)
    {
        var g = Glyph(glyph, size, brush);
        var b = new Border { Child = g, Width = 30, Height = 30, Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = tooltip, CornerRadius = new CornerRadius(7) };
        b.MouseEnter += (_, _) => b.SetResourceReference(Border.BackgroundProperty, "SurfaceHover");
        b.MouseLeave += (_, _) => b.Background = Brushes.Transparent;
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; onClick(); };
        return b;
    }

    public static FrameworkElement Pill(string label, bool selected, Action onClick)
    {
        var t = Text(label, 12, selected ? FontWeights.SemiBold : FontWeights.Medium, selected ? "AccentText" : "TextSecondary");
        var b = new Border { Child = t, Padding = new Thickness(10, 4, 10, 4), Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 6, 0) };
        b.SetResourceReference(Border.CornerRadiusProperty, "RadiusPill");
        b.SetResourceReference(Border.BackgroundProperty, selected ? "Accent" : "Surface");
        b.SetResourceReference(Border.BorderBrushProperty, selected ? "Accent" : "Border");
        b.BorderThickness = new Thickness(1);
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; onClick(); };
        return b;
    }

    public static FrameworkElement KeyHint(string key, string label)
    {
        var k = Text(key, 10.5, FontWeights.SemiBold, "TextSecondary");
        var kb = new Border { Child = k, Padding = new Thickness(5, 1, 5, 1), Margin = new Thickness(0, 0, 4, 0) };
        kb.SetResourceReference(Border.BackgroundProperty, "Surface");
        kb.SetResourceReference(Border.BorderBrushProperty, "Border");
        kb.BorderThickness = new Thickness(1);
        kb.CornerRadius = new CornerRadius(4);
        var p = Row(kb, Text(label, 11, null, "TextTertiary"));
        p.Margin = new Thickness(0, 0, 14, 0);
        return p;
    }

    public static FrameworkElement TagChip(string tag, Action? onClick = null, Action? onRemove = null)
    {
        var p = Row(Text("#" + tag, 11, FontWeights.Medium, "Accent"));
        if (onRemove != null)
        {
            var x = Glyph(G.Close, 8, "Accent");
            x.Margin = new Thickness(5, 0, 0, 0); x.Cursor = Cursors.Hand;
            x.MouseLeftButtonUp += (_, e) => { e.Handled = true; onRemove(); };
            p.Children.Add(x);
        }
        var b = new Border { Child = p, Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 5, 5) };
        b.SetResourceReference(Border.BackgroundProperty, "AccentSoft");
        b.SetResourceReference(Border.CornerRadiusProperty, "RadiusPill");
        if (onClick != null) { b.Cursor = Cursors.Hand; b.MouseLeftButtonUp += (_, e) => { e.Handled = true; onClick(); }; }
        return b;
    }

    // ── Inputs ──
    public static TextBox StyledTextBox(string text = "", bool mono = false, bool multiline = false)
    {
        var tb = new TextBox
        {
            Text = text, Background = Brushes.Transparent, BorderThickness = new Thickness(0), FontSize = 13,
            Padding = new Thickness(2, 3, 2, 3), VerticalContentAlignment = VerticalAlignment.Center
        };
        tb.SetResourceReference(Control.ForegroundProperty, "Text");
        tb.SetResourceReference(TextBoxBase.CaretBrushProperty, "Accent");
        tb.SetResourceReference(TextBoxBase.SelectionBrushProperty, "Accent");
        tb.SetResourceReference(Control.FontFamilyProperty, mono ? "FontMono" : "FontBody");
        if (multiline) { tb.AcceptsReturn = true; tb.TextWrapping = TextWrapping.Wrap; tb.VerticalScrollBarVisibility = ScrollBarVisibility.Auto; tb.VerticalContentAlignment = VerticalAlignment.Top; }
        return tb;
    }

    public static Border FieldFrame(UIElement child, double minHeight = 0)
    {
        var b = new Border { Child = child, Padding = new Thickness(9, 5, 9, 5), MinHeight = minHeight };
        b.SetResourceReference(Border.BackgroundProperty, "Elevated");
        b.SetResourceReference(Border.BorderBrushProperty, "Border");
        b.SetResourceReference(Border.BorderThicknessProperty, "BorderThickness");
        b.SetResourceReference(Border.CornerRadiusProperty, "RadiusButton");
        return b;
    }

    /// Search box with an icon and a placeholder.
    public static (FrameworkElement View, TextBox Box) SearchBox(string placeholder, bool large = false)
    {
        var box = StyledTextBox();
        box.FontSize = large ? 16 : 13;
        var ph = Text(placeholder, large ? 16 : 13, null, "TextTertiary");
        ph.IsHitTestVisible = false; ph.Margin = new Thickness(4, 0, 0, 0); ph.VerticalAlignment = VerticalAlignment.Center;
        box.TextChanged += (_, _) => ph.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var grid = new Grid();
        grid.Children.Add(box); grid.Children.Add(ph);
        var icon = Glyph(G.Search, large ? 15 : 12, "TextTertiary");
        icon.Margin = new Thickness(0, 0, 8, 0);
        var dock = new DockPanel();
        DockPanel.SetDock(icon, Dock.Left);
        dock.Children.Add(icon);
        dock.Children.Add(grid);
        var frame = FieldFrame(dock);
        frame.Padding = new Thickness(10, large ? 7 : 4, 10, large ? 7 : 4);
        return (frame, box);
    }

    /// Labelled text field; secret fields get a reveal toggle.
    public static (FrameworkElement View, Func<string> Get, Action<string> Set) Field(string label, string value, Action<string>? changed = null,
        string placeholder = "", bool mono = false, bool secret = false, bool multiline = false, double minHeight = 0)
    {
        var col = new StackPanel();
        col.Children.Add(Text(label, 11.5, FontWeights.SemiBold, "TextSecondary"));
        var tb = StyledTextBox(value, mono, multiline);
        if (minHeight > 0) tb.MinHeight = minHeight;
        var pb = new PasswordBox { Password = value, Background = Brushes.Transparent, BorderThickness = new Thickness(0), FontSize = 13, Padding = new Thickness(2, 3, 2, 3) };
        pb.SetResourceReference(Control.ForegroundProperty, "Text");
        pb.SetResourceReference(PasswordBox.CaretBrushProperty, "Accent");
        var ph = Text(placeholder, 13, null, "TextTertiary"); ph.IsHitTestVisible = false; ph.Margin = new Thickness(4, 3, 0, 0);
        void syncPh(string s) => ph.Visibility = s.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        syncPh(value);
        tb.TextChanged += (_, _) => { syncPh(tb.Text); if (secret && pb.Password != tb.Text) pb.Password = tb.Text; changed?.Invoke(tb.Text); };
        pb.PasswordChanged += (_, _) => { syncPh(pb.Password); if (tb.Text != pb.Password) tb.Text = pb.Password; };
        var grid = new Grid();
        grid.Children.Add(tb);
        if (secret) { grid.Children.Add(pb); tb.Visibility = Visibility.Collapsed; }
        grid.Children.Add(ph);
        var dock = new DockPanel();
        if (secret)
        {
            var eye = (Border)IconButton(G.Eye, () => { }, "Show / hide", "TextTertiary", 12);
            eye.Width = 24; eye.Height = 24;
            eye.MouseLeftButtonUp += (_, _) =>
            {
                var show = tb.Visibility != Visibility.Visible;
                tb.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                pb.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            };
            DockPanel.SetDock(eye, Dock.Right);
            dock.Children.Add(eye);
        }
        dock.Children.Add(grid);
        var frame = FieldFrame(dock, minHeight);
        frame.Margin = new Thickness(0, 5, 0, 0);
        col.Children.Add(frame);
        return (col, () => tb.Text, s => { tb.Text = s; pb.Password = s; });
    }

    /// On/off switch.
    public sealed class Switch : Border
    {
        private readonly Border _knob = new() { Width = 16, Height = 16, CornerRadius = new CornerRadius(8), Background = Brushes.White };
        private bool _on;
        public event Action<bool>? Toggled;

        public Switch(bool on)
        {
            Width = 38; Height = 22; CornerRadius = new CornerRadius(11); Cursor = Cursors.Hand; Padding = new Thickness(3);
            Child = _knob;
            IsOn = on;
            MouseLeftButtonUp += (_, e) => { e.Handled = true; IsOn = !IsOn; Toggled?.Invoke(IsOn); };
        }

        public bool IsOn
        {
            get => _on;
            set
            {
                _on = value;
                _knob.HorizontalAlignment = value ? HorizontalAlignment.Right : HorizontalAlignment.Left;
                SetResourceReference(BackgroundProperty, value ? "Accent" : "Border");
            }
        }
    }

    /// A dropdown made of a button + native-styled context menu (keeps the theme's look).
    public static FrameworkElement Choice<TValue>(IEnumerable<(TValue Value, string Label)> options, TValue current, Action<TValue> picked, double width = 0)
    {
        var opts = options.ToList();
        string labelOf(TValue v) => opts.FirstOrDefault(o => Equals(o.Value, v)).Label ?? v?.ToString() ?? "";
        var text = Text(labelOf(current), 12.5, FontWeights.Medium);
        var arrow = Glyph(G.Down, 9, "TextTertiary"); arrow.Margin = new Thickness(8, 0, 0, 0);
        var dock = new DockPanel();
        DockPanel.SetDock(arrow, Dock.Right);
        dock.Children.Add(arrow); dock.Children.Add(text);
        var b = FieldFrame(dock);
        b.Cursor = Cursors.Hand;
        if (width > 0) b.Width = width;
        b.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            var menu = new ContextMenu { PlacementTarget = b, Placement = PlacementMode.Bottom };
            foreach (var o in opts)
            {
                var mi = new MenuItem { Header = o.Label, IsCheckable = true, IsChecked = Equals(o.Value, current) };
                mi.Click += (_, _) => { current = o.Value; text.Text = o.Label; picked(o.Value); };
                menu.Items.Add(mi);
            }
            menu.IsOpen = true;
        };
        return b;
    }

    /// Setting row: title + subtitle on the left, control on the right.
    public static FrameworkElement SettingRow(string title, string? subtitle, UIElement control)
    {
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(Text(title, 13, FontWeights.Medium));
        if (!string.IsNullOrEmpty(subtitle)) { var s = Text(subtitle!, 11.5, null, "TextSecondary", wrap: true); s.Margin = new Thickness(0, 2, 20, 0); left.Children.Add(s); }
        var grid = new Grid { Margin = new Thickness(0, 6, 0, 6) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(left, 0);
        if (control is FrameworkElement fe) { fe.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(fe, 1); }
        grid.Children.Add(left); grid.Children.Add(control);
        return grid;
    }

    public static FrameworkElement EmptyState(Pose pose, string title, string message = "")
    {
        var col = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 320, Margin = new Thickness(16) };
        col.Children.Add(new Magpie(pose, 96) { HorizontalAlignment = HorizontalAlignment.Center });
        var t = Text(title, 15, FontWeights.SemiBold, font: "FontDisplay"); t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 14, 0, 4);
        col.Children.Add(t);
        if (message.Length > 0) { var m = Text(message, 12, null, "TextSecondary", wrap: true); m.TextAlignment = TextAlignment.Center; col.Children.Add(m); }
        return col;
    }

    /// Row padding, hover and selection. A single feather marks where you are.
    public static Border RowChrome(UIElement content, bool selected)
    {
        var grid = new Grid();
        grid.Children.Add(new Border { Child = content, Padding = new Thickness(10, ThemeSpec.RowPadding, 8, ThemeSpec.RowPadding) });
        if (selected)
        {
            var feather = new Border { Width = 3, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(2, 9, 0, 9), CornerRadius = new CornerRadius(1.5) };
            feather.SetResourceReference(Border.BackgroundProperty, "Sheen");
            grid.Children.Add(feather);
        }
        var b = new Border { Child = grid, Margin = new Thickness(0, 0, 0, ThemeSpec.RowSpacing), Background = Brushes.Transparent };
        b.SetResourceReference(Border.CornerRadiusProperty, "RadiusRow");
        if (selected) { b.SetResourceReference(Border.BackgroundProperty, "Selection"); return b; }
        b.MouseEnter += (_, _) => b.SetResourceReference(Border.BackgroundProperty, "SurfaceHover");
        b.MouseLeave += (_, _) => b.Background = Brushes.Transparent;
        return b;
    }

    /// A snippet's keyword, set in the mono font.
    public static Border KeywordChip(string keyword)
    {
        var b = new Border { Child = Mono(keyword, 11, FontWeights.SemiBold, "Accent"), Padding = new Thickness(6, 2, 6, 2), CornerRadius = new CornerRadius(6), VerticalAlignment = VerticalAlignment.Center, MaxWidth = 130 };
        b.SetResourceReference(Border.BackgroundProperty, "AccentSoft");
        return b;
    }

    /// "just now", "5m ago", "3 Dec"
    public static string Ago(DateTime utc) => Relative(utc) is var r && r == "now" ? "just now" : char.IsLetter(r[^1]) && !r.Contains(' ') ? r + " ago" : r;

    public static string Relative(DateTime utc)
    {
        var s = (DateTime.UtcNow - utc).TotalSeconds;
        if (s < 60) return "now";
        if (s < 3600) return $"{(int)(s / 60)}m";
        if (s < 86400) return $"{(int)(s / 3600)}h";
        if (s < 7 * 86400) return $"{(int)(s / 86400)}d";
        return utc.ToLocalTime().ToString("d MMM");
    }

    public static string Bytes(long b) => b < 1024 ? $"{b} B" : b < 1048576 ? $"{b / 1024.0:0.#} KB" : $"{b / 1048576.0:0.#} MB";

    /// Simple text prompt dialog.
    public static string? Prompt(Window? owner, string title, string message, string value = "")
    {
        var w = new Window { Title = title, Width = 380, SizeToContent = SizeToContent.Height, WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen, ResizeMode = ResizeMode.NoResize, Owner = owner, ShowInTaskbar = false };
        w.SetResourceReference(Window.BackgroundProperty, "Bg"); TitleBar.Follow(w);
        var (view, get, _) = Field(title, value);
        string? result = null;
        var col = Col(10, Text(message, 12, null, "TextSecondary", wrap: true), view,
            Row(Button("Cancel", () => w.Close()), new Border { Width = 8 }, Button("OK", () => { result = get(); w.Close(); }, Kind.Primary)));
        ((StackPanel)col.Children[^1]).HorizontalAlignment = HorizontalAlignment.Right;
        col.Margin = new Thickness(18);
        w.Content = col;
        w.ShowDialog();
        return string.IsNullOrWhiteSpace(result) ? null : result.Trim();
    }
}

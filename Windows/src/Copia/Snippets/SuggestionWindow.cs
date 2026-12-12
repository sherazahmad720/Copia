using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Copia.Core;
using Copia.Platform;

namespace Copia.Snippets;

/// Floating, never-activating list of snippet suggestions shown at the caret while typing.
/// Built in code; every colour / font / radius is a theme resource reference so theme switches apply live.
public sealed class SuggestionWindow : Window
{
    private const double CardWidth = 380;
    private const double Gutter = 10;           // transparent margin around the card (room for the shadow)

    private readonly SnippetEngine _engine;
    private readonly Grid _root;
    private readonly TextBlock _queryText;
    private readonly StackPanel _list;
    private readonly TextBlock _acceptKey;
    private Rect _caret;                          // device pixels

    public SuggestionWindow(SnippetEngine engine)
    {
        _engine = engine;
        // WPF makes the first Window created the Application.MainWindow — this popup must never be it.
        var app = System.Windows.Application.Current;
        if (app != null && ReferenceEquals(app.MainWindow, this)) app.MainWindow = null;
        Title = "Copia Snippets";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        SizeToContent = SizeToContent.Manual;
        Width = CardWidth + 2 * Gutter;
        Height = 120;
        SourceInitialized += (_, _) => NativeMethods.MakeNonActivating(new WindowInteropHelper(this).Handle);

        // ── Header: icon · trigger+query · "Snippets"
        var headerIcon = Glyph(Copia.UI.Ui.G.Snippet, 13, "Accent");
        headerIcon.Margin = new Thickness(0, 0, 6, 0);
        _queryText = Text("", 12, FontWeights.SemiBold, "Text", "FontMono");
        var headerLabel = Text("Snippets", 11, FontWeights.Normal, "TextTertiary");
        var header = new Grid { Margin = new Thickness(12, 9, 12, 9) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(headerIcon, 0); Grid.SetColumn(_queryText, 1); Grid.SetColumn(headerLabel, 2);
        header.Children.Add(headerIcon); header.Children.Add(_queryText); header.Children.Add(headerLabel);

        _list = new StackPanel { Margin = new Thickness(5) };

        // ── Footer hints
        var footer = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 7, 12, 7) };
        _acceptKey = Text("Tab", 10, FontWeights.SemiBold, "TextSecondary");
        footer.Children.Add(Hint(_acceptKey, "insert"));
        footer.Children.Add(Hint(Text("↑↓", 10, FontWeights.SemiBold, "TextSecondary"), "choose"));
        footer.Children.Add(Hint(Text("Esc", 10, FontWeights.SemiBold, "TextSecondary"), "dismiss"));

        var stack = new StackPanel();
        stack.Children.Add(header);
        stack.Children.Add(Divider());
        stack.Children.Add(_list);
        stack.Children.Add(Divider());
        stack.Children.Add(footer);

        var card = new Border
        {
            BorderThickness = new Thickness(1),
            Child = stack,
            Width = CardWidth,
            SnapsToDevicePixels = true,
            Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 3, Direction = 270, Opacity = 0.22, Color = Colors.Black },
        };
        card.SetResourceReference(Border.BackgroundProperty, "Elevated");
        card.SetResourceReference(Border.BorderBrushProperty, "Border");
        card.SetResourceReference(Border.CornerRadiusProperty, "RadiusCard");

        _root = new Grid { Margin = new Thickness(Gutter), VerticalAlignment = VerticalAlignment.Top };
        _root.Children.Add(card);
        Content = _root;
    }

    // ───────────── Public API (used by SnippetEngine) ─────────────

    /// Shows the panel below the caret (above it when there is no room). `caret` is in device pixels.
    public void ShowNear(Rect caret)
    {
        _caret = caret;
        Refresh();
        new WindowInteropHelper(this).EnsureHandle();
        Position();
        if (!IsVisible) Show();
        Position();
    }

    /// Rebuilds the rows from the engine state.
    public void Refresh()
    {
        _queryText.Text = _engine.Trigger + _engine.Query;
        var s = _engine.CurrentSettings;
        _acceptKey.Text = !s.AcceptWithTab && s.AcceptWithReturn ? "Enter" : "Tab";

        _list.Children.Clear();
        var matches = _engine.Matches;
        if (matches.Count == 0)
        {
            var empty = new StackPanel { Margin = new Thickness(0, 16, 0, 16), HorizontalAlignment = HorizontalAlignment.Center };
            var icon = Glyph(Copia.UI.Ui.G.Search, 18, "TextTertiary");
            icon.Margin = new Thickness(0, 0, 0, 6);
            var label = Text(_engine.Query.Length == 0 ? "No snippets yet" : $"No snippet matches “{_engine.Query}”", 12, FontWeights.Normal, "TextSecondary");
            label.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Children.Add(icon);
            empty.Children.Add(label);
            _list.Children.Add(empty);
        }
        else
        {
            for (int i = 0; i < matches.Count; i++) _list.Children.Add(Row(matches[i], i == _engine.Selected));
        }

        _root.Measure(new Size(Width, double.PositiveInfinity));
        var h = Math.Ceiling(_root.DesiredSize.Height);
        if (h > 0 && Math.Abs(Height - h) > 0.5) Height = h;
        if (IsVisible) Position();
    }

    /// True when a screen point (device pixels) is inside the visible panel.
    public bool ContainsScreenPoint(int x, int y)
    {
        if (!IsVisible) return false;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !NativeMethods.GetWindowRect(hwnd, out var r)) return false;
        return x >= r.Left && x < r.Right && y >= r.Top && y < r.Bottom;
    }

    // ───────────── Positioning (device pixels) ─────────────

    private void Position()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        var (work, scale) = NativeMethods.MonitorAt((int)_caret.X, (int)_caret.Y);
        if (scale <= 0) scale = 1;
        var wPx = Width * scale;
        var hPx = Height * scale;
        var gutter = Gutter * scale;

        // Card's top-left goes 12 px left of the caret and 6 px below it; the window includes the gutter.
        var x = _caret.Left - 12 * scale - gutter;
        var y = _caret.Bottom + 6 * scale - gutter;
        var hasWork = work.Right > work.Left && work.Bottom > work.Top;
        if (hasWork && y + hPx - gutter > work.Bottom - 8 * scale)
            y = _caret.Top - 6 * scale - hPx + gutter;   // flip above when no room
        if (hasWork)
        {
            x = Math.Min(Math.Max(x, work.Left + 8 * scale - gutter), work.Right - wPx - 8 * scale + gutter);
            y = Math.Min(Math.Max(y, work.Top + 8 * scale - gutter), work.Bottom - hPx - 8 * scale + gutter);
        }
        NativeMethods.SetWindowPos(hwnd, NativeMethods.HWND_TOPMOST, (int)Math.Round(x), (int)Math.Round(y), 0, 0,
            NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
    }

    // ───────────── Building blocks ─────────────

    private UIElement Row(Snippet s, bool selected)
    {
        var keyword = Text(s.Keyword, 11, FontWeights.SemiBold, selected ? "AccentText" : "Accent", "FontMono");
        keyword.Margin = new Thickness(6, 2, 6, 2);
        keyword.TextTrimming = TextTrimming.CharacterEllipsis;
        var badge = new Border { CornerRadius = new CornerRadius(5), Child = keyword, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 120 };
        badge.SetResourceReference(Border.BackgroundProperty, selected ? "Accent" : "AccentSoft");

        var title = Text(s.DisplayTitle, 12.5, FontWeights.Medium, "Text");
        var preview = Text(s.Preview, 11, FontWeights.Normal, "TextSecondary");
        var texts = new StackPanel { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(title);
        texts.Children.Add(preview);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(badge, 0); Grid.SetColumn(texts, 1);
        grid.Children.Add(badge); grid.Children.Add(texts);
        if (s.NeedsVault)
        {
            var lockIcon = s.VaultLink != null ? Glyph(Copia.UI.Ui.G.Link, 10, "Accent") : Glyph(Copia.UI.Ui.G.Lock, 10, "Warning");
            lockIcon.Margin = new Thickness(8, 0, 2, 0);
            Grid.SetColumn(lockIcon, 2);
            grid.Children.Add(lockIcon);
        }

        var row = new Border { Padding = new Thickness(8, 6, 8, 6), Child = grid, Cursor = Cursors.Hand, Margin = new Thickness(0, 1, 0, 1) };
        row.SetResourceReference(Border.CornerRadiusProperty, "RadiusRow");
        if (selected) row.SetResourceReference(Border.BackgroundProperty, "Selection");
        else row.Background = Brushes.Transparent;   // hit-testable
        var snippet = s;
        row.MouseLeftButtonUp += (_, e) => { e.Handled = true; _engine.Accept(snippet); };
        return row;
    }

    private static UIElement Hint(TextBlock key, string label)
    {
        var chip = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(4, 0, 4, 1), Child = key };
        chip.SetResourceReference(Border.BorderBrushProperty, "Border");
        var text = Text(label, 10.5, FontWeights.Normal, "TextTertiary");
        text.Margin = new Thickness(4, 0, 0, 0);
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        sp.Children.Add(chip);
        sp.Children.Add(text);
        return sp;
    }

    private static UIElement Divider()
    {
        var b = new Border { Height = 1, SnapsToDevicePixels = true };
        b.SetResourceReference(Border.BackgroundProperty, "Border");
        return b;
    }

    private static TextBlock Text(string text, double size, FontWeight weight, string brush, string font = "FontBody")
    {
        var tb = new TextBlock
        {
            Text = text,
            FontSize = size,
            FontWeight = weight,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        tb.SetResourceReference(TextBlock.ForegroundProperty, brush);
        tb.SetResourceReference(TextBlock.FontFamilyProperty, font);
        return tb;
    }

    private static TextBlock Glyph(string code, double size, string brush)
    {
        var tb = new TextBlock { Text = code, FontSize = size, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        tb.SetResourceReference(TextBlock.FontFamilyProperty, "FontIcon");
        tb.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return tb;
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using Copia.Clipboard;
using Copia.Core;
using Copia.Vault;

namespace Copia.UI;

/// Right-hand preview for the quick panel (and the clipboard detail in the main window).
public static class Previews
{
    public static FrameworkElement? For(AppServices s, object item, bool compact, string query = "") => item switch
    {
        ClipItem c => Clip(c, compact, query),
        Snippet sn => Snippet(s, sn),
        VaultItem v => Vault(v),
        _ => null
    };

    /// The quick panel (compact) shows where an item came from below it; the main window has that in its header.
    public static FrameworkElement Clip(ClipItem c, bool compact, string query = "")
    {
        var body = Body(c, compact, query);
        body.Margin = new Thickness(compact ? 14 : 18);
        if (!compact) return Ui.Scroll(body);

        var dock = new DockPanel();
        var meta = new StackPanel { Margin = new Thickness(14, 10, 14, 10) };
        var appLine = new DockPanel();
        var when = Ui.Text(c.CopiedAt.ToLocalTime().ToString("d MMM, HH:mm"), 11, null, "TextTertiary");
        DockPanel.SetDock(when, Dock.Right);
        appLine.Children.Add(when);
        appLine.Children.Add(Ui.Text(c.SourceAppName ?? "Unknown app", 11.5, FontWeights.Medium, "TextSecondary"));
        meta.Children.Add(appLine);
        var stats = string.Join(" · ", new[] { c.Stats, c.UseCount > 0 ? $"used {c.UseCount}×" : "" }.Where(x => x.Length > 0));
        if (stats.Length > 0) meta.Children.Add(Ui.Text(stats, 11, null, "TextTertiary"));
        if (c.Tags.Count > 0)
        {
            var wrap = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            foreach (var t in c.Tags) wrap.Children.Add(Ui.TagChip(t));
            meta.Children.Add(wrap);
        }
        if (Sensitive(c) is { } note) meta.Children.Add(note);
        var metaWrap = new Border { Child = meta, BorderThickness = new Thickness(0, 1, 0, 0) };
        metaWrap.SetResourceReference(Border.BorderBrushProperty, "Border");
        DockPanel.SetDock(metaWrap, Dock.Bottom);
        dock.Children.Add(metaWrap);
        dock.Children.Add(Ui.Scroll(body));
        return dock;
    }

    public static FrameworkElement? Sensitive(ClipItem c) =>
        c.IsSensitive && c.ExpiresAt is DateTime exp ? Ui.Text($"Sensitive · deletes at {exp.ToLocalTime():HH:mm}", 11, null, "Warning") : null;

    private static FrameworkElement Body(ClipItem c, bool compact, string query)
    {
        switch (c.Kind)
        {
            case ClipKind.Image when c.ImageFile != null && ImageStore.Load(c.ImageFile) is { } img:
                return new Image { Source = img, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, MaxHeight = compact ? 330 : 2000 };
            case ClipKind.Color when Rows.ParseColor(c.Text) is { } color:
                return ColorBody(color);
            case ClipKind.Link when Uri.TryCreate(c.Text?.Trim(), UriKind.Absolute, out var url) && url.Host.Length > 0:
                var host = Ui.Marked(url.Host.StartsWith("www.") ? url.Host[4..] : url.Host, query, 17, FontWeights.Bold, "Text", "FontDisplay");
                var full = PlainText(c.Text!.Trim(), false, query); full.Margin = new Thickness(-4, 4, 0, 12);
                var open = Ui.Button("Open link", () => AppServices.OpenUrl(c.Text!.Trim()), glyph: Ui.G.Globe); open.HorizontalAlignment = HorizontalAlignment.Left;
                return new StackPanel { Children = { host, full, open } };
            case ClipKind.File:
                var files = new StackPanel();
                foreach (var p in c.FilePaths)
                {
                    var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                    names.Children.Add(Ui.Text(System.IO.Path.GetFileName(p.TrimEnd('\\', '/')), 13, FontWeights.Medium));
                    names.Children.Add(Ui.Text(System.IO.Path.GetDirectoryName(p) ?? "", 11, null, "TextTertiary"));
                    var tile = Ui.IconTile(Ui.G.Folder, 32, "Kind3"); tile.Margin = new Thickness(0, 0, 10, 0);
                    var row = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
                    DockPanel.SetDock(tile, Dock.Left);
                    row.Children.Add(tile); row.Children.Add(names);
                    files.Children.Add(row);
                }
                return files;
            default:
                var text = c.Text ?? "";
                var max = compact ? 6000 : 60000;
                return PlainText(text.Length > max ? text[..max] : text, c.LooksLikeCode, query);
        }
    }

    /// Selectable text; while searching, the matching words are marked.
    private static FrameworkElement PlainText(string text, bool code, string query)
    {
        TextBoxBase box;
        if (SearchQuery.Words(query).Any(w => w[0] != '#' && text.Contains(w, StringComparison.OrdinalIgnoreCase)))
        {
            var para = new Paragraph { Margin = new Thickness(0) };
            para.Inlines.AddRange(Ui.Runs(text, query));
            box = new RichTextBox(new FlowDocument(para) { PagePadding = new Thickness(0) }) { VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
        }
        else box = new TextBox { Text = text, TextWrapping = TextWrapping.Wrap };
        box.IsReadOnly = true; box.Background = Brushes.Transparent; box.BorderThickness = new Thickness(0); box.FontSize = 12.5;
        box.SetResourceReference(Control.ForegroundProperty, "Text");
        box.SetResourceReference(Control.FontFamilyProperty, code ? "FontMono" : "FontBody");
        box.SetResourceReference(TextBoxBase.SelectionBrushProperty, "Accent");
        return box;
    }

    /// A big swatch plus the colour written the ways people paste it.
    private static FrameworkElement ColorBody(Color c)
    {
        var col = new StackPanel();
        var swatch = new Border { Height = 110, Background = new SolidColorBrush(c), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 10) };
        swatch.SetResourceReference(Border.CornerRadiusProperty, "RadiusRow");
        swatch.SetResourceReference(Border.BorderBrushProperty, "Border");
        col.Children.Add(swatch);
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0, hi = Math.Max(r, Math.Max(g, b)), lo = Math.Min(r, Math.Min(g, b)), d = hi - lo, l = (hi + lo) / 2;
        var sat = d == 0 ? 0 : d / (1 - Math.Abs(2 * l - 1));
        var h = d == 0 ? 0 : hi == r ? (g - b) / d % 6 : hi == g ? (b - r) / d + 2 : (r - g) / d + 4;
        h *= 60; if (h < 0) h += 360;
        foreach (var (name, value) in new[]
        {
            ("HEX", $"#{c.R:X2}{c.G:X2}{c.B:X2}"), ("RGB", $"rgb({c.R}, {c.G}, {c.B})"), ("HSL", $"hsl({Math.Round(h)}, {Math.Round(sat * 100)}%, {Math.Round(l * 100)}%)")
        })
        {
            var label = Ui.Text(name, 11, FontWeights.SemiBold, "TextTertiary"); label.Width = 40; label.VerticalAlignment = VerticalAlignment.Center;
            var copy = Ui.IconButton(Ui.G.Copy, () => { AppServices.Current.Paste.WriteText(value); Toast.Show($"{name} copied"); }, $"Copy {name}", size: 11);
            var text = Ui.Mono(value); text.VerticalAlignment = VerticalAlignment.Center;
            var row = new DockPanel();
            DockPanel.SetDock(copy, Dock.Right); DockPanel.SetDock(label, Dock.Left);
            row.Children.Add(copy); row.Children.Add(label); row.Children.Add(text);
            col.Children.Add(row);
        }
        return col;
    }

    public static FrameworkElement Snippet(AppServices s, Snippet sn)
    {
        var col = new StackPanel { Margin = new Thickness(14) };
        col.Children.Add(Ui.Text(sn.DisplayTitle, 14, FontWeights.SemiBold));
        col.Children.Add(Ui.Mono($"Type {s.Settings.Value.SnippetTrigger}{sn.Keyword}", 11.5, null, "Accent"));
        var body = Ui.Text(sn.VaultLink is { } link ? $"Linked to {s.LinkDescription(link) ?? "a vault item"} — always types its current value."
            : sn.IsProtected ? "Protected — unlock the vault to view." : sn.Content, 12.5, null, "Text", wrap: true);
        body.Margin = new Thickness(0, 12, 0, 12);
        col.Children.Add(body);
        col.Children.Add(Ui.Text($"Used {sn.UseCount}×" + (sn.Folder.Length > 0 ? $" · {sn.Folder}" : ""), 11, null, "TextTertiary"));
        return Ui.Scroll(col);
    }

    public static FrameworkElement Vault(VaultItem v)
    {
        var col = new StackPanel { Margin = new Thickness(16) };
        var head = Ui.Row(Rows.Avatar(v, 38));
        var names = new StackPanel { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(Ui.Text(v.Title, 15, FontWeights.SemiBold));
        names.Children.Add(Ui.Text(v.Kind.Label(), 11, null, "TextTertiary"));
        head.Children.Add(names);
        col.Children.Add(head);
        void Field(string label, string value)
        {
            var f = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
            f.Children.Add(Ui.Text(label, 11, FontWeights.SemiBold, "TextTertiary"));
            f.Children.Add(Ui.Text(value.Length == 0 ? "—" : value, 12.5));
            col.Children.Add(f);
        }
        switch (v.Kind)
        {
            case VaultItemKind.Login:
                Field("Username", v.Username);
                Field("Password", new string('•', Math.Clamp(v.Password.Length, 8, 16)));
                if (v.Urls.Count > 0) Field("Website", v.Urls[0]);
                break;
            case VaultItemKind.Otp:
                Field("Account", v.Username);
                break;
            case VaultItemKind.Card:
                Field("Cardholder", v.Cardholder); Field("Number", v.Subtitle); Field("Expires", v.CardExpiry);
                break;
            default:
                col.Children.Add(Ui.Text("Secure note · press Enter to copy", 12, null, "TextSecondary"));
                break;
        }
        if (v.HasTotp) { var t = TotpView(v.TotpSecret); t.Margin = new Thickness(0, 14, 0, 0); col.Children.Add(t); }
        return col;
    }

    /// Live 2FA code with a countdown ring.
    public static FrameworkElement TotpView(string secret, Action<string>? onCopy = null, double size = 20)
    {
        var code = Ui.Mono("", size, FontWeights.SemiBold);
        var ring = new System.Windows.Shapes.Ellipse { Width = 22, Height = 22, StrokeThickness = 3 };
        ring.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Accent");
        var secs = Ui.Text("", 9, FontWeights.Bold, "TextSecondary");
        secs.HorizontalAlignment = HorizontalAlignment.Center; secs.VerticalAlignment = VerticalAlignment.Center;
        var ringGrid = new Grid { Width = 24, Height = 24, Margin = new Thickness(10, 0, 0, 0) };
        ringGrid.Children.Add(ring); ringGrid.Children.Add(secs);
        var row = Ui.Row(code, ringGrid);
        if (onCopy != null) { var b = Ui.IconButton(Ui.G.Copy, () => onCopy(TotpConfig.Parse(secret)?.Code() ?? ""), "Copy code"); b.Margin = new Thickness(6, 0, 0, 0); row.Children.Add(b); }
        void tick()
        {
            if (TotpConfig.Parse(secret) is not { } cfg) { code.Text = "invalid secret"; return; }
            var c = cfg.Code();
            code.Text = c.Length == 6 ? c[..3] + " " + c[3..] : c;
            var rem = cfg.SecondsRemaining();
            secs.Text = rem.ToString();
            var frac = Math.Max(0.02, rem / (double)Math.Max(1, cfg.Period));
            ring.StrokeDashArray = new DoubleCollection { frac * Math.PI * 19 / 3, 100 };
            ring.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, rem <= 5 ? "Danger" : "Accent");
        }
        tick();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => tick();
        row.Loaded += (_, _) => timer.Start();
        row.Unloaded += (_, _) => timer.Stop();
        return row;
    }
}

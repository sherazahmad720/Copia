using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Copia.Clipboard;
using Copia.Core;
using Copia.Vault;

namespace Copia.UI;

/// Right-hand preview for the quick panel (and the clipboard detail in the main window).
public static class Previews
{
    public static FrameworkElement? For(AppServices s, object item, bool compact) => item switch
    {
        ClipItem c => Clip(c, compact),
        Snippet sn => Snippet(s, sn),
        VaultItem v => Vault(v),
        _ => null
    };

    public static FrameworkElement Clip(ClipItem c, bool compact)
    {
        var dock = new DockPanel();
        // meta footer
        var meta = new StackPanel { Margin = new Thickness(12) };
        var appLine = new DockPanel();
        var when = Ui.Text(c.CopiedAt.ToLocalTime().ToString("d MMM, HH:mm"), 11, null, "TextTertiary");
        DockPanel.SetDock(when, Dock.Right);
        appLine.Children.Add(when);
        appLine.Children.Add(Ui.Text(c.SourceAppName ?? "Unknown app", 11.5, FontWeights.Medium, "TextSecondary"));
        meta.Children.Add(appLine);
        meta.Children.Add(Ui.Text(Stats(c), 11, null, "TextTertiary"));
        if (c.Tags.Count > 0)
        {
            var wrap = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            foreach (var t in c.Tags) wrap.Children.Add(Ui.TagChip(t));
            meta.Children.Add(wrap);
        }
        if (c.IsSensitive && c.ExpiresAt is DateTime exp)
            meta.Children.Add(Ui.Text($"Sensitive · deletes at {exp.ToLocalTime():HH:mm}", 11, null, "Warning"));
        var metaWrap = new Border { Child = meta };
        metaWrap.SetResourceReference(Border.BorderBrushProperty, "Border");
        metaWrap.BorderThickness = new Thickness(0, 1, 0, 0);
        DockPanel.SetDock(metaWrap, Dock.Bottom);
        dock.Children.Add(metaWrap);

        FrameworkElement body;
        switch (c.Kind)
        {
            case ClipKind.Image when c.ImageFile != null && ImageStore.Load(c.ImageFile) is { } img:
                body = new Image { Source = img, Stretch = Stretch.Uniform, MaxHeight = compact ? 330 : 2000 };
                break;
            case ClipKind.Color when c.Text != null:
                var col = new StackPanel();
                try { col.Children.Add(new Border { Height = 120, CornerRadius = new CornerRadius(8), Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c.Text.Trim())) }); } catch { }
                var hex = Ui.Mono(c.Text.Trim().ToUpperInvariant(), 15, FontWeights.SemiBold); hex.Margin = new Thickness(0, 10, 0, 0);
                col.Children.Add(hex);
                body = col;
                break;
            case ClipKind.File:
                var files = new StackPanel();
                foreach (var p in c.FilePaths)
                {
                    var row = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
                    row.Children.Add(Ui.Text(System.IO.Path.GetFileName(p), 12.5, FontWeights.Medium));
                    row.Children.Add(Ui.Text(System.IO.Path.GetDirectoryName(p) ?? "", 10.5, null, "TextTertiary"));
                    files.Children.Add(row);
                }
                body = files;
                break;
            default:
                var text = c.Text ?? "";
                var looksLikeCode = new[] { "{", "}", ";", "=>", "function ", "def ", "const ", "</", "SELECT " }.Count(text.Contains) >= 2;
                var tb = new TextBox
                {
                    Text = text.Length > (compact ? 6000 : 60000) ? text[..(compact ? 6000 : 60000)] : text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
                    Background = Brushes.Transparent, BorderThickness = new Thickness(0), FontSize = 12.5 * ThemeManager.Current.TextScale
                };
                tb.SetResourceReference(Control.ForegroundProperty, "Text");
                tb.SetResourceReference(Control.FontFamilyProperty, looksLikeCode ? "FontMono" : "FontBody");
                tb.SetResourceReference(System.Windows.Controls.Primitives.TextBoxBase.SelectionBrushProperty, "Accent");
                body = tb;
                break;
        }
        body.Margin = new Thickness(14);
        dock.Children.Add(Ui.Scroll(body));
        return dock;
    }

    private static string Stats(ClipItem c)
    {
        switch (c.Kind)
        {
            case ClipKind.Image: return $"{c.ImageWidth}×{c.ImageHeight} px · {Ui.Bytes(c.ImageBytes ?? 0)}";
            case ClipKind.File: return $"{c.FilePaths.Length} file(s)";
            default:
                var t = c.Text ?? "";
                var words = t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
                var lines = t.Split('\n').Length;
                return $"{t.Length} characters · {words} words · {lines} lines · used {c.UseCount}×";
        }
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
            f.Children.Add(Ui.Text(label.ToUpperInvariant(), 9.5, FontWeights.Bold, "TextTertiary"));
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

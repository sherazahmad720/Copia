using System.IO;
using System.Reflection;
using Copia.Clipboard;
using Copia.Core;
using WF = System.Windows.Forms;
using SD = System.Drawing;

namespace Copia.UI;

/// Notification-area icon. Click → your copied items right away (pinned first, 1–9 shortcuts, Shift = plain text),
/// with one compact row of icons at the bottom — the Windows version of the Mac menu-bar list.
public sealed class TrayIcon : IDisposable
{
    private readonly AppServices _s;
    private readonly WF.NotifyIcon _icon;
    private readonly WF.ContextMenuStrip _menu = new() { ShowImageMargin = true, ShowCheckMargin = false };

    public TrayIcon(AppServices s)
    {
        _s = s;
        _icon = new WF.NotifyIcon
        {
            Text = "Copia",
            Icon = LoadIcon(),
            Visible = true,
            ContextMenuStrip = _menu,
        };
        _menu.Opening += (_, e) => { Rebuild(); e.Cancel = false; };
        _menu.Renderer = new WF.ToolStripProfessionalRenderer(new MenuColors());
        _icon.MouseUp += (_, e) =>
        {
            if (e.Button == WF.MouseButtons.Left)
            {
                // NotifyIcon only opens the menu on right-click; open it for left-click too.
                typeof(WF.NotifyIcon).GetMethod("ShowContextMenu", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(_icon, null);
            }
        };
        _icon.DoubleClick += (_, _) => _s.OpenMain();
    }

    private static SD.Icon LoadIcon()
    {
        try { return SD.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? SD.SystemIcons.Application; }
        catch { return SD.SystemIcons.Application; }
    }

    private void Rebuild()
    {
        _s.Paste.RememberForeground();
        _menu.Items.Clear();
        var tc = ThemeManager.Current;
        _menu.BackColor = SD.Color.FromArgb(255, tc.Elevated.R, tc.Elevated.G, tc.Elevated.B);
        _menu.ForeColor = SD.Color.FromArgb(255, tc.Text.R, tc.Text.G, tc.Text.B);
        var st = _s.Settings.Value;
        var all = _s.Clipboard.Ordered();
        var shown = all.Take(Math.Max(5, st.MenuItemCount)).ToList();

        if (shown.Count == 0)
            _menu.Items.Add(new WF.ToolStripMenuItem(_s.Monitor.IsPaused ? "Capturing is paused" : "Nothing copied yet") { Enabled = false });

        var wasPinned = shown.FirstOrDefault()?.IsPinned ?? false;
        for (var i = 0; i < shown.Count; i++)
        {
            var c = shown[i];
            if (wasPinned && !c.IsPinned) _menu.Items.Add(new WF.ToolStripSeparator());
            wasPinned = c.IsPinned;
            var title = c.DisplayTitle.Length > 60 ? c.DisplayTitle[..57] + "…" : c.DisplayTitle;
            var label = (i < 9 ? $"&{i + 1}  " : "     ") + (c.IsPinned ? "📌 " : "") + title.Replace("&", "&&");
            var item = new WF.ToolStripMenuItem(label) { ToolTipText = Tooltip(c), Image = Thumb(c) };
            var clip = c;
            item.MouseUp += (_, e) =>
            {
                var plain = WF.Control.ModifierKeys.HasFlag(WF.Keys.Shift);
                _menu.Close();
                System.Windows.Application.Current.Dispatcher.BeginInvoke(() => _s.PasteItem(clip, plain));
            };
            _menu.Items.Add(item);
        }
        if (all.Count > shown.Count)
            _menu.Items.Add(new WF.ToolStripMenuItem($"{all.Count - shown.Count} more in history…") { Enabled = false });

        _menu.Items.Add(new WF.ToolStripSeparator());
        if (!st.PasteDirectly) { /* nothing */ }
        _menu.Items.Add(new WF.ToolStripControlHost(IconBar()) { AutoSize = false, Size = new SD.Size(330, 38), Margin = WF.Padding.Empty, Padding = WF.Padding.Empty });
    }

    private WF.Control IconBar()
    {
        var bar = new WF.FlowLayoutPanel { Width = 330, Height = 36, Padding = new WF.Padding(8, 3, 4, 3), BackColor = SD.Color.Transparent, WrapContents = false };
        var st = _s.Settings.Value;
        void Add(string glyph, string tip, Action action)
        {
            var b = new WF.Button
            {
                Text = glyph, Width = 34, Height = 28, FlatStyle = WF.FlatStyle.Flat, Font = new SD.Font("Segoe Fluent Icons", 11f),
                Margin = new WF.Padding(1), Cursor = WF.Cursors.Hand, TabStop = false
            };
            if (!SD.FontFamily.Families.Any(f => f.Name == "Segoe Fluent Icons")) b.Font = new SD.Font("Segoe MDL2 Assets", 11f);
            b.ForeColor = _menu.ForeColor;
            b.FlatAppearance.BorderSize = 0;
            new WF.ToolTip().SetToolTip(b, tip);
            b.Click += (_, _) => { _menu.Close(); System.Windows.Application.Current.Dispatcher.BeginInvoke(action); };
            bar.Controls.Add(b);
        }
        Add(Ui.G.Search, $"Search history ({st.WinHotkeyClipboard})", () => _s.Panel.Show(PanelMode.Clipboard));
        Add(Ui.G.Snippet, $"Snippets ({st.WinHotkeySnippets})", () => _s.Panel.Show(PanelMode.Snippets));
        Add(Ui.G.Clock, $"2FA codes ({st.WinHotkeyCodes})", () => _s.Panel.Show(PanelMode.Codes));
        Add(_s.Vault.IsUnlocked ? Ui.G.Unlock : Ui.G.Lock, $"Vault ({st.WinHotkeyVault})", () => _s.Panel.Show(PanelMode.Vault));
        Add(_s.Monitor.IsPaused ? Ui.G.Play : Ui.G.Pause, _s.Monitor.IsPaused ? "Resume capturing" : "Pause capturing",
            () => { if (_s.Monitor.IsPaused) _s.Monitor.Resume(); else _s.Monitor.Pause(null); });
        Add(Ui.G.Delete, "Clear history…", () =>
        {
            if (Dialogs.Confirm(null, "Clear clipboard history?", "Pinned items are kept. This can't be undone.", "Clear"))
                _s.Clipboard.Clear(true);
        });
        Add(Ui.G.Window, "Open Copia", () => _s.OpenMain());
        Add(Ui.G.Settings, "Settings", () => _s.OpenSettings());
        Add(Ui.G.Power, "Quit Copia", () => System.Windows.Application.Current.Shutdown());
        return bar;
    }

    private static string Tooltip(ClipItem c)
    {
        var parts = new List<string>();
        if (c.Text != null && c.Kind != ClipKind.Image) parts.Add(c.Text.Length > 600 ? c.Text[..600] : c.Text);
        parts.Add(string.Join(" · ", new[] { c.SourceAppName, c.CopiedAt.ToLocalTime().ToString("d MMM, HH:mm") }.Where(x => !string.IsNullOrEmpty(x))));
        return string.Join("\n\n", parts);
    }

    private static SD.Image? Thumb(ClipItem c)
    {
        try
        {
            if (c.Kind == ClipKind.Image && c.ImageFile != null)
            {
                var path = File.Exists(ImageStore.ThumbPathOf(c.ImageFile)) ? ImageStore.ThumbPathOf(c.ImageFile) : ImageStore.PathOf(c.ImageFile);
                using var src = SD.Image.FromFile(path);
                var h = 32; var w = Math.Min(64, Math.Max(16, src.Width * h / Math.Max(1, src.Height)));
                return new SD.Bitmap(src, new SD.Size(w, h));
            }
            if (c.Kind == ClipKind.Color && c.Text != null)
            {
                var bmp = new SD.Bitmap(16, 16);
                using var g = SD.Graphics.FromImage(bmp);
                g.Clear(SD.ColorTranslator.FromHtml(c.Text.Trim()));
                return bmp;
            }
        }
        catch { }
        return null;
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
    }

    /// Menu colours that follow the current theme.
    private sealed class MenuColors : WF.ProfessionalColorTable
    {
        private static SD.Color C(System.Windows.Media.Color c) => SD.Color.FromArgb(255, c.R, c.G, c.B);
        private static ThemeSpec T => ThemeManager.Current;
        public override SD.Color ToolStripDropDownBackground => C(T.Elevated);
        public override SD.Color ImageMarginGradientBegin => C(T.Elevated);
        public override SD.Color ImageMarginGradientMiddle => C(T.Elevated);
        public override SD.Color ImageMarginGradientEnd => C(T.Elevated);
        public override SD.Color MenuItemSelected => C(T.SurfaceHover);
        public override SD.Color MenuItemBorder => C(T.Accent);
        public override SD.Color MenuBorder => C(T.IsDark ? T.Surface : T.Border);
        public override SD.Color SeparatorDark => C(T.IsDark ? T.Surface : T.Border);
        public override SD.Color SeparatorLight => C(T.Elevated);
    }
}

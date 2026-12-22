using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace Copia.UI;

/// Copia has one look, Magpie, by day and by night: ink and white, a teal-to-blue feather sheen on what matters,
/// and gold only for treasure (pins, stars, keys, search matches). Same colours as the Mac app.
public sealed class ThemeSpec
{
    public string Id = "day";
    public bool IsDark;
    public Color Background, Sidebar, Surface, SurfaceHover, Elevated, Border, Text, TextSecondary, TextTertiary,
        Accent, AccentText, Selection, Gold, Treasure, Success, Warning, Danger, SheenFrom, SheenTo;
    /// Text, links, images, files.
    public Color[] Kinds = Array.Empty<Color>();

    public const string DisplayFont = "Segoe UI Variable Display, Segoe UI";
    public const string BodyFont = "Segoe UI Variable Text, Segoe UI";
    public const string MonoFont = "Cascadia Mono, Consolas";
    public const double CardRadius = 14, RowRadius = 9, ButtonRadius = 8, PillRadius = 14, RowPadding = 7, RowSpacing = 2;

    public string Label => IsDark ? "Night" : "Day";

    private static Color C(uint hex, byte a = 255) => Color.FromArgb(a, (byte)(hex >> 16), (byte)(hex >> 8), (byte)hex);

    public static readonly ThemeSpec Day = new()
    {
        Id = "day",
        Background = C(0xF7FAFB), Sidebar = C(0xE1EBEE), Surface = C(0xFFFFFF), SurfaceHover = C(0xEAF1F4), Elevated = C(0xFFFFFF), Border = C(0xCEDBE1),
        Text = C(0x10222C), TextSecondary = C(0x3E525C), TextTertiary = C(0x51656F),
        Accent = C(0x0B6478), AccentText = Colors.White, Selection = C(0x0B6478, 31), Gold = C(0xF2B632), Treasure = C(0xB87A00),
        Success = C(0x17724A), Warning = C(0x855800), Danger = C(0xB3262E), SheenFrom = C(0x0D7480), SheenTo = C(0x1C5796),
        Kinds = new[] { C(0x0B6478), C(0x2A62B8), C(0x6450BE), C(0x1F7A5A) },
    };

    public static readonly ThemeSpec Night = new()
    {
        Id = "night", IsDark = true,
        Background = C(0x0F1A22), Sidebar = C(0x182633), Surface = C(0x172631), SurfaceHover = C(0x1F323F), Elevated = C(0x1C2E3A), Border = C(0x2B404D),
        Text = C(0xEAF3F6), TextSecondary = C(0xBACBD3), TextTertiary = C(0x9AAFB9),
        Accent = C(0x62CBDD), AccentText = C(0x06222A), Selection = C(0x62CBDD, 43), Gold = C(0xF6C95C), Treasure = C(0xF6C95C),
        Success = C(0x63D49D), Warning = C(0xF6C95C), Danger = C(0xFF8585), SheenFrom = C(0x6CD8CF), SheenTo = C(0x79B6F5),
        Kinds = new[] { C(0x62CBDD), C(0x85B4F8), C(0xB3A4F5), C(0x6FD3A8) },
    };

    /// Settings from older versions name themes that are gone; they map to the closer of the two.
    public static string Normalize(string? id) => id switch
    {
        "day" or "folio" or "riso" or "daylight" or "sand" => "day",
        "night" or "aurora" or "phosphor" or "graphite" => "night",
        _ => "system",
    };

    public static ThemeSpec Resolve(string? id, bool systemDark) => Normalize(id) switch { "day" => Day, "night" => Night, _ => systemDark ? Night : Day };

    public LinearGradientBrush Sheen()
    {
        var b = new LinearGradientBrush(SheenFrom, SheenTo, new Point(0, 0), new Point(1, 1));
        b.Freeze();
        return b;
    }
}

public static class ThemeManager
{
    public static ThemeSpec Current { get; private set; } = ThemeSpec.Day;
    public static event Action? Changed;
    private static string _id = "system";

    /// Segoe Fluent Icons on Windows 11, Segoe MDL2 Assets on Windows 10.
    public static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    public static bool SystemIsDark
    {
        get
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
            }
            catch { return false; }
        }
    }

    /// `systemChanged` runs after Windows itself switches between light and dark.
    public static void Init(string id, Action systemChanged)
    {
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category != UserPreferenceCategory.General) return;
            Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                if (ThemeSpec.Resolve(_id, SystemIsDark) == Current) return;
                Apply(_id);
                systemChanged();
            });
        };
        Apply(id);
    }

    public static void Apply(string id)
    {
        _id = id;
        var t = ThemeSpec.Resolve(id, SystemIsDark);
        Current = t;
        var r = Application.Current.Resources;
        void Brush(string key, Color c) { var b = new SolidColorBrush(c); b.Freeze(); r[key] = b; }
        // A colour and the soft tile it sits on.
        void Tint(string key, Color c) { Brush(key, c); Brush(key + "Soft", Color.FromArgb((byte)(t.IsDark ? 46 : 31), c.R, c.G, c.B)); }
        Brush("Bg", t.Background); Brush("Sidebar", t.Sidebar); Brush("Surface", t.Surface); Brush("SurfaceHover", t.SurfaceHover);
        Brush("Elevated", t.Elevated); Brush("Border", t.Border); Brush("Text", t.Text); Brush("TextSecondary", t.TextSecondary);
        Brush("TextTertiary", t.TextTertiary); Brush("AccentText", t.AccentText); Brush("Selection", t.Selection); Brush("Gold", t.Gold);
        Brush("Match", Color.FromArgb((byte)(t.IsDark ? 87 : 107), t.Gold.R, t.Gold.G, t.Gold.B));
        Brush("Footer", Color.FromArgb(150, t.Sidebar.R, t.Sidebar.G, t.Sidebar.B));
        Tint("Accent", t.Accent); Tint("Treasure", t.Treasure); Tint("Success", t.Success); Tint("Warning", t.Warning); Tint("Danger", t.Danger);
        for (var i = 0; i < t.Kinds.Length; i++) Tint("Kind" + i, t.Kinds[i]);
        r["Sheen"] = t.Sheen();
        var sky = new LinearGradientBrush(t.Sidebar, t.Background, 90); sky.Freeze();
        r["Sky"] = sky;
        r["FontBody"] = new FontFamily(ThemeSpec.BodyFont);
        r["FontDisplay"] = new FontFamily(ThemeSpec.DisplayFont);
        r["FontMono"] = new FontFamily(ThemeSpec.MonoFont);
        r["FontIcon"] = IconFont;
        r["RadiusCard"] = new CornerRadius(ThemeSpec.CardRadius);
        r["RadiusRow"] = new CornerRadius(ThemeSpec.RowRadius);
        r["RadiusButton"] = new CornerRadius(ThemeSpec.ButtonRadius);
        r["RadiusPill"] = new CornerRadius(ThemeSpec.PillRadius);
        Changed?.Invoke();
    }

    public static string KindKey(Copia.Core.ClipKind k) => k switch
    {
        Copia.Core.ClipKind.Link => "Kind1", Copia.Core.ClipKind.Image => "Kind2", Copia.Core.ClipKind.File => "Kind3", _ => "Kind0"
    };
}

/// Makes a window's title bar dark at night (Windows 10 2004 and later; older versions ignore it).
public static class TitleBar
{
    public static void Follow(Window w)
    {
        void apply()
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(w).Handle;
            if (hwnd == IntPtr.Zero) return;
            var dark = ThemeManager.Current.IsDark ? 1 : 0;
            try { DwmSetWindowAttribute(hwnd, 20 /*DWMWA_USE_IMMERSIVE_DARK_MODE*/, ref dark, sizeof(int)); } catch { }
        }
        w.SourceInitialized += (_, _) => apply();
        ThemeManager.Changed += apply;
        w.Closed += (_, _) => ThemeManager.Changed -= apply;
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}

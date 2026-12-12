using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Copia.UI;

/// The four Copia looks, adapted to Windows fonts (each changes fonts, icon style, shapes, density, art).
///  • Aurora Glass — Segoe UI Variable, rounded 16px cards, glass over the Gemini aurora art
///  • Folio        — Georgia / Cambria serif on warm paper, ruled rows, outline icons
///  • Phosphor     — Cascadia Mono terminal green, dense rows, scanlines, blinking cursor
///  • Riso Pop     — Bahnschrift Condensed caps, yellow sidebar, 2px black borders, hard shadows
public sealed class ThemeSpec
{
    public string Id = "aurora";
    public bool IsDark;
    public Color Background, Sidebar, Surface, SurfaceHover, Elevated, Border, Text, TextSecondary, TextTertiary,
        Accent, AccentText, Selection, Success, Warning, Danger;
    public string DisplayFont = "Segoe UI Variable Display, Segoe UI";
    public string BodyFont = "Segoe UI Variable Text, Segoe UI";
    public string MonoFont = "Cascadia Mono, Consolas";
    public double TextScale = 1;
    public bool DisplayUppercase;
    public string LabelPrefix = "";
    public bool LabelAccent, LabelTag;
    public double CardRadius = 12, RowRadius = 8, ButtonRadius = 8, PillRadius = 999;
    public double BorderWidth = 1;
    public string Shadow = "soft";          // none | soft | hard
    public double RowPadding = 6, RowSpacing = 2;
    public bool RowDividers, RowBordered;
    public bool IconsInCircle, IconsInSquare, FilledIcons;
    public string? BackdropImage;           // aurora | paper | halftone
    public double BackdropOpacity = 1;
    public bool BackdropTiled;
    public bool Scanlines, Glass, SelectionGlow, BlinkingCursor, DropCapPinned, KindTags;

    public string Label => Id switch
    {
        "aurora" => "Aurora Glass", "folio" => "Folio", "phosphor" => "Phosphor", "riso" => "Riso Pop", _ => "Automatic"
    };

    static Color C(uint hex, byte a = 255) => Color.FromArgb(a, (byte)(hex >> 16), (byte)(hex >> 8), (byte)hex);

    public static ThemeSpec Aurora => new()
    {
        Id = "aurora", IsDark = true,
        Background = C(0x0B0E1A), Sidebar = C(0x11152A, 190), Surface = C(0x161B30, 200), SurfaceHover = C(0x1E2440, 220),
        Elevated = C(0x232A4A), Border = C(0xFFFFFF, 31), Text = C(0xF2F4FF), TextSecondary = C(0xA9B0D0), TextTertiary = C(0x7A82A6),
        Accent = C(0x9D8CFF), AccentText = C(0x0B0E1A), Selection = C(0x9D8CFF, 56), Success = C(0x4ADE9B), Warning = C(0xFFC857), Danger = C(0xFF6B81),
        CardRadius = 16, RowRadius = 10, ButtonRadius = 10, BorderWidth = 1, Shadow = "soft", RowPadding = 9, RowSpacing = 4,
        IconsInCircle = true, FilledIcons = true, BackdropImage = "aurora", BackdropOpacity = 0.95, Glass = true, SelectionGlow = true,
    };

    public static ThemeSpec Folio => new()
    {
        Id = "folio", IsDark = false,
        Background = C(0xF6F1E7), Sidebar = C(0xEDE4D3), Surface = C(0xFBF8F1), SurfaceHover = C(0xF1EADC), Elevated = C(0xFFFDF8),
        Border = C(0xDDD2BE), Text = C(0x2A231C), TextSecondary = C(0x65584A), TextTertiary = C(0x8C7E6D),
        Accent = C(0xB23E1C), AccentText = Colors.White, Selection = C(0xB23E1C, 31), Success = C(0x3F6B2E), Warning = C(0x8F5A0B), Danger = C(0xA42C27),
        DisplayFont = "Georgia", BodyFont = "Cambria, Georgia", MonoFont = "Consolas", TextScale = 1.06, LabelAccent = true,
        CardRadius = 6, RowRadius = 4, ButtonRadius = 6, PillRadius = 4, Shadow = "none", RowPadding = 11, RowSpacing = 0, RowDividers = true,
        BackdropImage = "paper", BackdropOpacity = 0.85, BackdropTiled = true, DropCapPinned = true,
    };

    public static ThemeSpec Phosphor => new()
    {
        Id = "phosphor", IsDark = true,
        Background = C(0x0A0C0A), Sidebar = C(0x0E120E), Surface = C(0x121712), SurfaceHover = C(0x172017), Elevated = C(0x1A1F1A),
        Border = C(0x243024), Text = C(0xC8F7C5), TextSecondary = C(0x86B583), TextTertiary = C(0x668F63),
        Accent = C(0x3DFF8A), AccentText = C(0x03140A), Selection = C(0x3DFF8A, 41), Success = C(0x7CFFB2), Warning = C(0xFFB000), Danger = C(0xFF5F56),
        DisplayFont = "Cascadia Mono, Consolas", BodyFont = "Cascadia Mono, Consolas", MonoFont = "Cascadia Mono, Consolas", TextScale = 0.94,
        LabelPrefix = "// ", CardRadius = 4, RowRadius = 2, ButtonRadius = 3, PillRadius = 3, Shadow = "none",
        RowPadding = 4, RowSpacing = 0, RowDividers = true, Scanlines = true, BlinkingCursor = true,
    };

    public static ThemeSpec Riso => new()
    {
        Id = "riso", IsDark = false,
        Background = C(0xFAFAF5), Sidebar = C(0xFFE14D), Surface = C(0xFFFFFF), SurfaceHover = C(0xF0F0EA), Elevated = C(0xFFFFFF),
        Border = C(0x111111), Text = C(0x111111), TextSecondary = C(0x3A3A3A), TextTertiary = C(0x666666),
        Accent = C(0x2B45FF), AccentText = Colors.White, Selection = C(0xFF5CA8, 72), Success = C(0x00804F), Warning = C(0xB35C00), Danger = C(0xD91F26),
        DisplayFont = "Bahnschrift SemiBold Condensed, Arial Black", BodyFont = "Segoe UI, Arial", MonoFont = "Consolas",
        DisplayUppercase = true, LabelTag = true, CardRadius = 0, RowRadius = 0, ButtonRadius = 0, PillRadius = 0, BorderWidth = 2, Shadow = "hard",
        RowPadding = 9, RowSpacing = 8, RowBordered = true, IconsInSquare = true, FilledIcons = true,
        BackdropImage = "halftone", BackdropOpacity = 0.09, BackdropTiled = true, KindTags = true,
    };

    public static ThemeSpec Resolve(string id, bool systemDark) => id switch
    {
        "aurora" => Aurora, "folio" => Folio, "phosphor" => Phosphor, "riso" => Riso,
        _ => systemDark ? Aurora : Folio,
    };
}

public static class ThemeManager
{
    public static ThemeSpec Current { get; private set; } = ThemeSpec.Folio;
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

    public static void Init(string id)
    {
        _id = id;
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category == UserPreferenceCategory.General && _id == "system")
                Application.Current.Dispatcher.BeginInvoke(() => Apply(_id));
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
        Brush("Bg", t.Background); Brush("Sidebar", t.Sidebar); Brush("Surface", t.Surface); Brush("SurfaceHover", t.SurfaceHover);
        Brush("Elevated", t.Elevated); Brush("Border", t.Border); Brush("Text", t.Text); Brush("TextSecondary", t.TextSecondary);
        Brush("TextTertiary", t.TextTertiary); Brush("Accent", t.Accent); Brush("AccentText", t.AccentText); Brush("Selection", t.Selection);
        Brush("Success", t.Success); Brush("Warning", t.Warning); Brush("Danger", t.Danger);
        Brush("AccentSoft", Color.FromArgb((byte)(t.IsDark ? 51 : 33), t.Accent.R, t.Accent.G, t.Accent.B));
        r["FontBody"] = new FontFamily(t.BodyFont);
        r["FontDisplay"] = new FontFamily(t.DisplayFont);
        r["FontMono"] = new FontFamily(t.MonoFont);
        r["FontIcon"] = IconFont;
        r["RadiusCard"] = new CornerRadius(t.CardRadius);
        r["RadiusRow"] = new CornerRadius(t.RowRadius);
        r["RadiusButton"] = new CornerRadius(t.ButtonRadius);
        r["RadiusPill"] = new CornerRadius(Math.Min(t.PillRadius, 14));
        r["BorderThickness"] = new Thickness(t.BorderWidth);
        r["BackdropBrush"] = Backdrop(t);
        Changed?.Invoke();
    }

    /// The window background: colour + Gemini art / paper / halftone / scanlines.
    public static Brush Backdrop(ThemeSpec t)
    {
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(new SolidColorBrush(t.Background), null, new RectangleGeometry(new Rect(0, 0, 1600, 1000))));
        if (t.BackdropImage != null)
        {
            try
            {
                var img = new BitmapImage(new Uri($"pack://application:,,,/Assets/Themes/{t.BackdropImage}.jpg"));
                if (t.BackdropTiled)
                {
                    var tile = new ImageBrush(img) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 340, 340), ViewportUnits = BrushMappingMode.Absolute, Opacity = t.BackdropOpacity };
                    group.Children.Add(new GeometryDrawing(tile, null, new RectangleGeometry(new Rect(0, 0, 1600, 1000))));
                }
                else
                {
                    var d = new ImageDrawing(img, new Rect(0, 0, 1600, 1000));
                    group.Children.Add(new DrawingGroup { Opacity = t.BackdropOpacity, Children = { d } });
                }
            }
            catch { /* art missing → plain colour */ }
        }
        if (t.Scanlines)
        {
            var lines = new DrawingGroup();
            for (var y = 0; y < 1000; y += 3)
                lines.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromArgb(9, t.Accent.R, t.Accent.G, t.Accent.B)), null, new RectangleGeometry(new Rect(0, y, 1600, 1))));
            group.Children.Add(lines);
            var vignette = new RadialGradientBrush(Colors.Transparent, Color.FromArgb(110, 0, 0, 0)) { RadiusX = 0.75, RadiusY = 0.85 };
            group.Children.Add(new GeometryDrawing(vignette, null, new RectangleGeometry(new Rect(0, 0, 1600, 1000))));
        }
        var brush = new DrawingBrush(group) { Stretch = Stretch.UniformToFill };
        brush.Freeze();
        return brush;
    }

    /// Riso Pop flat colour tags per clipboard kind.
    public static Color KindColor(Copia.Core.ClipKind k) => k switch
    {
        Copia.Core.ClipKind.Text => Color.FromRgb(0x2B, 0x45, 0xFF),
        Copia.Core.ClipKind.Link => Color.FromRgb(0xFF, 0x5C, 0xA8),
        Copia.Core.ClipKind.Image => Color.FromRgb(0xFF, 0xE1, 0x4D),
        Copia.Core.ClipKind.File => Color.FromRgb(0x00, 0xC2, 0x7A),
        _ => Color.FromRgb(0xFF, 0x8A, 0x00),
    };
}

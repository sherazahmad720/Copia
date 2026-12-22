using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Copia.UI;

public enum Pose { Alert, Sleep, Carry, Key, Search, Fly }

/// Copia's magpie. It says at a glance what the app is doing, and is never needed to understand it.
public sealed class Magpie : Grid
{
    private const double Ratio = 576.0 / 408.0;
    private readonly Image _art = new() { Stretch = Stretch.Uniform };
    private readonly Ellipse _lid = new() { Fill = new SolidColorBrush(Color.FromRgb(0x1B, 0x27, 0x45)), Opacity = 0, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private readonly ScaleTransform _breath = new(1, 1);
    private readonly TranslateTransform _hop = new();
    private readonly DispatcherTimer _life = new();
    private readonly Random _random = new();
    private Pose _pose;

    /// `height` is the height of the artwork. The feet stand on its bottom edge.
    public Magpie(Pose pose, double height)
    {
        Height = height; Width = height * Ratio;
        Background = Brushes.Transparent;   // hit-testable
        RenderOptions.SetBitmapScalingMode(_art, BitmapScalingMode.HighQuality);
        _lid.Width = height * 0.066; _lid.Height = height * 0.062;
        Children.Add(_art); Children.Add(_lid);
        RenderTransformOrigin = new Point(0.5, 1);
        RenderTransform = new TransformGroup { Children = { _breath, new TranslateTransform(0, height * 0.025), _hop } };
        _pose = pose;
        Draw();
        MouseLeftButtonDown += (_, _) => Hop();
        _life.Tick += (_, _) => Live();
        IsVisibleChanged += (_, _) => { if (IsVisible && Moves) { Rest(); _life.Start(); } else _life.Stop(); };
    }

    /// Follows "Show animations in Windows".
    private static bool Moves => SystemParameters.ClientAreaAnimation;

    public Pose Pose
    {
        get => _pose;
        set
        {
            var changed = _pose != value;
            _pose = value;
            Draw();
            if (changed) Hop();
        }
    }

    private void Draw()
    {
        _art.Source = Art.Load($"magpie-{_pose.ToString().ToLowerInvariant()}.png");
        // Moonlight on the feathers, so the dark head stands out from the night sky.
        _art.Effect = ThemeManager.Current.IsDark ? new DropShadowEffect { Color = Color.FromRgb(0xBF, 0xE3, 0xF2), Opacity = 0.6, ShadowDepth = 0, BlurRadius = 3 } : null;
        // Where the eye is, so it can blink. Asleep it is already shut.
        var (x, y) = _pose switch { Pose.Key => (0.654, 0.191), Pose.Search => (0.810, 0.580), Pose.Fly => (0.746, 0.577), _ => (0.665, 0.199) };
        _lid.Margin = new Thickness(Width * x - _lid.Width / 2, Height * y - _lid.Height / 2, 0, 0);
    }

    private void Hop()
    {
        if (!Moves || !IsVisible) return;
        var a = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        a.KeyFrames.Add(new EasingDoubleKeyFrame(-Height * 0.09, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(110)), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        a.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(400)), new BounceEase { Bounces = 1, Bounciness = 4, EasingMode = EasingMode.EaseOut }));
        _hop.BeginAnimation(TranslateTransform.YProperty, a);
    }

    private void Rest() => _life.Interval = TimeSpan.FromSeconds(2.4 + _random.NextDouble() * 3);

    /// Short, occasional movements with nothing running in between, so the bird costs no battery.
    private void Live()
    {
        Rest();
        if (_pose == Pose.Sleep)
        {
            _breath.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, 1.025, TimeSpan.FromSeconds(1.3)) { AutoReverse = true, FillBehavior = FillBehavior.Stop, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
            return;
        }
        var blink = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(130), FillBehavior = FillBehavior.Stop };
        blink.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        _lid.BeginAnimation(OpacityProperty, blink);
        if (_random.Next(6) == 0) Hop();
    }
}

/// The painted scenery behind the magpie. Everything here is decoration: if a picture is missing, the app just looks plainer.
public static class Art
{
    private static readonly Dictionary<string, BitmapImage?> Cache = new();

    public static BitmapImage? Load(string file)
    {
        if (Cache.TryGetValue(file, out var hit)) return hit;
        BitmapImage? img = null;
        try { img = new BitmapImage(new Uri("pack://application:,,,/Assets/Themes/" + file)); img.Freeze(); } catch { img = null; }
        return Cache[file] = img;
    }

    private static LinearGradientBrush Fade(double top, double full)
    {
        var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        b.GradientStops.Add(new GradientStop(Color.FromScRgb((float)top, 0, 0, 0), 0));
        b.GradientStops.Add(new GradientStop(Colors.Black, full));
        b.Freeze();
        return b;
    }

    /// Hills under a sun or moon. Fades into the sky colour at the top.
    public static FrameworkElement Hills(ThemeSpec t, double width) => new Image
    {
        Source = Load(t.IsDark ? "hills-night.jpg" : "hills-day.jpg"), Width = width, Height = width * 716 / 640, Stretch = Stretch.Fill,
        OpacityMask = Fade(0, 0.1), IsHitTestVisible = false
    };

    /// The wide landscape, cropped to whatever space it gets, always keeping the ground.
    public static FrameworkElement Landscape(double height, bool faded = false)
    {
        var img = Load(ThemeManager.Current.IsDark ? "scene-night.jpg" : "scene-day.jpg");
        return new Border
        {
            Height = height, IsHitTestVisible = false, OpacityMask = faded ? Fade(0, 0.4) : null,
            Background = img == null ? null : new ImageBrush(img) { Stretch = Stretch.UniformToFill, AlignmentY = AlignmentY.Bottom }
        };
    }

    /// The sun, or at night the moon.
    public static FrameworkElement SkyLight(double size)
    {
        var gold = ThemeManager.Current.Gold;
        var glow = new RadialGradientBrush();
        glow.GradientStops.Add(new GradientStop(gold, 0));
        glow.GradientStops.Add(new GradientStop(gold, 0.25));
        glow.GradientStops.Add(new GradientStop(Color.FromArgb(80, gold.R, gold.G, gold.B), 0.27));
        glow.GradientStops.Add(new GradientStop(Color.FromArgb(0, gold.R, gold.G, gold.B), 1));
        glow.Freeze();
        return new Ellipse { Width = size * 4, Height = size * 4, Fill = glow, IsHitTestVisible = false };
    }
}

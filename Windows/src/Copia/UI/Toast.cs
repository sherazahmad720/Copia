using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Copia.UI;

/// Small non-activating HUD near the bottom of the screen ("Copied", "Vault locked", …).
public static class Toast
{
    private static Window? _window;
    private static DispatcherTimer? _timer;

    public static void Show(string message, string glyph = Ui.G.Check, double seconds = 1.6)
    {
        var app = Application.Current;
        if (app == null) return;
        if (!app.Dispatcher.CheckAccess()) { app.Dispatcher.BeginInvoke(() => Show(message, glyph, seconds)); return; }

        var w = _window ??= Create();
        FrameworkElement icon;
        if (PoseFor(glyph) is { } pose)
        {
            // The magpie brings good news. Problems keep a plain warning sign.
            var bird = new Magpie(pose, 40) { Margin = new Thickness(-8, -10, pose == Pose.Fly ? 4 : -4, -10) };
            bird.Loaded += (_, _) => { if (SystemParameters.ClientAreaAnimation) bird.BeginAnimation(FrameworkElement.MarginProperty, new ThicknessAnimation(new Thickness(-24, -4, bird.Margin.Right + 16, -16), bird.Margin, TimeSpan.FromMilliseconds(320)) { EasingFunction = new BackEase { Amplitude = 0.4, EasingMode = EasingMode.EaseOut } }); };
            icon = bird;
        }
        else { icon = Ui.Glyph(glyph, 15, glyph == Ui.G.Warn ? "Warning" : "Accent"); icon.Margin = new Thickness(0, 0, 10, 0); }
        var label = Ui.Text(message, 13, FontWeights.Medium);
        label.MaxWidth = 420; label.TextWrapping = TextWrapping.Wrap; label.VerticalAlignment = VerticalAlignment.Center;
        var card = Ui.Card(Ui.Row(icon, label), 12, elevated: true);
        card.Margin = new Thickness(16);
        w.Content = card;
        w.UpdateLayout();
        w.SizeToContent = SizeToContent.WidthAndHeight;
        var area = SystemParameters.WorkArea;
        w.Left = area.Left + (area.Width - w.ActualWidth) / 2;
        w.Top = area.Bottom - 120;
        w.Opacity = 0;
        w.Show();
        w.Left = area.Left + (area.Width - w.ActualWidth) / 2;
        w.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(140)));

        _timer?.Stop();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        _timer.Tick += (_, _) =>
        {
            _timer!.Stop();
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(220));
            fade.Completed += (_, _) => w.Hide();
            w.BeginAnimation(UIElement.OpacityProperty, fade);
        };
        _timer.Start();
    }

    private static Pose? PoseFor(string glyph) => glyph switch
    {
        Ui.G.Check or Ui.G.Copy or Ui.G.Text or Ui.G.Wand or Ui.G.User => Pose.Fly,
        Ui.G.Key or Ui.G.Unlock or Ui.G.Hello or Ui.G.Clock => Pose.Key,
        Ui.G.Lock => Pose.Sleep,
        _ => null
    };

    private static Window Create()
    {
        var w = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = System.Windows.Media.Brushes.Transparent,
            Topmost = true, ShowInTaskbar = false, ShowActivated = false, ResizeMode = ResizeMode.NoResize, Focusable = false,
            IsHitTestVisible = false, SizeToContent = SizeToContent.WidthAndHeight
        };
        w.SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(w).Handle;
            var ex = GetWindowLong(hwnd, -20);
            SetWindowLong(hwnd, -20, ex | 0x08000000 /*NOACTIVATE*/ | 0x00000080 /*TOOLWINDOW*/ | 0x00000020 /*TRANSPARENT*/);
        };
        return w;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
}

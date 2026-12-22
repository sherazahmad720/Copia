using System.Windows;
using System.Windows.Controls;

namespace Copia.UI;

/// Themed modal dialogs.
public static class Dialogs
{
    public static Window Sheet(Window? owner, string title, double width, double height)
    {
        var w = new Window
        {
            Title = title, Width = width, Height = height, Owner = owner?.IsVisible == true ? owner : null, ShowInTaskbar = owner == null,
            WindowStartupLocation = owner?.IsVisible == true ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            ResizeMode = ResizeMode.CanResizeWithGrip
        };
        w.SetResourceReference(Window.BackgroundProperty, "Bg");
        TitleBar.Follow(w);
        w.SetResourceReference(Window.ForegroundProperty, "Text");
        return w;
    }

    /// Returns the index of the clicked button, or -1 if closed.
    public static int Choose(Window? owner, string title, string message, string[] buttons)
    {
        var w = Sheet(owner, title, 460, 230);
        w.SizeToContent = SizeToContent.Height;
        w.ResizeMode = ResizeMode.NoResize;
        var result = -1;
        var col = new StackPanel { Margin = new Thickness(22) };
        col.Children.Add(Ui.Display(title, 17));
        var msg = Ui.Text(message, 12.5, null, "TextSecondary", wrap: true); msg.Margin = new Thickness(0, 8, 0, 18);
        col.Children.Add(msg);
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        for (var i = buttons.Length - 1; i >= 0; i--)
        {
            var idx = i;
            var b = Ui.Button(buttons[i], () => { result = idx; w.Close(); }, i == 0 ? Ui.Kind.Primary : Ui.Kind.Secondary);
            b.Margin = new Thickness(8, 0, 0, 0);
            row.Children.Add(b);
        }
        col.Children.Add(row);
        w.Content = col;
        w.ShowDialog();
        return result;
    }

    public static bool Confirm(Window? owner, string title, string message, string action) =>
        Choose(owner, title, message, new[] { action, "Cancel" }) == 0;

    public static void Info(Window? owner, string title, string message) => Choose(owner, title, message, new[] { "OK" });

    /// Asks for the master password (used before risky exports).
    public static string? AskPassword(Window? owner, string title, string message)
    {
        var w = Sheet(owner, title, 420, 230);
        w.SizeToContent = SizeToContent.Height; w.ResizeMode = ResizeMode.NoResize;
        string? result = null;
        var (field, get, _) = Ui.Field("Master password", "", secret: true);
        var col = new StackPanel { Margin = new Thickness(22) };
        col.Children.Add(Ui.Display(title, 17));
        var msg = Ui.Text(message, 12.5, null, "TextSecondary", wrap: true); msg.Margin = new Thickness(0, 8, 0, 12);
        col.Children.Add(msg);
        col.Children.Add(field);
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        row.Children.Add(Ui.Button("Cancel", () => w.Close()));
        var ok = Ui.Button("Continue", () => { result = get(); w.Close(); }, Ui.Kind.Primary); ok.Margin = new Thickness(8, 0, 0, 0);
        row.Children.Add(ok);
        col.Children.Add(row);
        w.Content = col;
        w.ShowDialog();
        return string.IsNullOrEmpty(result) ? null : result;
    }

    public static string? OpenFile(string filter, string? initialDir = null, bool multi = false) =>
        OpenFiles(filter, initialDir, false)?.FirstOrDefault();

    public static string[]? OpenFiles(string filter, string? initialDir = null, bool multi = true)
    {
        var d = new Microsoft.Win32.OpenFileDialog { Filter = filter, Multiselect = multi };
        if (initialDir != null && System.IO.Directory.Exists(initialDir)) d.InitialDirectory = initialDir;
        return d.ShowDialog() == true ? d.FileNames : null;
    }

    public static string? SaveFile(string filter, string fileName)
    {
        var d = new Microsoft.Win32.SaveFileDialog { Filter = filter, FileName = fileName };
        return d.ShowDialog() == true ? d.FileName : null;
    }

    public static string? PickFolder(string? initial = null)
    {
        var d = new Microsoft.Win32.OpenFolderDialog();
        if (initial != null && System.IO.Directory.Exists(initial)) d.InitialDirectory = initial;
        return d.ShowDialog() == true ? d.FolderName : null;
    }
}

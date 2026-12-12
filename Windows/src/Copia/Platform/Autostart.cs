using Microsoft.Win32;

namespace Copia.Platform;

/// "Launch at login" via HKCU\Software\Microsoft\Windows\CurrentVersion\Run.
public static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Copia";

    private static string ExePath =>
        Environment.ProcessPath ?? System.IO.Path.Combine(AppContext.BaseDirectory, "Copia.exe");

    private static string Command => $"\"{ExePath}\" --background";

    public static bool IsEnabled
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey, false);
                return key?.GetValue(ValueName) is string v && v.Length > 0;
            }
            catch { return false; }
        }
    }

    public static void Set(bool on)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey, true);
            if (key == null) return;
            if (on) key.SetValue(ValueName, Command, RegistryValueKind.String);
            else if (key.GetValue(ValueName) != null) key.DeleteValue(ValueName, false);
        }
        catch (Exception e) { System.Diagnostics.Debug.WriteLine($"Copia autostart: {e}"); }
    }
}

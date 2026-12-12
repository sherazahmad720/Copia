using System.IO;

namespace Copia.Core;

/// Everything Copia writes lives in %APPDATA%\Copia — same file names and formats as the Mac app,
/// so backups and the vault move between Mac and Windows.
public static class AppPaths
{
    public const string HostName = "com.copia.bridge";
    public const string ChromeExtensionId = "fbhjoniipjepphnhacejoggpinopeclc";
    public const string AppName = "Copia";

    private static string? _root;

    public static string Root
    {
        get
        {
            if (_root != null) return _root;
            var overrideDir = Environment.GetEnvironmentVariable("COPIA_DATA_DIR");
            _root = !string.IsNullOrWhiteSpace(overrideDir)
                ? overrideDir
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppName);
            Directory.CreateDirectory(_root);
            return _root;
        }
    }

    public static string Images { get { var p = Path.Combine(Root, "Images"); Directory.CreateDirectory(p); return p; } }
    public static string ClipboardFile => Path.Combine(Root, "clipboard.json");
    public static string SnippetsFile => Path.Combine(Root, "snippets.json");
    public static string VaultFile => Path.Combine(Root, "vault.json");
    public static string SettingsFile => Path.Combine(Root, "settings-windows.json");
    public static string QuickUnlockFile => Path.Combine(Root, "quickunlock.bin");

    /// Per-user named pipe the copia-bridge.exe helper connects to.
    public static string PipeName => $"copia-bridge-{Environment.UserName}";

    public static string DefaultBackupFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Copia Backups");

    public static string ExeDirectory => AppContext.BaseDirectory;
    public static string BridgeExe => Path.Combine(ExeDirectory, "copia-bridge.exe");
    public static string BundledExtensionFolder => Path.Combine(ExeDirectory, "ChromeExtension");
    public static string ExportedExtensionFolder => Path.Combine(Root, "ChromeExtension");

    public static long DirectorySize(string path)
    {
        try { return new DirectoryInfo(path).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length); }
        catch { return 0; }
    }
}

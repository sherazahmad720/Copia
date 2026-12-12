using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using Copia.Core;
using Microsoft.Win32;

namespace Copia.Bridge;

/// Registers the native-messaging host (copia-bridge.exe) with every installed Chromium browser:
/// one manifest in %APPDATA%\Copia plus an HKCU registry key per browser pointing at it.
/// Idempotent; re-run at every launch so a moved install keeps working.
public static class NativeHostInstaller
{
    public sealed record Browser(string Name, string RegistryKey, string ProbeDir);

    private static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    private static string Key(string vendorPath) => $@"Software\{vendorPath}\NativeMessagingHosts\{AppPaths.HostName}";

    public static IReadOnlyList<Browser> Browsers { get; } = new List<Browser>
    {
        new("Google Chrome", Key(@"Google\Chrome"), Path.Combine(Local, @"Google\Chrome\User Data")),
        new("Microsoft Edge", Key(@"Microsoft\Edge"), Path.Combine(Local, @"Microsoft\Edge\User Data")),
        new("Brave", Key(@"BraveSoftware\Brave-Browser"), Path.Combine(Local, @"BraveSoftware\Brave-Browser\User Data")),
        new("Chromium", Key("Chromium"), Path.Combine(Local, @"Chromium\User Data")),
        new("Vivaldi", Key("Vivaldi"), Path.Combine(Local, @"Vivaldi\User Data")),
    };

    public static string ManifestPath => Path.Combine(AppPaths.Root, AppPaths.HostName + ".json");

    /// Writes the manifest and registers it for each installed browser. Returns the browsers that were connected.
    public static List<string> InstallAll()
    {
        var done = new List<string>();
        try
        {
            var manifest = new JsonObject
            {
                ["name"] = AppPaths.HostName,
                ["description"] = "Copia — local password vault bridge",
                ["path"] = AppPaths.BridgeExe,
                ["type"] = "stdio",
                ["allowed_origins"] = new JsonArray(JsonValue.Create($"chrome-extension://{AppPaths.ChromeExtensionId}/")),
            };
            var json = manifest.ToJsonString(new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            });
            Json.WriteBytes(ManifestPath, System.Text.Encoding.UTF8.GetBytes(json));
        }
        catch (Exception e)
        {
            System.Diagnostics.Debug.WriteLine($"Copia: writing native host manifest failed: {e.Message}");
            return done;
        }

        foreach (var b in Browsers)
        {
            if (!IsInstalled(b)) continue;
            try
            {
                using var key = Registry.CurrentUser.CreateSubKey(b.RegistryKey, true);
                key?.SetValue("", ManifestPath, RegistryValueKind.String);
                if (key != null) done.Add(b.Name);
            }
            catch (Exception e) { System.Diagnostics.Debug.WriteLine($"Copia: registering {b.Name} failed: {e.Message}"); }
        }
        return done;
    }

    public static void UninstallAll()
    {
        foreach (var b in Browsers)
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(b.RegistryKey, false); } catch { }
        }
        try { if (File.Exists(ManifestPath)) File.Delete(ManifestPath); } catch { }
    }

    /// Copies the bundled extension to %APPDATA%\Copia\ChromeExtension (a stable path for "Load unpacked").
    public static string? ExportExtension()
    {
        var src = AppPaths.BundledExtensionFolder;
        var dst = AppPaths.ExportedExtensionFolder;
        if (!Directory.Exists(src)) return null;
        try
        {
            if (Directory.Exists(dst)) Directory.Delete(dst, true);
            CopyDirectory(src, dst);
            return dst;
        }
        catch (Exception e)
        {
            System.Diagnostics.Debug.WriteLine($"Copia: exporting extension failed: {e.Message}");
            return null;
        }
    }

    private static void CopyDirectory(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (var file in Directory.GetFiles(src))
            File.Copy(file, Path.Combine(dst, Path.GetFileName(file)), true);
        foreach (var dir in Directory.GetDirectories(src))
            CopyDirectory(dir, Path.Combine(dst, Path.GetFileName(dir)));
    }

    /// The browser's registry entry points at an existing manifest.
    public static bool IsConnected(Browser b)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(b.RegistryKey, false);
            return key?.GetValue("") is string path && File.Exists(path);
        }
        catch { return false; }
    }

    public static bool IsInstalled(Browser b) => Directory.Exists(b.ProbeDir);
}

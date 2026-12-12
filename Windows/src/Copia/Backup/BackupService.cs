using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Threading;
using Copia.Clipboard;
using Copia.Core;
using Copia.Snippets;
using Copia.Vault;

namespace Copia.Backup;

/// Decrypted vault export for moving to another password manager (same shape as the Mac app's).
public sealed class PlainVaultExport
{
    public string Format { get; set; } = "copia-vault-plain";
    public int Version { get; set; } = 1;
    public DateTime ExportedAt { get; set; } = DateTime.UtcNow;
    public string Warning { get; set; } = "This file contains unencrypted passwords. Delete it after use.";
    public List<VaultItem> Items { get; set; } = new();
}

public sealed class RestoreOptions
{
    public bool Clipboard { get; set; } = true;
    public bool Snippets { get; set; } = true;
    public bool Settings { get; set; } = false;
    public bool Vault { get; set; } = true;
    public bool Replace { get; set; } = false;
    public string VaultPassword { get; set; } = "";
}

/// Plain-JSON backups. Combined = one file; separate = one file per section in a dated folder.
/// The vault section is always the encrypted vault file — backups never contain plaintext secrets
/// unless the user explicitly exports a decrypted copy.
public sealed class BackupService(SettingsStore settings, ClipboardStore clipboard, SnippetStore snippets, VaultStore vault)
{
    private const string FilePrefix = "copia-backup-";
    private DispatcherTimer? _timer;
    private DispatcherTimer? _startup;

    public string? LastError { get; private set; }
    public bool IsRunning { get; private set; }

    private static readonly JsonDocumentOptions DocOptions = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    // ───────── Schedule ─────────

    public void StartSchedule()
    {
        _timer?.Stop();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromHours(1) };
        _timer.Tick += (_, _) => RunIfDue();
        _timer.Start();
        _startup?.Stop();
        _startup = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        _startup.Tick += (_, _) => { _startup?.Stop(); RunIfDue(); };
        _startup.Start();
    }

    public void RunIfDue()
    {
        var s = settings.Value;
        if (!s.AutoBackupEnabled) return;
        var interval = s.BackupFrequency == BackupFrequency.Daily ? TimeSpan.FromDays(1) : TimeSpan.FromDays(7);
        if (s.LastBackupAt is DateTime last && DateTime.UtcNow - last.ToUniversalTime() < interval) return;
        try { RunBackup(); }
        catch (Exception e) { Debug.WriteLine($"Copia scheduled backup failed: {e.Message}"); }
    }

    private CopiaBackup Snapshot(bool includeImages)
    {
        clipboard.Flush(); snippets.Flush(); settings.Flush();
        var b = new CopiaBackup
        {
            AppVersion = typeof(BackupService).Assembly.GetName().Version?.ToString(3),
            Settings = settings.Value.Clone(),
            Clipboard = clipboard.Items.Where(i => !i.IsSensitive).ToList(),
            Snippets = snippets.Snippets.ToList(),
            Vault = vault.CurrentFile,
        };
        if (includeImages)
        {
            var images = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var item in b.Clipboard)
            {
                if (item.ImageFile is string name && ImageStore.Data(name) is byte[] data) images[name] = Convert.ToBase64String(data);
            }
            b.Images = images;
        }
        return b;
    }

    /// Writes a backup into the configured folder (or `folderOverride`) and prunes old ones. Returns the written path
    /// (the JSON file in combined mode, the dated folder in separate mode).
    public string RunBackup(string? folderOverride = null, BackupMode? modeOverride = null)
    {
        IsRunning = true;
        try
        {
            var s = settings.Value;
            var folder = folderOverride ?? s.BackupFolder;
            var mode = modeOverride ?? s.BackupMode;
            var keep = Math.Max(1, s.BackupKeepCount);
            var stamp = DateTime.Now.ToString("yyyy-MM-dd_HHmm", CultureInfo.InvariantCulture);
            string path;
            try
            {
                Directory.CreateDirectory(folder);
                var full = Snapshot(s.IncludeImagesInBackup);
                if (mode == BackupMode.Combined)
                {
                    path = Path.Combine(folder, $"{FilePrefix}{stamp}.json");
                    Json.Write(path, full, pretty: true);
                }
                else
                {
                    path = Path.Combine(folder, $"{FilePrefix}{stamp}");
                    Directory.CreateDirectory(path);
                    Json.Write(Path.Combine(path, "clipboard.json"),
                        new CopiaBackup { AppVersion = full.AppVersion, Clipboard = full.Clipboard, Images = full.Images }, pretty: true);
                    Json.Write(Path.Combine(path, "snippets.json"),
                        new CopiaBackup { AppVersion = full.AppVersion, Snippets = full.Snippets }, pretty: true);
                    Json.Write(Path.Combine(path, "settings.json"),
                        new CopiaBackup { AppVersion = full.AppVersion, Settings = full.Settings }, pretty: true);
                    if (full.Vault != null)
                        Json.Write(Path.Combine(path, "vault.json"),
                            new CopiaBackup { AppVersion = full.AppVersion, Vault = full.Vault }, pretty: true);
                }
                if (s.QrBackupEnabled)
                {
                    // QR copy next to the JSON (inside the folder in "separate" mode).
                    var qrPath = mode == BackupMode.Combined
                        ? Path.Combine(folder, $"{FilePrefix}{stamp}-qr.pdf")
                        : Path.Combine(path, "qr-backup.pdf");
                    var payloads = QrBackup.Payloads(full);
                    var created = DateTime.Now.ToString("d MMM yyyy, HH:mm", CultureInfo.CurrentCulture);
                    var note = $"{payloads.Count} codes · created {created} · snippets, settings, pinned clips, vault (encrypted)";
                    QrBackup.WritePdf(payloads, qrPath, note);
                }
                LastError = null;
            }
            catch (Exception e)
            {
                LastError = e.Message;
                throw;
            }
            if (folderOverride == null)
            {
                settings.Update(x => x.LastBackupAt = DateTime.UtcNow);
                Prune(folder, keep);
            }
            return path;
        }
        finally { IsRunning = false; }
    }

    /// Groups the JSON and its QR PDF by timestamp so "keep N" means N backups, not N files.
    private static void Prune(string folder, int keep)
    {
        try
        {
            var names = Directory.EnumerateFileSystemEntries(folder)
                .Select(x => Path.GetFileName(x))
                .Where(n => n.StartsWith(FilePrefix, StringComparison.Ordinal)).ToList();
            static string StampOf(string name)
            {
                var rest = name[FilePrefix.Length..];
                return rest.Length > 15 ? rest[..15] : rest;   // yyyy-MM-dd_HHmm
            }
            var keepStamps = names.Select(StampOf).Distinct(StringComparer.Ordinal)
                .OrderByDescending(x => x, StringComparer.Ordinal).Take(keep).ToHashSet(StringComparer.Ordinal);
            foreach (var name in names.Where(n => !keepStamps.Contains(StampOf(n))))
            {
                var p = Path.Combine(folder, name);
                try
                {
                    if (Directory.Exists(p)) Directory.Delete(p, recursive: true);
                    else File.Delete(p);
                }
                catch (Exception e) { Debug.WriteLine($"Copia prune failed for {p}: {e.Message}"); }
            }
        }
        catch (Exception e) { Debug.WriteLine($"Copia prune failed: {e.Message}"); }
    }

    // ───────── Restore ─────────

    private static byte[] StripBom(byte[] data) =>
        data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF ? data[3..] : data;

    /// Reads a backup file, a single section file from a "separate" backup, or a bare vault.json.
    public CopiaBackup Read(string path)
    {
        var data = StripBom(File.ReadAllBytes(path));
        string? format = null;
        using (var doc = JsonDocument.Parse(data, DocOptions))
        {
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("format", out var f) && f.ValueKind == JsonValueKind.String)
                format = f.GetString();
        }
        if (format == "copia-vault")
            return new CopiaBackup { Vault = Json.Parse<VaultFile>(data) ?? throw new InvalidDataException("The vault file is damaged.") };
        if (format != "copia-backup") throw new InvalidDataException("This file is not a Copia backup.");

        CopiaBackup? b;
        try
        {
            b = Json.Parse<CopiaBackup>(data);
        }
        catch (JsonException)
        {
            // A settings section from another platform/version that doesn't fit — restore everything else.
            if (JsonNode.Parse(data, documentOptions: DocOptions) is not JsonObject obj || !obj.ContainsKey("settings")) throw;
            obj.Remove("settings");
            b = JsonSerializer.Deserialize<CopiaBackup>(obj, Json.Options);
        }
        if (b == null || b.Format != "copia-backup") throw new InvalidDataException("This file is not a Copia backup.");
        return b;
    }

    private static bool IsSafeImageName(string name) =>
        name.Length > 0 && Path.GetFileName(name) == name && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && name != "." && name != "..";

    /// Applies a backup. Vault merge needs the backup's master password and an unlocked vault.
    public async Task<string> RestoreAsync(CopiaBackup b, RestoreOptions o)
    {
        var done = new List<string>();
        if (o.Clipboard && b.Clipboard is List<ClipItem> items)
        {
            var images = new List<(string Name, byte[] Data)>();
            foreach (var (name, b64) in b.Images ?? new Dictionary<string, string>())
            {
                if (!IsSafeImageName(name)) continue;
                try { images.Add((name, Convert.FromBase64String(b64))); } catch (FormatException) { }
            }
            void WriteImages()
            {
                foreach (var (name, data) in images)
                {
                    try { Json.WriteBytes(ImageStore.PathOf(name), data); }
                    catch (Exception e) { Debug.WriteLine($"Copia image restore failed: {e.Message}"); }
                }
            }
            WriteImages();
            var usable = items.Where(i => i.Kind != ClipKind.Image
                || (i.ImageFile is string f && IsSafeImageName(f) && File.Exists(ImageStore.PathOf(f)))).ToList();
            clipboard.Import(usable, o.Replace);
            if (o.Replace) WriteImages();   // replacing deletes the old items' image files, which may share names
            done.Add($"{usable.Count} clipboard items");
        }
        if (o.Snippets && b.Snippets is List<Snippet> sn)
        {
            snippets.Import(sn, o.Replace);
            done.Add($"{sn.Count} snippets");
        }
        if (o.Settings && b.Settings is AppSettings restored)
        {
            var s = restored.Clone();
            s.LastBackupAt = settings.Value.LastBackupAt;
            s.OnboardingDone = true;
            settings.Replace(s);
            done.Add("settings");
        }
        if (o.Vault && b.Vault is VaultFile v)
        {
            if (o.Replace || vault.State == VaultState.Missing)
            {
                vault.ReplaceFile(v);
                done.Add("vault (unlock it with the backup's master password)");
            }
            else
            {
                if (!vault.IsUnlocked) throw new VaultException("Unlock your vault first to merge vault items.");
                var vaultItems = await vault.DecryptExternalAsync(v, o.VaultPassword);
                var n = vault.ImportItems(vaultItems, replace: false);
                done.Add($"{n} vault items");
            }
        }
        return done.Count == 0 ? "Nothing to restore." : "Restored " + string.Join(", ", done) + ".";
    }

    // ───────── Plain vault export ─────────

    public void ExportPlainVault(string path) =>
        Json.Write(path, new PlainVaultExport { Items = vault.Items.ToList() }, pretty: true);

    /// A Copia plain export (JSON) or a password CSV from another manager.
    public List<VaultItem> ImportPlainVault(string path)
    {
        var data = StripBom(File.ReadAllBytes(path));
        try
        {
            using var doc = JsonDocument.Parse(data, DocOptions);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("items", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                var export = Json.Parse<PlainVaultExport>(data);
                if (export != null) return export.Items;
            }
        }
        catch (JsonException) { /* not JSON → try CSV */ }
        string text;
        try { text = new UTF8Encoding(false, true).GetString(data); }
        catch (DecoderFallbackException) { return new List<VaultItem>(); }
        return CsvImporter.ImportLogins(text);
    }
}

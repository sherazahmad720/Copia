using System.Text.Json.Serialization;

namespace Copia.Core;

public enum PanelPosition { Cursor, Center, LastPosition }
public enum SensitiveHandling { Keep, Expire, Skip }
public enum BackupFrequency { Daily, Weekly }
public enum BackupMode { Combined, Separate }
public enum SnippetExpandMode { Instant, Delimiter, Manual }

/// An app excluded from capture / snippets. On Windows `bundleID` holds the process name (e.g. "KeePassXC").
public sealed class AppRef
{
    [JsonPropertyName("bundleID")] public string BundleId { get; set; } = "";
    public string Name { get; set; } = "";
}

/// Global shortcut: Win32 virtual-key + modifier flags (MOD_ALT=1, MOD_CONTROL=2, MOD_SHIFT=4, MOD_WIN=8).
public sealed class HotkeyCombo
{
    public int Key { get; set; }
    public int Modifiers { get; set; }

    public HotkeyCombo() { }
    public HotkeyCombo(int key, int modifiers) { Key = key; Modifiers = modifiers; }

    [JsonIgnore] public bool IsDisabled => Key == 0;

    public static HotkeyCombo Disabled => new(0, 0);
    public const int Alt = 1, Ctrl = 2, Shift = 4, Win = 8;

    public override string ToString()
    {
        if (IsDisabled) return "Not set";
        var parts = new List<string>();
        if ((Modifiers & Ctrl) != 0) parts.Add("Ctrl");
        if ((Modifiers & Alt) != 0) parts.Add("Alt");
        if ((Modifiers & Shift) != 0) parts.Add("Shift");
        if ((Modifiers & Win) != 0) parts.Add("Win");
#if !COPIA_TESTS
        var k = System.Windows.Input.KeyInterop.KeyFromVirtualKey(Key);
        parts.Add(k switch
        {
            >= System.Windows.Input.Key.D0 and <= System.Windows.Input.Key.D9 => ((int)(k - System.Windows.Input.Key.D0)).ToString(),
            System.Windows.Input.Key.OemComma => ",",
            System.Windows.Input.Key.OemPeriod => ".",
            System.Windows.Input.Key.Space => "Space",
            _ => k.ToString()
        });
#else
        parts.Add(Key.ToString());
#endif
        return string.Join("+", parts);
    }

    public HotkeyCombo Copy() => new(Key, Modifiers);
    public bool SameAs(HotkeyCombo o) => Key == o.Key && Modifiers == o.Modifiers;
}

/// Windows settings. Field names match the Mac app where the meaning is shared, so a Mac backup's
/// settings section partly applies here (hotkeys are platform-specific and use their own keys).
public sealed class AppSettings
{
    // General
    public string Theme { get; set; } = "system";               // system | aurora | folio | phosphor | riso
    public PanelPosition PanelPosition { get; set; } = PanelPosition.Cursor;
    public HotkeyCombo WinHotkeyClipboard { get; set; } = new(0x56, HotkeyCombo.Ctrl | HotkeyCombo.Alt);  // Ctrl+Alt+V
    public HotkeyCombo WinHotkeySnippets { get; set; } = new(0x53, HotkeyCombo.Ctrl | HotkeyCombo.Alt);   // Ctrl+Alt+S
    public HotkeyCombo WinHotkeyVault { get; set; } = new(0x50, HotkeyCombo.Ctrl | HotkeyCombo.Alt);      // Ctrl+Alt+P
    public HotkeyCombo WinHotkeyCodes { get; set; } = new(0x4F, HotkeyCombo.Ctrl | HotkeyCombo.Alt);      // Ctrl+Alt+O
    public bool OnboardingDone { get; set; }
    public double[]? LastPanelOrigin { get; set; }
    public bool LaunchAtLogin { get; set; } = true;

    // Clipboard
    public int HistoryLimit { get; set; } = 200;
    public int MenuItemCount { get; set; } = 20;
    public bool CaptureImages { get; set; } = true;
    public int MaxImageMB { get; set; } = 10;
    public bool CaptureRichText { get; set; } = true;
    public bool CaptureFiles { get; set; } = true;
    public bool PasteDirectly { get; set; } = true;
    public bool PinnedOnTop { get; set; } = true;
    public bool ShowPreviewPane { get; set; } = true;
    public bool ClearUnpinnedOnQuit { get; set; }
    public SensitiveHandling SensitiveHandling { get; set; } = SensitiveHandling.Expire;
    public int SensitiveExpirySeconds { get; set; } = 300;
    public List<AppRef> IgnoredApps { get; set; } = new()
    {
        new() { BundleId = "KeePassXC", Name = "KeePassXC" },
        new() { BundleId = "KeePass", Name = "KeePass" },
        new() { BundleId = "1Password", Name = "1Password" },
        new() { BundleId = "Bitwarden", Name = "Bitwarden" },
    };

    // Snippets
    public bool SnippetsEnabled { get; set; } = true;
    public string SnippetTrigger { get; set; } = "///";
    public bool AcceptWithTab { get; set; } = true;
    public bool AcceptWithReturn { get; set; } = true;
    public SnippetExpandMode SnippetExpandMode { get; set; } = SnippetExpandMode.Delimiter;
    public List<AppRef> SnippetDisabledApps { get; set; } = new();

    // Vault
    public int AutoLockMinutes { get; set; } = 15;
    public bool LockOnSleep { get; set; } = true;
    [JsonPropertyName("touchIDEnabled")] public bool QuickUnlockEnabled { get; set; }   // Windows Hello
    public bool RequirePasswordOnLaunch { get; set; }
    public bool KeepVaultUnlocked { get; set; }
    public bool QuickUnlockOffered { get; set; }
    public int ClipboardClearSeconds { get; set; } = 30;
    public GeneratorOptions Generator { get; set; } = new();

    // Browser
    public bool BrowserIntegrationEnabled { get; set; } = true;

    // Backup
    public bool AutoBackupEnabled { get; set; } = true;
    public BackupFrequency BackupFrequency { get; set; } = BackupFrequency.Daily;
    public string? BackupFolderPath { get; set; }
    public int BackupKeepCount { get; set; } = 10;
    public BackupMode BackupMode { get; set; } = BackupMode.Combined;
    public bool IncludeImagesInBackup { get; set; }
    public bool QrBackupEnabled { get; set; } = true;
    public DateTime? LastBackupAt { get; set; }

    [JsonIgnore]
    public string BackupFolder => string.IsNullOrWhiteSpace(BackupFolderPath) ? AppPaths.DefaultBackupFolder : BackupFolderPath!;

    public static readonly int[] HistoryPresets = { 20, 50, 100, 200, 500, 1000, 2000 };

    public AppSettings Clone() => Json.Parse<AppSettings>(Json.Bytes(this))!;
}

#if !COPIA_TESTS
/// Holds settings, saves them (debounced) and announces every change with (old, new).
public sealed class SettingsStore
{
    public AppSettings Value { get; private set; }
    public event Action<AppSettings, AppSettings>? Changed;
    private readonly DebouncedSaver _saver;

    public SettingsStore()
    {
        AppSettings? loaded = null;
        try { loaded = Json.Read<AppSettings>(AppPaths.SettingsFile); } catch { /* corrupt → defaults */ }
        Value = loaded ?? new AppSettings();
        _saver = new DebouncedSaver(Save);
    }

    /// Apply a change: `settings.Update(s => s.HistoryLimit = 500)`.
    public void Update(Action<AppSettings> change)
    {
        var old = Value.Clone();
        change(Value);
        _saver.Schedule();
        Changed?.Invoke(old, Value);
    }

    public void Replace(AppSettings next)
    {
        var old = Value;
        Value = next;
        _saver.Schedule();
        Changed?.Invoke(old, Value);
    }

    public void Save() => Json.Write(AppPaths.SettingsFile, Value, pretty: true);
    public void Flush() => _saver.Flush();
}
#endif

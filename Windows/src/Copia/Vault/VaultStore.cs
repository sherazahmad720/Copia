using System.Runtime.InteropServices;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Threading;
using Copia.Core;
using Microsoft.Win32;

namespace Copia.Vault;

public enum VaultState { Missing, Locked, Unlocked }

public sealed class VaultException(string message) : Exception(message);

public sealed class VaultHealth
{
    public List<VaultItem> Weak = new(), Reused = new(), Old = new();
    public int Total => Weak.Concat(Reused).Concat(Old).Select(i => i.Id).Distinct().Count();
}

/// The encrypted password vault (same vault.json format as the Mac app). All public members are meant to be
/// called on the WPF UI thread; KDF work runs on the thread pool and awaits resume on the caller's context.
/// Items returned by <see cref="Items"/> / <see cref="Item"/> are the live instances — Clone() before editing,
/// then pass the copy to <see cref="Upsert"/> (which stores its own copy).
public sealed class VaultStore
{
    private const string WrongPassword = "Wrong master password.";
    private const string Corrupt = "The vault file is damaged.";

    private static readonly byte[] PayloadAad = Encoding.UTF8.GetBytes("copia-vault-payload-v1");
    private static readonly byte[] WrapAad = Encoding.UTF8.GetBytes("copia-vault-key-v1");
    private static readonly byte[] SnippetAad = Encoding.UTF8.GetBytes("copia-snippet-v1");
    private static readonly byte[] QuickUnlockEntropy = Encoding.UTF8.GetBytes("copia-quick-unlock");

    private readonly SettingsStore _settings;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _timer;
    private List<VaultItem> _items = new();
    private byte[]? _key;
    private VaultFile? _file;
    private DateTime _lastActivity = DateTime.UtcNow;

    public VaultState State { get; private set; } = VaultState.Missing;
    public bool IsUnlocked => State == VaultState.Unlocked;
    public bool IsWorking { get; private set; }
    public int Revision { get; private set; }
    public IReadOnlyList<VaultItem> Items => _items;

    /// Quick unlock is only offered after one master-password unlock per app launch (when required by settings).
    public bool PasswordUnlockedThisSession { get; private set; }

    /// Raised after any state or item change.
    public event Action? Changed;
    /// true = the vault just locked, false = it just unlocked.
    public event Action<bool>? LockChanged;

    public VaultStore(SettingsStore settings)
    {
        _settings = settings;
        _dispatcher = Dispatcher.CurrentDispatcher;
        LoadFile();
        _timer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = TimeSpan.FromSeconds(20) };
        _timer.Tick += (_, _) => CheckAutoLock();
        _timer.Start();
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
    }

    // ───────── System events (raised on a SystemEvents thread → marshal to the UI dispatcher) ─────────

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionLock) _dispatcher.InvokeAsync(LockForSleep);
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend) _dispatcher.InvokeAsync(LockForSleep);
    }

    private void LockForSleep()
    {
        var s = _settings.Value;
        if (s.LockOnSleep && !s.KeepVaultUnlocked) Lock();
    }

    /// Locks after N minutes with no keyboard or mouse input at all — not N minutes without using the vault,
    /// so it never locks while you're working.
    private void CheckAutoLock()
    {
        if (State != VaultState.Unlocked || _settings.Value.KeepVaultUnlocked) return;
        var minutes = _settings.Value.AutoLockMinutes;
        if (minutes <= 0) return;
        if (SystemIdle() > TimeSpan.FromMinutes(minutes)) Lock();
    }

    [StructLayout(LayoutKind.Sequential)] private struct LastInputInfo { public uint CbSize; public uint DwTime; }
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInputInfo info);

    private TimeSpan SystemIdle()
    {
        var info = new LastInputInfo { CbSize = (uint)Marshal.SizeOf<LastInputInfo>() };
        return GetLastInputInfo(ref info)
            ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.DwTime))
            : DateTime.UtcNow - _lastActivity;
    }

    // ───────── Quick restart (updates / reinstalls) ─────────

    private static string ResumeFile => Path.Combine(AppPaths.Root, "resume.txt");

    /// Called when Copia exits: if the vault is open, it may reopen without asking if Copia is back within 2 minutes.
    public void RememberForQuickRestart()
    {
        var s = _settings.Value;
        try
        {
            if (State == VaultState.Unlocked && !s.RequirePasswordOnLaunch && (s.QuickUnlockEnabled || s.KeepVaultUnlocked))
                File.WriteAllText(ResumeFile, DateTime.UtcNow.AddMinutes(2).Ticks.ToString());
            else File.Delete(ResumeFile);
        }
        catch { }
    }

    /// At launch: reopen silently after a quick restart (see RememberForQuickRestart).
    public void ResumeAfterQuickRestart()
    {
        long until = 0;
        try { if (File.Exists(ResumeFile)) { long.TryParse(File.ReadAllText(ResumeFile), out until); File.Delete(ResumeFile); } } catch { }
        if (until <= DateTime.UtcNow.Ticks || State != VaultState.Locked || _settings.Value.RequirePasswordOnLaunch) return;
        var vk = ReadQuickAccessKey();
        if (vk == null) return;
        try { OpenWith(vk); PasswordUnlockedThisSession = true; SetUnlocked(); }
        catch (Exception e) { Debug.WriteLine($"Copia: resume key rejected: {e.Message}"); }
    }

    // ───────── File ─────────

    private void LoadFile()
    {
        VaultFile? f = null;
        try { f = Json.Read<VaultFile>(AppPaths.VaultFile); }
        catch (Exception e) { Debug.WriteLine($"Copia vault read failed: {e.Message}"); }
        _file = f;
        State = f != null ? VaultState.Locked : VaultState.Missing;
    }

    public VaultFile? CurrentFile => _file;

    private void Persist()
    {
        if (_file == null || _key == null) return;
        var json = Json.Bytes(_items);
        _file.Payload = Convert.ToBase64String(VaultCrypto.Seal(json, _key, PayloadAad));
        _file.UpdatedAt = DateTime.UtcNow;
        Json.Write(AppPaths.VaultFile, _file, pretty: true);
    }

    private void Commit()
    {
        Revision++;
        Touch();
        try { Persist(); }
        catch (Exception e) { Debug.WriteLine($"Copia: could not save vault: {e}"); }
        Changed?.Invoke();
    }

    private void SetWorking(bool on)
    {
        if (IsWorking == on) return;
        IsWorking = on;
        Changed?.Invoke();
    }

    private static byte[]? FromBase64(string s)
    {
        try { return Convert.FromBase64String(s); }
        catch (FormatException) { return null; }
    }

    // ───────── Create / unlock / lock ─────────

    public async Task CreateAsync(string password)
    {
        SetWorking(true);
        try
        {
            var salt = VaultCrypto.RandomBytes(16);
            var iterations = VaultCrypto.DefaultIterations;
            var kek = await Task.Run(() => VaultCrypto.DeriveKey(password, salt, iterations));
            var vk = VaultCrypto.RandomBytes(VaultCrypto.KeySize);
            var wrapped = VaultCrypto.Seal(vk, kek, WrapAad);
            CryptographicOperations.ZeroMemory(kek);
            _file = new VaultFile
            {
                Kdf = new KdfParams { Iterations = iterations, Salt = Convert.ToBase64String(salt) },
                WrappedKey = Convert.ToBase64String(wrapped),
                Payload = "",
                UpdatedAt = DateTime.UtcNow,
            };
            _key = vk;
            _items = new List<VaultItem>();
            Persist();
            PasswordUnlockedThisSession = true;
            SetUnlocked();
        }
        finally { SetWorking(false); }
    }

    public async Task UnlockAsync(string password)
    {
        var file = _file ?? throw new VaultException(Corrupt);
        SetWorking(true);
        try
        {
            var vk = await UnwrapKeyAsync(file, password);
            OpenWith(vk);
            PasswordUnlockedThisSession = true;
            var s = _settings.Value;
            if (s.QuickUnlockEnabled || s.KeepVaultUnlocked) StoreKeyForQuickAccess();
            SetUnlocked();
        }
        finally { SetWorking(false); }
    }

    /// Windows Hello is set up and usable on this PC.
    public static async Task<bool> IsQuickUnlockAvailableAsync()
    {
        try
        {
            var availability = await global::Windows.Security.Credentials.UI.UserConsentVerifier.CheckAvailabilityAsync();
            return availability == global::Windows.Security.Credentials.UI.UserConsentVerifierAvailability.Available;
        }
        catch (Exception e)
        {
            Debug.WriteLine($"Copia: Windows Hello check failed: {e.Message}");
            return false;
        }
    }

    public bool CanQuickUnlock
    {
        get
        {
            var s = _settings.Value;
            return s.QuickUnlockEnabled && File.Exists(AppPaths.QuickUnlockFile)
                && (!s.RequirePasswordOnLaunch || PasswordUnlockedThisSession);
        }
    }

    /// Windows Hello prompt, then the DPAPI-protected key file.
    public async Task<bool> QuickUnlockAsync()
    {
        if (!CanQuickUnlock || _file == null) return false;
        try
        {
            var result = await global::Windows.Security.Credentials.UI.UserConsentVerifier.RequestVerificationAsync("Unlock your Copia vault");
            if (result != global::Windows.Security.Credentials.UI.UserConsentVerificationResult.Verified) return false;
        }
        catch (Exception e)
        {
            Debug.WriteLine($"Copia: Windows Hello failed: {e.Message}");
            return false;
        }
        var vk = ReadQuickAccessKey();
        if (vk == null) return false;
        try
        {
            OpenWith(vk);
            SetUnlocked();
            return true;
        }
        catch (Exception e)
        {
            Debug.WriteLine($"Copia: quick unlock key rejected: {e.Message}");
            return false;
        }
    }

    /// "Keep vault unlocked": open silently from the DPAPI key file at launch, never auto-lock.
    public bool AutoUnlockIfKept()
    {
        if (!_settings.Value.KeepVaultUnlocked || State != VaultState.Locked) return false;
        var vk = ReadQuickAccessKey();
        if (vk == null) return false;
        try
        {
            OpenWith(vk);
            PasswordUnlockedThisSession = true;
            SetUnlocked();
            return true;
        }
        catch (Exception e)
        {
            Debug.WriteLine($"Copia: kept-unlocked key rejected: {e.Message}");
            return false;
        }
    }

    /// Stores the vault key (DPAPI, current user) so Quick Unlock / Keep-unlocked work. Needs an unlocked vault.
    public bool StoreKeyForQuickAccess()
    {
        if (_key == null) return false;
        try
        {
            var blob = ProtectedData.Protect(_key, QuickUnlockEntropy, DataProtectionScope.CurrentUser);
            Json.WriteBytes(AppPaths.QuickUnlockFile, blob);
            return true;
        }
        catch (Exception e)
        {
            Debug.WriteLine($"Copia: could not store quick-unlock key: {e.Message}");
            return false;
        }
    }

    public void ForgetQuickAccessKey()
    {
        try { if (File.Exists(AppPaths.QuickUnlockFile)) File.Delete(AppPaths.QuickUnlockFile); }
        catch (Exception e) { Debug.WriteLine($"Copia: could not delete quick-unlock key: {e.Message}"); }
    }

    private static byte[]? ReadQuickAccessKey()
    {
        try
        {
            if (!File.Exists(AppPaths.QuickUnlockFile)) return null;
            var blob = File.ReadAllBytes(AppPaths.QuickUnlockFile);
            var key = ProtectedData.Unprotect(blob, QuickUnlockEntropy, DataProtectionScope.CurrentUser);
            return key.Length == VaultCrypto.KeySize ? key : null;
        }
        catch (Exception e)
        {
            Debug.WriteLine($"Copia: could not read quick-unlock key: {e.Message}");
            return null;
        }
    }

    private static Task<byte[]> UnwrapKeyAsync(VaultFile file, string password)
    {
        var kdf = file.Kdf ?? throw new VaultException(Corrupt);
        var salt = FromBase64(kdf.Salt ?? "");
        var wrapped = FromBase64(file.WrappedKey ?? "");
        if (salt == null || salt.Length == 0 || wrapped == null) throw new VaultException(Corrupt);
        var iterations = kdf.Iterations;
        if (iterations <= 0) throw new VaultException(Corrupt);
        return Task.Run(() =>
        {
            var kek = VaultCrypto.DeriveKey(password, salt, iterations);
            try { return VaultCrypto.Open(wrapped, kek, WrapAad); }
            catch (CryptographicException) { throw new VaultException(WrongPassword); }
            finally { CryptographicOperations.ZeroMemory(kek); }
        });
    }

    private static List<VaultItem> DecryptItems(VaultFile file, byte[] vk, string authFailureMessage)
    {
        if (string.IsNullOrEmpty(file.Payload)) return new List<VaultItem>();
        var blob = FromBase64(file.Payload) ?? throw new VaultException(Corrupt);
        byte[] plain;
        try { plain = VaultCrypto.Open(blob, vk, PayloadAad); }
        catch (CryptographicException) { throw new VaultException(authFailureMessage); }
        try { return Json.Parse<List<VaultItem>>(plain) ?? new List<VaultItem>(); }
        catch (JsonException) { throw new VaultException(Corrupt); }
    }

    private void OpenWith(byte[] vk)
    {
        var file = _file ?? throw new VaultException(Corrupt);
        _items = DecryptItems(file, vk, WrongPassword);
        _key = vk;
    }

    private void SetUnlocked()
    {
        State = VaultState.Unlocked;
        Touch();
        Revision++;
        LockChanged?.Invoke(false);
        Changed?.Invoke();
    }

    public void Lock()
    {
        if (State != VaultState.Unlocked) return;
        if (_key != null) CryptographicOperations.ZeroMemory(_key);
        _key = null;
        _items = new List<VaultItem>();
        State = VaultState.Locked;
        Revision++;
        LockChanged?.Invoke(true);
        Changed?.Invoke();
    }

    public void Touch() => _lastActivity = DateTime.UtcNow;

    /// Verifies the master password without changing state (for sensitive actions like plain export).
    public async Task<bool> VerifyAsync(string password)
    {
        if (_file == null) return false;
        try
        {
            var vk = await UnwrapKeyAsync(_file, password);
            CryptographicOperations.ZeroMemory(vk);
            return true;
        }
        catch (Exception) { return false; }
    }

    /// Re-wraps the vault key with a new master password (the data is never re-keyed).
    public async Task ChangePasswordAsync(string current, string next)
    {
        var file = _file;
        if (file == null || _key == null) throw new VaultException(Corrupt);
        // Own copy: Lock() zeroes _key, and an auto-lock may fire while the KDF runs.
        var key = (byte[])_key.Clone();
        SetWorking(true);
        try
        {
            var check = await UnwrapKeyAsync(file, current);
            CryptographicOperations.ZeroMemory(check);
            var salt = VaultCrypto.RandomBytes(16);
            var iterations = VaultCrypto.DefaultIterations;
            var kek = await Task.Run(() => VaultCrypto.DeriveKey(next, salt, iterations));
            var wrapped = VaultCrypto.Seal(key, kek, WrapAad);
            CryptographicOperations.ZeroMemory(kek);
            if (!IsUnlocked || _key == null || !ReferenceEquals(file, _file))
                throw new VaultException("The vault was locked while changing the password. Unlock it and try again.");
            file.Kdf = new KdfParams { Iterations = iterations, Salt = Convert.ToBase64String(salt) };
            file.WrappedKey = Convert.ToBase64String(wrapped);
            _file = file;
            Persist();
            Changed?.Invoke();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            SetWorking(false);
        }
    }

    // ───────── Items ─────────

    public VaultItem? Item(Guid id) => _items.FirstOrDefault(i => i.Id == id);

    public void Upsert(VaultItem item)
    {
        if (!IsUnlocked) return;
        var i = item.Clone();
        var now = DateTime.UtcNow;
        i.UpdatedAt = now;
        var idx = _items.FindIndex(x => x.Id == i.Id);
        if (idx >= 0)
        {
            var old = _items[idx];
            if (old.Password != i.Password && old.Password.Length > 0)
            {
                i.PasswordHistory.Insert(0, new PasswordHistoryEntry { Password = old.Password, ChangedAt = now });
                if (i.PasswordHistory.Count > 10) i.PasswordHistory.RemoveRange(10, i.PasswordHistory.Count - 10);
                i.PasswordChangedAt = now;
            }
            _items[idx] = i;
        }
        else
        {
            if (i.Password.Length > 0) i.PasswordChangedAt = now;
            _items.Insert(0, i);
        }
        Commit();
    }

    public void Delete(Guid id)
    {
        if (!IsUnlocked) return;
        _items.RemoveAll(i => i.Id == id);
        Commit();
    }

    public void ToggleFavorite(Guid id)
    {
        var item = Item(id);
        if (item == null) return;
        item.Favorite = !item.Favorite;
        Commit();
    }

    public void MarkUsed(Guid id)
    {
        var item = Item(id);
        if (item == null) return;
        item.LastUsedAt = DateTime.UtcNow;
        Commit();
    }

    // ───────── Tags ─────────

    /// All tags with how many items use each, most used first.
    public List<(string Tag, int Count)> TagCounts
    {
        get
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var item in _items)
                foreach (var t in item.Tags.Distinct(StringComparer.Ordinal))
                    counts[t] = counts.TryGetValue(t, out var c) ? c + 1 : 1;
            var list = counts.Select(kv => (Tag: kv.Key, Count: kv.Value)).ToList();
            list.Sort((a, b) => a.Count != b.Count ? b.Count.CompareTo(a.Count)
                : string.Compare(a.Tag, b.Tag, StringComparison.CurrentCultureIgnoreCase));
            return list;
        }
    }

    public static string NormalizeTag(string t)
    {
        t ??= "";
        static bool Trim(char c) => c == '#' || c == ',' || char.IsWhiteSpace(c);
        int start = 0, end = t.Length;
        while (start < end && Trim(t[start])) start++;
        while (end > start && Trim(t[end - 1])) end--;
        return t[start..end].ToLowerInvariant();
    }

    public void AddTag(string tag, IEnumerable<Guid> ids)
    {
        var t = NormalizeTag(tag);
        if (t.Length == 0) return;
        bool changed = false;
        foreach (var id in ids)
        {
            var item = Item(id);
            if (item != null && !item.Tags.Contains(t)) { item.Tags.Add(t); changed = true; }
        }
        if (changed) Commit();
    }

    public void RemoveTag(string tag, IEnumerable<Guid> ids)
    {
        bool changed = false;
        foreach (var id in ids)
        {
            var item = Item(id);
            if (item != null && item.Tags.Contains(tag)) { item.Tags.RemoveAll(x => x == tag); changed = true; }
        }
        if (changed) Commit();
    }

    public void RenameTag(string old, string next)
    {
        var n = NormalizeTag(next);
        if (n.Length == 0 || n == old) return;
        foreach (var item in _items.Where(i => i.Tags.Contains(old)))
            item.Tags = item.Tags.Select(x => x == old ? n : x).Distinct(StringComparer.Ordinal).ToList();
        Commit();
    }

    public void DeleteTag(string tag)
    {
        foreach (var item in _items) item.Tags.RemoveAll(x => x == tag);
        Commit();
    }

    // ───────── Matching ─────────

    private static string Letters(string s) => new(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    private static string SiteName(string host)
    {
        var site = DomainMatcher.RegistrableDomain(host);
        var first = site.Split('.', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        return first.ToLowerInvariant();
    }

    private static List<VaultItem> SortByScore(List<(VaultItem Item, int Score)> scored) =>
        scored.OrderByDescending(x => x.Score)
            .ThenByDescending(x => x.Item.LastUsedAt ?? DateTime.MinValue)
            .Select(x => x.Item).ToList();

    /// Logins for this exact site (same host, or saved for the whole domain), best match first.
    public List<VaultItem> LoginsFor(string pageUrl) => ScoredLogins(pageUrl, DomainMatcher.IsSameSite);

    /// Logins saved for *other* subdomains of the same domain — shown only on request.
    public List<VaultItem> OtherSiteLoginsFor(string pageUrl) => ScoredLogins(pageUrl, s => s == 1);

    private List<VaultItem> ScoredLogins(string pageUrl, Func<int, bool> keep)
    {
        var scored = new List<(VaultItem, int)>();
        foreach (var item in _items.Where(i => i.Kind == VaultItemKind.Login))
        {
            var best = item.Urls.Count == 0 ? 0 : item.Urls.Max(u => DomainMatcher.MatchScore(u, pageUrl));
            if (best > 0 && keep(best)) scored.Add((item, best));
        }
        return SortByScore(scored);
    }

    /// 2FA items for a web page: by saved website first, then by issuer name
    /// (e.g. an imported "Google" code matches accounts.google.com).
    public List<VaultItem> CodesFor(string pageUrl)
    {
        var host = DomainMatcher.Host(pageUrl);
        if (host == null) return new List<VaultItem>();
        var siteName = SiteName(host);
        var scored = new List<(VaultItem, int)>();
        foreach (var item in _items.Where(i => i.HasTotp))
        {
            var score = item.Urls.Count == 0 ? 0 : item.Urls.Max(u => DomainMatcher.MatchScore(u, pageUrl));
            if (score == 0 && siteName.Length >= 3)
            {
                var t = Letters(item.Title);
                if (t == siteName || t.StartsWith(siteName, StringComparison.Ordinal)
                    || (t.Length >= 4 && siteName.StartsWith(t, StringComparison.Ordinal))) score = 1;
            }
            if (score > 0) scored.Add((item, score));
        }
        // Codes saved for this exact site win; issuer-name / sibling-subdomain guesses only when there are none.
        if (scored.Any(x => DomainMatcher.IsSameSite(x.Item2))) scored.RemoveAll(x => !DomainMatcher.IsSameSite(x.Item2));
        return SortByScore(scored);
    }

    /// Separate 2FA entries that probably belong to a login — best guess first.
    /// Signals: same website, same account e-mail, issuer name matching the site or title.
    public List<(VaultItem Item, bool Suggested)> OtpCandidates(VaultItem login)
    {
        var siteNames = login.Urls.Select(DomainMatcher.Host).Where(h => h != null)
            .Select(h => SiteName(h!)).Where(s => s.Length >= 3).ToList();
        var titleWords = System.Text.RegularExpressions.Regex.Split(login.Title.ToLowerInvariant(), @"[^\p{L}\p{N}]+")
            .Where(w => w.Length >= 3).ToList();
        var scored = new List<(VaultItem Item, int Score)>();
        foreach (var item in _items.Where(i => i.Id != login.Id && i.HasTotp && i.Kind == VaultItemKind.Otp))
        {
            int score = 0;
            // Same arithmetic as the Mac app (including the per-URL × 3).
            foreach (var u in login.Urls)
            {
                var m = item.Urls.Count == 0 ? 0 : item.Urls.Max(x => DomainMatcher.MatchScore(x, u));
                if (DomainMatcher.IsSameSite(m)) score = Math.Max(score, 6);   // same site only, not sibling subdomains
            }
            var t = Letters(item.Title);
            if (siteNames.Any(s => t == s || t.StartsWith(s, StringComparison.Ordinal) || (t.Length >= 4 && s.StartsWith(t, StringComparison.Ordinal))))
                score += 4;
            if (titleWords.Any(w => t.Contains(w, StringComparison.Ordinal))) score += 2;
            if (login.Username.Length > 0 && string.Equals(item.Username, login.Username, StringComparison.OrdinalIgnoreCase)) score += 3;
            scored.Add((item, score));
        }
        scored.Sort((a, b) => a.Score != b.Score ? b.Score.CompareTo(a.Score)
            : string.Compare(a.Item.Title, b.Item.Title, StringComparison.CurrentCultureIgnoreCase));
        return scored.Select(x => (x.Item, x.Score >= 3)).ToList();
    }

    /// Moves a separate 2FA entry onto a login (so browser fill includes the code).
    public void Link(Guid otpId, Guid loginId, bool removeSeparate)
    {
        var otp = Item(otpId);
        var original = Item(loginId);
        if (otp == null || original == null) return;
        var login = original.Clone();
        login.TotpSecret = otp.TotpSecret;
        Upsert(login);
        if (removeSeparate) Delete(otpId);
    }

    /// Adds or updates a login captured in the browser. Returns true when something changed.
    public bool SaveLogin(string url, string username, string password, string? title)
    {
        if (!IsUnlocked || string.IsNullOrEmpty(password)) return false;
        username ??= "";
        var existing = LoginsFor(url).FirstOrDefault(i => i.Username == username);
        if (existing != null)
        {
            if (existing.Password == password) return false;
            var copy = existing.Clone();
            copy.Password = password;
            Upsert(copy);
            return true;
        }
        var host = DomainMatcher.Host(url) ?? url;
        var item = new VaultItem
        {
            Kind = VaultItemKind.Login,
            Title = !string.IsNullOrEmpty(title) ? title : host,
            Username = username,
            Password = password,
        };
        item.Urls = Uri.TryCreate(url, UriKind.Absolute, out var u) && !string.IsNullOrEmpty(u.Scheme) && !string.IsNullOrEmpty(u.Host)
            ? new List<string> { $"{u.Scheme}://{u.Host}" }
            : new List<string> { url };
        Upsert(item);
        return true;
    }

    public int ImportItems(IEnumerable<VaultItem> items, bool replace)
    {
        if (!IsUnlocked) return 0;
        var incoming = items.ToList();
        if (replace)
        {
            _items = incoming;
            Commit();
            return incoming.Count;
        }
        int added = 0;
        foreach (var item in incoming)
        {
            var idx = _items.FindIndex(x => x.Id == item.Id);
            if (idx >= 0)
            {
                if (item.UpdatedAt > _items[idx].UpdatedAt) { _items[idx] = item; added++; }
                continue;
            }
            bool dup = _items.Any(x => x.Kind == item.Kind && x.Title == item.Title && x.Username == item.Username && x.Password == item.Password);
            if (!dup) { _items.Add(item); added++; }
        }
        Commit();
        return added;
    }

    /// Adds 2FA accounts (e.g. from a Google Authenticator export) as "2FA Code" items.
    /// Skips HOTP and secrets that already exist in the vault. Returns how many were added.
    public int ImportOtp(IEnumerable<OtpAccount> accounts)
    {
        if (!IsUnlocked) return 0;
        var existing = new HashSet<string>(StringComparer.Ordinal);
        foreach (var i in _items)
            if (TotpConfig.Parse(i.TotpSecret)?.Secret is byte[] s) existing.Add(Convert.ToBase64String(s));
        int added = 0;
        foreach (var a in accounts)
        {
            if (a.IsHotp || existing.Contains(Convert.ToBase64String(a.Secret))) continue;
            _items.Add(new VaultItem
            {
                Kind = VaultItemKind.Otp,
                Title = a.Issuer.Length == 0 ? a.Name : a.Issuer,
                Username = a.Name,
                TotpSecret = OtpMigration.OtpauthUri(a),
                Tags = new List<string> { "2fa" },
            });
            added++;
        }
        if (added > 0) Commit();
        return added;
    }

    /// Opens another vault file (from a backup) with its own master password.
    public async Task<List<VaultItem>> DecryptExternalAsync(VaultFile file, string password)
    {
        var vk = await UnwrapKeyAsync(file, password);
        try { return DecryptItems(file, vk, Corrupt); }
        finally { CryptographicOperations.ZeroMemory(vk); }
    }

    /// Replaces the vault on disk with a backup copy (it keeps the backup's master password).
    public void ReplaceFile(VaultFile file)
    {
        Lock();
        ForgetQuickAccessKey();
        Json.Write(AppPaths.VaultFile, file, pretty: true);
        LoadFile();
        Revision++;
        Changed?.Invoke();
    }

    // ───────── Protected snippets ─────────

    public string? SealString(string s)
    {
        if (_key == null) return null;
        try { return Convert.ToBase64String(VaultCrypto.Seal(Encoding.UTF8.GetBytes(s), _key, SnippetAad)); }
        catch (CryptographicException) { return null; }
    }

    public string? OpenString(string sealedBase64)
    {
        if (_key == null) return null;
        var blob = FromBase64(sealedBase64 ?? "");
        if (blob == null) return null;
        try { return new UTF8Encoding(false, true).GetString(VaultCrypto.Open(blob, _key, SnippetAad)); }
        catch (Exception e) when (e is CryptographicException or DecoderFallbackException) { return null; }
    }

    // ───────── Health ─────────

    public VaultHealth Health
    {
        get
        {
            var h = new VaultHealth();
            var logins = _items.Where(i => i.Kind == VaultItemKind.Login && i.Password.Length > 0).ToList();
            var counts = logins.GroupBy(i => i.Password, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
            var yearAgo = DateTime.UtcNow.AddDays(-365);
            foreach (var item in logins)
            {
                if (PasswordStrength.Evaluate(item.Password).Score <= 1) h.Weak.Add(item);
                if (counts.TryGetValue(item.Password, out var c) && c > 1) h.Reused.Add(item);
                if ((item.PasswordChangedAt ?? item.CreatedAt) < yearAgo) h.Old.Add(item);
            }
            return h;
        }
    }
}

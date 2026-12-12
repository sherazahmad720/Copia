using System.Reflection;
using System.Text.Json.Nodes;
using Copia.Core;
using Copia.Platform;
using Copia.Vault;

namespace Copia.Bridge;

/// Answers requests from the browser extension (runs on the UI thread). Secrets only leave the app for an
/// explicit fill/copy request on an unlocked vault; listing never includes passwords. Port of BridgeHandler.swift.
public sealed class BridgeHandler
{
    private readonly VaultStore _vault;
    private readonly PasteService _paste;
    private readonly SettingsStore _settings;

    public Action ShowUnlockUI { get; set; } = () => { };

    public BridgeHandler(VaultStore vault, PasteService paste, SettingsStore settings)
    {
        _vault = vault;
        _paste = paste;
        _settings = settings;
    }

    public async Task<JsonObject> Handle(JsonObject msg)
    {
        if (!_settings.Value.BrowserIntegrationEnabled) return Fail("disabled");
        var type = Str(msg, "type") ?? "";
        switch (type)
        {
            case "status":
            case "hello":
                return Status();
            case "unlock":
                if (_vault.State == VaultState.Locked && _vault.CanQuickUnlock)
                {
                    try { await _vault.QuickUnlockAsync(); }
                    catch (Exception e) { System.Diagnostics.Debug.WriteLine($"Copia bridge unlock: {e.Message}"); }
                }
                if (!_vault.IsUnlocked) ShowUnlockUI();
                return Status();
            case "lock":
                _vault.Lock();
                return Status();
            case "generate":
                return new JsonObject { ["ok"] = true, ["password"] = PasswordGenerator.Generate(_settings.Value.Generator) };
        }

        if (!_vault.IsUnlocked) return Fail("locked");
        _vault.Touch();

        switch (type)
        {
            case "list":
            {
                var url = Str(msg, "url") ?? "";
                var host = DomainMatcher.Host(url);
                return new JsonObject
                {
                    ["ok"] = true,
                    ["items"] = JsonList(_vault.LoginsFor(url).Select(Summary)),
                    ["others"] = JsonList(_vault.OtherSiteLoginsFor(url).Select(Summary)),
                    ["site"] = host == null ? "" : DomainMatcher.RegistrableDomain(host),
                };
            }
            case "search":
            {
                var q = (Str(msg, "query") ?? "").Trim();
                var found = _vault.Items.Where(i => i.Kind == VaultItemKind.Login && i.Matches(q)).Take(50);
                return Ok("items", JsonList(found.Select(Summary)));
            }
            case "codes":
            {
                // 2FA codes: for a page (url) or across the vault (query). Includes the live code.
                var q = (Str(msg, "query") ?? "").Trim();
                var url = Str(msg, "url");
                List<VaultItem> list;
                if (q.Length > 0) list = _vault.Items.Where(i => i.HasTotp && i.Matches(q)).Take(30).ToList();
                else if (!string.IsNullOrEmpty(url)) list = _vault.CodesFor(url);
                else list = _vault.Items.Where(i => i.HasTotp).Take(30).ToList();
                return Ok("items", JsonList(list.Select(CodeSummary).Where(x => x != null).Select(x => x!)));
            }
            case "credential":
            {
                var item = Lookup(msg);
                if (item == null) return Fail("not_found");
                _vault.MarkUsed(item.Id);
                var output = new JsonObject { ["ok"] = true, ["username"] = item.Username, ["password"] = item.Password };
                if (item.HasTotp && TotpConfig.Parse(item.TotpSecret) is { } cfg) output["totp"] = cfg.Code();
                return output;
            }
            case "totp":
            {
                var item = Lookup(msg);
                if (item == null || TotpConfig.Parse(item.TotpSecret) is not { } cfg) return Fail("no_totp");
                _vault.MarkUsed(item.Id);
                return new JsonObject { ["ok"] = true, ["code"] = cfg.Code(), ["remaining"] = cfg.SecondsRemaining() };
            }
            case "copy":
            {
                var item = Lookup(msg);
                if (item == null) return Fail("not_found");
                var field = Str(msg, "field") ?? "password";
                var value = field switch
                {
                    "username" => item.Username,
                    "totp" => TotpConfig.Parse(item.TotpSecret)?.Code() ?? "",
                    _ => item.Password,
                };
                if (string.IsNullOrEmpty(value)) return Fail("empty");
                if (field == "username") _paste.WriteText(value);
                else _paste.CopySecret(value, _settings.Value.ClipboardClearSeconds);
                _vault.MarkUsed(item.Id);
                return new JsonObject { ["ok"] = true };
            }
            case "check":
            {
                var url = Str(msg, "url") ?? "";
                var username = Str(msg, "username") ?? "";
                var password = Str(msg, "password") ?? "";
                var existing = _vault.LoginsFor(url).FirstOrDefault(i => i.Username == username);
                var state = existing == null ? "new" : (existing.Password == password ? "same" : "changed");
                return new JsonObject { ["ok"] = true, ["status"] = state };
            }
            case "save":
            {
                var url = Str(msg, "url") ?? "";
                var username = Str(msg, "username") ?? "";
                var password = Str(msg, "password") ?? "";
                var title = Str(msg, "title");
                if (url.Length == 0 || password.Length == 0) return Fail("invalid");
                var changed = _vault.SaveLogin(url, username, password, title);
                if (changed)
                {
                    var host = DomainMatcher.Host(url);
                    Copia.UI.Toast.Show($"Saved login for {(string.IsNullOrEmpty(host) ? url : host)}", Copia.UI.Ui.G.Key);
                }
                return new JsonObject { ["ok"] = true, ["saved"] = changed };
            }
            default:
                return Fail("unknown_type");
        }
    }

    private JsonObject Status()
    {
        var state = _vault.State switch
        {
            VaultState.Missing => "missing",
            VaultState.Locked => "locked",
            _ => "unlocked",
        };
        var v = Assembly.GetEntryAssembly()?.GetName().Version;
        var version = v == null ? "1.0" : (v.Build > 0 ? $"{v.Major}.{v.Minor}.{v.Build}" : $"{v.Major}.{v.Minor}");
        return new JsonObject
        {
            ["ok"] = true,
            ["state"] = state,
            ["version"] = version,
            ["biometrics"] = _vault.CanQuickUnlock,
        };
    }

    private VaultItem? Lookup(JsonObject msg) =>
        Str(msg, "itemId") is string s && Guid.TryParse(s, out var id) ? _vault.Item(id) : null;

    private static JsonObject? CodeSummary(VaultItem item)
    {
        if (TotpConfig.Parse(item.TotpSecret) is not { } cfg) return null;
        return new JsonObject
        {
            ["id"] = item.Id.ToString("D").ToUpperInvariant(),
            ["title"] = item.Title,
            ["username"] = item.Username,
            ["kind"] = item.Kind.ToString().ToLowerInvariant(),
            ["code"] = cfg.Code(),
            ["remaining"] = cfg.SecondsRemaining(),
            ["period"] = cfg.Period,
        };
    }

    private static JsonObject Summary(VaultItem item) => new()
    {
        ["id"] = item.Id.ToString("D").ToUpperInvariant(),
        ["title"] = item.Title,
        ["username"] = item.Username,
        ["url"] = item.Urls.FirstOrDefault() ?? "",
        ["hasTotp"] = item.HasTotp,
        ["favorite"] = item.Favorite,
    };

    private static JsonArray JsonList(IEnumerable<JsonObject> items)
    {
        var arr = new JsonArray();
        foreach (var i in items) arr.Add(i);
        return arr;
    }

    private static JsonObject Ok(string key, JsonNode value) => new() { ["ok"] = true, [key] = value };

    private static JsonObject Fail(string code) => new() { ["ok"] = false, ["error"] = code };

    private static string? Str(JsonObject msg, string key) =>
        msg[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
}

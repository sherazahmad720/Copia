# Copia for Windows

The Windows version of Copia — clipboard history, snippets, a local password vault with an
authenticator, and the same Chrome/Edge extension. Native WPF on .NET 10, 100% local.

**Same data formats as the Mac app.** `clipboard.json`, `snippets.json`, the encrypted `vault.json`
and backups (JSON and QR PDF) are interchangeable — restore a Mac backup on Windows and vice versa,
unlock it with the same master password.

## Install

Download from the repository's **Actions → Windows build** run (artifact) or from **Releases**:

- `Copia-Setup-x.y.z.exe` — per-user installer (no admin rights), starts with Windows
- `Copia-x.y.z-win-x64-portable.zip` — unzip anywhere and run `Copia.exe`

Requires Windows 10 (2004+) or Windows 11, x64. No .NET install needed (self-contained).

## Shortcuts (change in Settings → General)

| Shortcut | |
|---|---|
| `Ctrl+Alt+V` | Clipboard history |
| `Ctrl+Alt+S` | Snippets |
| `Ctrl+Alt+O` | 2FA codes — Enter types the code into your app |
| `Ctrl+Alt+P` | Vault |
| `Enter` / `Shift+Enter` | Paste / paste plain text |
| `Ctrl+1…9` · `Ctrl+P` · `Ctrl+Del` · `Ctrl+K` · `Tab` | Quick paste · pin · delete · actions · switch tab |
| `///keyword` then `Tab` | Expand a snippet anywhere |
| Tray icon | Click for your recent copies, with a compact icon row |

## What's the same as on the Mac

Clipboard history (text, rich text, links, colours, images, files; pins, tags, filters, OCR, transforms,
sensitive-data auto-expiry, ignored apps) · snippets with live suggestions and placeholders · vault with
logins, 2FA codes, notes, cards, tags, password health, generator, Google Authenticator import, Link 2FA
code, QR 2FA backup · Quick Unlock (Windows Hello — fingerprint, face or PIN) or Keep vault unlocked ·
browser extension (fill, save, 2FA) · automatic JSON + QR-PDF backups · the four themes
(Aurora Glass, Folio, Phosphor, Riso Pop) adapted to Windows fonts.

Windows-specific notes: no Accessibility permission is needed. Password managers that mark the clipboard
with `ExcludeClipboardContentFromMonitorProcessing` are never captured. Copia's shortcuts don't clash with
Windows' own `Win+V`.

## Browser extension

Settings → Browser → **Prepare extension**, then in `chrome://extensions` (or `edge://extensions`) turn on
Developer mode → **Load unpacked** → choose the folder that opened. The host is registered for Chrome,
Edge, Brave, Chromium and Vivaldi automatically.

## Build it yourself

```powershell
dotnet publish Windows/src/Copia/Copia.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o publish
dotnet publish Windows/src/Copia.Bridge/Copia.Bridge.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o publish
```

CI: `.github/workflows/windows.yml` builds on every push, including changes to `Windows/` or the
extension, smoke-tests the app, uploads the zip + installer, and publishes a Release for tags `v*`.

## Layout

```
Windows/src/Copia/Core        models, Mac-compatible JSON, settings, paths
Windows/src/Copia/Clipboard   history store, images, sensitive detector, transforms
Windows/src/Copia/Snippets    store, placeholders, keyboard hook engine, suggestion window
Windows/src/Copia/Vault       crypto (AES-GCM + PBKDF2), store, TOTP, generator, OTP migration, QR
Windows/src/Copia/Backup      backups + QR backup PDF
Windows/src/Copia/Platform    clipboard listener, paste (SendInput), hotkeys, autostart
Windows/src/Copia/Bridge      named-pipe server for the extension + native-host registration
Windows/src/Copia/UI          themes, quick panel, main window, tray, settings, sheets
Windows/src/Copia.Bridge      copia-bridge.exe (native-messaging host)
Windows/installer             Inno Setup script
```

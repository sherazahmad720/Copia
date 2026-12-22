<p align="center">
  <img src="assets/icon-512.png" width="104" alt="Copia icon">
</p>

<h1 align="center">Copia</h1>

<p align="center">
  <b>Clipboard history, text snippets, 2FA codes and a password vault in one native app.</b><br>
  For macOS and Windows. No account, no cloud, no network code.
</p>

<p align="center">
  <a href="LICENSE"><img alt="MIT license" src="https://img.shields.io/badge/license-MIT-blue"></a>
  <img alt="macOS 14 or later" src="https://img.shields.io/badge/macOS-14%2B-black">
  <img alt="Windows 10 and 11" src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4">
</p>

<p align="center">
  <img src="docs/media/demo.gif" width="880" alt="Copia searching clipboard history, then showing snippets, 2FA codes, the vault and the night look">
</p>

## Why

A clipboard manager, a text expander, an authenticator and a password manager are four apps for the
same gesture: *press a key, find a thing, put it where you're typing.* Copia does all four, and keeps
everything in files on your own computer.

- **Clipboard:** text, links, images, files and colours. Search, pin and tag them, or pull text out of images with OCR.
- **Snippets:** type `///addr` in any app and it becomes your address.
- **2FA codes:** press a shortcut and Copia types the code for you. Imports from Google Authenticator.
- **Vault:** logins, cards and notes, encrypted with AES-256-GCM. Unlock with Touch ID or Windows Hello.
- **They work together:** turn a vault field into a snippet, and `///github-pw` always types the current password.
- **Browser extension:** fills logins and 2FA codes in Chrome, Edge, Brave and other Chromium browsers.
- **Backups you can read:** plain JSON, plus a printable QR-code PDF. The vault stays encrypted in both.

Native on both platforms: SwiftUI and AppKit on the Mac, WPF on Windows. No Electron.

## Install

Download the latest build from **[Releases](https://github.com/sherazahmad720/Copia/releases/latest)**.

**macOS 14+**: unzip and move `Copia.app` to Applications. The app isn't notarized by Apple yet, so macOS
blocks the first launch. Open **System Settings → Privacy & Security** and click **Open Anyway**. Then allow
**Accessibility** when asked, which Copia needs in order to paste and to expand snippets in other apps.

**Windows 10 / 11**: run `Copia-Setup-x.y.z.exe`, or unzip the portable version. The installer isn't
code-signed yet, so SmartScreen may warn you: choose **More info → Run anyway**.

Would you rather not trust an unsigned download? [Build it yourself](#build-from-source). It's one command on each platform.

**Browser extension**: Copia → Settings → Browser → **Prepare extension**, then in `chrome://extensions`
turn on Developer mode and **Load unpacked**.

## Is it safe?

Copia is young and **has not been independently audited**. [SECURITY.md](SECURITY.md) explains exactly what is
encrypted, what isn't (clipboard history is plain JSON), and what Copia can't protect you from. Please read
it before moving your passwords in.

You don't have to take the "no network" claim on trust either. Search the source for `URLSession` or
`HttpClient`: there are no results.

## Meet the magpie

Magpies collect things and keep them, so Copia has one. It leans in when you search, carries off what you copy,
holds the key when your vault is open and sleeps when it's locked. It follows your system's light or dark
setting, or you can pick day or night, and it keeps still if you've turned animations off.

| Day | Night |
|---|---|
| ![Clipboard history by day](docs/media/main-day-clipboard.png) | ![The vault by night](docs/media/main-night-vault.png) |
| ![Snippets by day](docs/media/main-day-snippets.png) | ![2FA codes by night](docs/media/panel-night-codes.png) |

## Shortcuts

All of these can be changed in Settings.

| | macOS | Windows |
|---|---|---|
| Clipboard history | `⇧⌘V` | `Ctrl+Alt+V` |
| Snippets | `⌃⌥S` | `Ctrl+Alt+S` |
| 2FA codes | `⌃⌥O` | `Ctrl+Alt+O` |
| Vault | `⌃⌥P` | `Ctrl+Alt+P` |
| Paste / paste as plain text | `↩` / `⇧↩` | `Enter` / `Shift+Enter` |
| Paste item 1–9 | `⌘1…9` | `Ctrl+1…9` |
| Pin · actions · next tab | `⌘P` · `⌘K` · `⇥` | `Ctrl+P` · `Ctrl+K` · `Tab` |
| Change the filter | `←` `→` | `←` `→` |
| Delete · undo delete | `⌘⌫` · `⌘Z` | `Ctrl+Del` · `Ctrl+Z` |
| Expand a snippet | `///keyword` | `///keyword` |

<details>
<summary><b>Full feature list</b></summary>

**Clipboard**: text, rich text, links, colours, images and files · history of 10–5,000 items · pin, tag, filter,
search · ignored apps · sensitive data (cards, API keys, private keys) deleted after a set time or never saved ·
transforms (case, JSON, Base64, URL, slug) · on-device OCR.

**Snippets**: your choice of trigger (`///`, `@@@`, `--`) · suggestions at the caret · expand instantly, after a
space, or only with Tab · `{date}` `{time}` `{clipboard}` `{uuid}` `{cursor}` · folders · protected snippets
encrypted with the vault key · snippets linked to a vault field.

**Vault**: logins, notes, cards, custom fields, tags · password and passphrase generator · weak, reused and old
password checks · password history · auto-lock · copied secrets cleared from the clipboard · import from Chrome,
Safari, Firefox, Edge, Bitwarden, 1Password and LastPass.

**2FA**: Google Authenticator import by QR · `otpauth://` links · link a code to a login · QR export.

**Browser extension**: fill, save and update logins · matches the exact subdomain first · fills 2FA codes,
including six-box inputs.

**Backups**: automatic daily or weekly JSON, combined or separate · QR-code PDF · merge or replace on restore ·
a Mac backup opens on Windows and the other way round.

</details>

## Build from source

**macOS**: needs Xcode 16 and `brew install xcodegen`.

```bash
./scripts/build.sh --install
```

**Windows**: needs the .NET 10 SDK. See [Windows/README.md](Windows/README.md) for a full release build.

```powershell
dotnet build Windows/src/Copia/Copia.csproj -c Release
```

Data lives in `~/Library/Application Support/Copia/` on the Mac and `%APPDATA%\Copia\` on Windows.

## Contributing

Issues and pull requests are welcome: see [CONTRIBUTING.md](CONTRIBUTING.md). The most useful reports right now
are **sites where the extension doesn't fill** and **apps where snippets don't expand**.

## License

[MIT](LICENSE). The app icon, the magpie and its landscapes were generated with Google Gemini. Windows builds use
[QRCoder](https://github.com/codebude/QRCoder) (MIT) and [ZXing.Net](https://github.com/micjahn/ZXing.Net) (Apache-2.0).

# Vault / backup port notes (Swift → C#)

The file formats match the Mac app byte for byte where it matters: vault.json (PBKDF2-SHA256 + AES-GCM in
CryptoKit's combined layout, the same AAD strings), backup JSON, `COPIA1|…` QR payloads (raw DEFLATE, the same as
Apple's `.zlib`), Google Authenticator migration protobuf, and otpauth URIs.

These parts could not be ported 1:1:

- **Quick unlock.** On the Mac this is Touch ID plus the Keychain. On Windows it is Windows Hello
  (`UserConsentVerifier`) as the gate, and the vault key is protected with DPAPI (CurrentUser, entropy
  `copia-quick-unlock`) in `%APPDATA%\Copia\quickunlock.bin`. DPAPI does not need Hello to decrypt, so Hello here is
  a user-presence check only, not hardware-bound. `RequestVerificationAsync` in a desktop app can open its dialog
  behind Copia's window. If that turns out to be a problem, switch to `IUserConsentVerifierInterop::RequestVerificationForWindowAsync(hwnd)`.
- **Lock triggers.** The Mac app uses screensDidSleep, willSleep, sessionDidResignActive and screenIsLocked. Windows
  uses `SystemEvents.SessionSwitch` (SessionLock) and `PowerModeChanged` (Suspend). A display turning off without a
  session lock does not lock the vault.
- **Passphrase words.** Windows has no `/usr/share/dict/words`, so an embedded list of about 500 common words
  (about 9 bits per word) is used. The Mac uses about 13 bits per word, so a 5-word passphrase is somewhat weaker
  here.
- **QR rendering and decoding.** QRCoder and ZXing.Net replace CoreImage and Vision. QR images get a 2-module quiet
  zone, and QRCoder's built-in 4-module zone is stripped first. PDF pages are rendered with `Windows.Data.Pdf` at 3x
  and 4.5x of PDF points (`PdfPage.Size` is in DIPs and is converted with 72/96), the same pixel sizes as the Mac.
- **QR backup PDF.** It is written by hand with the same layout (US Letter, 2×3 grid, 200 pt codes) but uses
  Helvetica instead of the system font. Text is ASCII: "·" is written as WinAnsi octal and "→" becomes "->".
- **URL parsing.** `System.Uri` replaces Foundation's `URL`/`URLComponents`, and it is a little more lenient
  (for example, with unencoded characters in an otpauth URI). `Uri.Host` is lower-cased, which only changes how a
  login saved from the browser stores the host's case. `TotpConfig.Parse` reads the query by hand with
  Foundation-compatible percent-decoding.
- **Text transforms.** "Format JSON" sorts keys like the Mac but writes `"key": value` (Foundation writes
  `"key" : value`). Upper and lower case use the invariant culture (Swift's `uppercased()` turns ß into SS; .NET
  does not).
- **Items are reference types.** `VaultStore.Items` and `Item(id)` return live objects. Call `Clone()` before
  editing, then pass the copy to `Upsert` (which stores its own clone, so password history is detected correctly).
- **Reading backups.** If a backup's `settings` section does not deserialize into the Windows `AppSettings` (for
  example, a Mac backup with incompatible field types), `BackupService.Read` drops that section and restores the
  rest. `Read` also requires `"format": "copia-backup"` (or `"copia-vault"`).
- **Restoring images.** Image file names in a backup are checked (file name only, no path parts) before they are
  written.

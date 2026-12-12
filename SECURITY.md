# Security

Copia stores passwords, so please read this before you trust it with yours.

**Copia has not had an independent security audit.** It is a young project. Keep a backup, and
don't make it the only copy of anything you can't afford to lose.

## Reporting a vulnerability

Please don't open a public issue. Use **Security → Report a vulnerability** on this repository
to report it privately.

## What is encrypted

| Data | At rest |
|---|---|
| Vault (logins, 2FA secrets, cards, notes) | AES-256-GCM. A random vault key is wrapped by a key derived from your master password with PBKDF2-SHA256, 600,000 rounds |
| Protected snippets | AES-256-GCM with the vault key |
| Clipboard history, ordinary snippets, settings | **Not encrypted.** Plain JSON, readable by your user account only |

Anything that looks like a card number, API key or private key is removed from clipboard history
after five minutes by default. The detection is pattern-based and can miss things.

## Unlocking

- The vault can always be opened with the master password. There is no recovery if you forget it.
- If you turn on Quick Unlock or "Keep vault unlocked", the vault key is also stored on the device:
  in the login Keychain on macOS, or in a DPAPI-protected file on Windows. The Touch ID / Windows
  Hello prompt is a check made by Copia. The stored key itself is not bound to biometrics.
- With either option on, Copia reopens the vault without asking if it restarts within two minutes
  of quitting. Turn on "Require master password after restart" to prevent that.

## What Copia does not protect against

- **Malware running as you.** A program running under your user account while the vault is unlocked
  can read what you can. In particular, the browser bridge only accepts connections from Copia's own
  helper, but another program running as you could start that helper itself.
- Someone using your computer while the vault is unlocked.
- A malicious browser, or a malicious extension with access to the pages you fill.

## Network

Copia contains no networking code: no accounts, sync, telemetry, crash reports or update checks.
The browser extension talks only to the app on the same computer, through native messaging.
If you point backups at a synced folder such as iCloud Drive, that service uploads them. The vault
stays encrypted inside the backup; clipboard history and ordinary snippets do not.

# Contributing

Bug reports, fixes and ideas are welcome. For anything larger than a small fix, open an issue first
so we can agree on the approach before you spend time on it.

## Principles

1. **Local only.** No networking code, accounts or telemetry.
2. **Simple over complete.** A new feature should need little or no new UI.
3. **Mac and Windows stay compatible.** `vault.json`, `snippets.json`, `clipboard.json` and backups
   must open on both. If you change a format on one side, change the other in the same pull request.

## Build

**macOS** (14+, Xcode 16): `brew install xcodegen`, then `./scripts/build.sh`, or
`xcodegen generate && open Copia.xcodeproj`.

**Windows** (.NET 10 SDK): `dotnet build Windows/src/Copia/Copia.csproj`.

Set `COPIA_DATA_DIR` to an empty folder while developing, so you never test on your real vault.

## Good places to start

- Pattern fixes in the sensitive-data detector (`SensitiveDetector.swift`, `SensitiveDetector.cs`)
- New text transforms (`TextTransforms.swift`, `TextTransforms.cs`)
- Login or verification-code fields the browser extension misses (`ChromeExtension/content.js`)

Never put real passwords, codes or personal clipboard content in an issue or screenshot.
Security problems go through [SECURITY.md](SECURITY.md), not public issues.

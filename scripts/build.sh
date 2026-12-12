#!/usr/bin/env bash
# Build Copia.app (Release), sign it, and optionally install it to /Applications.
#
#   ./scripts/build.sh            # build into ./build/Copia.app
#   ./scripts/build.sh --install  # build, copy to /Applications, and launch
#
# Signing: uses $COPIA_SIGN_IDENTITY if set, otherwise the first "Apple Development"
# identity in your keychain, otherwise ad-hoc ("-"). A real identity keeps the
# Accessibility permission across rebuilds; ad-hoc builds need it re-granted each time.
set -euo pipefail

cd "$(dirname "$0")/.."
ROOT="$(pwd)"
BUILD="$ROOT/build"
DERIVED="$BUILD/DerivedData"
APP="$BUILD/Copia.app"

command -v xcodegen >/dev/null || { echo "xcodegen is required: brew install xcodegen"; exit 1; }

echo "▸ Generating Xcode project"
xcodegen generate --quiet

echo "▸ Building (Release)"
xcodebuild -project Copia.xcodeproj -scheme Copia -configuration Release \
  -derivedDataPath "$DERIVED" \
  -destination 'generic/platform=macOS' ARCHS="arm64 x86_64" ONLY_ACTIVE_ARCH=NO \
  CODE_SIGNING_ALLOWED=NO CODE_SIGNING_REQUIRED=NO \
  -quiet build

rm -rf "$APP"
mkdir -p "$BUILD"
cp -R "$DERIVED/Build/Products/Release/Copia.app" "$APP"

IDENTITY="${COPIA_SIGN_IDENTITY:-}"
if [[ -z "$IDENTITY" ]]; then
  IDENTITY="$(security find-identity -v -p codesigning 2>/dev/null | awk -F'"' '/Apple Development/ {print $2; exit}')"
fi
[[ -z "$IDENTITY" ]] && IDENTITY="-"

echo "▸ Signing with: $IDENTITY"
sign() {
  codesign --force --options runtime --timestamp=none --sign "$IDENTITY" "$@"
}
ENT="$ROOT/App/Copia.entitlements"
if ! sign "$APP/Contents/MacOS/copia-bridge" 2>/dev/null || ! sign --entitlements "$ENT" "$APP" 2>/dev/null; then
  echo "  (signing with $IDENTITY failed — falling back to ad-hoc)"
  IDENTITY="-"
  sign "$APP/Contents/MacOS/copia-bridge"
  sign --entitlements "$ENT" "$APP"
fi
codesign --verify --deep --strict "$APP"
echo "✓ Built $APP"

if [[ "${1:-}" == "--install" ]]; then
  echo "▸ Installing to /Applications"
  osascript -e 'tell application "Copia" to quit' >/dev/null 2>&1 || true
  pkill -x Copia >/dev/null 2>&1 || true
  sleep 0.5
  rm -rf /Applications/Copia.app
  cp -R "$APP" /Applications/Copia.app
  open /Applications/Copia.app
  echo "✓ Installed and launched /Applications/Copia.app"
fi

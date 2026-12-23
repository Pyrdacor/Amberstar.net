#!/usr/bin/env bash
# Creates the signed (ad hoc) app bundle for macOS from the published files.
# Usage: Mac/create-app.sh <publish folder> <versions.dat> <version> <output folder>
set -euo pipefail

PUBLISH="$1"
VERSIONS="$2"
# only numbers are allowed (without a suffix like -alpha)
VERSION="${3%%-*}"
APP="$4/Amberstar.net.app"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"

mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
sed "s/@VERSION@/$VERSION/g" "$ROOT/Mac/Info.plist" > "$APP/Contents/Info.plist"

# Only code may be in the folder MacOS, everything else would break the signature.
cp "$PUBLISH/Amberstar.net" "$PUBLISH"/*.dylib "$APP/Contents/MacOS/"
chmod 755 "$APP/Contents/MacOS/"*
cp "$VERSIONS" "$APP/Contents/Resources/versions.dat"
cp "$ROOT/Icons/Amberstar.icns" "$APP/Contents/Resources/"

plutil -lint "$APP/Contents/Info.plist"
codesign --sign - --force "$APP/Contents/MacOS/"*.dylib
codesign --sign - --force "$APP"
codesign --verify --deep --strict --verbose "$APP"

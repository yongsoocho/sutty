#!/bin/bash
# Builds a development Sutty.app and its ZIP on a Mac.
#   macos/package-app.sh arm64|x64
# The app is signed ad hoc: it runs on the Mac that built it, and Gatekeeper refuses a
# downloaded copy. A release needs a Developer ID signature and notarization (issue #148).
set -euo pipefail
cd "$(dirname "$0")/.."

architecture="${1:-}"
case "$architecture" in
  arm64|x64) ;;
  *) echo "Usage: $0 arm64|x64" >&2; exit 2 ;;
esac

output="artifacts/macos-$architecture"
app="$output/Sutty.app"
if [ -e "$output" ]; then
  echo "Use a fresh output directory: $output already exists." >&2
  exit 1
fi

project=src/sutty.UI.Mac/sutty.UI.Mac.csproj
# Restore first, without the publish settings: those would change the lock files of the shared projects.
dotnet restore macos/sutty.mac.slnx --locked-mode
dotnet publish "$project" --no-restore -c Release -r "osx-$architecture" --self-contained true \
  --output "$output/publish" \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=false \
  -p:EnableCompressionInSingleFile=true -p:DebugSymbols=false -p:DebugType=None

# Code belongs in MacOS and data in Resources, or the signature does not verify.
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
mv "$output/publish/Sutty" "$output/publish"/*.dylib "$app/Contents/MacOS/"
mv "$output/publish/Terminal" "$output/publish/THIRD_PARTY_NOTICES.txt" "$output/publish/LICENSE" "$app/Contents/Resources/"
rmdir "$output/publish" || { echo "Unexpected published files:" >&2; ls -R "$output/publish" >&2; exit 1; }
version="$(dotnet msbuild "$project" -getProperty:Version)"
sed "s/@VERSION@/$version/" macos/Info.plist > "$app/Contents/Info.plist"
plutil -lint "$app/Contents/Info.plist"

for library in "$app/Contents/MacOS"/*.dylib; do
  codesign --force --sign - "$library"
done
codesign --force --sign - "$app"
codesign --verify --deep --strict --verbose=2 "$app"

pwsh -NoProfile -File macos/Assert-AppBundle.ps1 -App "$app" -Architecture "$architecture"
ditto -c -k --sequesterRsrc --keepParent "$app" "$output/sutty-macos-$architecture-dev.zip"
du -sk "$app" "$output/sutty-macos-$architecture-dev.zip"

#!/bin/bash
# Checks what a built Sutty.app really contains.
#   Scripts/check-bundle.sh path/to/Sutty.app arm64|x86_64
set -euo pipefail
app="$1"
architecture="$2"
fail() { echo "FAIL: $*" >&2; exit 1; }

foreign="$(find "$app" \( -iname '*.dll' -o -iname '*.exe' -o -iname '*.pri' -o -iname '*.winmd' -o -iname '*coreclr*' \
  -o -iname '*mono*' -o -iname '*avalonia*' -o -iname '*.deps.json' -o -iname '*.runtimeconfig.json' -o -type l \) -print)"
[ -z "$foreign" ] || fail "files of another platform, .NET or links: $foreign"

count=0
while IFS= read -r file; do
  file -b "$file" | grep -q 'Mach-O' || continue
  count=$((count + 1))
  [ "$(lipo -archs "$file")" = "$architecture" ] || fail "$file is $(lipo -archs "$file")"
  minimum="$(otool -l "$file" | awk '/ minos / { print $2; exit }')"
  [ "${minimum%%.*}" -le 14 ] || fail "$file needs macOS $minimum"
  others="$(otool -L "$file" | tail -n +2 | awk '{ print $1 }' | grep -vE '^(/usr/lib/|/System/Library/)' || true)"
  [ -z "$others" ] || fail "$file needs $others"
done < <(find "$app" -type f)
[ "$count" -ge 1 ] || fail "no program"
codesign --verify --deep --strict "$app"
echo "PASS: $app has $count native file(s) for $architecture and only system libraries."
echo "Size: $(du -sk "$app" | cut -f1) KiB"

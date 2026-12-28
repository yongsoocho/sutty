#!/bin/bash
# Proves that the macOS app and Sutty for Windows stay apart.
#   macOS/Scripts/check-isolation.sh [base commit]
# With a base, also proves that a pull request changed nothing outside the macOS paths. That is
# the same as saying: without those paths, Windows builds from exactly the files it had before.
set -euo pipefail
cd "$(git -C "$(dirname "$0")" rev-parse --show-toplevel)"
base="${1:-}"
failed=0
report() { # name, offending lines
  if [ -z "$2" ]; then echo "PASS: $1"; else echo "FAIL: $1"; printf '%s\n' "$2"; failed=1; fi
}
own=(':(top,glob)macOS/**' ':(top,glob).github/workflows/macos-*.yml')
others=(':(top)' ':(top,exclude).github/workflows/ci.yml' ':(top,exclude,glob).github/scripts/ci_*.py' ':(top,exclude,glob)macOS/**' ':(top,exclude,glob).github/workflows/macos-*.yml')

report "no Windows build, workflow or source file refers to the macOS app" \
  "$(git grep -nE '(^|[^A-Za-z])macOS[/\\]|macos-(ci|release)|Sutty\.xcodeproj' -- "${others[@]}" ':(top,exclude,glob)**/*.md' || true)"
# This script and the documents name the Windows paths in order to talk about them.
report "no macOS file refers to the Windows source" \
  "$(git grep -nE '\.\./\.\./|(^|[^A-Za-z/.])(src|tests|extensions)/|sutty\.slnx|\.csproj' -- "${own[@]}" \
     ':(top,exclude,glob)macOS/**/*.md' ':(top,exclude)macOS/Scripts/check-isolation.sh' || true)"
report "no link leads out of or into the macOS app" "$(git ls-files -s | awk '$1 == "120000"')"
report "no C#, .NET or Windows binary is in the macOS app" \
  "$(git ls-files -- "${own[@]}" | grep -iE '\.(cs|csproj|slnx?|props|targets|xaml|axaml|dll|exe)$' || true)"

if [ -n "$base" ]; then
  changed="$(git diff --name-only "$base"...HEAD -- "${others[@]}")"
  report "nothing outside the macOS paths changed" "$changed"
  number() { printf '%s\n' "$changed" | grep -v "${2:-^$}" | grep -cE "$1" || true; }
  echo "Windows source files changed: $(number '^(src|tests|extensions)/.*\.(cs|xaml|js|css|html|json|py|cjs)$' 'packages\.lock\.json$')"
  echo "Windows project files changed: $(number '\.(csproj|slnx|props|targets|pubxml)$|^global\.json$')"
  echo "Windows dependencies changed: $(number 'packages\.lock\.json$')"
  echo "Windows packaging files changed: $(number '\.appxmanifest$|^\.github/scripts/')"
  echo "Windows workflows changed: $(number '^\.github/workflows/')"
fi
exit $failed

#!/bin/bash
# Runs the built self-tests of the shared projects on a Mac. One known limitation is expected
# and reported by name. Any other failure, and any missing result, fails this script.
#   macos/shared-tests.sh [log folder]
set -uo pipefail
cd "$(dirname "$0")/.."
logs="${1:-artifacts/shared}"
projects=(Core.Security Command Terminal Setting Sftp)

# macOS reports a held file lock as EAGAIN 35. KnownHostsStore knows 11 (Linux), 32 and 33.
# Shared code is not changed in this step of #148, see docs/MACOS.md. Remove this with the fix.
known_project=Core.Security
known_text='known-hosts-atomic-snapshot.json.lock'"'"' because it is being used by another process'

rm -rf "$logs"
mkdir -p "$logs"
for project in "${projects[@]}"; do
  (
    dotnet run --project "tests/sutty.$project.SelfTest" --no-build > "$logs/$project.log" 2>&1
    echo $? > "$logs/$project.code"
  ) &
done
wait

failed=0
for project in "${projects[@]}"; do
  code="$(cat "$logs/$project.code" 2>/dev/null)"
  if [ "$code" = 0 ]; then
    if [ "$project" = "$known_project" ]; then
      echo "FAIL: $project now passes. Remove its known limitation from $0."
      failed=1
    else
      echo "PASS: $project"
    fi
  elif [ -n "$code" ] && [ "$project" = "$known_project" ] && grep -qF "$known_text" "$logs/$project.log"; then
    echo "KNOWN LIMITATION: $project stops at the known-host file lock. Its later checks did not run."
  else
    echo "FAIL: $project, exit code ${code:-missing}"
    tail -n 40 "$logs/$project.log"
    failed=1
  fi
done
exit $failed

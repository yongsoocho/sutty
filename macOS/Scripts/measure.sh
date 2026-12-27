#!/bin/bash
# Starts a built app as Finder does, and reports what it uses while idle.
#   Scripts/measure.sh path/to/Sutty.app
set -euo pipefail
app="$(cd "$1" && pwd)"
# A data folder of its own: tabs left by an earlier run would make the app ask before it opens a shell.
data="$(mktemp -d)"
open -n --env "SUTTY_DATA=$data" "$app"
process=
for _ in $(seq 100); do
  process="$(pgrep -f "$app/Contents/MacOS/Sutty" | head -1 || true)"
  [ -n "$process" ] && break
  sleep 0.1
done
[ -n "$process" ] || { echo "FAIL: the app did not start" >&2; exit 1; }
sleep 10
shell="$(pgrep -P "$process" | head -1 || true)"
[ -n "$shell" ] || { echo "FAIL: the app has no shell" >&2; kill "$process"; exit 1; }
seconds() { ps -o time= -p "$1" | awk -F'[:.]' '{ print $1 * 60 + $2 + $3 / 100 }'; }
before="$(seconds "$process")"
sleep 20
after="$(seconds "$process")"
echo "Idle memory (RSS): $(($(ps -o rss= -p "$process") / 1024)) MiB"
footprint "$process" 2>/dev/null | grep -i 'phys_footprint:' | head -1 || true
echo "Idle CPU over 20 s: $(echo "scale=2; ($after - $before) * 100 / 20" | bc) %"
echo "Threads: $(ps -M -p "$process" | tail -n +2 | wc -l | tr -d ' ')"

# Even when the app is killed, the kernel hangs up its shell.
kill -9 "$process"
for _ in $(seq 50); do kill -0 "$shell" 2>/dev/null || break; sleep 0.1; done
if kill -0 "$shell" 2>/dev/null; then echo "FAIL: the shell outlived the app" >&2; exit 1; fi
echo "PASS: no shell is left after the app is killed"

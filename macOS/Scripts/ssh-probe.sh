#!/bin/bash
# Checks the SSH library against the OpenSSH server of this Mac. The server listens on loopback
# only, runs without administrator rights, and accepts only keys made for this run.
set -euo pipefail
cd "$(dirname "$0")/.."
architecture="$(uname -m)"
Scripts/build-libssh2.sh "$architecture"
prefix="$PWD/.dependencies/$architecture"
swift build --package-path SSHProbe -Xcc "-I$prefix/include" -Xswiftc "-I$prefix/include" -Xlinker "-L$prefix/lib"

# sshd checks every parent of authorized_keys, so a world-writable /tmp does not work.
folder="$(mktemp -d "$HOME/sutty-ssh-probe.XXXXXX")"
server=
agent=
cleanup() {
  if [ -n "$server" ]; then kill "$server" 2>/dev/null || true; fi
  if [ -n "$agent" ]; then kill "$agent" 2>/dev/null || true; fi
  rm -rf "$folder"
}
trap cleanup EXIT

for type in ed25519 rsa ecdsa; do ssh-keygen -q -t "$type" -N '' -C '' -f "$folder/$type"; done
ssh-keygen -q -t ed25519 -N synthetic -C '' -f "$folder/locked"
ssh-keygen -q -t ed25519 -N '' -C '' -f "$folder/agent"
ssh-keygen -q -t ed25519 -N '' -C '' -f "$folder/stranger"
ssh-keygen -q -t ed25519 -N '' -C '' -f "$folder/host"
cat "$folder"/{ed25519,rsa,ecdsa,locked,agent}.pub > "$folder/authorized_keys"
port="$(python3 -c 'import socket; s = socket.socket(); s.bind(("127.0.0.1", 0)); print(s.getsockname()[1])')"
cat > "$folder/sshd_config" <<CONFIG
ListenAddress 127.0.0.1
Port $port
HostKey "$folder/host"
PidFile "$folder/pid"
AuthorizedKeysFile "$folder/authorized_keys"
AuthenticationMethods publickey
PasswordAuthentication no
KbdInteractiveAuthentication no
UsePAM no
PrintMotd no
LogLevel ERROR
MaxStartups 50
Subsystem sftp internal-sftp
CONFIG
/usr/sbin/sshd -D -e -f "$folder/sshd_config" &
server=$!
for _ in $(seq 100); do [ -f "$folder/pid" ] && break; sleep 0.05; done

eval "$(ssh-agent -s)" > /dev/null
agent="$SSH_AGENT_PID"
ssh-add -q "$folder/agent"
rm "$folder/agent"
fingerprint="$(ssh-keygen -lf "$folder/host.pub" | cut -d' ' -f2)"
SSHProbe/.build/debug/SSHProbe "$port" "$(id -un)" "$folder" "$fingerprint"

#!/bin/bash
# Starts a loopback OpenSSH server for the UI tests and prints "port user key-file". It runs
# without administrator rights and accepts one key made for it. End it with the printed folder:
#   kill "$(cat FOLDER/pid)"; rm -rf FOLDER
set -euo pipefail
folder="$(mktemp -d "$HOME/sutty-ui-server.XXXXXX")"
ssh-keygen -q -t ed25519 -N '' -C '' -f "$folder/key"
ssh-keygen -q -t ed25519 -N '' -C '' -f "$folder/host"
cp "$folder/key.pub" "$folder/authorized_keys"
port="$(python3 -c 'import socket; s = socket.socket(); s.bind(("127.0.0.1", 0)); print(s.getsockname()[1])')"
cat > "$folder/config" <<CONFIG
ListenAddress 127.0.0.1
Port $port
HostKey "$folder/host"
PidFile "$folder/pid"
AuthorizedKeysFile "$folder/authorized_keys"
AuthenticationMethods publickey
UsePAM no
PrintMotd no
LogLevel ERROR
CONFIG
/usr/sbin/sshd -f "$folder/config" -E "$folder/log"
echo "$port $(id -un) $folder/key"

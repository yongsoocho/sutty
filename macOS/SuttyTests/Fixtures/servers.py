"""Loopback SSH and Telnet servers for the tests. Every account and answer is synthetic.

Prints one JSON line with the ports, then serves until its input ends. It covers what the
macOS OpenSSH server cannot do without administrator rights: passwords, codes, and faults.
"""

import asyncio
import json
import sys

import asyncssh

HOST = "127.0.0.1"


class Accounts(asyncssh.SSHServer):
    def connection_made(self, connection):
        self.user = None

    def begin_auth(self, username):
        self.user = username
        return True

    def password_auth_supported(self):
        return self.user in ("password", "password-then-code")

    def validate_password(self, username, password):
        return username == "password" and password == "synthetic 비밀"

    def kbdint_auth_supported(self):
        return self.user in ("asks-password", "code")

    def get_kbdint_challenge(self, username, lang, submethods):
        self.round = 0
        return "", "Step one", "", [("Password: ", False)]

    def validate_kbdint_response(self, username, responses):
        self.round += 1
        if self.round == 1:
            if list(responses) != ["synthetic 비밀"]:
                return False
            if username == "asks-password":
                return True
            return "", "Step two", "", [("Name: ", True), ("Code: ", False)]
        return list(responses) == ["홍길동", "123456"]

    def connection_requested(self, dest_host, dest_port, orig_host, orig_port):
        return dest_host == HOST


async def shell(process):
    columns, rows, _, _ = process.get_terminal_size()
    process.stdout.write(f"open={columns}x{rows} {process.get_terminal_type()}\r\n")
    line = ""
    while True:
        try:
            data = await process.stdin.read(4096)
        except asyncssh.TerminalSizeChanged as change:
            process.stdout.write(f"now={change.width}x{change.height}\r\n")
            continue
        if not data:
            break
        line += data
        while "\r" in line:
            command, line = line.split("\r", 1)
            if command.startswith("exit "):
                process.exit(int(command[5:]))
                return
            if command == "drop":
                process.channel.get_connection().abort()
                return
            process.stdout.write(f"[{command}]\r\n")


async def telnet(reader, writer):
    writer.write(bytes([255, 251, 1, 255, 253, 24, 255, 253, 31]))
    size = kind = None
    buffer = b""
    try:
        while data := await reader.read(4096):
            buffer += data
            while (start := buffer.find(bytes([255, 250]))) >= 0 and (end := buffer.find(bytes([255, 240]), start)) >= 0:
                block, buffer = buffer[start + 2:end], buffer[:start] + buffer[end + 2:]
                if block[0] == 31:
                    size = f"{block[1] * 256 + block[2]}x{block[3] * 256 + block[4]}"
                    writer.write(f"size={size}\r\n".encode())
                elif block[0] == 24:
                    kind = block[2:].decode()
                    writer.write(f"type={kind}\r\n".encode())
            if bytes([255, 251, 24]) in buffer:
                buffer = buffer.replace(bytes([255, 251, 24]), b"")
                writer.write(bytes([255, 250, 24, 1, 255, 240]))
            buffer = buffer.replace(bytes([255, 251, 31]), b"").replace(bytes([255, 253, 1]), b"")
            while b"\r\0" in buffer:
                line, buffer = buffer.split(b"\r\0", 1)
                if line == b"quit":
                    return
                if line == b"drop":
                    writer.transport.abort()
                    return
                writer.write(b"[" + line + b"]\r\n")
            await writer.drain()
    finally:
        writer.close()


async def silent(reader, writer):
    await reader.read()
    writer.close()


async def main():
    keys = [asyncssh.generate_private_key("ssh-ed25519") for _ in range(2)]
    ssh = [await asyncssh.create_server(
        Accounts, HOST, 0, server_host_keys=[key], process_factory=shell, line_editor=False,
        login_timeout=60) for key in keys]
    plain = await asyncio.start_server(telnet, HOST, 0)
    mute = await asyncio.start_server(silent, HOST, 0)
    print(json.dumps({
        "ssh": ssh[0].sockets[0].getsockname()[1],
        "other": ssh[1].sockets[0].getsockname()[1],
        "telnet": plain.sockets[0].getsockname()[1],
        "silent": mute.sockets[0].getsockname()[1],
        "fingerprint": keys[0].get_fingerprint(),
    }), flush=True)
    await asyncio.get_running_loop().run_in_executor(None, sys.stdin.read)


asyncio.run(main())

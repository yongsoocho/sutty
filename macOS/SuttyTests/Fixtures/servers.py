"""Loopback SSH, Telnet and proxy servers for the tests. Every account and answer is synthetic.

Prints one JSON line with the ports, then serves until its input ends. It covers what the
macOS OpenSSH server cannot do without administrator rights: passwords, codes, and faults.
Without asyncssh there is no SSH server, and the tests that need one are skipped.
"""

import asyncio
import base64
import fcntl
import json
import os
import pty
import struct
import sys
import termios

try:
    import asyncssh
except ImportError:
    asyncssh = None

HOST = "127.0.0.1"


class Accounts(asyncssh.SSHServer if asyncssh else object):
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


async def telnet_shell(reader, writer):
    """A shell on a terminal of its own, as telnetd gives one, for vim, top and tmux."""
    loop = asyncio.get_running_loop()
    writer.write(bytes([255, 251, 1, 255, 251, 3, 255, 253, 24, 255, 253, 31]))
    process, terminal = pty.fork()
    if process == 0:
        os.environ.update(TERM="xterm-256color", PS1="$ ")
        os.execv("/bin/bash", ["bash", "--noprofile", "--norc"])

    async def show():
        try:
            while data := await loop.run_in_executor(None, os.read, terminal, 65536):
                # The command byte is doubled, and a return without a new line is followed by a zero.
                data = data.replace(b"\xff", b"\xff\xff").replace(b"\r", b"\r\0").replace(b"\r\0\n", b"\r\n")
                writer.write(data)
                await writer.drain()
        except OSError:
            pass
        writer.close()

    showing = asyncio.create_task(show())
    buffer = b""
    try:
        while data := await reader.read(65536):
            buffer += data
            typed = bytearray()
            while buffer:
                if buffer[0] == 13:
                    if len(buffer) < 2:
                        break
                    typed.append(13)
                    buffer = buffer[2 if buffer[1] == 0 else 1:]
                elif buffer[0] != 255:
                    typed.append(buffer[0])
                    buffer = buffer[1:]
                elif len(buffer) > 1 and buffer[1] == 255:
                    typed.append(255)
                    buffer = buffer[2:]
                elif len(buffer) > 1 and buffer[1] == 250:
                    end = buffer.find(bytes([255, 240]))
                    if end < 0:
                        break
                    if buffer[2] == 31:
                        columns, rows = struct.unpack(">HH", buffer[3:end].replace(b"\xff\xff", b"\xff"))
                        fcntl.ioctl(terminal, termios.TIOCSWINSZ, struct.pack("HHHH", rows, columns, 0, 0))
                    buffer = buffer[end + 2:]
                elif len(buffer) > 2:
                    buffer = buffer[3:]
                else:
                    break
            if typed:
                await loop.run_in_executor(None, os.write, terminal, bytes(typed))
    except OSError:
        pass
    finally:
        try:
            os.kill(process, 9)
        except ProcessLookupError:
            pass
        os.waitpid(process, 0)
        showing.cancel()
        writer.close()


async def silent(reader, writer):
    await reader.read()
    writer.close()


async def proxy(reader, writer):
    """HTTP CONNECT, SOCKS4a and SOCKS5 on one port, for the account below. Only it knows server.invalid."""
    user, password = b"proxy", "synthetic 비밀".encode()

    async def open_way():
        first = await reader.readexactly(1)
        if first == b"C":
            head = first + await reader.readuntil(b"\r\n\r\n")
            if b"Basic " + base64.b64encode(user + b":" + password) + b"\r\n" not in head:
                writer.write(b"HTTP/1.1 407 Proxy Authentication Required\r\n\r\n")
                return None
            host, port = head.split(b" ")[1].rsplit(b":", 1)
            return host, int(port), b"HTTP/1.1 200 Connection established\r\nVia: test\r\n\r\n", b"HTTP/1.1 403 Forbidden\r\n\r\n"
        if first == b"\x04":
            part = await reader.readexactly(7)
            port, address = int.from_bytes(part[1:3], "big"), part[3:7]
            if (await reader.readuntil(b"\0"))[:-1] != user:
                writer.write(b"\x00\x5d" + bytes(6))
                return None
            named = address[:3] == bytes(3)
            host = (await reader.readuntil(b"\0"))[:-1] if named else ".".join(map(str, address)).encode()
            return host, port, b"\x00\x5a" + bytes(6), b"\x00\x5b" + bytes(6)
        methods = await reader.readexactly((await reader.readexactly(1))[0])
        if 2 not in methods:
            writer.write(b"\x05\xff")
            return None
        writer.write(b"\x05\x02")
        await reader.readexactly(1)
        account = [await reader.readexactly((await reader.readexactly(1))[0]) for _ in range(2)]
        writer.write(b"\x01\x00" if account == [user, password] else b"\x01\x01")
        if account != [user, password]:
            return None
        kind = (await reader.readexactly(4))[3]
        if kind == 3:
            host = await reader.readexactly((await reader.readexactly(1))[0])
        else:
            host = ".".join(map(str, await reader.readexactly(4))).encode()
        port = int.from_bytes(await reader.readexactly(2), "big")
        # The answer names the proxy's own address by name, which clients must skip whole.
        return host, port, b"\x05\x00\x00\x03\x05proxy\x00\x00", b"\x05\x02\x00\x01" + bytes(6)

    async def copy(source, target):
        try:
            while data := await source.read(65536):
                target.write(data)
                await target.drain()
        except OSError:
            pass
        target.close()

    try:
        if way := await open_way():
            host, port, accepted, refused = way
            if host not in (b"server.invalid", HOST.encode()):
                writer.write(refused)
                return
            server = await asyncio.open_connection(HOST, port)
            writer.write(accepted)
            await asyncio.gather(copy(reader, server[1]), copy(server[0], writer))
    except (asyncio.IncompleteReadError, OSError):
        pass
    finally:
        writer.close()


async def main():
    ports = {}
    if asyncssh:
        key = asyncssh.generate_private_key("ssh-ed25519")
        ssh = await asyncssh.create_server(
            Accounts, HOST, 0, server_host_keys=[key], process_factory=shell, line_editor=False, login_timeout=60)
        ports = {"ssh": ssh.sockets[0].getsockname()[1], "fingerprint": key.get_fingerprint()}
    plain = await asyncio.start_server(telnet, HOST, 0)
    login = await asyncio.start_server(telnet_shell, HOST, 0)
    mute = await asyncio.start_server(silent, HOST, 0)
    gate = await asyncio.start_server(proxy, HOST, 0)
    ports.update({name: server.sockets[0].getsockname()[1] for name, server in
                  {"telnet": plain, "shell": login, "silent": mute, "proxy": gate}.items()})
    print(json.dumps(ports), flush=True)
    await asyncio.get_running_loop().run_in_executor(None, sys.stdin.read)


asyncio.run(main())

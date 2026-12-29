"""Exercise launch scenarios with --headless or an explicit desktop app path."""

import argparse
import asyncio
import os
import secrets
from pathlib import Path
from tempfile import TemporaryDirectory

import asyncssh


async def run(root, app, folder_tree=False):
    host_key = asyncssh.generate_private_key("ssh-ed25519")
    client = asyncssh.generate_private_key("ssh-ed25519")
    client.write_private_key(root / "identity")
    direct_key = None
    direct_shells = 0
    if app is not None:
        rsa = asyncssh.generate_private_key("ssh-rsa", key_size=2048)
        rsa.write_private_key(root / "테스트 키.pem", "pkcs1-pem")
        direct_key = rsa.convert_to_public()
    # This tree must not expose the test key or the server's observation files.
    files = root / "files"
    files.mkdir()
    (files / "한 글").mkdir()
    if folder_tree:
        for name in ("logs/archive", "백업", "denied/recovered"):
            (files / name).mkdir(parents=True)
        for index in range(1, 10):
            (files / "slow" / f"listing-{index}").mkdir(parents=True)
        for index in range(300):
            (files / "many" / f"folder-{index:03}").mkdir(parents=True)
    # A second account with folders of its own, for switching between two sessions.
    second_files = root / "second-files"
    for name in ("한 글", "second-only"):
        (second_files / name).mkdir(parents=True)
    slow_listings = 0
    requests = {"terminal": [], "files": []}

    def observe(channel, event):
        user = channel.get_extra_info("username")
        if user in requests:
            requests[user].append(event)

    class FileServer(asyncssh.SFTPServer):
        async def scandir(self, path):
            nonlocal slow_listings
            folder = path.rstrip(b"/")
            if folder == "/한 글".encode():
                (root / "listed").touch()
            elif folder == b"/denied" and (root / "deny").exists():
                raise asyncssh.SFTPPermissionDenied("refused by the test")
            elif folder == b"/slow":
                # Every reading returns a different folder, so a row shows which reading
                # it came from. The test holds a reading open while it changes the tree.
                slow_listings += 1
                number = slow_listings
                (root / f"slow-{number}").touch()
                while (root / "hold").exists():
                    await asyncio.sleep(0.05)
                async for entry in super().scandir(path):
                    if entry.filename == f"listing-{number}".encode():
                        yield entry
                return
            async for entry in super().scandir(path):
                yield entry

    title_users = {"title-1", "title-2", "title-3"}
    shell_users = {"terminal", "manual", "logout", "rapid", "slow-sftp"} | title_users
    allowed_users = shell_users | {"command", "pty-denied", "shell-denied", "agent-ok"}
    password_users = {"terminal", "files", "second", "no-agent", "no-keys", "rejected-key", "agent-ok", "strict-agent",
                      "cancel-prompt", "wrong-pin", "no-agent-option", "key-only"}
    challenge = secrets.token_hex(16)
    (root / "challenge").write_text(challenge, encoding="ascii")
    sftp_started = asyncio.Event()
    logout_sent = asyncio.Event()

    class FixtureProcess(asyncssh.SSHServerProcess):
        # Reject the protocol request after successful key authentication, rather
        # than simulating a failure with a nonzero exit from an accepted shell.
        def pty_requested(self, term_type, term_size, term_modes):
            observe(self, "pty")
            if self.get_extra_info("username") == "pty-denied":
                (root / "pty-denied").touch()
                return False
            return super().pty_requested(term_type, term_size, term_modes)

        def exec_requested(self, command):
            observe(self, "exec")
            return super().exec_requested(command)

        def subsystem_requested(self, subsystem):
            observe(self, subsystem)
            return super().subsystem_requested(subsystem)

        def shell_requested(self):
            observe(self, "shell")
            if self.get_extra_info("username") == "shell-denied":
                if self.term_type:
                    (root / "shell-denied").touch()
                return False
            return super().shell_requested()

    class Server(asyncssh.SSHServer):
        def begin_auth(self, username):
            self.username = username
            return True

        def auth_completed(self):
            if self.username in requests:
                requests[self.username].append("auth")

        def password_auth_supported(self):
            return self.username in password_users

        def validate_password(self, username, password):
            (root / ("password-" + username)).touch()
            return username in password_users and password == challenge

        def kbdint_auth_supported(self):
            return self.username == "interactive-fallback"

        def get_kbdint_challenge(self, username, lang, submethods):
            return ("", "", "", [("verification code", False)])

        def validate_kbdint_response(self, username, responses):
            return responses == [challenge]

        def public_key_auth_supported(self):
            return True

        def validate_public_key(self, username, key):
            if username == "ec2-user":
                if key == client.convert_to_public():
                    (root / "direct-rejected").touch()
                return direct_key is not None and key == direct_key
            if username in password_users or username == "interactive-fallback":
                (root / ("attempt-" + username)).touch()
            return username in allowed_users and key == client.convert_to_public()

        def session_requested(self):
            return FixtureProcess(channel, sftp, sftp_version=3, allow_scp=False)

    async def sftp(ch):
        if ch.get_extra_info("username") == "slow-sftp":
            # Keep the subsystem handshake pending across the PTY's clean exit.
            sftp_started.set()
            await asyncio.wait_for(logout_sent.wait(), 10)
            await asyncio.sleep(2)
        second = ch.get_extra_info("username") == "second"
        return FileServer(ch, chroot=str(second_files if second else files))

    async def channel(process):
        nonlocal direct_shells
        # No local command execution. Match only the test's fixed messages.
        if process.command is not None:
            command = process.command.strip()
            if command == "timeout":
                await process.wait_closed()
                return
            if command == "long":
                # Longer than the limit for connecting, which must not end a command (R11).
                await asyncio.sleep(65)
            process.stdout.write("fixture response\n")
            process.exit(0 if command in ("success", "long") else 19)
            return
        username = process.get_extra_info("username")
        if username == "ec2-user":
            if process.term_type != "xterm-256color":
                process.exit(1)
                return
            direct_shells += 1
            (root / f"direct-shell-{direct_shells}").touch()
            process.stdout.write("direct fixture shell\r\n")
            await asyncio.sleep(1)
            process.exit(0)
            return
        if username not in shell_users or not process.term_type:
            process.exit(1)
            return
        process.stdout.write("fixture shell\r\n")
        if username == "terminal":
            if app is None:
                for expected in ("probe", "flood", "more", "exit"):
                    if (await process.stdin.readline()).strip() != expected:
                        process.exit(1)
                        return
                    requests[username].append(expected)
                    if expected == "flood":
                        process.stdout.write("x" * (3 * 1024 * 1024))
                    process.stdout.write("fixture acknowledged\r\n")
            else:
                (root / "terminal-open").touch()
                while not (root / "logout-now").exists():
                    await asyncio.sleep(0.1)
            process.exit(0)
            return
        if username in title_users:
            # Keep renaming the terminal, with both title codes and both terminators.
            count = 0
            while not (root / "titles-done").exists():
                code, end = 2 * (count % 2), ("\x07", "\x1b\\")[count // 2 % 2]
                process.stdout.write(f"\x1b]{code};user@{username}-{count}:/work/{count}{end}")
                if count == 0:
                    (root / username).touch()
                count += 1
                await asyncio.sleep(0.1)
            process.exit(0)
            return
        if username == "manual":
            (root / username).touch()
            await process.wait_closed()
            return
        if username == "logout":
            await asyncio.sleep(1)
        elif username == "slow-sftp":
            await asyncio.wait_for(sftp_started.wait(), 10)
        # Before the exit: the client looks for this file as soon as it sees the shell end.
        (root / username).touch()
        # 'rapid' deliberately exits without yielding to the client.
        process.exit(0)
        if username == "slow-sftp":
            logout_sent.set()

    # A plain TCP peer for Telnet launches. It sends one banner without any option
    # negotiation, so every byte it receives was typed by the client on its own.
    telnet = {"connections": 0, "received": b""}

    async def telnet_session(reader, writer):
        telnet["connections"] += 1
        index = telnet["connections"]
        try:
            writer.write(b"fixture telnet\r\nlogin: ")
            await writer.drain()
            (root / f"telnet-open-{index}").touch()
            try:
                telnet["received"] += await asyncio.wait_for(reader.read(256), 3)
            except asyncio.TimeoutError:
                pass
        except OSError:
            pass
        finally:
            # Ending the session from the remote side must end the caller, not its tab.
            writer.close()

    telnet_server = await asyncio.start_server(telnet_session, "127.0.0.1", 0)
    telnet_port = telnet_server.sockets[0].getsockname()[1]

    async with telnet_server, asyncssh.listen(
        "127.0.0.1", 0, server_factory=Server, server_host_keys=[host_key],
    ) as server:
        if app is None:
            project = Path(__file__).resolve().parents[1] / "sutty.LiveServer.SelfTest"
            command = [
                "dotnet", "run", "--project", str(project), "--no-build", "--no-restore",
                "--", "--loopback-launch",
            ]
        else:
            test = Path(__file__).with_name("Test-LaunchLifetime.ps1")
            command = [
                "powershell.exe", "-NoProfile", "-WindowStyle", "Hidden", "-File", str(test), str(app),
            ]
        arguments = [str(root), str(server.get_port()), host_key.get_fingerprint()]
        if app is not None:
            arguments.append(str(telnet_port))
        environment = dict(os.environ)
        if folder_tree:
            arguments.append("-FolderTree")
            # A small first generation (hex bytes) makes collections frequent, so state
            # that a collection can drop is dropped here rather than only for some users.
            environment["DOTNET_GCgen0size"] = "40000"
        probe = await asyncio.create_subprocess_exec(*command, *arguments, env=environment)
        if await probe.wait():
            raise RuntimeError("Launch lifetime test failed")
        print("Dedicated session requests:", requests)
        if folder_tree:
            if requests != {"terminal": [], "files": ["auth", "sftp"]}:
                raise RuntimeError("Unexpected protocol request")
            return
        expected = ["auth", "pty", "shell"]
        if app is None:
            expected.extend(["probe", "flood", "more", "exit"])
        # With the app: one SFTP-only launch through a renamed copy, then two through
        # the plain executable (joining a window, and starting one).
        files_expected = ["auth", "sftp"] * (1 if app is None else 3)
        if requests != {"terminal": expected, "files": files_expected} or not (root / "listed").exists():
            raise RuntimeError("Unexpected protocol request or missing directory listing")
        if app is not None:
            if direct_shells != 2:
                raise RuntimeError("Expected exactly one direct SSH shell per executable")
            print("Telnet connections:", telnet["connections"], "unprompted bytes:", len(telnet["received"]))
            # Rejected and declined launches never connect. The two accepted ones
            # connect once each and send nothing the user did not type.
            if telnet["connections"] != 2 or telnet["received"]:
                raise RuntimeError("Unexpected Telnet connection count or unprompted input")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--headless", action="store_true", help="Run only the prebuilt .NET console test")
    mode.add_argument("app", type=Path, nargs="?", help="Launch this GUI in a disposable interactive Windows profile")
    parser.add_argument("--folder-tree", action="store_true", help="Only check the folder trees of the GUI")
    args = parser.parse_args()
    if args.folder_tree and args.headless:
        parser.error("--folder-tree needs the desktop app")
    with TemporaryDirectory(prefix="sutty-launch-") as folder:
        asyncio.run(run(Path(folder), None if args.headless else args.app.resolve(strict=True),
                        args.folder_tree))

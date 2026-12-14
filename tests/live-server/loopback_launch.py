"""Run on an interactive Windows desktop with asyncssh and an unpacked Sutty build."""

import asyncio
import sys
from pathlib import Path
from tempfile import TemporaryDirectory

import asyncssh


async def run(root, app):
    host_key = asyncssh.generate_private_key("ssh-ed25519")
    client = asyncssh.generate_private_key("ssh-ed25519")
    client.write_private_key(root / "identity")

    class Server(asyncssh.SSHServer):
        def public_key_auth_supported(self):
            return True

        def validate_public_key(self, username, key):
            return username in {"logout", "manual", "command"} and key == client.convert_to_public()

    async def channel(process):
        # No local command execution. Match only the test's fixed messages.
        if process.command is not None:
            command = process.command.strip()
            if command == "timeout":
                await process.wait_closed()
                return
            process.stdout.write("fixture response\n")
            process.exit(0 if command == "success" else 19)
            return
        username = process.get_extra_info("username")
        if username not in {"logout", "manual"}:
            process.exit(1)
            return
        (root / username).touch()
        process.stdout.write("fixture shell\r\n")
        if username == "logout":
            await asyncio.sleep(1)
            process.exit(0)
        else:
            await process.wait_closed()

    async with asyncssh.listen(
        "127.0.0.1", 0, server_factory=Server, server_host_keys=[host_key],
        process_factory=channel, sftp_factory=lambda ch: asyncssh.SFTPServer(ch, chroot=str(root)),
    ) as server:
        test = Path(__file__).with_name("Test-LaunchLifetime.ps1")
        probe = await asyncio.create_subprocess_exec(
            "powershell.exe", "-NoProfile", "-WindowStyle", "Hidden", "-File", str(test), str(app),
            str(root), str(server.get_port()), host_key.get_fingerprint(),
        )
        if await probe.wait():
            raise RuntimeError("Launch lifetime test failed")


if __name__ == "__main__":
    with TemporaryDirectory(prefix="sutty-launch-") as folder:
        asyncio.run(run(Path(folder), Path(sys.argv[1]).resolve(strict=True)))

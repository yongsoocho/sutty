"""Run the prebuilt Sutty SSH client against a temporary, unprivileged Linux sshd."""

import os
import pwd
import socket
import subprocess
import time
from contextlib import contextmanager
from pathlib import Path
from tempfile import TemporaryDirectory

SFTP_SERVER = "/usr/lib/openssh/sftp-server"


@contextmanager
def server(root):
    if os.geteuid() == 0:
        raise RuntimeError("Run the OpenSSH fixture as an unprivileged user")
    user = pwd.getpwuid(os.getuid()).pw_name
    for name, options in (
        ("host", ["-t", "ed25519"]),
        ("ubuntu", ["-t", "ed25519"]),
        ("테스트 키.pem", ["-t", "rsa", "-b", "2048", "-m", "PEM"]),
        ("rejected", ["-t", "ed25519"]),
    ):
        subprocess.run(["ssh-keygen", "-q", *options, "-N", "", "-C", "", "-f", root / name], check=True)
    (root / "authorized_keys").write_bytes(
        (root / "ubuntu.pub").read_bytes() + (root / "테스트 키.pem.pub").read_bytes())
    pin = subprocess.check_output(["ssh-keygen", "-lf", root / "host.pub"], text=True).split()[1]
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        port = sock.getsockname()[1]

    # Only the disposable keys work, and input is never evaluated as a command: anything but
    # the probes gets SFTP, whose checks touch only the temporary folder. The second probe is
    # answered with its own bytes, as numbers and as they are.
    probe = root / "probe.sh"
    probe.write_text(f"""case "$SSH_ORIGINAL_COMMAND" in
sutty-probe) echo sutty-ready ;;
sutty-echo*) printf %s "$SSH_ORIGINAL_COMMAND" | od -An -v -tx1 | tr -d ' \\n'; echo; printf %s "$SSH_ORIGINAL_COMMAND"
  printf %s "$SSH_ORIGINAL_COMMAND" >&2 ;;
*) exec {SFTP_SERVER} ;;
esac
""", encoding="utf-8")
    config = root / "sshd_config"
    config.write_text(f"""ListenAddress 127.0.0.1
Port {port}
HostKey "{root}/host"
PidFile "{root}/pid"
AuthorizedKeysFile "{root}/authorized_keys"
AllowUsers {user}
AuthenticationMethods publickey
PasswordAuthentication no
KbdInteractiveAuthentication no
DisableForwarding yes
PermitUserRC no
PrintMotd no
PrintLastLog no
PermitTTY no
LogLevel ERROR
Subsystem sftp {SFTP_SERVER}
ForceCommand /bin/sh "{probe}"
""", encoding="utf-8")
    with subprocess.Popen(["/usr/sbin/sshd", "-D", "-e", "-f", config]) as daemon:
        try:
            for _ in range(100):
                if daemon.poll() is not None:
                    raise RuntimeError("OpenSSH fixture exited at startup")
                if (root / "pid").exists():
                    break
                time.sleep(0.05)
            else:
                raise TimeoutError("OpenSSH fixture did not start")
            yield user, port, pin
        finally:
            daemon.terminate()
            try:
                daemon.wait(timeout=5)
            except subprocess.TimeoutExpired:
                daemon.kill()


def run():
    project = Path(__file__).resolve().parents[1] / "sutty.LiveServer.SelfTest"
    # sshd checks every parent of authorized_keys up to the account's home.
    # A private directory directly under a world-writable /tmp fails StrictModes.
    with TemporaryDirectory(prefix="sutty-openssh-", dir=Path.home()) as folder:
        root = Path(folder)
        with server(root) as (user, port, pin):
            for version in (2, 3):
                output = root / f"rsa-v{version}.ppk"
                subprocess.run(["puttygen", root / "테스트 키.pem", "-O", "private",
                                "--ppk-param", f"version={version}", "-o", output],
                               check=True, stdin=subprocess.DEVNULL, timeout=10)
                if not output.read_bytes().startswith(f"PuTTY-User-Key-File-{version}: ssh-rsa".encode()):
                    raise RuntimeError("Unexpected PPK format")
            result = subprocess.run(["dotnet", "run", "--project", project, "--no-build", "--no-restore",
                                     "--", "--loopback-openssh", folder, user, str(port), pin], timeout=130)
            if result.returncode:
                raise RuntimeError("Sutty direct OpenSSH checks failed")


if __name__ == "__main__":
    run()

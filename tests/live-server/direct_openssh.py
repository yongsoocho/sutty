"""Run the prebuilt Sutty SSH client against a temporary, unprivileged Linux sshd."""

import os
import pwd
import socket
import subprocess
import time
from contextlib import contextmanager
from pathlib import Path
from tempfile import TemporaryDirectory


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

    # Only the disposable keys work, and input is never evaluated as a command.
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
ForceCommand test "$SSH_ORIGINAL_COMMAND" = sutty-probe && echo sutty-ready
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
    with TemporaryDirectory(prefix="sutty-openssh-") as folder, server(Path(folder)) as (user, port, pin):
        subprocess.run(["dotnet", "run", "--project", project, "--no-build", "--no-restore",
                        "--", "--loopback-openssh", folder, user, str(port), pin], check=True, timeout=100)


if __name__ == "__main__":
    run()

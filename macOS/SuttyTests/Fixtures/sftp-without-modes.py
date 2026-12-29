"""The SFTP server of this Mac, except that it does not tell the modes of files.

    sftp-without-modes.py LOG [--refuse-stat] [option of sftp-server]...

Folders keep theirs, which also says that they are folders. LOG gets a line for every write.
With --refuse-stat nothing at all is told about a file while it arrives.
"""

import contextlib
import struct
import subprocess
import sys
import threading

WRITE, LSTAT, STAT, STATUS, ATTRIBUTES = 6, 7, 17, 101, 105
DENIED = 3
SIZE, OWNER, MODE = 1, 2, 4

options = sys.argv[2:]
refuses = "--refuse-stat" in options
server = subprocess.Popen(["/usr/libexec/sftp-server", *(option for option in options if option != "--refuse-stat")], stdin=subprocess.PIPE, stdout=subprocess.PIPE)


def packets(source):
    while head := source.read(4):
        yield source.read(struct.unpack(">I", head)[0])


lock = threading.Lock()  # Refusals and the answers of the server share the output.


def send(target, packet):
    with lock if target is sys.stdout.buffer else contextlib.nullcontext():
        target.write(struct.pack(">I", len(packet)) + packet)
        target.flush()


def requests():
    with open(sys.argv[1], "a") as log:
        for packet in packets(sys.stdin.buffer):
            if packet[0] == WRITE:
                print("write", file=log, flush=True)
            if refuses and packet[0] in (LSTAT, STAT) and packet.endswith(b".part"):
                send(sys.stdout.buffer, bytes([STATUS]) + packet[1:5] + struct.pack(">III", DENIED, 0, 0))
            else:
                send(server.stdin, packet)
    server.stdin.close()


def without_mode(packet):
    flags = struct.unpack(">I", packet[5:9])[0]
    place = 9 + (8 if flags & SIZE else 0) + (8 if flags & OWNER else 0)
    if not flags & MODE or struct.unpack(">I", packet[place:place + 4])[0] & 0o170000 != 0o100000:
        return packet
    return packet[:5] + struct.pack(">I", flags & ~MODE) + packet[9:place] + packet[place + 4:]


threading.Thread(target=requests, daemon=True).start()
for packet in packets(server.stdout):
    send(sys.stdout.buffer, without_mode(packet) if packet[0] == ATTRIBUTES else packet)

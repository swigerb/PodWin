import hashlib
import json
import socket
import sys
import time

if len(sys.argv) not in (3, 4):
    raise SystemExit(3)

port = int(sys.argv[1])
total = int(sys.argv[2])
pace_seconds = int(sys.argv[3]) / 1000 if len(sys.argv) == 4 else 0
connection = socket.create_connection(("127.0.0.1", port), timeout=15)
connection.settimeout(15)
connection.sendall(b"CONNECT example.test:443 HTTP/1.1\r\nHost: example.test:443\r\n\r\n")
head = b""
while b"\r\n\r\n" not in head and len(head) < 8192:
    data = connection.recv(4096)
    if not data:
        raise SystemExit(4)
    head += data
if not head.startswith(b"HTTP/1.1 200 "):
    raise SystemExit(5)

remaining = total
source_hash = hashlib.sha256()
reply_hash = hashlib.sha256()
block = bytes(range(256)) * 64
while remaining:
    chunk = block[:min(len(block), remaining)]
    source_hash.update(chunk)
    connection.sendall(chunk)
    received = 0
    while received < len(chunk):
        data = connection.recv(len(chunk) - received)
        if not data:
            raise SystemExit(6)
        reply_hash.update(data)
        received += len(data)
    remaining -= len(chunk)
    if pace_seconds:
        time.sleep(pace_seconds)
connection.shutdown(socket.SHUT_WR)
print(json.dumps({
    "bytes": total,
    "source": source_hash.hexdigest(),
    "reply": reply_hash.hexdigest()
}, separators=(",", ":")))

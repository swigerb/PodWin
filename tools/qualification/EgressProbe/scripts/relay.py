# EgressProbe Phase Q prototype relay. Minimal PWRP/1 only.
import select
import socket
import struct
import sys

MAX = 16384
WINDOW = 131072


def frame(kind, stream, payload):
    if len(payload) > MAX:
        raise ValueError()
    return bytes((kind, 0)) + len(payload).to_bytes(2, "big") + stream.to_bytes(4, "big") + payload


def write_all(data):
    view = memoryview(data)
    while view:
        count = 1
        count = sys.stdout.buffer.write(view)
        if count is None:
            sys.stdout.buffer.flush()
            count = len(view)
        view = view[count:]
    sys.stdout.buffer.flush()


def read_frame():
    data = b""
    while len(data) < 8:
        part = sys.stdin.buffer.read1(8 - len(data))
        if not part:
            raise EOFError()
        data += part
    kind, flags, length, stream = struct.unpack(">BBHI", data)
    if flags or length > MAX or stream >= 0x80000000:
        raise ValueError()
    payload = b""
    while len(payload) < length:
        part = sys.stdin.buffer.read1(length - len(payload))
        if not part:
            raise EOFError()
        payload += part
    return kind, stream, payload


def valid_hello(item, variant, port):
    kind, stream, value = item
    return kind == 1 and stream == 0 and value == b"PWRP\x01\x01" + bytes((variant, 0)) + port.to_bytes(2, "big")


def main():
    if len(sys.argv) != 3 or sys.argv[1] != "pwrp1":
        raise SystemExit(3)
    try:
        port = int(sys.argv[2], 10)
    except ValueError:
        raise SystemExit(3)
    if port < 1024 or port > 65535 or sys.version_info < (3, 6):
        raise SystemExit(3)

    try:
        listener = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
        listener.bind(("127.0.0.1", port))
        listener.listen(64)
    except OSError:
        raise SystemExit(2)

    write_all(frame(1, 0, b"PWRP\x01\x02\x01\x00" + port.to_bytes(2, "big")))
    try:
        if read_frame() != (1, 0, b"PWRP\x01\x01\x00\x00" + port.to_bytes(2, "big")):
            raise ValueError()
    except (EOFError, ValueError):
        return 3

    client = None
    stream = 0
    opened = False
    send_window = WINDOW
    pending = b""
    close_sent = False
    request = b""
    try:
        while True:
            readers = [listener] if client is None else [client, sys.stdin.buffer]
            if client is None:
                readers.append(sys.stdin.buffer)
            ready, _, _ = select.select(readers, [], [], 1)
            for ready_item in ready:
                if ready_item is listener:
                    candidate, _ = listener.accept()
                    candidate.setblocking(True)
                    head = b""
                    candidate.settimeout(10)
                    while b"\r\n\r\n" not in head and len(head) < 8192:
                        chunk = candidate.recv(8192 - len(head))
                        if not chunk:
                            candidate.close()
                            candidate = None
                            break
                        head += chunk
                    if candidate is None:
                        continue
                    first, separator, tail = head.partition(b"\r\n\r\n")
                    line = first.split(b"\r\n", 1)[0]
                    bits = line.split(b" ")
                    if len(bits) != 3 or bits[0] != b"CONNECT":
                        candidate.close()
                        continue
                    authority = bits[1].rsplit(b":", 1)
                    if len(authority) != 2:
                        candidate.close()
                        continue
                    try:
                        destination_port = int(authority[1])
                    except ValueError:
                        candidate.close()
                        continue
                    host = authority[0]
                    if host.startswith(b"[") and host.endswith(b"]"):
                        host = host[1:-1]
                    if destination_port < 1 or destination_port > 65535 or not 1 <= len(host) <= 253 or any(
                            value < 0x21 or value > 0x7e for value in host):
                        candidate.close()
                        continue
                    stream += 1
                    payload = destination_port.to_bytes(2, "big") + bytes((len(host),)) + host
                    client = candidate
                    pending = tail
                    write_all(frame(2, stream, payload))
                    continue
                if client is not None and ready_item is client:
                    chunk = client.recv(MAX if send_window >= MAX else send_window)
                    if not chunk:
                        if not close_sent:
                            write_all(frame(6, stream, b""))
                            close_sent = True
                        client.close()
                        client = None
                        continue
                    if not opened:
                        continue
                    count = min(send_window, len(chunk))
                    if count == 0:
                        continue
                    write_all(frame(4, stream, chunk[:count]))
                    send_window -= count
                    continue
                kind, incoming_stream, value = read_frame()
                if incoming_stream != 0 and incoming_stream != stream:
                    raise ValueError()
                if kind == 3 and incoming_stream == stream and len(value) == 1:
                    if value == b"\x00" and client is not None:
                        opened = True
                        client.sendall(b"HTTP/1.1 200 Connection Established\r\n\r\n")
                        while pending and send_window:
                            count = min(MAX, send_window, len(pending))
                            write_all(frame(4, stream, pending[:count]))
                            send_window -= count
                            pending = pending[count:]
                    else:
                        if client is not None:
                            client.close()
                            client = None
                elif kind == 4 and incoming_stream == stream and 0 < len(value) <= MAX:
                    if client is None:
                        continue
                    client.sendall(value)
                    write_all(frame(5, stream, len(value).to_bytes(4, "big")))
                elif kind == 5 and incoming_stream == stream and len(value) == 4:
                    increment = int.from_bytes(value, "big")
                    if increment < 1 or increment > 1 << 30:
                        raise ValueError()
                    send_window = min((1 << 31) - 1, send_window + increment)
                elif kind == 6 and incoming_stream == stream and len(value) == 0:
                    if client is not None:
                        client.shutdown(socket.SHUT_WR)
                else:
                    raise ValueError()
    except (BrokenPipeError, EOFError, OSError, ValueError):
        return 3
    finally:
        if client is not None:
            try:
                client.close()
            except OSError:
                pass
        listener.close()
    return 0


raise SystemExit(main())

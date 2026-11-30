import os
import sys
import threading

if sys.version_info < (3, 6):
    raise SystemExit(3)

sys.stdout.write("")
sys.stdout.flush()
os.write(2, b"egress-probe-stderr\n")

if "--flood-stderr" in sys.argv[1:]:
    def flood():
        remaining = 1024 * 1024
        block = b"s" * 16384
        try:
            while remaining:
                count = min(len(block), remaining)
                os.write(2, block[:count])
                remaining -= count
        except OSError:
            pass
    threading.Thread(target=flood, daemon=True).start()

try:
    while True:
        data = os.read(0, 65536)
        if not data:
            break
        view = memoryview(data)
        while view:
            count = os.write(1, view)
            if count == 0:
                raise BrokenPipeError()
            view = view[count:]
    os.write(2, b"egress-probe-eof\n")
except (BrokenPipeError, OSError):
    pass

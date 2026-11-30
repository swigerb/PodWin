import os
import sys

if len(sys.argv) != 2 or sys.version_info < (3, 6):
    raise SystemExit(3)

remaining = int(sys.argv[1])
block = bytes(range(256)) * 256
while remaining:
    count = min(len(block), remaining)
    sys.stdout.buffer.write(block[:count])
    remaining -= count
sys.stdout.buffer.flush()
os.write(2, b"egress-probe-source-complete\n")

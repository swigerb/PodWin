import sys

if sys.version_info < (3, 6):
    raise SystemExit(3)

while True:
    data = sys.stdin.buffer.read(65536)
    if not data:
        break

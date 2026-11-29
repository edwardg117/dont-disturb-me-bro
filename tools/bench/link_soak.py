"""Watch the hub <-> sign ESP-NOW link for a fixed time and summarise it.

Usage: python tools/bench/link_soak.py PORT SECONDS

Opens the hub's port with DTR and RTS held low (so it is not reset), sends
HELLO (the hub stays silent until a program speaks), then counts "# send"
lines, "# ack" lines, STATE lines with link=0, and the longest gap between
acks (also from the start to the first ack and from the last ack to the end).
Prints one summary line. Exits 1 if any link=0 was seen, 2 on bad usage or
if the port cannot be opened, 0 otherwise.
"""

import sys
import time

import serial


def main() -> int:
    if len(sys.argv) != 3:
        print(__doc__.strip(), file=sys.stderr)
        return 2
    port = sys.argv[1]
    try:
        seconds = float(sys.argv[2])
    except ValueError:
        print(f"SECONDS must be a number, got {sys.argv[2]!r}\n", file=sys.stderr)
        print(__doc__.strip(), file=sys.stderr)
        return 2

    ser = serial.Serial()
    ser.port = port
    ser.baudrate = 115200
    ser.timeout = 0.05
    ser.dsrdtr = False
    ser.rtscts = False
    ser.dtr = False
    ser.rts = False
    try:
        ser.open()
    except serial.SerialException as e:
        print(f"cannot open {port}: {e}", file=sys.stderr)
        return 2

    sends = acks = link_down = 0
    buf = b""
    try:
        ser.write(b"HELLO\n")
        start = time.monotonic()
        deadline = start + seconds
        last_ack = start
        max_gap = 0.0
        while True:
            now = time.monotonic()
            if now >= deadline:
                break
            buf += ser.read(ser.in_waiting or 1)
            while b"\n" in buf:
                line, buf = buf.split(b"\n", 1)
                line = line.rstrip(b"\r")
                t = time.monotonic()
                if line.startswith(b"# send"):
                    sends += 1
                elif line.startswith(b"# ack"):
                    acks += 1
                    max_gap = max(max_gap, t - last_ack)
                    last_ack = t
                elif line.startswith(b"STATE") and b"link=0" in line:
                    link_down += 1
        max_gap = max(max_gap, deadline - last_ack)
    finally:
        ser.close()

    pct = 100.0 * acks / sends if sends else 0.0
    print(f"seconds={seconds:g} sends={sends} acks={acks} ({pct:.1f}%) "
          f"link0={link_down} max_ack_gap={max_gap:.2f}s "
          f"{'FAIL' if link_down else 'OK'}")
    return 1 if link_down else 0


if __name__ == "__main__":
    sys.exit(main())

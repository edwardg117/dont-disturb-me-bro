"""Print serial lines from a board for a fixed time.

Usage: python tools/bench/capture.py PORT SECONDS

DTR and RTS are held low so opening the port does not reset the board.
"""

import sys
import time

import serial


def main() -> int:
    if len(sys.argv) != 3:
        print(__doc__.strip(), file=sys.stderr)
        return 2
    port, seconds = sys.argv[1], float(sys.argv[2])

    ser = serial.Serial()
    ser.port = port
    ser.baudrate = 115200
    ser.timeout = 0.2
    ser.dtr = False
    ser.rts = False
    ser.open()
    try:
        deadline = time.monotonic() + seconds
        while time.monotonic() < deadline:
            line = ser.readline()
            if line:
                print(line.decode("utf-8", errors="replace").rstrip("\r\n"), flush=True)
    finally:
        ser.close()
    return 0


if __name__ == "__main__":
    sys.exit(main())

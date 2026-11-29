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
    ser.timeout = 0.2
    ser.dtr = False
    ser.rts = False
    try:
        ser.open()
    except serial.SerialException as e:
        print(f"cannot open {port}: {e}\n", file=sys.stderr)
        print(__doc__.strip(), file=sys.stderr)
        return 1
    try:
        # The boards stay silent until a program sends something. The hub
        # answers this empty line with ERR; the sign just starts logging.
        ser.write(b"\n")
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

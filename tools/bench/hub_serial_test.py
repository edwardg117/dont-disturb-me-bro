"""Bench test for the hub's USB serial protocol.

Usage: python tools/bench/hub_serial_test.py PORT [--no-sign] [--button]

  --no-sign  the sign is powered off, so link=0 is expected (default link=1)
  --button   finish with a manual check: press the hub button when asked

The port is opened with DTR and RTS held low so the hub is not reset.
Lines starting with '#' are logs and are ignored. Exits 0 if every check
passed, 1 otherwise.
"""

import argparse
import re
import sys
import time

import serial

REPLY_TIMEOUT_S = 1.0  # every reply must arrive within this
QUIET_S = 0.5          # after a reply, nothing else may arrive for this long
STATE_RE = re.compile(rb"^STATE on=[01] link=[01] src=(boot|button|pc|phone)$")


class Fail(Exception):
    pass


class Hub:
    def __init__(self, port: str):
        self.port = port
        self.ser = None
        self.buf = b""
        self.max_latency = 0.0

    def open(self) -> list:
        ser = serial.Serial()
        ser.port = self.port
        ser.baudrate = 115200
        ser.timeout = 0.02
        ser.dsrdtr = False
        ser.rtscts = False
        ser.dtr = False
        ser.rts = False
        ser.open()
        self.ser = ser
        self.buf = b""
        # Output queued while no one was reading arrives first; drop it.
        return self._drain(0.5)

    def close(self):
        self.ser.close()
        self.ser = None

    def _drain(self, seconds: float) -> list:
        lines = []
        deadline = time.monotonic() + seconds
        while time.monotonic() < deadline:
            line = self._readline(deadline)
            if line is not None:
                lines.append(line)
        return lines

    def _readline(self, deadline: float):
        """Next raw line including its b'\\n', or None at the deadline."""
        while b"\n" not in self.buf:
            if time.monotonic() >= deadline:
                return None
            chunk = self.ser.read(self.ser.in_waiting or 1)
            self.buf += chunk
        line, self.buf = self.buf.split(b"\n", 1)
        return line + b"\n"

    def _next_protocol_line(self, deadline: float):
        """Next non-log line without its terminator, or None at the deadline."""
        while True:
            raw = self._readline(deadline)
            if raw is None:
                return None
            if raw.startswith(b"#"):
                continue
            if b"\r" in raw:
                raise Fail(f"line contains \\r: {raw!r}")
            return raw[:-1]

    def send(self, data: bytes):
        self.ser.write(data)

    def ask(self, cmd: bytes, timeout: float = REPLY_TIMEOUT_S) -> bytes:
        """Send cmd + \\n and return the first protocol line in reply."""
        start = time.monotonic()
        self.send(cmd + b"\n")
        return self.reply(start, cmd, timeout)

    def reply(self, start: float, what: bytes, timeout: float = REPLY_TIMEOUT_S) -> bytes:
        line = self._next_protocol_line(start + timeout)
        if line is None:
            raise Fail(f"no reply to {what!r} within {timeout} s")
        self.max_latency = max(self.max_latency, time.monotonic() - start)
        return line

    def quiet(self, after: bytes, seconds: float = QUIET_S):
        """Assert that no further protocol line arrives for a while."""
        line = self._next_protocol_line(time.monotonic() + seconds)
        if line is not None:
            raise Fail(f"unexpected extra line after {after!r}: {line!r}")


def check(name: str, got: bytes, want):
    ok = bool(want.match(got)) if isinstance(want, re.Pattern) else got == want
    if not ok:
        raise Fail(f"{name}: got {got!r}, want {want if isinstance(want, bytes) else want.pattern!r}")
    print(f"PASS: {name} -> {got.decode()}")


def expect_one(hub: Hub, cmd: bytes, want, name: str = None):
    """cmd gets exactly one protocol line, matching want."""
    check(name or cmd.decode(errors="replace"), hub.ask(cmd), want)
    hub.quiet(cmd)


def run(hub: Hub, link: int, button: bool):
    hub.open()

    expect_one(hub, b"HELLO", b"DND-HUB 1")
    expect_one(hub, b"GET", STATE_RE)

    pc_on = f"STATE on=1 link={link} src=pc".encode()
    pc_off = f"STATE on=0 link={link} src=pc".encode()
    expect_one(hub, b"SET 1", pc_on)
    expect_one(hub, b"SET 1", pc_on, "SET 1 again (no change)")
    expect_one(hub, b"SET 0", pc_off)
    expect_one(hub, b"SET 0", pc_off, "SET 0 again (no change)")
    expect_one(hub, b"GET", pc_off, "GET after SET 0")

    for bad in [b"set 1", b"SET 2", b"SET", b"", b"HELLO extra", b"A" * 300,
                b"GET ", b"GE\x00T", b"GET\x00", b"SET 1 ", b"\r"]:
        expect_one(hub, bad, b"ERR", f"{bad[:20]!r}{'...' if len(bad) > 20 else ''} is ERR")
    expect_one(hub, b"GET", pc_off, "GET after bad lines still on=0")

    # \r\n line endings are tolerated.
    start = time.monotonic()
    hub.send(b"GET\r\n")
    check("GET\\r\\n", hub.reply(start, b"GET\\r\\n"), pc_off)
    hub.quiet(b"GET\\r\\n")

    # A command split across two writes is still one line.
    start = time.monotonic()
    hub.send(b"HEL")
    time.sleep(0.1)
    hub.send(b"LO\n")
    check("HEL + LO split", hub.reply(start, b"HEL|LO"), b"DND-HUB 1")
    hub.quiet(b"HEL|LO")

    # Back-to-back commands in one write get their replies in order.
    start = time.monotonic()
    hub.send(b"HELLO\nGET\nnope\nSET 1\nSET 0\n")
    for want in [b"DND-HUB 1", pc_off, b"ERR", pc_on, pc_off]:
        check("back-to-back", hub.reply(start, b"back-to-back"), want)
    hub.quiet(b"back-to-back")

    # Opening the port must not reset the hub: state survives a reopen.
    expect_one(hub, b"SET 1", pc_on, "SET 1 before reopen")
    hub.close()
    time.sleep(1.0)
    stale = hub.open()
    if any(b"hub-c6 boot" in line for line in stale):
        raise Fail("hub rebooted when the port was reopened")
    expect_one(hub, b"GET", pc_on, "GET after reopen still on=1")

    print(f"max reply latency {hub.max_latency * 1000:.0f} ms")

    if not button:
        expect_one(hub, b"SET 0", pc_off, "SET 0 (restore)")
        print("SKIPPED: button check (run with --button)")
        return

    print("press the button now", flush=True)
    start = time.monotonic()
    line = hub.reply(start, b"button press", timeout=15.0)
    check("button press", line, f"STATE on=0 link={link} src=button".encode())
    hub.quiet(b"button press")


def main() -> int:
    ap = argparse.ArgumentParser(description="Hub USB serial protocol bench test")
    ap.add_argument("port")
    ap.add_argument("--no-sign", action="store_true", help="sign is off; expect link=0")
    ap.add_argument("--button", action="store_true", help="include the manual button check")
    args = ap.parse_args()

    hub = Hub(args.port)
    try:
        run(hub, 0 if args.no_sign else 1, args.button)
    except serial.SerialException as e:
        print(f"FAIL: serial error on {args.port}: {e}")
        return 1
    except Fail as e:
        print(f"FAIL: {e}")
        return 1
    finally:
        if hub.ser is not None:
            hub.close()
    print("ALL PASS")
    return 0


if __name__ == "__main__":
    sys.exit(main())

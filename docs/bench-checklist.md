# Bench checklist: firmware

Hardware checks for the hub (XIAO ESP32-C6 with the button, COM3 on the
bench PC) and the sign (XIAO ESP32-C5 with the LEDs, COM4). Ports may differ
on another PC: `arduino-cli board list`.

Timings come from `firmware/shared/DndShared/dnd_protocol.h`: the hub
resends the state every 2 s (`HEARTBEAT_MS`), reports `link=0` when no reply
has arrived for 6 s (`LINK_TIMEOUT_MS`), and the sign turns itself off after
300 s without a valid message from the hub (`SIGN_SILENCE_MS`).

To watch a board: `python tools/bench/capture.py COM3 30` (or `COM4`). It
opens the port without resetting the board. Hub log lines look like
`# send on=1 seq=42` and `# ack on=1 seq=42`; sign lines `# set on=1 seq=42`
and `# timeout`.

Before starting: both boards flashed from the current `build/firmware`
branch, each with its `secrets.h` filled in (see README), tray app closed so
COM3 is free.

## Verified on the bench (2026-11-28, by script and serial log, no person)

- [x] **Radio link.** Both boards powered; `capture.py COM3 10`.
  Expected: each `# send on=X seq=N` is followed by `# ack on=X seq=N` with
  the same seq.
- [x] **Bad packets ignored.** Test packets with the wrong key, the wrong
  size, and the wrong magic byte. Expected: the receiver logs nothing (no
  `# set` / `# ack`) and its output does not change.
- [x] **Sign silence timeout fires once.** `SIGN_SILENCE_MS` temporarily set
  to 10 s, no SET reaching the sign, `capture.py COM4 30`. Expected: one
  `# timeout` line, not repeated, LED off. Restored to 300 000 ms afterwards.
- [x] **Heartbeat.** `capture.py COM3 10`, no button press. Expected: a
  `# send` line every 2 s.
- [x] **Link loss and return.** Sign held in its bootloader (radio silent),
  then released. Expected: hub prints `STATE ... link=0` about 6 s after the
  sign goes quiet, and `STATE ... link=1` once the sign answers again.
- [x] **No phantom presses.** `capture.py COM3 22`, button untouched.
  Expected: no `src=button` state line in 22 s.
- [x] **Serial protocol.** Sign powered; `python tools/bench/hub_serial_test.py COM3`.
  Expected: `ALL PASS`.
- [x] **Opening the port does not reboot the hub.** Covered by the script
  above (reopen with DTR and RTS low keeps `on=1`, no `# hub-c6 boot`).
- [x] **Heartbeat with the port closed.** COM3 closed (nothing reading the
  hub). Expected: the hub keeps sending every 2 s (`capture.py COM4 10` shows
  `# set` lines 2 s apart); output it cannot deliver is dropped, not queued.
- [x] **Tray app transport.** The tray app's real serial transport on COM3.
  Expected: connects (`HELLO` / `DND-HUB 1`), `SET 1` and `SET 0` work, and
  it connects again after the connection drops.

## Owed: needs a person

Record the date and result next to each item when done.

- [ ] **Button, one toggle per press.** `capture.py COM3 60`. Press the
  button ten times at varying speed (slow, fast, a quick double tap), then
  hold it for 3 s and release. Expected: exactly one `STATE on=... src=button`
  line per press, `on` alternating; the 3 s hold gives one toggle, not more;
  release gives none.
- [ ] **Button held at power-up.** Hold the button, plug in the hub, keep
  holding for a second, release, with `capture.py COM3 10` running as soon
  as COM3 appears. Expected: no `src=button` line and the sign stays off.
  The next press toggles normally.
- [ ] **Serial script with the button.** Sign powered;
  `python tools/bench/hub_serial_test.py COM3 --button`, press the button
  when it prints `press the button now`. Expected: `ALL PASS` (the press
  gives `STATE on=0 link=1 src=button`).
- [ ] **Sign replug catches up.** Sign ON (button or `SET 1`), `capture.py COM3 60`.
  Unplug the sign. Expected: `STATE on=1 link=0 ...` within about 6 s.
  Replug the sign. Expected: it lights again within about 3 s without a
  press, and the hub prints `STATE on=1 link=1 ...`.
- [ ] **Hub on a charger.** Power the hub from a plain USB phone charger (no
  PC). Expected: the button still toggles the sign.
- [ ] **Serial script with no sign.** Unplug the sign, wait at least 6 s,
  `python tools/bench/hub_serial_test.py COM3 --no-sign`. Expected:
  `ALL PASS` (every state line has `link=0`).
- [ ] **Which way round the C5's built-in LED is.** Press the button and
  look at the small LED on the sign board. If it is ON while the hub says
  `on=1`, leave `STATUS_LED_ACTIVE_LOW` as it is. If it is inverted (lit
  while `on=0`), flip `STATUS_LED_ACTIVE_LOW` in `firmware/sign-c5/config.h`
  and reflash the sign. Result: ______
- [ ] **Real LED circuit.** Wire it on the sign board: pad D0 (GPIO 1) →
  ~470 Ω → 2N3904 base; emitter → GND; 5V → 150 Ω → LED → collector, one
  150 Ω resistor per LED (three in parallel). Expected: all three LEDs light
  when the sign is on, and are fully off (no glow) when it is off.
- [ ] **Hub unplugged: sign times out.** Sign ON, `capture.py COM4 330`
  started, then unplug the hub. Expected: the sign stays on for 5 minutes,
  then turns off and prints `# timeout` once.
- [ ] **Range.** Put the sign where it will really live, outside the office,
  with the hub at the desk. Toggle ten times with the button. Expected: the
  sign follows every press at once (a missed send is repeated within 2 s), and the hub's state lines stay
  `link=1` (`capture.py COM3 60` while testing).

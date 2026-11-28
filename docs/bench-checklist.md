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

# Bench checklist: tray app

Checks for the Windows tray app (`windows/DndTray`) with the hub on COM3 and
the sign powered. Build and publish as in the README. Timings come from
`windows/DndTray/Program.cs`: the hub is retried every 2 s and Teams is
polled every 20 s. While the tray app runs it holds COM3, so `capture.py`
and the firmware scripts cannot open the hub.

## Verified (2026-11-28, by tests and script, no person)

- [x] **Unit suite.** `dotnet test windows/DndSign.sln`. Expected: 161
  passed, 0 failed.
- [x] **Real serial connection to the hub.** `DND_HW=1` set, then
  `dotnet test windows/DndSign.sln --filter FullyQualifiedName~HardwareTests`.
  Expected: connects (`HELLO` / `DND-HUB 1`), `SET 1` and `SET 0` work, and
  after closing and reopening the port the hub still reports `on=1` (no
  reboot). The test leaves the sign off. It never opens COM4
  (`DND_HW_SKIP`).
- [x] **Starts with no IDs.** Published exe with the empty `ClientId` and
  `TenantId` that ship in `appsettings.json`. Expected: keeps running with no
  error (the menu should then read `Teams: not set up`, which needs a person
  to see).
- [x] **Second copy exits.** Start `DndTray.exe` again while it runs.
  Expected: the second process exits at once with code 0; one copy remains.
- [x] **Published exe from a clean folder.** `publish/` copied to a folder
  outside the repo, no `%AppData%\DndSign` or `%LocalAppData%\DndSign`.
  Expected: the exe starts and keeps running, and
  `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` value `DndSign` is
  the quoted path of the exe in the new folder. Neither settings folder is
  created until a menu tick changes or someone signs in. Clean-up afterwards:
  `reg delete "HKCU\Software\Microsoft\Windows\CurrentVersion\Run" /v DndSign /f`.

## Owed: needs a person

Record the date and result next to each item when done.

- [ ] **Tray icon and tooltips.** Red dot when on, grey ring when off, grey
  ring with an orange "!" when the sign or hub is unreachable. Hover:
  `Do Not Disturb Sign — On`, `— Off`, `— Sign unreachable`, `— Button hub
  not connected`. Check the "!" can be seen at real tray size. Result: ______
- [ ] **Left-click toggles.** Each left-click on the icon turns the sign on
  or off, and the icon follows.
- [ ] **Menu items.** Right-click: `Turn sign on/off` (greyed out when the
  hub is missing), `Follow Teams` (ticked), the Teams status line (greyed
  out), `Sign in to Teams`, `Start with Windows` (ticked), `Exit`.
- [ ] **Sign unplugged.** Unplug the sign. Expected: the "!" icon and
  `Sign unreachable` within about 6 s. Replug: back to red or grey without a
  click.
- [ ] **Hub unplugged.** Unplug the hub. Expected: the "!" icon,
  `Button hub not connected`, toggle greyed out. Replug: recovers by itself
  within a few seconds.
- [ ] **Exit.** Sign on, then Exit. Expected: the sign goes off and no ghost
  icon is left in the tray (hover where it was).
- [ ] **Teams IDs.** Put the CTO's Application (client) ID and Directory
  (tenant) ID into `appsettings.json` next to the exe as `ClientId` and
  `TenantId`, then restart the app. Expected: the menu reads
  `Teams: not signed in`.
- [ ] **Sign in.** `Sign in to Teams`. Expected: the browser opens, sign-in
  works, and the menu shows the current status (e.g. `Teams: Available`).
- [ ] **Teams lights the sign.** Set Teams to Do Not Disturb, then Busy.
  Expected: the sign lights within about 20 s. Set Available. Expected: it
  goes off within about 20 s.
- [ ] **Manual wins.** Teams Busy, sign lit, click to turn it off. Expected:
  it stays off for a few polls (over 40 s), and lights again only after
  Teams goes to Available and back to Busy.
- [ ] **Follow Teams off.** Untick `Follow Teams`, change Teams between
  Busy and Available. Expected: the sign does not change. Tick it again.
  Expected: the sign follows the current status at the next poll.
- [ ] **Restart keeps the sign-in.** Exit and start the app again.
  Expected: no sign-in prompt; the Teams status appears within about 20 s.
- [ ] **Sleep.** Sign on, put the PC to sleep. Expected: the sign goes off.
- [ ] **Wake while Busy.** Teams Busy, wake the PC. Expected: the sign comes
  back on shortly after waking.
- [ ] **Lock.** Sign on, lock the PC (Win+L). Expected: no change.
- [ ] **Sign out and in of Windows.** Expected: the sign goes off on sign
  out, and the app starts by itself after signing back in.
- [ ] **Cancelled shutdown.** Start a shutdown and cancel it (for example
  with an unsaved file open). Expected (accepted behaviour): the sign stays
  off and Teams no longer drives it until the PC next wakes from sleep or the
  app restarts; the button and a click still toggle it. Result: ______

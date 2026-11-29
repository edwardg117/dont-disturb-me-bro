# Before gifting (due Friday 4 December 2026)

1. Wire the LED circuit on the sign board (see **Real LED circuit** below).
2. Get the Application (client) ID and Directory (tenant) ID from the CTO and
   publish with them:
   `powershell -NoProfile -ExecutionPolicy Bypass -File windows/publish.ps1 -ClientId <client-id> -TenantId <tenant-id>`
   (the script ends with `Teams IDs: set`).
3. Do one real Teams sign-in with the published exe, ideally on a PC in the
   company tenant.
4. Run the owed checks below (both lists).
5. Copy the whole `publish/` folder (`DndTray.exe` and `appsettings.json`)
   to the recipient, with `docs/gift-setup.md`.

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

- [x] **Unit suite.** `dotnet test windows/DndSign.sln`. Expected: 188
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
  not connected`. Check the "!" can be seen at real tray size (100 % display
  scaling, normal taskbar); if it cannot, report it. Result: ______
- [ ] **Left-click toggles.** Each left-click on the icon turns the sign on
  or off, and the icon follows.
- [ ] **Menu items.** Right-click: `Turn sign on/off` (greyed out when the
  hub is missing), `Follow Teams` (ticked), the Teams status line (greyed
  out), `Sign in to Teams`, `Start with Windows` (ticked), `Exit`.
- [ ] **Sign unplugged.** Unplug the sign. Expected: the "!" icon and
  `Sign unreachable` within about 6 s. Replug: back to red or grey without a
  click.
- [ ] **Hub unplugged while the app runs.** Unplug the hub. Expected: no
  crash or error box, the "!" icon, `Button hub not connected`, toggle greyed
  out. Replug: recovers by itself within a few seconds.
- [ ] **App started before the hub.** Exit the app, unplug the hub, start the
  app, then plug the hub in. Expected: it connects by itself within a few
  seconds (the "!" goes away) without restarting the app.
- [ ] **Exit.** Sign on, then Exit. Expected: the icon disappears at once,
  the sign goes off, and no ghost icon is left in the tray (hover where it
  was).
- [ ] **Teams IDs.** Publish with
  `windows/publish.ps1 -ClientId <client-id> -TenantId <tenant-id>` (the CTO's
  Application (client) ID and Directory (tenant) ID), then start the
  published exe. Expected: the menu reads `Teams: not signed in`.
- [ ] **Sign in.** `Sign in to Teams`. Expected: the browser opens, sign-in
  works, and the menu shows the current status (e.g. `Teams: Available`).
- [ ] **Permission screen on first sign-in.** On the first sign-in with an
  account (ideally the company tenant), note whether Microsoft shows a
  permission/consent screen ("Read your presence information") and whether
  a normal user may accept it or it says an admin must approve. If admin
  approval is needed, the CTO must grant consent for the app registration
  before gifting. Result: ______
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
- [ ] **Lock and unlock keep a manual override.** Teams Busy, sign lit,
  click to turn it off. Lock the PC, wait over 20 s, unlock. Expected: the
  sign is still off (the override survives) and the menu has no `(paused)`.
- [ ] **Sign out and in of Windows.** Use the published exe (a debug build
  never registers start-with-Windows). Expected: the sign goes off on sign
  out, and the app starts by itself after signing back in.
- [ ] **Cancelled shutdown.** Signed in to Teams, Teams Busy, sign lit. Start
  a sign-out or shutdown and cancel it (for example with an unsaved file
  open). Expected (accepted behaviour): the sign goes off and Teams
  following is paused; the menu line reads e.g. `Teams: Busy (paused)` (only
  when a Teams status is shown; `not signed in` and the like get no
  `(paused)`). The button and a left-click still toggle the sign throughout.
  Following resumes, and `(paused)` disappears, when the PC is next unlocked,
  wakes from sleep, `Follow Teams` is unticked and ticked again, or the app
  restarts; after unlock or wake the sign follows Teams at once, after the
  re-tick at the next poll (within about 20 s). Check at least the unlock
  case. Result: ______

# Results from the hands-on run, 2026-11-29

Done with a person at the bench. These supersede the matching unchecked
items above.

- [x] **Button, five presses and a 3 s hold.** Six state changes logged for
  six presses; the hold counted once.
- [x] **C5 built-in LED polarity.** Lit when the hub reports `on=1`.
  `STATUS_LED_ACTIVE_LOW` is correct as shipped.
- [x] **Sign unplugged and replugged while on.** Hub reported `link=0` six
  seconds after the unplug and `link=1` when the sign returned; the light
  came back without a press.
- [x] **Hub on a charger.** The button toggles the sign with no PC.
- [x] **Sign reacts late when its port is unread (found and fixed).** Before:
  the sign's reply to each hub message arrived about 2 s late. After: seven
  of seven replies immediate, with the sign's port unread for 70 s.
- [x] **Hub mute after a physical plug-in (found and fixed).** Before: the hub
  ran and obeyed commands but sent nothing to the PC. After: it answers the
  first `HELLO` after a plug-in. Confirmed on one replug with the fix in
  place; re-check with the tray app (start the app after plugging the hub in).
- [ ] **Hub unplugged: sign off after 5 minutes.** Started but the result was
  not recorded.

Tray app (debug build), same day:

- [x] **Icon and tooltip.** Grey ring, `Do Not Disturb Sign — Off`.
- [x] **Left click toggles** the sign and the icon (red dot when on).
- [x] **Physical button updates the icon** within a second.
- [x] **Menu** has the six items in the planned order.
- [x] **Sign unplugged.** Orange badge and "sign unreachable" within about
  ten seconds; recovers on replug. The badge is clearly visible at tray size
  (the "!" inside it is not legible, the tooltip says which fault it is).
- [x] **Hub unplugged while the app runs.** "Button hub not connected", no
  crash, recovers by itself on replug. This also re-confirms the plug-in fix.
- [x] **Exit.** Icon removed with no ghost, sign turned off.
- [x] **Button with the app closed** still toggles the sign.
- [x] **App started before the hub.** Shows "not connected", then connects
  by itself when the hub is plugged in.

- [x] **Lock and unlock (Win + L).** Sign stayed on while locked and after
  unlock; no "(paused)"; the button still worked afterwards.
- [x] **Sleep and wake.** Sign turned off as the PC went to sleep and stayed
  off; after waking the app was connected, not paused, and a left click
  turned the sign on at once. Done without Teams, so the "Follow Teams
  re-tick after wake" part is still owed.

Published exe (`publish/DndTray.exe`), same day:

- [x] **Sign out and start with Windows.** Start with Windows was ticked on
  first run; the sign turned off at sign-out; after signing back in the app
  started by itself, connected to the hub and a left click turned the sign
  on. The start-up entry was removed from the test PC afterwards.

Still owed: everything unchecked in the lists above that is not covered here,
including the real LED circuit, the 5-minute sign timeout, the Teams sign-in
and the Teams side of sleep and unlock.

# Hub Bluetooth service (phone plan, Task 1), 2026-11-29

Branch `build/phone`. Hub flashed with the Bluetooth firmware (larger app
partition, `PartitionScheme=no_ota`); the sign's firmware is unchanged.

Sign link, measured with `tools/bench/link_soak.py`:

| Run | Sends | Acked | `link=0` | Longest ack gap |
|---|---|---|---|---|
| Old firmware, 120 s | 60 | 60 | 0 | 2.03 s |
| Bluetooth firmware, no phone, 120 s | 60 | 60 | 0 | 2.05 s |
| Bluetooth firmware, phone connected and subscribed, 600 s | 323 | 323 | 0 | 2.03 s |

- [x] **Flash and regression.** First flash with the new partition table
  kept the ESP-NOW pairing; `hub_serial_test.py COM3` ALL PASS; button
  toggles the sign at once.
- [x] **Pairing checks with nRF Connect on an Android phone** (all eight):
  "DND Sign" found; a wrong code fails and the hub advertises again; the
  right code pairs; State reads `00`/`01`; writing `01`/`00` switches the
  sign and `02` changes nothing; a button press arrives as a State
  notification; unplugging the sign turns Status to `00` within about 6 s
  and back to `01` on replug; reconnecting asks for no code.
- [x] **Button with a phone connected.** Well over ten presses during the
  600 s run, none delayed.
- [x] **Go/no-go: GO.** Zero link drops, 100 % acknowledged, longest gap
  about 2 s. The script does not itself prove the phone stayed connected for
  the whole run; that rests on the person watching the phone.

Not yet checked: a second phone while one is connected; out of range and
back; a stranger pairing without a code; a run of several hours.

# Phone app on a real phone (phone plan, Task 4), 2026-11-29

Release APK built from `1f6f0e5`, copied to an Android phone over USB and
installed from the file. "DND Sign" was forgotten in Bluetooth settings
first, so pairing started from nothing.

- [x] **First run.** Bluetooth permission prompt, "Looking for the hub",
  the code prompt, then "Connected" with the sign's real state.
- [x] **Toggle.** The button switches the sign both ways.
- [x] **Desk button.** The app follows a press on the hub.
- [x] **Sign unplugged.** "Sign unreachable", and back to "Connected" on
  replug.
- [x] **Hub unplugged.** "Hub not found", and it reconnects on replug with
  no code.
- [x] **Close and reopen.** Connected again with no code.
- [x] **Bluetooth off.** "Bluetooth is off" with a button that turns it
  back on.
- [x] **Cancel at the code prompt.** The app keeps retrying and shows
  "Pairing failed" with "Try again" after about a minute, not at once.
  Cancelling before the code prompt appears causes no problem.
- [x] **Try again after a cancel.** Up to about 30 s to find the hub, then
  the code prompt and "Connected".
- [x] **Appearance.** "DO NOT DISTURB" fits on one line inside the round
  button (screenshot checked).

Known and accepted: "Pairing failed" after a cancelled or wrong code takes
about a minute, because the phone does not report the failure directly and
the app falls back to counting three dropped connections.

Not yet checked: the tray app and the phone app running together; range
through a wall; a second phone.

# Final regression (phone plan, Task 5), 2026-11-29

Measured by the controller on the Bluetooth firmware:

- `hub_serial_test.py COM3`: ALL PASS (max reply latency 94 ms).
- `dotnet test windows/DndSign.sln`: 188 of 188 passed.
- `link_soak.py COM3 120`: sends=60 acks=60 link0=0 max_ack_gap=2.02 s.
  Whether the phone was connected during this run was not confirmed; the
  600 s run in the "Hub Bluetooth service" section is the one with a phone
  connected.
- `mobile/build-apk.ps1`: exit 0.

Still owed: range through a wall; tray app and phone app together; a second
phone.

- [x] **Range (2026-11-29).** Hub on the desk, phone in the next room: the
  toggle works through one wall. Distance not measured. Real use is through
  glass, which is the easier case.

- [x] **Retest after the hub's disconnect-reason change (`a9f5f29`),
  2026-11-29.** Hub reflashed; `hub_serial_test.py COM3` ALL PASS; 30 s soak
  15 of 15 acknowledged. On the phone, after forgetting the hub and
  cancelling at the code prompt, the app shows "Hub not found" for 10 to
  30 s and then prompts to pair again. Accepted by the author. Whether
  "Pairing failed" itself now appears sooner was not recorded.

- [x] **Real LED circuit on a breadboard (2026-11-29).** Wired by the
  author as described under "Real LED circuit" and reported working as
  expected. Not yet soldered or fitted in the sign. Brightness, the
  5-minute "hub unplugged" timeout with the real LEDs, and heat after a
  long run were not reported.

- [x] **Hub unplugged: sign off after 5 minutes (2026-11-29).** With the
  real LEDs on the breadboard, the sign stayed lit after the hub was
  unplugged and turned itself off after 5 minutes. Reported by the author.

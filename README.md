# dont-disturb-me-bro

A two-board "Do Not Disturb" desk sign. A button hub on your desk tells a
lit sign by the door whether you are busy. The boards talk over ESP-NOW
(no Wi-Fi network, no cloud).

- **Hub:** Seeed XIAO ESP32-C6 with a button, plugged into the PC by USB.
- **Sign:** Seeed XIAO ESP32-C5 driving the LEDs.

## Setup (Windows)

```powershell
winget install ArduinoSA.CLI
arduino-cli core update-index
arduino-cli core install esp32:esp32
python -m pip install -r tools/bench/requirements.txt
```

## Phone app (Android, `mobile/`)

A Flutter app that toggles the sign over Bluetooth LE. Android only, sideloaded.

Toolchain installed on the build PC (not on PATH; call it by full path):

| Item | Version | Location |
|---|---|---|
| Flutter (stable) | 3.50.1, Dart 3.14.0 | `C:\src\flutter` |
| Android SDK | platform 36, build-tools 36.0.0, platform-tools | `C:\src\android-sdk` |

```
cd mobile
C:\src\flutter\bin\flutter.bat pub get
C:\src\flutter\bin\flutter.bat test
C:\src\flutter\bin\flutter.bat analyze
C:\src\flutter\bin\flutter.bat build apk --debug
```

`minSdk` is 31 (Android 12) and the manifest declares `BLUETOOTH_SCAN` with
`neverForLocation` (plus `BLUETOOTH_CONNECT`), so no location permission is
needed and Location services can stay off.

Dependencies:

| Package | Licence | Use |
|---|---|---|
| `universal_ble` 3.4.2 | BSD-3-Clause | Bluetooth LE |
| `permission_handler` | MIT | Bluetooth permissions |

(`flutter_blue_plus` was tried first and dropped: it needs a paid licence for
for-profit use, and its Gradle script sends the app's package name, label and
version to an external URL on every build.)

### Building the APK

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File mobile/build-apk.ps1
```

The script runs `flutter test` (49 tests), then `flutter build apk --release`,
and copies the result to `publish/DndSign.apk` (about 43 MB; `publish/` is
git-ignored), printing its path and size. It uses `flutter` from PATH, or
`C:\src\flutter\bin\flutter.bat` if that is missing, and stops with an error
if the tests or the build fail. Copy the APK to the phone and open it there.

### Bluetooth protocol

The hub advertises as `DND Sign` whenever no phone is connected.

| Item | Value |
|---|---|
| Service UUID (advertised) | `f1bcaf76-36e2-44e0-a246-bbaddfa3274c` |
| State characteristic | `98b51522-63e8-44f9-b8c9-447bd5677d79`: read, write (with response), notify |
| Status characteristic | `a1613e03-b2b1-478d-8491-2aa9b2223322`: read, notify |

- State is exactly 1 byte, `0x00` off or `0x01` on (the hub's wanted state).
  A write of any other length or value is ignored.
- Status is exactly 1 byte, `0x00` sign unreachable or `0x01` link healthy.
- A write is acknowledged at once; the new state arrives as a notification,
  like every other change.
- Every read, write and subscription needs an encrypted, authenticated bond.
  The hub shows no screen, so the phone types the 6-digit `BLE_PASSKEY` (see
  Secrets) the first time. The bond is kept, so later connections ask for
  nothing.

### Coexistence with the sign link

ESP-NOW and Bluetooth share the hub's one radio, so this was measured
(`tools/bench/link_soak.py`, details in `docs/bench-checklist.md` under "Hub
Bluetooth service"): with a phone connected and subscribed for 600 s, all 323
sends were acknowledged, there were zero `link=0` and the longest gap was
about 2 s. The hub button stayed instant. Results from a real phone are in
"Phone app on a real phone" at the end of the same file.

### Known limitations

- Android 12 or newer only.
- Works only while the app is open on screen; there is no background service.
- One phone at a time.
- Bluetooth range has not been measured yet.
- The release APK is signed with the Flutter template's debug key. An update
  built on a different PC is signed with a different key, so the old app must
  be uninstalled first.
- After a cancelled or wrong code, "Pairing failed" takes about a minute to
  appear.

## Pins

| Board | Pad | GPIO | Use | Set in |
|---|---|---|---|---|
| Hub (C6) | D0 | 0 | button to GND, internal pull-up, pressed = LOW | `firmware/hub-c6/config.h` |
| Sign (C5) | D0 | 1 | LED driver, HIGH = on | `firmware/sign-c5/config.h` |
| Sign (C5) | built-in LED | 27 | mirrors the sign (`STATUS_LED_ACTIVE_LOW`) | `firmware/sign-c5/config.h` |

LED circuit: D0 → ~470 Ω → 2N3904 base; emitter → GND; 5V → 150 Ω → LED →
collector, one resistor per LED. As of 2026-11-28 this circuit is not yet
wired and the built-in LED's polarity is not yet confirmed by eye; both are
owed items in `docs/bench-checklist.md`.

## Secrets (MACs and keys)

Each board needs a git-ignored `secrets.h` next to its sketch. Copy the
example and fill it in:

```powershell
copy firmware\hub-c6\secrets.example.h firmware\hub-c6\secrets.h
copy firmware\sign-c5\secrets.example.h firmware\sign-c5\secrets.h
```

- `PEER_MAC` is the *other* board's Wi-Fi STA MAC: the hub's file gets the
  sign's MAC, the sign's file gets the hub's. The easiest way to read a
  board's MAC is to flash the pin probe to it: it prints
  `# mac=AA:BB:CC:DD:EE:FF` every 5 s (`capture.py <port> 10`). The hub and
  sign firmware print the same `# mac=` line once at boot.
- `DND_PMK` and `DND_LMK` are 16-byte ESP-NOW keys and must be identical in
  both files. Generate each one with:

  ```powershell
  python -c "import secrets; print(', '.join('0x%02X' % b for b in secrets.token_bytes(16)))"
  ```

- `BLE_PASSKEY` (hub only) is the 6-digit code a phone types to pair over
  Bluetooth; it goes on the gift card. The build refuses `123456` and anything
  outside 100000-999999. Pick one with:

  ```powershell
  python -c "import secrets; print(secrets.randbelow(900000) + 100000)"
  ```

New keys take effect only when both boards are reflashed; until then they
ignore each other.

## Build and flash

```powershell
# compile only
powershell -ExecutionPolicy Bypass -File tools/bench/build.ps1 -Sketch hub-c6 -Board c6
# compile and upload the hub, then the sign (find ports with: arduino-cli board list)
powershell -ExecutionPolicy Bypass -File tools/bench/build.ps1 -Sketch hub-c6 -Board c6 -Port COM3 -Upload
powershell -ExecutionPolicy Bypass -File tools/bench/build.ps1 -Sketch sign-c5 -Board c5 -Port COM4 -Upload
```

`-Sketch` is `hub-c6`, `sign-c5` or `probe/pin-probe`; `-Board` is `c6` or
`c5`. The script picks the FQBN with USB CDC on boot enabled, adds the
shared library `firmware/shared/DndShared`, and writes output to `build/`.
Close the tray app before uploading to the hub: it holds the port open.

The hub runs ESP-NOW and Bluetooth LE together, which is too big for the
default 1.2 MB app partition, so the `c6` FQBN also sets
`PartitionScheme=no_ota` (2 MB app, no over-the-air updates). NVS, which holds
the Bluetooth bonds, keeps the same place in flash.

## Bench tools

- `firmware/probe/pin-probe` prints the board's MAC every 5 s and which pad
  changes when you press the button (used to find `BUTTON_PIN`).
- `python tools/bench/capture.py COM3 10` prints serial output for 10
  seconds without resetting the board.
- `python tools/bench/hub_serial_test.py COM3` checks the hub's serial
  protocol with the sign powered (`--no-sign` if it is off: expects
  `link=0`). Add `--button` to finish by pressing the hub button when asked.
- `docs/bench-checklist.md` lists the hardware checks, done and owed.

## Timing

The hub sends the wanted state on every change and again every 2 s. It
reports `link=0` when the sign has not answered for 6 s. The sign turns off
after 5 minutes without hearing the hub. All three are in
`firmware/shared/DndShared/dnd_protocol.h`. Both boards start off at power-up;
nothing is saved to flash.

## Connecting from a PC

The hub's USB port is a serial port: 115200 baud, ASCII, one command per
`\n`-terminated line (`\r\n` is accepted). Commands are case-sensitive.

| PC sends | Hub replies |
|---|---|
| `HELLO` | `DND-HUB 1` |
| `GET` | one state line |
| `SET 1` / `SET 0` | one state line (`src=pc`), also when nothing changed |
| anything else | `ERR` |

State line: `STATE on=<0|1> link=<0|1> src=<boot|button|pc|phone>`, ending in
a single `\n`. The hub also sends a state line, unprompted, whenever `on` or
`link` changes (for example a button press). A `SET` that changes `on` gets
exactly one state line: the reply. Lines starting with `#` are logs; ignore
them. Lines longer than 63 characters, or containing a NUL byte, get `ERR`.

**Open the port with RTS low or the hub reboots.** The C6's built-in
USB-Serial/JTAG resets the chip when RTS is asserted, and pyserial's
defaults assert it (and DTR). Measured on 2026-11-28 (state `on=1` before
opening, then `GET` after):

| DTR at open | RTS at open | Hub |
|---|---|---|
| low | low | keeps state |
| high | low | keeps state |
| low | high | reboots (`on=0 src=boot`) |
| high | high (pyserial default) | reboots |

So: pyserial `ser.dtr = False; ser.rts = False` before `ser.open()` (see
`tools/bench/capture.py`); .NET `System.IO.Ports.SerialPort` with
`DtrEnable = false`, `RtsEnable = false` and `Handshake.None` (the defaults).
Never use RTS/CTS hardware handshake. Keep DTR low too.

**The boards are silent until a program speaks to them.** Neither board
sends anything over USB after power-up. The first byte a program sends turns
output on, so always send `HELLO` after opening and ignore anything that
arrives before its `DND-HUB 1` reply. If lines stop being collected (the
program has gone away), the board discards what is queued and goes silent
again until the next input. The hub never waits for the PC. The sign has no
commands; send it an empty line to see its logs (`tools/bench/capture.py`
does this, and the hub answers that line with `ERR`).

Why it works this way (found on the bench, 2026-11-29; the code is in
`firmware/shared/DndShared/dnd_log.h`):

- A board cannot tell whether a program has its port open, only that it is
  plugged in. Printing regardless filled the USB output buffer, and each
  print then blocked for up to about 2 s. The sign reacted to the button
  that late whenever its port was not being read.
- After a physical plug-in (not after a reset) the Arduino core's USB output
  did not start: replies were queued but never left the board. Restarting
  the output path when a program first speaks fixes it. A reset with the
  port already enumerated does not reproduce this, so test it by unplugging.

## Windows tray app

`windows/DndTray` is the tray app (C#, .NET 10 SDK, WinForms); tests are in
`windows/DndTray.Tests`.

```powershell
dotnet build windows/DndSign.sln
dotnet test windows/DndSign.sln
# also talk to the real hub (sign powered; never opens COM4, see DND_HW_SKIP)
$env:DND_HW = "1"; dotnet test windows/DndSign.sln --filter FullyQualifiedName~HardwareTests; Remove-Item Env:DND_HW
```

Publishing makes one self-contained `DndTray.exe` plus `appsettings.json`
in `publish/` at the repo root:

```powershell
# with Teams: the Entra app registration's IDs (both or neither, each a GUID)
powershell -NoProfile -ExecutionPolicy Bypass -File windows/publish.ps1 -ClientId <client-id> -TenantId <tenant-id>
# without IDs: keeps the IDs from the previous publish/appsettings.json, if it had any
powershell -NoProfile -ExecutionPolicy Bypass -File windows/publish.ps1
```

Teams needs the Application (client) ID and Directory (tenant) ID of the
Entra app registration (see the design spec). They are **not secrets**: the
app is a public client with no client secret, and anyone with the exe can
read them. They are still kept out of git: the script writes them only into
`publish/appsettings.json` (git-ignored) as `ClientId` and `TenantId`, never
into the tracked `windows/DndTray/appsettings.json`, which stays empty. The
script ends by printing the exe path, its size and whether the IDs are
`set` or `empty` (never the values), with a WARNING if they are empty. With
empty IDs the app still works, without Teams (`Teams: not set up`).

**Finding the hub (a deviation from the design).** The design planned to
pick the hub by its USB vendor/product ID first. The app does not filter by
USB ID: every 2 s until connected it lists all serial ports (sorted by name),
opens each in turn at 115200 baud with DTR and RTS low (giving up on an open
after 1 s), sends `HELLO`, and takes the first port that replies exactly
`DND-HUB 1` within 1 s, ignoring any other lines before it. Ports that fail
or stay silent are closed and skipped. So any other serial device on the PC
briefly receives a `HELLO` line while the app is looking for the hub.

Debug builds never write the start-up entry. A Release or published exe
writes `DndSign` under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`
each time it starts (untick **Start with Windows** to remove it). Settings are
in `%AppData%\DndSign`, the Teams sign-in in `%LocalAppData%\DndSign`.
`docs/gift-setup.md` is the card for the recipient.

### Known limitations

- Teams sign-in has not yet been tested against a real tenant.
- The exe is unsigned, so Windows SmartScreen may warn on first run; it is
  large (about 112 MB) because it bundles the .NET runtime.
- No app icon (the exe has the default icon; the tray icon is drawn at run
  time).
- No log file; failures show only in the tray icon and menu.
- A second Windows user signed in on the same PC sees `Button hub not
  connected`: the first user's app holds the serial port.
- The start-with-Windows entry stores the exe's full path and is rewritten
  only when the app starts. If the exe is moved after it has run, Windows
  keeps trying the old place at sign-in (and nothing starts) until the app
  is run once from the new place.

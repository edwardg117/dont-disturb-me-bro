# Do Not Disturb sign — design

Date: 2026-11-28

## Intent

A Secret Santa gift for the author's boss (the company CEO). A 3D-printed
"DO NOT DISTURB" sign sits on the desk outside his office and lights red when
he doesn't want to be disturbed. He can switch it from a button on his desk,
from his Windows PC, or from his phone, and it turns on by itself when
Microsoft Teams says he is on Do Not Disturb or in a meeting.

It is a gift, so it must work with almost no setup and must not need anything
from the company network.

## Goals

- One press of the desk button toggles the sign.
- A Windows system-tray app toggles the sign and shows its state.
- The tray app follows his Teams presence and lights the sign automatically.
- A phone app toggles the sign and shows its state.
- Works out of the box: plug in two USB cables, install one app, sign in once.

## Non-goals

- Code signing of the Windows app (deferred by the author).
- iPhone build. Android first; iPhone only once his phone is known and the
  author chooses to pay for an Apple developer account.
- Any use of office Wi-Fi, a cloud service of our own, or Home Assistant.
- Brightness, colours, animations or text other than a fixed red on/off.
- Battery operation. Both boards are USB powered.

## Anti-goals

- The sign showing the wrong state while the apps claim it is right.
- Teams and the manual controls fighting each other (sign flipping back
  seconds after he pressed the button).
- A stranger being able to flip his sign.
- Setup that needs IT, network credentials or a manual he has to read.

## Hardware (as given by the author)

| Part | Role |
|---|---|
| Seeed Studio XIAO ESP32-C6 | **Desk hub.** Already has a push button wired to it. Sits on his desk, plugged into his PC by a short USB-A to USB-C cable. |
| Seeed Studio XIAO ESP32-C5 | **Sign.** Sits outside the office, powered from USB-C. Drives three red LEDs through one 2N3904 NPN transistor. |
| 3 red LEDs, 2N3904 | Light the lettering. |
| Housing and sign face | 3D printed by the author. Out of scope here. |

The previous owner's button firmware (`Georgia - Kettle/transmitter/`) reads
the button on `BUTTON_PIN = 0` with the internal pull-up, pressed = LOW. On the
XIAO ESP32-C6 GPIO 0 is pad D0; confirm with a probe on the real board. The
board was first described as an ESP32-C3, but `esptool` identified it as an
ESP32-C6 on 2026-11-28, so the hub is a C6 throughout. The C6 may still
carry old firmware; it will be overwritten.

`Georgia - Kettle/` is the previous owner's original Bluetooth kettle project
(button transmitter, servo receiver, and CAD files for the enclosures). It is
reference only and git-ignored. It confirms the earlier firmware used the
Arduino ESP32 core and its BLE library.

`BoilKettle/` in the repo root is the previous owner's firmware for a
different board (an Apple HomeKit servo switch built on Arduino + HomeSpan).
It is reference only, contains Wi-Fi secrets, is git-ignored, and nothing is
reused from it.

## Approaches considered

**A. Desk hub on USB (chosen).** The tray app talks to the C6 over the USB
cable that powers it. The C6 relays to the C5 sign with ESP-NOW (direct
board-to-board radio). The phone talks Bluetooth LE to the C6. Nothing
depends on the PC having Bluetooth or on the company network, and the most
valuable feature (Teams) runs over a cable. Cost: button and phone only work
while the C6 has power from the PC.

**B. Everything over Bluetooth to the sign.** The C5 accepts Bluetooth
connections from the C6, PC and phone. Independent pieces, but it needs
Bluetooth on his desktop PC, the PC-to-sign link crosses the office wall, and
Windows Bluetooth from a background app is the least reliable link.

**C. Both boards on office Wi-Fi.** The sign serves a web page; no phone app
needed and iPhone works free. But he must put two gadgets on the company
Wi-Fi before the gift does anything, and it breaks under client isolation or
a password change.

The author picked A.

## How it works

```
 Phone app ──Bluetooth LE──┐
                           ▼
 Tray app ──USB serial──► C6 desk hub ──ESP-NOW──► C5 sign ──► 2N3904 ──► 3 LEDs
 (reads Teams presence)    ▲
                Button ────┘
```

### Where the state lives (author's assistant's call)

Every control goes through the C6, so **the C6 owns the wanted state** (on or
off). The C5 is a simple output: it does what the C6 last told it and reports
back. This replaces an earlier idea that the sign would hold the state.

- The C6 starts with the sign **off** at power-up. Nothing is saved to flash.
- The C5 starts **off** at power-up.
- The C6 sends the wanted state to the C5 on every change and repeats it as a
  heartbeat (about every 2 seconds). The C5 answers each message with its
  actual state. So a sign that was unplugged catches up within seconds.
- If the C5 hears nothing from the C6 for a while (suggest 5 minutes) it
  turns off, so the sign does not stay red overnight after the PC is shut
  down.
- The C6 tracks **link health**: healthy if the C5 answered recently
  (suggest within 6 seconds), otherwise "sign unreachable".

### Behaviour agreed with the author

- **Button:** each press toggles. Debounced.
- **Teams and manual take turns.** The tray app sends a command only when the
  Teams-derived state *changes* (and once when it starts or reconnects).
  A button press or app toggle therefore sticks until his Teams status next
  changes. He can turn the sign off mid-meeting and it stays off until the
  next change.
- **Teams states that light the sign (author's decision):** any time Teams
  shows him as Busy or Do Not Disturb. That covers calls, joined meetings,
  presenting, focus time, and calendar meetings or events marked busy even
  when he has not joined a call. In Graph terms: `availability` is `Busy`,
  `BusyIdle` (busy but away from the keyboard; assistant's call to include
  it) or `DoNotDisturb`. Everything else (Available, Away, Be Right Back, Offline)
  is off. Setting his status to Busy by hand also lights it.
- **He can see the state from inside:** tray icon is red when on, neutral
  when off, and shows a warning when the hub or sign is unreachable. The
  phone app shows the same three conditions.
- **Tray app:** starts with Windows, has a "Follow Teams" tick box (default
  on), a toggle item, and reconnects by itself when the C6 is replugged.
- **PC sleep and shutdown (assistant's call).** Many PCs keep USB ports
  powered when asleep or off, so the hub may keep running. The tray app
  therefore sends "off" when Windows suspends or shuts down, and re-applies
  the current Teams state when it resumes. Locking the PC changes nothing,
  because he may lock it during an in-person meeting. The hub itself never
  turns the sign off just because the PC app went away, so the button keeps
  working without the app.
- **Security:** the two boards only accept each other (fixed peer addresses
  and an encryption key set at flash time). The phone must pair once using a
  6-digit code that ships on a card with the gift.

## Components

### 1. Shared protocol

Three small interfaces. Exact encoding is the builder's choice within these
constraints.

**ESP-NOW, C6 ↔ C5.** Fixed 2.4 GHz channel (the C6 is 2.4 GHz only), peers
registered by MAC address, ESP-NOW encryption enabled. Two messages:
`SET {on, seq}` from C6 and `STATE {on, seq}` reply from C5. One shared
header file defines both, used by both firmwares.

**USB serial, tray app ↔ C6.** Line-based text over the C6's built-in USB
serial port. Needs: an identify handshake with a protocol version (so the app
can find the right COM port and reject anything else), set on/off, query, and
unsolicited state lines from the C6 whenever the wanted state or link health
changes (so a button press updates the tray icon at once). State lines carry:
wanted on/off, link healthy or not, and what caused the last change
(button, PC, phone).

**Bluetooth LE, phone ↔ C6.** One custom GATT service with:
a state characteristic (read, write, notify: on/off) and a status
characteristic (read, notify: link health). Both require an encrypted, bonded
connection using a static 6-digit passkey.

### 2. C6 desk-hub firmware

- Reads the button, owns the wanted state, runs the ESP-NOW heartbeat, the
  USB serial protocol and the BLE service, all at once.
- A change from any source updates the wanted state, is sent to the C5, and
  is reported to both the serial port and BLE subscribers.
- Must keep working with no PC app running and no phone connected.

### 3. C5 sign firmware

- Listens for `SET`, drives the LED GPIO, replies `STATE`.
- Turns off on power-up and after the silence timeout.
- LED circuit: GPIO → base resistor → 2N3904 base; emitter to ground; each
  LED with its own series resistor between the supply and the collector.

### 4. Windows tray app

- C# on .NET 10 (already installed on the author's machine), a tray-only
  Windows app with no main window. Single self-contained exe, unsigned.
- **Device link:** finds the C6 among COM ports by USB ID plus the identify
  handshake, keeps the port open, reconnects on unplug/replug.
- **Teams presence:** Microsoft Graph `GET /me/presence` with the delegated
  `Presence.Read` permission, signed in with MSAL (interactive once, silent
  afterwards, token cache protected per Windows user). Polled (suggest every
  15–30 seconds). An Entra app registration (single tenant, public client)
  supplies the client ID and tenant ID, kept in a config file next to the
  exe, not hard-coded. The boss is an Entra admin and can grant consent if
  the tenant requires it.
- **Presence → wanted state** is a pure function, unit tested, and
  edge-triggered as described under Behaviour.
- **If sign-in is missing or Graph fails:** manual control keeps working, the
  menu shows "Teams: not signed in" or "Teams: unavailable", and the sign is
  left as it is.
- Settings (Follow Teams, start with Windows) persist per user.

### 5. Phone app

- Flutter, one codebase, Android build only for now (sideloaded APK).
- One screen: a large on/off toggle, the sign state, and connection status
  (connected / hub not found / sign unreachable).
- First run: scan for the hub, pair with the 6-digit code. Afterwards it
  reconnects automatically when opened.
- Only works within Bluetooth range of the C6 on his desk.

## Build order

1. **Firmware for both boards** and the shared protocol: button, ESP-NOW and
   USB serial. Result: the button toggles the sign. This alone is a giftable
   product.
2. **Tray app** with manual control, then Teams presence.
3. **Phone control:** the Bluetooth LE service on the C6, then the Android
   app. Kept last and separate so it cannot put steps 1 and 2 at risk, and so
   it can be dropped or deferred if his phone turns out to be an iPhone.

His PC can run an unsigned exe (confirmed by the author). If tenant
conditional access blocks the sign-in, he is the Entra admin and can allow
it.

Later, not in this design: code signing; a GitHub Actions workflow that
builds the exe when a release is tagged; an iPhone build.

## Repository layout (assistant's call)

```
firmware/
  shared/        protocol header used by both boards
  hub-c6/        desk hub
  sign-c5/       sign
windows/         tray app + tests
mobile/          Flutter app
docs/
BoilKettle/      git-ignored reference, not part of the project
```

Per-device secrets (peer MAC addresses, ESP-NOW key, BLE passkey) live in a
git-ignored header with a committed example file, the same pattern
`BoilKettle/secrets.example.h` uses.

## Testing

- **Unit tests (no hardware):** presence → wanted-state mapping and its
  edge-triggering; serial line parsing in the tray app; protocol
  encode/decode.
- **Bench checklist (hardware):** button toggles sign; unplug and replug the
  sign and it catches up; unplug the hub and the sign times out to off; tray
  icon tracks button presses; replugging the hub reconnects the tray app;
  manual off during a Teams call sticks until the call ends; phone pairs only
  with the right code; ESP-NOW and BLE work at the same time on the C6; range
  through a wall.

## Left to the builder

- Firmware framework and build tool. Suggestion: Arduino core for ESP32 with
  `arduino-cli`, since both XIAO boards are documented for it. **Check first
  that the installed core version supports the ESP32-C5**, including BLE and
  ESP-NOW, and read current documentation rather than relying on memory.
  ESP-IDF is the fallback. Neither is installed on the author's machine yet,
  nor is Flutter.
- GPIO choice on the C5 for the LED driver; finding the button pin on the C6
  (ask the author, or probe); pull-up and active level.
- Resistor values, once the author confirms the LEDs' forward voltage and
  whether they are fed from 5 V or 3.3 V.
- Opening the C6's USB serial port from Windows can reset the board through
  the DTR/RTS lines. Make sure connecting the tray app does not reboot the
  hub.
- ESP-NOW and BLE share one radio on the C6. Confirm coexistence early.
- Exact timings, message encoding, BLE UUIDs, icon artwork, app wording.
- How to register the app with Windows start-up, and the settings location.

## Deadline and hardware

- The Secret Santa is **Friday 4 December 2026**. Steps 1 and 2 of the build
  order must be done by then. Step 3 (phone) ships with the gift only if
  there is time; otherwise it follows later.
- Both boards are with the author and can be plugged into the development PC,
  so each step is verified on real hardware as it is built.
- Whether the LED and transistor circuit is wired yet, which C5 pin it uses,
  and whether the LEDs run from 5 V or 3.3 V is to be confirmed with the
  author at the start of step 1.

## Entra app registration

Microsoft only lets an app read someone's Teams presence if the app
identifies itself with an ID issued by an Entra app registration. It is a
one-off, roughly five-minute form with no secret or cost involved. The author
arranges it before the gift is given so the boss only has to sign in.

**The company CTO will create it in the company tenant** (author's decision):

- Single tenant, name such as "Do Not Disturb Sign".
- Platform "Mobile and desktop applications" with redirect URI
  `http://localhost`.
- Microsoft Graph delegated permission `Presence.Read` (plus the default
  `User.Read`), ideally with admin consent granted so the boss sees no
  consent prompt.
- No client secret.
- The CTO sends back the Application (client) ID and Directory (tenant) ID,
  which go in the tray app's config file.

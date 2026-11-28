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

## Build and flash

```powershell
# compile only
powershell -ExecutionPolicy Bypass -File tools/bench/build.ps1 -Sketch hub-c6 -Board c6
# compile and upload (find the port with: arduino-cli board list)
powershell -ExecutionPolicy Bypass -File tools/bench/build.ps1 -Sketch sign-c5 -Board c5 -Port COM7 -Upload
```

`-Sketch` is `hub-c6`, `sign-c5` or `probe/pin-probe`; `-Board` is `c6` or
`c5`. The script picks the FQBN with USB CDC on boot enabled and writes
output to `build/`.

## Bench tools

- `firmware/probe/pin-probe` prints the board's MAC (`# mac=...`) and which
  pad changes when you press the button. Use it to fill in `BUTTON_PIN` in
  `firmware/hub-c6/config.h`.
- `python tools/bench/capture.py COM5 10` prints serial output for 10
  seconds without resetting the board.

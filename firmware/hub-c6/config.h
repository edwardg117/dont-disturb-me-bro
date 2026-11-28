// Hub (XIAO ESP32-C6) pin configuration.
#pragma once

// GPIO the button is wired to: pad D0 (GPIO 0).
// Confirmed with the pin probe on 2026-11-28: three presses, each 1 -> 0 -> 1.
#define BUTTON_PIN 0

// true: the pad reads 0 while the button is pressed (INPUT_PULLUP wiring).
#define BUTTON_ACTIVE_LOW true

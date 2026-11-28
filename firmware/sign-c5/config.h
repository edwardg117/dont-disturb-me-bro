// Sign (XIAO ESP32-C5) pin configuration.
#pragma once

// GPIO that drives the LED transistor: pad D0 (GPIO 1). Active high:
// HIGH turns the 2N3904 on and lights the LEDs.
// Not wired yet as of 2026-11-28 (pad agreed with the author).
#define LED_PIN 1

// The board's built-in LED mirrors the sign so it can be seen without the
// LED circuit. GPIO 27 in the core 3.3.12 XIAO_ESP32C5 variant.
#define STATUS_LED_PIN LED_BUILTIN

// true: the built-in LED lights when its pin is LOW. Polarity not yet
// confirmed by eye; the test pattern is 200 ms on / 1800 ms off so the short
// flash shows which level is "on".
#define STATUS_LED_ACTIVE_LOW true

// Non-blocking USB serial output shared by the hub and the sign.
//
// A board cannot tell whether a program has its USB port open, only that it
// is plugged in. Printing regardless fills the core's TX ring whenever nothing
// is reading, and that goes wrong in two ways seen on the bench:
//   - with the default TX timeout each print then blocks loop() for up to
//     ~2 s (the sign reacted late);
//   - after a physical plug-in the full ring never starts draining when a
//     program finally opens the port, so the board stays mute until reset.
//
// So the boards only talk to a program that has spoken first:
//   - output is off at boot;
//   - dndSerialHeard() turns it on (call it when input arrives);
//   - if a line no longer fits, the listener has gone: the queued output is
//     discarded and output turns off again until the next input.
// Nothing here ever blocks.
#pragma once

#include <Arduino.h>
#include <stdarg.h>

#define DND_SERIAL_BUF_SIZE 1024  // USB CDC TX ring and RX queue

inline bool& dndTalking() {
  static bool talking = false;
  return talking;
}

// Call instead of Serial.begin().
inline void dndSerialBegin() {
  Serial.setTxBufferSize(DND_SERIAL_BUF_SIZE);
  Serial.setRxBufferSize(DND_SERIAL_BUF_SIZE);
  Serial.begin(115200);
  Serial.setTxTimeoutMs(0);  // a write takes what fits and returns at once
}

// A program on the PC has sent something: it is listening.
//
// Starting to talk also restarts the core's TX path. After a physical plug-in
// the core believes it is connected but its TX interrupt is idle, and data
// queued by write() then never leaves the board (seen on the bench: replies
// queued, zero bytes delivered, until the ring overflowed and was flushed).
// With a TX timeout of 0, flush() returns at once, empties the ring (boot
// noise from the core included) and marks the link not connected; the core's
// not-connected write path re-arms the interrupt on every write, which is
// what gets output moving.
inline void dndSerialHeard() {
  if (dndTalking()) return;
  dndTalking() = true;
  Serial.flush();
}

// Queues one whole line while a program is listening; otherwise drops it.
inline void dndWriteLine(const char* s, size_t len) {
  if (len == 0 || !dndTalking()) return;
  if (Serial.availableForWrite() < (int)len) {
    // Nobody is collecting. With a TX timeout of 0, flush() returns at once
    // and discards the queued output, so the next listener starts clean.
    dndTalking() = false;
    Serial.flush();
    return;
  }
  Serial.write((const uint8_t*)s, len);
}

inline void dndWriteLine(const char* s) { dndWriteLine(s, strlen(s)); }

// printf for '#' log lines; fmt must end with a newline.
inline void dndLogf(const char* fmt, ...) {
  char buf[96];
  va_list ap;
  va_start(ap, fmt);
  int n = vsnprintf(buf, sizeof buf, fmt, ap);
  va_end(ap);
  if (n <= 0) return;
  if ((size_t)n >= sizeof buf) {  // truncated: keep it one terminated line
    n = sizeof buf - 1;
    buf[n - 1] = '\n';
  }
  dndWriteLine(buf, n);
}

// Non-blocking USB serial output shared by the hub and the sign.
//
// The boards' USB CDC port (HWCDC) otherwise waits up to 20 x 100 ms per
// write once its TX ring is full, which happens whenever the board is plugged
// into a PC and nothing is reading the port. That stalls loop(): the hub's
// heartbeat slips and the sign reacts late. With a TX timeout of 0 a write
// takes what fits and returns at once, and dndWriteLine() drops a whole line
// rather than queue part of one.
#pragma once

#include <Arduino.h>
#include <stdarg.h>

#define DND_SERIAL_BUF_SIZE 1024  // USB CDC TX ring and RX queue

// Call instead of Serial.begin().
inline void dndSerialBegin() {
  Serial.setTxBufferSize(DND_SERIAL_BUF_SIZE);
  Serial.setRxBufferSize(DND_SERIAL_BUF_SIZE);
  Serial.begin(115200);
  Serial.setTxTimeoutMs(0);
}

// Queues one whole line, or drops it if the TX ring cannot take all of it.
// Never blocks. Never call Serial.flush(): with a TX timeout of 0 it discards
// the TX buffer.
inline void dndWriteLine(const char* s, size_t len) {
  if (len == 0 || Serial.availableForWrite() < (int)len) return;
  Serial.write((const uint8_t*)s, len);
}

inline void dndWriteLine(const char* s) { dndWriteLine(s, strlen(s)); }

// printf for '#' log lines; fmt must end with '\n'.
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

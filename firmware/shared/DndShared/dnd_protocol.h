// Wire format shared by the hub (XIAO ESP32-C6) and the sign (XIAO ESP32-C5).
#pragma once
#include <stddef.h>
#include <stdint.h>
#include <string.h>

#define DND_MAGIC 0xD7
#define DND_SET 1    // hub -> sign: wanted state
#define DND_STATE 2  // sign -> hub: actual state, echoes the SET's seq

// Fixed 2.4 GHz Wi-Fi channel for ESP-NOW on both boards.
#define DND_CHANNEL 1

#define HEARTBEAT_MS 2000      // hub resends SET this often
#define LINK_TIMEOUT_MS 6000   // link healthy if a STATE arrived within this
#define SIGN_SILENCE_MS 300000 // sign turns off after this without a valid SET

struct __attribute__((packed)) DndMsg {
  uint8_t magic;  // DND_MAGIC
  uint8_t type;   // DND_SET or DND_STATE
  uint8_t on;     // 0 or 1
  uint32_t seq;   // hub increments per SET; sign echoes it
};

// True if data is exactly one DndMsg with the right magic and type and a
// 0/1 "on" field. Anything else is dropped silently by the caller.
inline bool dndValid(const uint8_t* data, size_t len, uint8_t expectedType) {
  if (data == nullptr || len != sizeof(DndMsg)) return false;
  DndMsg m;
  memcpy(&m, data, sizeof m);
  return m.magic == DND_MAGIC && m.type == expectedType && m.on <= 1;
}

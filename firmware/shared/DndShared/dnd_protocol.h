// Wire format shared by the hub (XIAO ESP32-C6) and the sign (XIAO ESP32-C5).
#pragma once
#include <stddef.h>
#include <stdint.h>
#include <stdio.h>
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

// --- Bluetooth LE (hub <-> phone) -------------------------------------------
// State: 1 byte, 0x00 off / 0x01 on (the hub's wanted state); read, write
// with response, notify. Any other length or value written is ignored.
// Status: 1 byte, 0x00 sign unreachable / 0x01 link healthy; read, notify.
// Every access needs an encrypted, authenticated (passkey, MITM) bond.

#define DND_BLE_NAME "DND Sign"
#define DND_BLE_SERVICE_UUID "f1bcaf76-36e2-44e0-a246-bbaddfa3274c"
#define DND_BLE_STATE_UUID "98b51522-63e8-44f9-b8c9-447bd5677d79"
#define DND_BLE_STATUS_UUID "a1613e03-b2b1-478d-8491-2aa9b2223322"

// --- USB serial protocol (hub <-> PC) ---------------------------------------
// 115200 baud, ASCII, one command per '\n'-terminated line, case-sensitive.

enum DndCmd { CMD_HELLO, CMD_GET, CMD_SET_ON, CMD_SET_OFF, CMD_UNKNOWN };

#define DND_HELLO_REPLY "DND-HUB 1"

// line is one received line without its terminator ('\n', or '\r\n').
// Anything that is not exactly a known command is CMD_UNKNOWN.
inline DndCmd dndParseLine(const char* line) {
  if (line == nullptr) return CMD_UNKNOWN;
  if (strcmp(line, "HELLO") == 0) return CMD_HELLO;
  if (strcmp(line, "GET") == 0) return CMD_GET;
  if (strcmp(line, "SET 1") == 0) return CMD_SET_ON;
  if (strcmp(line, "SET 0") == 0) return CMD_SET_OFF;
  return CMD_UNKNOWN;
}

// Writes "STATE on=<0|1> link=<0|1> src=<src>\n" (terminator included, so the
// line can go out in one write). Returns what snprintf returns.
inline int dndFormatState(char* out, size_t n, bool on, bool link, const char* src) {
  return snprintf(out, n, "STATE on=%d link=%d src=%s\n", on ? 1 : 0, link ? 1 : 0, src);
}

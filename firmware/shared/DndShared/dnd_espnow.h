// Encrypted unicast ESP-NOW peer shared by the hub and the sign.
// Built on the Arduino ESP_NOW library of esp32 core 3.3.12.
#pragma once

#include "dnd_log.h"
#include <Arduino.h>
#include <WiFi.h>
#include <ESP32_NOW.h>
#include <esp_wifi.h>

#include "dnd_protocol.h"

// Puts the radio in STA mode (no network), pinned to 2.4 GHz channel
// DND_CHANNEL, and starts ESP-NOW with the shared primary master key.
inline bool dndRadioBegin(const uint8_t pmk[16]) {
  WiFi.mode(WIFI_STA);  // never WiFi.begin(): no network connection
  while (!WiFi.STA.started()) delay(10);
  // The C5 is dual-band; without this it may sit on a 5 GHz channel.
  // On 2.4 GHz-only chips (C6) this is a no-op that returns true.
  if (!WiFi.setBandMode(WIFI_BAND_MODE_2G_ONLY)) return false;
  if (WiFi.setChannel(DND_CHANNEL) != ESP_OK) return false;
  return ESP_NOW.begin(pmk);
}

// Boot line both boards print, e.g. "# mac=AA:BB:CC:DD:EE:FF channel=1 band=2g".
// The mac is the STA MAC the other board must have as PEER_MAC.
inline void dndLogRadio() {
  Serial.printf("# mac=%s channel=%u band=%s\n", WiFi.macAddress().c_str(), WiFi.channel(),
                WiFi.getBand() == WIFI_BAND_2G ? "2g" : "5g");
}

class DndPeer : public ESP_NOW_Peer {
public:
  // lmk is copied by ESP_NOW_Peer; a non-null lmk makes the peer encrypted.
  DndPeer(const uint8_t mac[6], const uint8_t lmk[16])
    : ESP_NOW_Peer(mac, DND_CHANNEL, WIFI_IF_STA, lmk) {}

  // Registers the peer with ESP-NOW. Call after dndRadioBegin().
  bool begin() { return add(); }

  bool sendMsg(const DndMsg& msg) {
    return send(reinterpret_cast<const uint8_t*>(&msg), sizeof msg) == sizeof msg;
  }

  // fn runs in the Wi-Fi task, only for messages that pass dndValid() with
  // the type this board expects (the hub expects STATE, the sign SET).
  void setHandler(void (*fn)(const DndMsg&), uint8_t expectedType) {
    handler = fn;
    expected = expectedType;
  }

  void onReceive(const uint8_t* data, size_t len, bool broadcast) override {
    if (broadcast || handler == nullptr || !dndValid(data, len, expected)) return;
    DndMsg msg;
    memcpy(&msg, data, sizeof msg);
    handler(msg);
  }

  void onSent(bool) override {}

private:
  void (*handler)(const DndMsg&) = nullptr;
  uint8_t expected = 0;
};

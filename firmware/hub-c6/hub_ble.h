// Bluetooth LE service for the phone (protocol in dnd_protocol.h).
//
// The only file in the hub that includes the BLE library (esp32 core 3.3.12,
// NimBLE backend on the C6). Every read, write and subscription needs an
// encrypted, authenticated bond made with a static 6-digit passkey that the
// hub "displays" (IO capability display-only) and the phone types in.
//
// The library calls our callbacks from the Bluetooth host task. They never
// touch the hub's state and never write to Serial: they validate, push to a
// FreeRTOS queue without waiting, and return. loop() drains the queues with
// hubBlePollWrite(), which also writes the "# ble ..." log lines.
#pragma once

#include <Arduino.h>
#include <BLEDevice.h>
#include <BLEServer.h>
#include <BLESecurity.h>
#include <dnd_log.h>
#include <dnd_protocol.h>

#define HUB_BLE_WRITE_QUEUE_LEN 4  // valid phone writes not yet applied
#define HUB_BLE_EVENT_QUEUE_LEN 8  // log events not yet written

enum HubBleEvent : uint8_t { HUB_BLE_CONNECT, HUB_BLE_DISCONNECT, HUB_BLE_AUTH_OK, HUB_BLE_AUTH_FAILED };

inline QueueHandle_t& hubBleWrites() {
  static QueueHandle_t q = nullptr;
  return q;
}

inline QueueHandle_t& hubBleEvents() {
  static QueueHandle_t q = nullptr;
  return q;
}

inline BLECharacteristic*& hubBleStateChr() {
  static BLECharacteristic* c = nullptr;
  return c;
}

inline BLECharacteristic*& hubBleStatusChr() {
  static BLECharacteristic* c = nullptr;
  return c;
}

// Last value given to hubBleReport(); what State reads as. Written by loop(),
// read by the Bluetooth task.
inline volatile uint8_t& hubBleStateValue() {
  static volatile uint8_t v = 0;
  return v;
}

inline void hubBlePushEvent(HubBleEvent e) {
  if (hubBleEvents() != nullptr) xQueueSend(hubBleEvents(), &e, 0);  // full: drop the log line
}

class HubBleServerCallbacks : public BLEServerCallbacks {
public:
  void onConnect(BLEServer*, ble_gap_conn_desc*) override { hubBlePushEvent(HUB_BLE_CONNECT); }

  // Advertising stops when a phone connects, so only one is connected at a
  // time; start it again so the next phone (or this one) can find the hub.
  void onDisconnect(BLEServer* server, ble_gap_conn_desc*) override {
    hubBlePushEvent(HUB_BLE_DISCONNECT);
    server->startAdvertising();
  }
};

// Replaces every library default, several of which print to Serial (one
// prints the passkey).
class HubBleSecurityCallbacks : public BLESecurityCallbacks {
public:
  explicit HubBleSecurityCallbacks(BLEServer* server) : server(server) {}

  uint32_t onPassKeyRequest() override { return BLESecurity::getPassKey(); }  // not used: display-only
  void onPassKeyNotify(uint32_t) override {}  // the code is on the gift card, never shown
  bool onSecurityRequest() override { return true; }
  bool onConfirmPIN(uint32_t) override { return false; }  // numeric comparison is not offered
  bool onAuthorizationRequest(uint16_t, uint16_t, bool) override { return false; }  // no _AUTHOR flags

  void onAuthenticationComplete(ble_gap_conn_desc*) override {}

  // Called for every encryption change, successful or not. An encrypted link
  // that is not authenticated (Just Works, no passkey) counts as a failure.
  // Either way a failed phone is dropped so the hub advertises again.
  void onAuthenticationComplete(ble_gap_conn_desc* desc, int status) override {
    bool ok = status == 0 && desc != nullptr && desc->sec_state.encrypted && desc->sec_state.authenticated;
    hubBlePushEvent(ok ? HUB_BLE_AUTH_OK : HUB_BLE_AUTH_FAILED);
    if (!ok && desc != nullptr) server->disconnect(desc->conn_handle, BLE_ERR_AUTH_FAIL);  // 0x05, the reason the app waits for
  }

private:
  BLEServer* server;
};

class HubBleStateCallbacks : public BLECharacteristicCallbacks {
public:
  // Runs just before the library copies the value out, so a read always sees
  // the reported state even if it raced with onWrite() restoring it.
  void onRead(BLECharacteristic* chr, ble_gap_conn_desc*) override {
    uint8_t reported = hubBleStateValue();
    chr->setValue(&reported, 1);
  }

  // The library has already stored the written bytes as the value. Put the
  // reported state back, so State only ever reads as what the hub reported;
  // a valid change arrives as a notification once loop() has applied it.
  void onWrite(BLECharacteristic* chr, ble_gap_conn_desc*) override {
    size_t len = chr->getLength();
    uint8_t v = len == 1 ? chr->getData()[0] : 0xFF;
    uint8_t reported = hubBleStateValue();
    chr->setValue(&reported, 1);
    if (v <= 1 && hubBleWrites() != nullptr) {
      bool on = v == 1;
      xQueueSend(hubBleWrites(), &on, 0);  // full: drop it, the phone sees no change
    }
  }
};

// Starts the server and advertising. Call once, after the Wi-Fi radio is up.
inline bool hubBleBegin(uint32_t passkey) {
  hubBleWrites() = xQueueCreate(HUB_BLE_WRITE_QUEUE_LEN, sizeof(bool));
  hubBleEvents() = xQueueCreate(HUB_BLE_EVENT_QUEUE_LEN, sizeof(HubBleEvent));
  if (hubBleWrites() == nullptr || hubBleEvents() == nullptr) return false;

  if (!BLEDevice::init(DND_BLE_NAME)) return false;

  BLESecurity::setPassKey(true, passkey);
  BLESecurity::setCapability(ESP_IO_CAP_OUT);              // display only
  BLESecurity::setAuthenticationMode(true, true, true);    // bonding, MITM, secure connections

  BLEServer* server = BLEDevice::createServer();
  if (server == nullptr) return false;
  server->setCallbacks(new HubBleServerCallbacks());
  BLEDevice::setSecurityCallbacks(new HubBleSecurityCallbacks(server));

  BLEService* service = server->createService(DND_BLE_SERVICE_UUID);
  if (service == nullptr) return false;

  // On NimBLE the _AUTHEN flags are enforced by the stack: an access without
  // an authenticated (MITM) encrypted link is refused before any callback.
  BLECharacteristic* state = service->createCharacteristic(
    DND_BLE_STATE_UUID, BLECharacteristic::PROPERTY_READ | BLECharacteristic::PROPERTY_WRITE |
                          BLECharacteristic::PROPERTY_NOTIFY | BLECharacteristic::PROPERTY_READ_AUTHEN |
                          BLECharacteristic::PROPERTY_WRITE_AUTHEN);
  BLECharacteristic* status = service->createCharacteristic(
    DND_BLE_STATUS_UUID, BLECharacteristic::PROPERTY_READ | BLECharacteristic::PROPERTY_NOTIFY |
                           BLECharacteristic::PROPERTY_READ_AUTHEN);
  if (state == nullptr || status == nullptr) return false;
  state->setCallbacks(new HubBleStateCallbacks());

  uint8_t zero = 0;
  state->setValue(&zero, 1);
  status->setValue(&zero, 1);
  hubBleStateChr() = state;
  hubBleStatusChr() = status;

  service->start();
  BLEAdvertising* adv = BLEDevice::getAdvertising();
  adv->addServiceUUID(DND_BLE_SERVICE_UUID);
  adv->setScanResponse(true);  // the 128-bit UUID and the name do not both fit in one packet
  BLEDevice::startAdvertising();
  return true;
}

// True once per valid phone write, oldest first, with the wanted state in
// *on. Also writes any pending "# ble ..." log lines. Never blocks.
inline bool hubBlePollWrite(bool* on) {
  HubBleEvent e;
  while (hubBleEvents() != nullptr && xQueueReceive(hubBleEvents(), &e, 0) == pdTRUE) {
    switch (e) {
      case HUB_BLE_CONNECT: dndWriteLine("# ble connect\n"); break;
      case HUB_BLE_DISCONNECT: dndWriteLine("# ble disconnect\n"); break;
      case HUB_BLE_AUTH_OK: dndWriteLine("# ble auth ok\n"); break;
      case HUB_BLE_AUTH_FAILED: dndWriteLine("# ble auth failed\n"); break;
    }
  }
  return hubBleWrites() != nullptr && xQueueReceive(hubBleWrites(), on, 0) == pdTRUE;
}

// Stores both values and notifies subscribed phones of whichever changed
// (notify() skips links that are not encrypted). Safe with no phone
// connected, and does nothing if hubBleBegin() failed.
inline void hubBleReport(bool on, bool link) {
  static int lastOn = -1, lastLink = -1;  // -1: nothing reported yet
  BLECharacteristic* state = hubBleStateChr();
  BLECharacteristic* status = hubBleStatusChr();
  if (state == nullptr || status == nullptr) return;
  uint8_t s = on ? 1 : 0;
  uint8_t l = link ? 1 : 0;
  hubBleStateValue() = s;
  state->setValue(&s, 1);
  status->setValue(&l, 1);
  if (lastOn != s) state->notify();
  if (lastLink != l) status->notify();
  lastOn = s;
  lastLink = l;
}

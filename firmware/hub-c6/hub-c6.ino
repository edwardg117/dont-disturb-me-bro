// Hub (XIAO ESP32-C6). Temporary link driver: sends SET alternating on/off
// every 2 s over encrypted ESP-NOW and logs each STATE the sign returns.
#include <dnd_espnow.h>

#include "secrets.h"  // PEER_MAC (sign), DND_PMK, DND_LMK

static DndPeer sign(PEER_MAC, DND_LMK);
static QueueHandle_t rxQueue;
static uint32_t seq = 0;
static uint32_t lastSendMs = 0;
static bool wantOn = false;

// Runs in the Wi-Fi task: hand the message to loop().
static void onState(const DndMsg& msg) {
  xQueueSend(rxQueue, &msg, 0);
}

void setup() {
  Serial.begin(115200);
  Serial.println("# hub-c6 boot");

  rxQueue = xQueueCreate(8, sizeof(DndMsg));
  if (!dndRadioBegin(DND_PMK) || !sign.begin()) {
    Serial.println("# error radio");
  }
  sign.setHandler(onState, DND_STATE);
  dndLogRadio();
}

void loop() {
  if (millis() - lastSendMs >= HEARTBEAT_MS) {
    lastSendMs = millis();
    wantOn = !wantOn;
    DndMsg msg = {DND_MAGIC, DND_SET, (uint8_t)wantOn, ++seq};
    bool ok = sign.sendMsg(msg);
    Serial.printf("# send on=%u seq=%lu%s\n", msg.on, (unsigned long)msg.seq, ok ? "" : " failed");
  }

  DndMsg msg;
  if (xQueueReceive(rxQueue, &msg, pdMS_TO_TICKS(10)) == pdTRUE) {
    Serial.printf("# ack on=%u seq=%lu\n", msg.on, (unsigned long)msg.seq);
  }
}

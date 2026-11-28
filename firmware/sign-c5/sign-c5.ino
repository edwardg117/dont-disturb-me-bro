// Sign (XIAO ESP32-C5): receives SET from the hub over encrypted ESP-NOW,
// drives the LED output and replies STATE with the actual pin level.
#include <dnd_espnow.h>

#include "config.h"
#include "secrets.h"  // PEER_MAC (hub), DND_PMK, DND_LMK

static DndPeer hub(PEER_MAC, DND_LMK);
static QueueHandle_t rxQueue;
static uint32_t lastSetMs = 0;

void setSign(bool on) {
  digitalWrite(LED_PIN, on ? HIGH : LOW);
  digitalWrite(STATUS_LED_PIN, (on != STATUS_LED_ACTIVE_LOW) ? HIGH : LOW);
}

// Runs in the Wi-Fi task: hand the message to loop().
static void onSet(const DndMsg& msg) {
  xQueueSend(rxQueue, &msg, 0);
}

void setup() {
  pinMode(LED_PIN, OUTPUT);
  pinMode(STATUS_LED_PIN, OUTPUT);
  setSign(false);

  Serial.begin(115200);
  Serial.println("# sign-c5 boot");

  rxQueue = xQueueCreate(8, sizeof(DndMsg));
  if (!dndRadioBegin(DND_PMK) || !hub.begin()) {
    Serial.println("# error radio");
  }
  hub.setHandler(onSet, DND_SET);
  dndLogRadio();
}

void loop() {
  DndMsg msg;
  if (xQueueReceive(rxQueue, &msg, pdMS_TO_TICKS(10)) == pdTRUE) {
    setSign(msg.on);
    lastSetMs = millis();
    DndMsg reply = {DND_MAGIC, DND_STATE, (uint8_t)digitalRead(LED_PIN), msg.seq};
    hub.sendMsg(reply);
    Serial.printf("# set on=%u seq=%lu\n", msg.on, (unsigned long)msg.seq);
  }

  if (millis() - lastSetMs > SIGN_SILENCE_MS) {
    setSign(false);
  }
}

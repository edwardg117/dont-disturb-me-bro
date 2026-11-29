// Sign (XIAO ESP32-C5): receives SET from the hub over encrypted ESP-NOW,
// drives the LED output and replies STATE with the actual pin level.
#include <dnd_espnow.h>
#include <dnd_log.h>

#include "config.h"
#include "secrets.h"  // PEER_MAC (hub), DND_PMK, DND_LMK

static DndPeer hub(PEER_MAC, DND_LMK);
static QueueHandle_t rxQueue;
static uint32_t lastSetMs = 0;
static bool timedOut = false;  // silence timeout already handled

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

  dndSerialBegin();  // non-blocking output: see dnd_log.h
  dndWriteLine("# sign-c5 boot\n");

  rxQueue = xQueueCreate(8, sizeof(DndMsg));
  hub.setHandler(onSet, DND_SET);
  if (!dndRadioBegin(DND_PMK) || !hub.begin()) {
    dndWriteLine("# error radio\n");
  }
  dndLogRadio();
}

void loop() {
  // Any input means a program is listening; the sign has no commands.
  while (Serial.read() >= 0) dndSerialHeard();

  DndMsg msg;
  if (xQueueReceive(rxQueue, &msg, pdMS_TO_TICKS(10)) == pdTRUE) {
    setSign(msg.on);
    lastSetMs = millis();
    timedOut = false;
    dndLogf("# set on=%u seq=%lu\n", msg.on, (unsigned long)msg.seq);
    DndMsg reply = {DND_MAGIC, DND_STATE, (uint8_t)digitalRead(LED_PIN), msg.seq};
    if (!hub.sendMsg(reply)) {
      dndLogf("# state on=%u seq=%lu failed\n", reply.on, (unsigned long)reply.seq);
    }
  }

  if (!timedOut && millis() - lastSetMs > SIGN_SILENCE_MS) {
    timedOut = true;
    setSign(false);
    dndWriteLine("# timeout\n");
  }
}

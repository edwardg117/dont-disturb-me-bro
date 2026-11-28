// Hub (XIAO ESP32-C6): owns the wanted on/off state. A button toggles it,
// every change is sent to the sign as SET over encrypted ESP-NOW, and the
// current state is re-sent every HEARTBEAT_MS. Each STATE the sign returns
// keeps the link healthy for LINK_TIMEOUT_MS.
#include <dnd_espnow.h>

#include "config.h"
#include "secrets.h"  // PEER_MAC (sign), DND_PMK, DND_LMK

#if BUTTON_PIN < 0
#error "BUTTON_PIN must be a GPIO number (>= 0)"
#endif

#define DEBOUNCE_MS 30

enum Source { SRC_BOOT, SRC_BUTTON, SRC_PC, SRC_PHONE };

// Reports a press edge once the raw level has been stable for DEBOUNCE_MS
// and differs from the last accepted level. Starts from the level read at
// boot, so a button held during boot needs a release and a new press.
struct Debouncer {
  bool stable;          // last accepted level (true = pressed)
  bool raw;             // last raw sample
  uint32_t rawSinceMs;  // when raw last changed

  void begin(bool pressed, uint32_t now) {
    stable = raw = pressed;
    rawSinceMs = now;
  }

  // True exactly once per accepted released -> pressed transition.
  bool pressEdge(bool pressed, uint32_t now) {
    if (pressed != raw) {
      raw = pressed;
      rawSinceMs = now;
      return false;
    }
    if (raw != stable && now - rawSinceMs >= DEBOUNCE_MS) {
      stable = raw;
      return stable;
    }
    return false;
  }
};

static DndPeer sign(PEER_MAC, DND_LMK);
static QueueHandle_t rxQueue;
static Debouncer button;

static bool wanted = false;
static Source wantedSrc = SRC_BOOT;
static uint32_t seq = 0;
static uint32_t lastSendMs = 0;
static uint32_t lastAckMs = 0;  // 0 = no STATE since boot or since link loss

static bool reportedOn = false;    // last values passed to onStateChanged()
static bool reportedLink = false;

bool wantedOn() { return wanted; }

bool linkHealthy() {
  return lastAckMs != 0 && millis() - lastAckMs <= LINK_TIMEOUT_MS;
}

// Single place that reports state; called only when on or link changed.
void onStateChanged() {
  Serial.printf("# state on=%u link=%u\n", wantedOn(), linkHealthy());
}

static void checkStateChanged() {
  bool on = wantedOn();
  bool link = linkHealthy();
  if (on != reportedOn || link != reportedLink) {
    reportedOn = on;
    reportedLink = link;
    onStateChanged();
  }
}

static bool buttonPressed() {
  return (digitalRead(BUTTON_PIN) == LOW) == BUTTON_ACTIVE_LOW;
}

static void sendWanted() {
  lastSendMs = millis();
  DndMsg msg = {DND_MAGIC, DND_SET, (uint8_t)wanted, ++seq};
  bool ok = sign.sendMsg(msg);
  Serial.printf("# send on=%u seq=%lu%s\n", msg.on, (unsigned long)msg.seq, ok ? "" : " failed");
}

void setWanted(bool on, Source src) {
  wanted = on;
  wantedSrc = src;
  sendWanted();
  checkStateChanged();
}

// Runs in the Wi-Fi task: hand the message to loop().
static void onState(const DndMsg& msg) {
  xQueueSend(rxQueue, &msg, 0);
}

void setup() {
  pinMode(BUTTON_PIN, INPUT_PULLUP);

  Serial.begin(115200);
  Serial.println("# hub-c6 boot");

  rxQueue = xQueueCreate(8, sizeof(DndMsg));
  sign.setHandler(onState, DND_STATE);
  if (!dndRadioBegin(DND_PMK) || !sign.begin()) {
    Serial.println("# error radio");
  }
  dndLogRadio();

  button.begin(buttonPressed(), millis());
  setWanted(false, SRC_BOOT);
}

void loop() {
  uint32_t now = millis();

  if (button.pressEdge(buttonPressed(), now)) {
    setWanted(!wantedOn(), SRC_BUTTON);
  }

  if (millis() - lastSendMs >= HEARTBEAT_MS) {
    sendWanted();
  }

  // Any valid STATE proves the sign is alive, whatever seq it echoes.
  DndMsg msg;
  while (xQueueReceive(rxQueue, &msg, 0) == pdTRUE) {
    uint32_t t = millis();
    lastAckMs = t != 0 ? t : 1;
    Serial.printf("# ack on=%u seq=%lu\n", msg.on, (unsigned long)msg.seq);
  }

  // Forget an expired ack so millis() wraparound can never revive it.
  if (lastAckMs != 0 && !linkHealthy()) lastAckMs = 0;

  checkStateChanged();
  delay(1);
}

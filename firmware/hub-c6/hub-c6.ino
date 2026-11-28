// Hub (XIAO ESP32-C6): owns the wanted on/off state. A button toggles it,
// every change is sent to the sign as SET over encrypted ESP-NOW, and the
// current state is re-sent every HEARTBEAT_MS. Each STATE the sign returns
// keeps the link healthy for LINK_TIMEOUT_MS. A PC can read and set the
// state over USB serial (see dnd_protocol.h); every log line starts with '#'.
#include <dnd_espnow.h>
#include <stdarg.h>

#include "config.h"
#include "secrets.h"  // PEER_MAC (sign), DND_PMK, DND_LMK

#if BUTTON_PIN < 0
#error "BUTTON_PIN must be a GPIO number (>= 0)"
#endif

#define DEBOUNCE_MS 30
#define CMD_LINE_MAX 64       // received command line, including the NUL
#define SERIAL_BUF_SIZE 1024  // USB CDC TX ring and RX queue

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

static bool reportedOn = false;    // last values latched by checkStateChanged()
static bool reportedLink = false;
static uint32_t stateReports = 0;  // number of onStateChanged() calls

static char lineBuf[CMD_LINE_MAX];
static size_t lineLen = 0;
static bool lineBad = false;  // overflowed or contained a NUL: answer ERR

static const char* srcName(Source src) {
  switch (src) {
    case SRC_BUTTON: return "button";
    case SRC_PC: return "pc";
    case SRC_PHONE: return "phone";
    default: return "boot";
  }
}

// Queues one whole line, or drops it if the TX ring cannot take all of it
// (no PC reading). Never blocks: setup() sets the TX timeout to 0. Dropping
// whole lines keeps a short write from gluing a log onto a protocol line.
static void writeLine(const char* s, size_t len) {
  if (len == 0 || Serial.availableForWrite() < (int)len) return;
  Serial.write((const uint8_t*)s, len);
}

static void writeLine(const char* s) { writeLine(s, strlen(s)); }

// printf for '#' log lines; fmt must end with '\n'.
static void logPrintf(const char* fmt, ...) {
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
  writeLine(buf, n);
}

// Sends the state line for the snapshot checkStateChanged() last latched.
static void writeState() {
  char buf[48];
  int n = dndFormatState(buf, sizeof buf, reportedOn, reportedLink, srcName(wantedSrc));
  if (n > 0 && (size_t)n < sizeof buf) writeLine(buf, n);
}

bool wantedOn() { return wanted; }

bool linkHealthy() {
  return lastAckMs != 0 && millis() - lastAckMs <= LINK_TIMEOUT_MS;
}

// Single place that reports a change; called only when on or link changed,
// after checkStateChanged() latched reportedOn/reportedLink.
void onStateChanged() {
  stateReports++;
  writeState();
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
  logPrintf("# send on=%u seq=%lu%s\n", msg.on, (unsigned long)msg.seq, ok ? "" : " failed");
}

void setWanted(bool on, Source src) {
  wanted = on;
  wantedSrc = src;
  sendWanted();
  checkStateChanged();
}

static void handleLine(const char* line) {
  DndCmd cmd = dndParseLine(line);
  switch (cmd) {
    case CMD_HELLO:
      writeLine(DND_HELLO_REPLY "\n");
      break;
    case CMD_GET:
      writeState();
      break;
    case CMD_SET_ON:
    case CMD_SET_OFF: {
      // A change is reported by setWanted() itself; that line is the reply.
      uint32_t before = stateReports;
      setWanted(cmd == CMD_SET_ON, SRC_PC);
      if (stateReports == before) writeState();
      break;
    }
    default:
      writeLine("ERR\n");
      break;
  }
}

// Reads what has arrived without waiting and handles at most one complete
// line per call, so a burst of commands is spread over several loops and
// the replies have time to drain. A line longer than CMD_LINE_MAX - 1 bytes,
// or one containing a NUL, is discarded up to its '\n' and answered with ERR.
static void pollSerial() {
  for (int budget = 256; budget > 0; budget--) {
    int c = Serial.read();
    if (c < 0) return;
    if (c == '\n') {
      if (lineLen > 0 && lineBuf[lineLen - 1] == '\r') lineLen--;
      lineBuf[lineLen] = '\0';
      handleLine(lineBad ? nullptr : lineBuf);
      lineLen = 0;
      lineBad = false;
      return;
    }
    if (lineBad) continue;
    if (c == '\0' || lineLen >= CMD_LINE_MAX - 1) {
      lineBad = true;
    } else {
      lineBuf[lineLen++] = (char)c;
    }
  }
}

// Runs in the Wi-Fi task: hand the message to loop().
static void onState(const DndMsg& msg) {
  xQueueSend(rxQueue, &msg, 0);
}

void setup() {
  pinMode(BUTTON_PIN, INPUT_PULLUP);

  Serial.setTxBufferSize(SERIAL_BUF_SIZE);
  Serial.setRxBufferSize(SERIAL_BUF_SIZE);
  Serial.begin(115200);
  // HWCDC otherwise waits up to 20 x 100 ms per write once its TX ring is
  // full (port closed or not read), which stalls the heartbeat. With 0 a
  // write takes what fits and returns at once.
  Serial.setTxTimeoutMs(0);
  writeLine("# hub-c6 boot\n");

  rxQueue = xQueueCreate(8, sizeof(DndMsg));
  sign.setHandler(onState, DND_STATE);
  if (!dndRadioBegin(DND_PMK) || !sign.begin()) {
    writeLine("# error radio\n");
  }
  dndLogRadio();

  button.begin(buttonPressed(), millis());
  setWanted(false, SRC_BOOT);
}

void loop() {
  uint32_t now = millis();

  pollSerial();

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
    logPrintf("# ack on=%u seq=%lu\n", msg.on, (unsigned long)msg.seq);
  }

  // Forget an expired ack so millis() wraparound can never revive it.
  if (lastAckMs != 0 && !linkHealthy()) lastAckMs = 0;

  checkStateChanged();
  delay(1);
}

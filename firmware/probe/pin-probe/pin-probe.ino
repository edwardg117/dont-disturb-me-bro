// pin-probe: find which XIAO pad the button is wired to, and print the MAC.
//
// Sets every pad D0..D10 to INPUT_PULLUP, prints "# mac=<WiFi STA MAC>" at
// boot, then prints "pin D<n> (GPIO <g>) -> <0|1>" whenever a pad changes.
// Serial is USB CDC at 115200.

#include <WiFi.h>

#if defined(CONFIG_IDF_TARGET_ESP32C6)
// XIAO ESP32-C6: D0..D10
static const int kPadGpio[] = {0, 1, 2, 21, 22, 23, 16, 17, 19, 20, 18};
#elif defined(CONFIG_IDF_TARGET_ESP32C5)
// XIAO ESP32-C5: D0..D10
static const int kPadGpio[] = {1, 0, 25, 7, 23, 24, 11, 12, 8, 9, 10};
#else
#error "pin-probe supports only XIAO ESP32-C6 and XIAO ESP32-C5"
#endif

static const int kPadCount = sizeof(kPadGpio) / sizeof(kPadGpio[0]);
static int lastLevel[kPadCount];

static void printMac() {
  Serial.print("# mac=");
  Serial.println(WiFi.macAddress());
}

void setup() {
  Serial.begin(115200);
  unsigned long start = millis();
  while (!Serial && millis() - start < 2000) {
    delay(10);
  }

  WiFi.mode(WIFI_STA);  // the STA MAC is only readable once Wi-Fi is up

  for (int i = 0; i < kPadCount; i++) {
    pinMode(kPadGpio[i], INPUT_PULLUP);
  }
  delay(10);
  for (int i = 0; i < kPadCount; i++) {
    lastLevel[i] = digitalRead(kPadGpio[i]);
  }

  printMac();
  Serial.println("# probe ready: press the button");
}

void loop() {
  for (int i = 0; i < kPadCount; i++) {
    int level = digitalRead(kPadGpio[i]);
    if (level != lastLevel[i]) {
      lastLevel[i] = level;
      Serial.printf("pin D%d (GPIO %d) -> %d\n", i, kPadGpio[i], level);
    }
  }

  // Repeat the MAC every 5 s so a monitor opened late still sees it.
  static unsigned long lastMac = 0;
  if (millis() - lastMac >= 5000) {
    lastMac = millis();
    printMac();
  }
  delay(5);
}

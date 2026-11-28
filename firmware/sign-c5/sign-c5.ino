// Sign (XIAO ESP32-C5): drives the LED output. No radio yet; loop() runs an
// asymmetric test pattern (200 ms on, 1800 ms off).
#include "config.h"

void setSign(bool on) {
  digitalWrite(LED_PIN, on ? HIGH : LOW);
  digitalWrite(STATUS_LED_PIN, (on != STATUS_LED_ACTIVE_LOW) ? HIGH : LOW);
}

void setup() {
  pinMode(LED_PIN, OUTPUT);
  pinMode(STATUS_LED_PIN, OUTPUT);
  setSign(false);

  Serial.begin(115200);
  Serial.println("# sign-c5 boot");
}

void loop() {
  setSign(true);
  Serial.println("# sign on");
  delay(200);

  setSign(false);
  Serial.println("# sign off");
  delay(1800);
}

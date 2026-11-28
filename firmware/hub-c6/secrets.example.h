// Copy to secrets.h (git-ignored) and fill in real values.
// Generate keys with: python -c "import secrets; print(', '.join('0x%02X' % b for b in secrets.token_bytes(16)))"
#pragma once
#include <stdint.h>

// Wi-Fi STA MAC of the other board (XIAO ESP32-C5 sign), as printed at its boot
// in the "# mac=" line.
static const uint8_t PEER_MAC[6] = {0x00, 0x00, 0x00, 0x00, 0x00, 0x00};

// ESP-NOW keys. Must be identical on the hub and the sign.
static const uint8_t DND_PMK[16] = {0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
                                    0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00};
static const uint8_t DND_LMK[16] = {0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
                                    0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00};

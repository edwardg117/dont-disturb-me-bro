/// Bluetooth LE protocol shared with the hub firmware (see the phone-app plan).
const String serviceUuid = 'f1bcaf76-36e2-44e0-a246-bbaddfa3274c';
const String stateUuid = '98b51522-63e8-44f9-b8c9-447bd5677d79';
const String statusUuid = 'a1613e03-b2b1-478d-8491-2aa9b2223322';
const String deviceName = 'DND Sign';

/// State characteristic value: exactly one byte, 1 = on, 0 = off.
List<int> encodeState(bool on) => [on ? 1 : 0];

/// Decodes a state or status value. Anything except exactly [0] or [1]
/// (wrong length, other byte) is null, so a bad notification is ignored.
bool? decodeFlag(List<int> bytes) {
  if (bytes.length != 1) return null;
  if (bytes[0] == 1) return true;
  if (bytes[0] == 0) return false;
  return null;
}

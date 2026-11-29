import 'package:flutter_test/flutter_test.dart';
import 'package:dnd_sign/ble_hub_link.dart';

void main() {
  group('isPairingFailure', () {
    test('HCI auth reasons on disconnect', () {
      expect(isPairingFailure(disconnectReason: 0x05), isTrue);
      expect(isPairingFailure(disconnectReason: 0x06), isTrue);
      expect(isPairingFailure(disconnectReason: 0x13), isFalse);
      expect(isPairingFailure(disconnectReason: 0x08), isFalse);
    });

    test('createBond ending without a bond', () {
      expect(
          isPairingFailure(
              operation: 'createBond',
              message: 'Failed to create bond. BmBondStateEnum.none'),
          isTrue);
      expect(
          isPairingFailure(
              operation: 'createBond', message: 'Timed out after 60s'),
          isFalse);
    });

    test('GATT auth and encryption statuses on protected operations', () {
      for (final op in ['setNotifyValue', 'readCharacteristic']) {
        expect(isPairingFailure(operation: op, androidCode: 5), isTrue);
        expect(isPairingFailure(operation: op, androidCode: 15), isTrue);
        expect(isPairingFailure(operation: op, androidCode: 137), isTrue);
        expect(isPairingFailure(operation: op, androidCode: 133), isFalse);
        expect(isPairingFailure(operation: op, androidCode: null), isFalse);
      }
    });

    test('connect carries HCI codes, not GATT codes', () {
      expect(isPairingFailure(operation: 'connect', androidCode: 5), isTrue);
      expect(isPairingFailure(operation: 'connect', androidCode: 15), isFalse);
      expect(isPairingFailure(operation: 'connect', androidCode: 0x3e),
          isFalse);
    });

    test('plugin errors without a native code are not pairing failures', () {
      expect(isPairingFailure(operation: 'discoverServices'), isFalse);
      expect(isPairingFailure(), isFalse);
    });
  });
}

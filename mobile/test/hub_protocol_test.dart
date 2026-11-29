import 'package:dnd_sign/hub_protocol.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  test('encodeState', () {
    expect(encodeState(true), [1]);
    expect(encodeState(false), [0]);
  });

  test('decodeFlag accepts exactly [0] and [1]', () {
    expect(decodeFlag([1]), true);
    expect(decodeFlag([0]), false);
    expect(decodeFlag([]), isNull);
    expect(decodeFlag([2]), isNull);
    expect(decodeFlag([1, 0]), isNull);
    expect(decodeFlag([255]), isNull);
  });

  test('constants match the protocol table', () {
    expect(serviceUuid, 'f1bcaf76-36e2-44e0-a246-bbaddfa3274c');
    expect(stateUuid, '98b51522-63e8-44f9-b8c9-447bd5677d79');
    expect(statusUuid, 'a1613e03-b2b1-478d-8491-2aa9b2223322');
    expect(deviceName, 'DND Sign');
  });
}

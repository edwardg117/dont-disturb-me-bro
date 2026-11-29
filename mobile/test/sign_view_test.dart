import 'package:dnd_sign/hub_link.dart';
import 'package:dnd_sign/sign_view.dart';
import 'package:flutter_test/flutter_test.dart';

void check(
  HubSnapshot s, {
  required String headline,
  required String status,
  String? hint,
  required SignTone tone,
  required bool toggle,
  String? fix,
}) {
  final v = signViewFor(s);
  expect(v.headline, headline);
  expect(v.status, status);
  expect(v.hint, hint);
  expect(v.tone, tone);
  expect(v.toggleEnabled, toggle);
  expect(v.fixLabel, fix);
}

void main() {
  const dnd = 'DO NOT DISTURB';
  const unreachable = 'Sign unreachable';
  const plug = 'Check the sign is plugged in.';
  const dots = '\u2026';

  test('connected on, link ok', () {
    check(const HubSnapshot(HubPhase.connected, on: true, link: true),
        headline: dnd, status: 'Connected', tone: SignTone.on, toggle: true);
  });
  test('connected off, link ok', () {
    check(const HubSnapshot(HubPhase.connected, on: false, link: true),
        headline: 'Off', status: 'Connected', tone: SignTone.off, toggle: true);
  });
  test('connected on, link down', () {
    check(const HubSnapshot(HubPhase.connected, on: true, link: false),
        headline: dnd, status: unreachable, hint: plug,
        tone: SignTone.warning, toggle: true);
  });
  test('connected off, link down', () {
    check(const HubSnapshot(HubPhase.connected, on: false, link: false),
        headline: 'Off', status: unreachable, hint: plug,
        tone: SignTone.warning, toggle: true);
  });
  test('connected, not read yet', () {
    check(const HubSnapshot(HubPhase.connected),
        headline: dots, status: 'Connected', tone: SignTone.neutral, toggle: false);
  });
  test('searching', () {
    check(const HubSnapshot(HubPhase.searching),
        headline: dots, status: 'Looking for the hub',
        tone: SignTone.neutral, toggle: false);
  });
  test('connecting', () {
    check(const HubSnapshot(HubPhase.connecting),
        headline: dots, status: 'Connecting',
        hint: 'Enter the 6-digit code from the card if asked.',
        tone: SignTone.neutral, toggle: false);
  });
  test('hubNotFound', () {
    check(const HubSnapshot(HubPhase.hubNotFound),
        headline: dots, status: 'Hub not found',
        hint: 'Move closer to the button on your desk.',
        tone: SignTone.warning, toggle: false);
  });
  test('pairingFailed', () {
    check(const HubSnapshot(HubPhase.pairingFailed),
        headline: dots, status: 'Pairing failed',
        hint: 'Try again. If it keeps failing, forget "DND Sign" in Bluetooth settings first.',
        tone: SignTone.warning, toggle: false, fix: 'Try again');
  });
  test('bluetoothOff', () {
    check(const HubSnapshot(HubPhase.bluetoothOff),
        headline: dots, status: 'Bluetooth is off',
        tone: SignTone.warning, toggle: false, fix: 'Turn on Bluetooth');
  });
  test('permissionDenied', () {
    check(const HubSnapshot(HubPhase.permissionDenied),
        headline: dots, status: 'Bluetooth permission needed',
        tone: SignTone.warning, toggle: false, fix: 'Allow');
  });

  test('HubSnapshot value equality', () {
    expect(const HubSnapshot(HubPhase.connected, on: true, link: false),
        const HubSnapshot(HubPhase.connected, on: true, link: false));
    expect(const HubSnapshot(HubPhase.connected, on: true),
        isNot(const HubSnapshot(HubPhase.connected, on: false)));
  });

  test('FakeHubLink records writes, fails on request, counts fixes', () async {
    final f = FakeHubLink();
    expect(f.current.phase, HubPhase.searching);
    final seen = <HubSnapshot>[];
    f.snapshots.listen(seen.add);
    f.emit(const HubSnapshot(HubPhase.bluetoothOff));
    await Future<void>.delayed(Duration.zero);
    expect(f.current.phase, HubPhase.bluetoothOff);
    expect(seen.single.phase, HubPhase.bluetoothOff);
    expect(await f.setOn(true), true);
    f.failWrites = true;
    expect(await f.setOn(false), false);
    expect(f.writes, [true]);
    await f.fixProblem();
    expect(f.fixCalls, 1);
  });
}

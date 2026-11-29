import 'package:material_ui/material_ui.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:dnd_sign/hub_link.dart';
import 'package:dnd_sign/sign_screen.dart';

Future<FakeHubLink> pumpScreen(
    WidgetTester tester, HubSnapshot initial) async {
  final fake = FakeHubLink();
  fake.emit(initial);
  await tester.pumpWidget(MaterialApp(home: SignScreen(link: fake)));
  return fake;
}

String textOf(WidgetTester tester, String key) =>
    tester.widget<Text>(find.byKey(Key(key))).data!;

bool toggleEnabled(WidgetTester tester) =>
    tester.widget<InkWell>(find.byKey(const Key('toggle'))).onTap != null;

const connectedOff =
    HubSnapshot(HubPhase.connected, on: false, link: true);
const connectedOn = HubSnapshot(HubPhase.connected, on: true, link: true);

void main() {
  testWidgets('off to on only after the snapshot', (tester) async {
    final fake = await pumpScreen(tester, connectedOff);
    expect(textOf(tester, 'headline'), 'Off');
    expect(textOf(tester, 'status'), 'Connected');

    await tester.tap(find.byKey(const Key('toggle')));
    await tester.pump();
    expect(fake.writes, [true]);
    expect(textOf(tester, 'headline'), 'Off');

    fake.emit(connectedOn);
    await tester.pump();
    expect(textOf(tester, 'headline'), 'DO NOT DISTURB');
    expect(toggleEnabled(tester), isTrue);
  });

  testWidgets('on writes false', (tester) async {
    final fake = await pumpScreen(tester, connectedOn);
    await tester.tap(find.byKey(const Key('toggle')));
    await tester.pump();
    expect(fake.writes, [false]);
    await tester.pump(const Duration(seconds: 3));
  });

  testWidgets('two fast taps write once', (tester) async {
    final fake = await pumpScreen(tester, connectedOff);
    await tester.tap(find.byKey(const Key('toggle')));
    await tester.tap(find.byKey(const Key('toggle')));
    await tester.pump();
    expect(fake.writes, [true]);
    expect(toggleEnabled(tester), isFalse);
    await tester.pump(const Duration(seconds: 3));
    expect(toggleEnabled(tester), isTrue);
  });

  testWidgets('failed write shows snackbar and re-enables', (tester) async {
    final fake = await pumpScreen(tester, connectedOff);
    fake.failWrites = true;
    await tester.tap(find.byKey(const Key('toggle')));
    await tester.pump();
    await tester.pump();
    expect(find.text('Could not reach the hub'), findsOneWidget);
    expect(textOf(tester, 'headline'), 'Off');
    expect(toggleEnabled(tester), isTrue);
    await tester.pump(const Duration(seconds: 5));
  });

  testWidgets('hub not found: no write, hint shown', (tester) async {
    final fake =
        await pumpScreen(tester, const HubSnapshot(HubPhase.hubNotFound));
    await tester.tap(find.byKey(const Key('toggle')), warnIfMissed: false);
    await tester.pump();
    expect(fake.writes, isEmpty);
    expect(textOf(tester, 'hint'), contains('Move closer'));
  });

  testWidgets('bluetooth off shows fix button', (tester) async {
    final fake =
        await pumpScreen(tester, const HubSnapshot(HubPhase.bluetoothOff));
    expect(find.descendant(
        of: find.byKey(const Key('fix')),
        matching: find.text('Turn on Bluetooth')), findsOneWidget);
    await tester.tap(find.byKey(const Key('fix')));
    await tester.pump();
    expect(fake.fixCalls, 1);
  });

  testWidgets('pairing failed hint', (tester) async {
    await pumpScreen(tester, const HubSnapshot(HubPhase.pairingFailed));
    expect(textOf(tester, 'hint'), contains('forget "DND Sign"'));
  });

  testWidgets('sign unreachable still writes', (tester) async {
    final fake = await pumpScreen(
        tester, const HubSnapshot(HubPhase.connected, on: true, link: false));
    expect(textOf(tester, 'status'), 'Sign unreachable');
    await tester.tap(find.byKey(const Key('toggle')));
    await tester.pump();
    expect(fake.writes, [false]);
    await tester.pump(const Duration(seconds: 3));
  });
}

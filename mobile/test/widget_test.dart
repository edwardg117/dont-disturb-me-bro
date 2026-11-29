import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:dnd_sign/hub_link.dart';
import 'package:dnd_sign/main.dart';
import 'package:dnd_sign/sign_screen.dart';

class CountingLink extends FakeHubLink {
  int starts = 0;
  int stops = 0;

  @override
  Future<void> start() async => starts++;

  @override
  Future<void> stop() async => stops++;
}

void main() {
  testWidgets('app shows SignScreen on the link and starts it',
      (tester) async {
    final link = CountingLink();
    link.emit(const HubSnapshot(HubPhase.connected, on: false, link: true));
    await tester.pumpWidget(DndApp(link: link));

    expect(find.byType(SignScreen), findsOneWidget);
    expect(tester.widget<Text>(find.byKey(const Key('status'))).data,
        'Connected');
    expect(link.starts, 1);
  });

  testWidgets('pause stops the link, resume starts it again', (tester) async {
    final link = CountingLink();
    await tester.pumpWidget(DndApp(link: link));
    expect(link.starts, 1);

    // The engine steps through each state, as on a real phone.
    void go(AppLifecycleState s) =>
        tester.binding.handleAppLifecycleStateChanged(s);

    go(AppLifecycleState.inactive);
    expect(link.stops, 0, reason: 'a dialog on top must not stop the link');
    go(AppLifecycleState.hidden);
    go(AppLifecycleState.paused);
    expect(link.stops, 1);

    go(AppLifecycleState.hidden);
    go(AppLifecycleState.inactive);
    go(AppLifecycleState.resumed);
    expect(link.starts, 2);
  });
}

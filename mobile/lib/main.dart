import 'dart:async';

import 'package:material_ui/material_ui.dart';

import 'ble_hub_link.dart';
import 'hub_link.dart';
import 'sign_screen.dart';

void main() {
  runApp(DndApp(link: BleHubLink()));
}

/// Starts the link while the app is on screen and stops it (disconnect,
/// stop scanning) when the app is paused, so the hub is free for others.
class DndApp extends StatefulWidget {
  const DndApp({super.key, required this.link});

  final HubLink link;

  @override
  State<DndApp> createState() => _DndAppState();
}

class _DndAppState extends State<DndApp> {
  late final AppLifecycleListener _lifecycle;

  @override
  void initState() {
    super.initState();
    _lifecycle = AppLifecycleListener(
      onResume: () => unawaited(widget.link.start()),
      onPause: () => unawaited(widget.link.stop()),
    );
    unawaited(widget.link.start());
  }

  @override
  void dispose() {
    _lifecycle.dispose();
    unawaited(widget.link.stop());
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    return MaterialApp(
      title: 'Do Not Disturb Sign',
      theme: ThemeData(colorScheme: ColorScheme.fromSeed(seedColor: Colors.red)),
      home: SignScreen(link: widget.link),
    );
  }
}

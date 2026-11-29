import 'dart:async';

enum HubPhase {
  bluetoothOff,
  permissionDenied,
  searching,
  hubNotFound,
  connecting,
  pairingFailed,
  connected,
}

/// What the app knows about the hub right now. [on] and [link] are non-null
/// only when [phase] is [HubPhase.connected] and the value has been read.
class HubSnapshot {
  final HubPhase phase;
  final bool? on;
  final bool? link;

  const HubSnapshot(this.phase, {this.on, this.link});

  @override
  bool operator ==(Object other) =>
      other is HubSnapshot &&
      other.phase == phase &&
      other.on == on &&
      other.link == link;

  @override
  int get hashCode => Object.hash(phase, on, link);

  @override
  String toString() => 'HubSnapshot($phase, on: $on, link: $link)';
}

abstract class HubLink {
  Stream<HubSnapshot> get snapshots;
  HubSnapshot get current;
  Future<void> start();
  Future<void> stop();

  /// Returns false if the write failed.
  Future<bool> setOn(bool on);

  /// Opens the permission prompt or the Bluetooth-on prompt, whichever
  /// [current] calls for.
  Future<void> fixProblem();
}

class FakeHubLink implements HubLink {
  final StreamController<HubSnapshot> _controller =
      StreamController<HubSnapshot>.broadcast();
  HubSnapshot _current = const HubSnapshot(HubPhase.searching);

  final List<bool> writes = [];
  bool failWrites = false;
  int fixCalls = 0;

  void emit(HubSnapshot s) {
    _current = s;
    _controller.add(s);
  }

  @override
  Stream<HubSnapshot> get snapshots => _controller.stream;

  @override
  HubSnapshot get current => _current;

  @override
  Future<void> start() async {}

  @override
  Future<void> stop() async {}

  @override
  Future<bool> setOn(bool on) async {
    if (failWrites) return false;
    writes.add(on);
    return true;
  }

  @override
  Future<void> fixProblem() async {
    fixCalls++;
  }
}

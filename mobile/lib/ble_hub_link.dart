import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:flutter_blue_plus/flutter_blue_plus.dart';
import 'package:permission_handler/permission_handler.dart';

import 'hub_link.dart';
import 'hub_protocol.dart';

// The only file that talks to flutter_blue_plus or permission_handler.
//
// State machine (one link, one attempt at a time):
//
//   start ─► permission? ─no─► permissionDenied (fixProblem: ask / settings)
//              │yes
//              ▼
//           adapter on? ─no─► bluetoothOff (fixProblem: turnOn)
//              │yes                ▲ adapter off at any time
//              ▼                   │
//           searching ─10 s─► hubNotFound (still scanning)
//              │ scan result
//              ▼
//           connecting: connect 15 s, bond, discover, subscribe both
//              │                    │ auth failure ─► pairingFailed
//              ▼                    │ other failure ─► searching, rescan in 2 s
//           connected: read Status, then State; notifications update
//              │ disconnect / error ─► searching, rescan in 2 s
//
// Every scan/connect attempt has a number ([_attempt]). Abandoning an
// attempt (stop, adapter change, retry, pairing failure) bumps it, so any
// callback or await that finishes later sees a different number and does
// nothing. stop() also bumps [_session] so the adapter listener of an old
// start() is ignored.
//
// Which signals mean "pairing failed" (only inside the pairing window: from
// connect until both subscriptions succeed, plus the 2 s back-off after a
// failure in that window):
//   1. The device's bond-state stream (after its initial value) reports
//      `none`: Android's pairing ended without a bond (dialog cancelled,
//      wrong code, timed out).
//   2. createBond() fails with "Failed to create bond" (the bond ended in
//      `none`; same event as 1, seen from the other side).
//   3. A protected GATT operation (subscribe or read) fails with Android
//      GATT status 5 INSUFFICIENT_AUTHENTICATION, 15 INSUFFICIENT_ENCRYPTION
//      or 137 GATT_AUTH_FAIL.
//   4. The link drops with HCI reason 0x05 AUTHENTICATION_FAILURE or 0x06
//      PIN_OR_KEY_MISSING (typically: the phone has a stale bond the hub no
//      longer knows).
//   5. Fallback, so a silent cancel never loops for ever: three attempts in
//      a row that connected but lost the link inside the pairing window.
// Anything else is an ordinary failure and goes back to scanning.

/// GATT statuses (Android) that mean the operation needed a bond we lack.
const Set<int> _gattAuthStatuses = {5, 15, 137};

/// HCI disconnect reasons (Android) that mean authentication failed.
const Set<int> _hciAuthReasons = {0x05, 0x06};

/// Consecutive link drops inside the pairing window before giving up.
const int _maxDropsBeforeAuth = 3;

/// Pure classification of why a step failed inside the pairing window.
///
/// [operation] is the plugin function that failed (for example `connect`,
/// `createBond`, `setNotifyValue`, `readCharacteristic`), [androidCode] the
/// native Android code it carried (null for the plugin's own errors such as
/// timeouts), [message] its description, and [disconnectReason] the HCI
/// reason of the most recent disconnect, if the link is down.
@visibleForTesting
bool isPairingFailure({
  String? operation,
  int? androidCode,
  String? message,
  int? disconnectReason,
}) {
  if (disconnectReason != null && _hciAuthReasons.contains(disconnectReason)) {
    return true;
  }
  if (operation == 'createBond' &&
      (message ?? '').startsWith('Failed to create bond')) {
    return true;
  }
  if (androidCode == null || operation == null) return false;
  if (operation == 'connect') {
    // connect() reports the HCI disconnect reason as its code.
    return _hciAuthReasons.contains(androidCode);
  }
  return _gattAuthStatuses.contains(androidCode);
}

class BleHubLink implements HubLink {
  final StreamController<HubSnapshot> _controller =
      StreamController<HubSnapshot>.broadcast();
  HubSnapshot _current = const HubSnapshot(HubPhase.searching);

  bool _started = false;
  int _session = 0;
  int _attempt = 0;
  bool _adapterOn = false;
  StreamSubscription<BluetoothAdapterState>? _adapterSub;

  // Per-attempt resources, all released by _abandonAttempt().
  StreamSubscription<List<ScanResult>>? _scanSub;
  StreamSubscription<BluetoothConnectionState>? _connSub;
  StreamSubscription<BluetoothBondState>? _bondSub;
  StreamSubscription<List<int>>? _stateSub;
  StreamSubscription<List<int>>? _statusSub;
  Timer? _notFoundTimer;
  Timer? _retryTimer;
  BluetoothDevice? _device;
  BluetoothCharacteristic? _stateChr;
  bool _pairingWindow = false;
  bool _linkUp = false;
  bool? _on;
  bool? _link;

  // Survives attempts; reset when a connection authenticates.
  int _dropsBeforeAuth = 0;

  @override
  Stream<HubSnapshot> get snapshots => _controller.stream;

  @override
  HubSnapshot get current => _current;

  void _emit(HubSnapshot s) {
    if (s == _current) return;
    _current = s;
    _controller.add(s);
  }

  void _emitConnected() {
    // `on` is held back until `link` is known, so the screen never shows a
    // healthy "Connected" for a sign it has not heard about yet.
    _emit(HubSnapshot(HubPhase.connected,
        on: _link == null ? null : _on, link: _link));
  }

  // ---------------------------------------------------------------- public

  @override
  Future<void> start() async {
    if (_started) return;
    _started = true;
    final session = ++_session;
    try {
      await _run(session, request: true);
    } catch (_) {
      if (session == _session) _emit(const HubSnapshot(HubPhase.searching));
    }
  }

  @override
  Future<void> stop() async {
    if (!_started) return;
    _started = false;
    _session++;
    _adapterOn = false;
    final adapterSub = _adapterSub;
    _adapterSub = null;
    _dropsBeforeAuth = 0;
    try {
      await adapterSub?.cancel();
    } catch (_) {}
    try {
      await _abandonAttempt().timeout(const Duration(seconds: 5));
    } catch (_) {}
    _emit(const HubSnapshot(HubPhase.searching));
  }

  @override
  Future<bool> setOn(bool on) async {
    final chr = _stateChr;
    final attempt = _attempt;
    if (chr == null ||
        _pairingWindow ||
        _current.phase != HubPhase.connected) {
      return false;
    }
    try {
      await chr
          .write(encodeState(on), withoutResponse: false, timeout: 3)
          .timeout(const Duration(seconds: 3));
      return attempt == _attempt;
    } catch (_) {
      return false;
    }
  }

  @override
  Future<void> fixProblem() async {
    try {
      switch (_current.phase) {
        case HubPhase.permissionDenied:
          final statuses = await _permissions.request();
          if (statuses.values.any((s) => s.isPermanentlyDenied)) {
            await openAppSettings();
          } else if (_started &&
              statuses.values.every((s) => s.isGranted)) {
            await _run(_session, request: false);
          }
        case HubPhase.bluetoothOff:
          await FlutterBluePlus.turnOn();
        case HubPhase.pairingFailed:
          if (_started && _adapterOn) await _beginScan();
        case HubPhase.searching:
        case HubPhase.hubNotFound:
        case HubPhase.connecting:
        case HubPhase.connected:
          break;
      }
    } catch (_) {
      // Never throws: the adapter listener keeps the phase honest.
    }
  }

  // ------------------------------------------------------------- lifecycle

  static const List<Permission> _permissions = [
    Permission.bluetoothScan,
    Permission.bluetoothConnect,
  ];

  Future<void> _run(int session, {required bool request}) async {
    final statuses = request
        ? await _permissions.request()
        : {for (final p in _permissions) p: await p.status};
    if (session != _session) return;
    if (!statuses.values.every((s) => s.isGranted)) {
      _emit(const HubSnapshot(HubPhase.permissionDenied));
      return;
    }
    await _adapterSub?.cancel();
    if (session != _session) return;
    _adapterOn = false;
    _adapterSub = FlutterBluePlus.adapterState.listen(
      (s) => _onAdapter(session, s),
      onError: (Object _) {},
    );
  }

  void _onAdapter(int session, BluetoothAdapterState s) {
    if (!_started || session != _session) return;
    switch (s) {
      case BluetoothAdapterState.on:
        if (!_adapterOn) {
          _adapterOn = true;
          unawaited(_beginScan());
        }
      case BluetoothAdapterState.off:
      case BluetoothAdapterState.turningOff:
      case BluetoothAdapterState.unavailable:
        _adapterOn = false;
        unawaited(_abandonAttempt());
        _emit(const HubSnapshot(HubPhase.bluetoothOff));
      case BluetoothAdapterState.unauthorized:
        _adapterOn = false;
        unawaited(_abandonAttempt());
        _emit(const HubSnapshot(HubPhase.permissionDenied));
      case BluetoothAdapterState.unknown:
      case BluetoothAdapterState.turningOn:
        break;
    }
  }

  /// Releases everything the current attempt holds and makes any of its
  /// pending callbacks stale. Never throws.
  Future<void> _abandonAttempt() async {
    _attempt++;
    _notFoundTimer?.cancel();
    _notFoundTimer = null;
    _retryTimer?.cancel();
    _retryTimer = null;
    final subs = [_scanSub, _connSub, _bondSub, _stateSub, _statusSub];
    _scanSub = null;
    _connSub = null;
    _bondSub = null;
    _stateSub = null;
    _statusSub = null;
    final device = _device;
    _device = null;
    _stateChr = null;
    _pairingWindow = false;
    _linkUp = false;
    _on = null;
    _link = null;
    for (final sub in subs) {
      try {
        await sub?.cancel();
      } catch (_) {}
    }
    try {
      await FlutterBluePlus.stopScan();
    } catch (_) {}
    if (device != null) {
      try {
        // queue: false so an in-flight connect is cancelled, not waited on.
        await device.disconnect(queue: false);
      } catch (_) {}
    }
  }

  // ------------------------------------------------------------- scanning

  Future<void> _beginScan() async {
    final cleanup = _abandonAttempt(); // bumps _attempt synchronously
    final attempt = _attempt;
    await cleanup;
    if (attempt != _attempt || !_started || !_adapterOn) return;
    _emit(const HubSnapshot(HubPhase.searching));
    _notFoundTimer = Timer(const Duration(seconds: 10), () {
      if (attempt == _attempt && _current.phase == HubPhase.searching) {
        _emit(const HubSnapshot(HubPhase.hubNotFound));
      }
    });
    _scanSub = FlutterBluePlus.onScanResults.listen(
      (results) {
        if (attempt != _attempt || results.isEmpty) return;
        unawaited(_onFound(attempt, results.last.device));
      },
      onError: (Object _) {
        if (attempt == _attempt) _retryLater(attempt);
      },
    );
    try {
      await FlutterBluePlus.startScan(
        withServices: [Guid(serviceUuid)],
        // BLUETOOTH_SCAN is neverForLocation: do not require Location on.
        androidCheckLocationServices: false,
      );
    } catch (_) {
      if (attempt == _attempt) _retryLater(attempt);
    }
  }

  Future<void> _onFound(int attempt, BluetoothDevice device) async {
    if (_device != null) return; // already handling a result
    _device = device;
    _notFoundTimer?.cancel();
    _notFoundTimer = null;
    final scanSub = _scanSub;
    _scanSub = null;
    try {
      await scanSub?.cancel();
    } catch (_) {}
    try {
      await FlutterBluePlus.stopScan();
    } catch (_) {}
    if (attempt != _attempt) return;
    await _connect(attempt, device);
  }

  // ----------------------------------------------------------- connecting

  Future<void> _connect(int attempt, BluetoothDevice device) async {
    _emit(const HubSnapshot(HubPhase.connecting));
    _pairingWindow = true;
    try {
      _bondSub = device.bondState.skip(1).listen(
        (b) {
          if (attempt == _attempt &&
              _pairingWindow &&
              b == BluetoothBondState.none) {
            unawaited(_pairingFailed(attempt));
          }
        },
        onError: (Object _) {},
      );

      await device.connect(
        license: License.nonprofit,
        timeout: const Duration(seconds: 15),
        mtu: null,
      );
      if (attempt != _attempt) return;
      _linkUp = true;

      _connSub = device.connectionState.listen((s) {
        if (attempt == _attempt && s == BluetoothConnectionState.disconnected) {
          _onFailure(attempt, null, device);
        }
      });

      // Ask for the bond now (avoids Android's double pairing dialog). The
      // hub has usually already asked; this then just waits for the result.
      try {
        await device.createBond(timeout: 60);
      } on FlutterBluePlusException catch (e) {
        if (attempt != _attempt) return;
        if (isPairingFailure(operation: e.function, message: e.description)) {
          await _pairingFailed(attempt);
          return;
        }
        // Anything else (already pairing, platform quirk): carry on, the
        // first protected operation below decides.
      } catch (_) {
        if (attempt != _attempt) return;
      }
      if (attempt != _attempt) return;

      final services = await device.discoverServices();
      if (attempt != _attempt) return;
      final service = services
          .where((s) => s.uuid == Guid(serviceUuid))
          .firstOrNull;
      final stateChr = service?.characteristics
          .where((c) => c.uuid == Guid(stateUuid))
          .firstOrNull;
      final statusChr = service?.characteristics
          .where((c) => c.uuid == Guid(statusUuid))
          .firstOrNull;
      if (stateChr == null || statusChr == null) {
        throw StateError('hub service or characteristics missing');
      }

      _statusSub = statusChr.onValueReceived.listen((v) {
        if (attempt != _attempt) return;
        final link = decodeFlag(v);
        if (link == null) return;
        _link = link;
        if (!_pairingWindow) _emitConnected();
      });
      _stateSub = stateChr.onValueReceived.listen((v) {
        if (attempt != _attempt) return;
        final on = decodeFlag(v);
        if (on == null) return;
        _on = on;
        if (!_pairingWindow) _emitConnected();
      });

      await statusChr.setNotifyValue(true, timeout: 30);
      if (attempt != _attempt) return;
      await stateChr.setNotifyValue(true, timeout: 30);
      if (attempt != _attempt) return;

      // Authenticated: the pairing window is over.
      _pairingWindow = false;
      _dropsBeforeAuth = 0;
      _stateChr = stateChr;
      final bondSub = _bondSub;
      _bondSub = null;
      unawaited(bondSub?.cancel());
      _emitConnected();

      // Status first, so `on` is never shown without `link`.
      _applyRead(attempt, isStatus: true, await statusChr.read());
      if (attempt != _attempt) return;
      _applyRead(attempt, isStatus: false, await stateChr.read());
    } catch (e) {
      _onFailure(attempt, e, device);
    }
  }

  void _applyRead(int attempt, List<int> value, {required bool isStatus}) {
    if (attempt != _attempt) return;
    final flag = decodeFlag(value);
    if (flag == null) return;
    if (isStatus) {
      _link = flag;
    } else {
      _on = flag;
    }
    _emitConnected();
  }

  void _onFailure(int attempt, Object? error, BluetoothDevice device) {
    if (attempt != _attempt || _retryTimer != null) return;
    if (_current.phase == HubPhase.pairingFailed) return;
    if (_pairingWindow) {
      int? reason;
      if (device.isDisconnected) {
        try {
          reason = device.disconnectReason?.code;
        } catch (_) {}
      }
      final fbp = error is FlutterBluePlusException ? error : null;
      final pairing = isPairingFailure(
        operation: fbp?.function,
        androidCode:
            fbp != null && fbp.platform == ErrorPlatform.android ? fbp.code : null,
        message: fbp?.description,
        disconnectReason: reason,
      );
      if (pairing) {
        unawaited(_pairingFailed(attempt));
        return;
      }
      if (_linkUp && ++_dropsBeforeAuth >= _maxDropsBeforeAuth) {
        unawaited(_pairingFailed(attempt));
        return;
      }
    }
    _retryLater(attempt);
  }

  /// Drops the link, shows "searching" and rescans after 2 s. The bond
  /// watcher stays alive during the wait, because Android can report the
  /// failed bond after the disconnect.
  void _retryLater(int attempt) {
    if (attempt != _attempt || _retryTimer != null) return;
    _stateChr = null;
    _on = null;
    _link = null;
    _notFoundTimer?.cancel();
    _notFoundTimer = null;
    for (final sub in [_scanSub, _connSub, _stateSub, _statusSub]) {
      unawaited(sub?.cancel().catchError((Object _) {}));
    }
    _scanSub = null;
    _connSub = null;
    _stateSub = null;
    _statusSub = null;
    final device = _device;
    if (device != null) {
      unawaited(device
          .disconnect(queue: false)
          .catchError((Object _) {}));
    } else {
      unawaited(FlutterBluePlus.stopScan().catchError((Object _) {}));
    }
    _emit(const HubSnapshot(HubPhase.searching));
    _retryTimer = Timer(const Duration(seconds: 2), () {
      if (attempt != _attempt) return;
      _retryTimer = null;
      unawaited(_beginScan());
    });
  }

  Future<void> _pairingFailed(int attempt) async {
    if (attempt != _attempt) return;
    _dropsBeforeAuth = 0;
    // Emit before awaiting the cleanup (the disconnect can take a moment),
    // so a later adapter change cannot be overwritten by this.
    final cleanup = _abandonAttempt();
    _emit(const HubSnapshot(HubPhase.pairingFailed));
    await cleanup;
  }
}

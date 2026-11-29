import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:permission_handler/permission_handler.dart';
import 'package:universal_ble/universal_ble.dart';

import 'hub_link.dart';
import 'hub_protocol.dart';

// The only file that talks to universal_ble or permission_handler.
//
// State machine (one link, one attempt at a time):
//
//   start ─► permission? ─no─► permissionDenied (fixProblem: ask / settings)
//              │yes
//              ▼
//           adapter on? ─no─► bluetoothOff (fixProblem: enable)
//              │yes                ▲ adapter off at any time
//              ▼                   │
//           searching ─10 s─► hubNotFound (still scanning)
//              │ scan result
//              ▼
//           connecting: connect 15 s, discover, subscribe Status then State
//              │                    │ pairing signal ─► pairingFailed
//              ▼                    │ other failure  ─► searching, rescan in 2 s
//           connected: read Status, then State; notifications update
//              │ disconnect / error ─► searching, rescan in 2 s
//
// Every scan/connect attempt has a number ([_attempt]). Abandoning an attempt
// (stop, adapter change, retry, pairing failure) bumps it, so any callback or
// await that finishes later sees a different number and does nothing. stop()
// also bumps [_session] so the adapter listener of an old start() is ignored.
//
// Each attempt also gets a fresh [AttemptFacts], filled only from events on
// subscriptions that attempt opened. Nothing from an earlier attempt (or a
// cached "last disconnect reason") can count toward "pairing failed".
//
// Signals that mean "pairing failed" (only while not yet authenticated, i.e.
// before both subscriptions succeed, including the 2 s wait after a failure):
//   1. universal_ble's pairingStateStream for the hub emits `false` during the
//      attempt. On Android this is a bond that went BONDING -> NONE (dialog
//      cancelled, wrong code, timed out) or any other bond loss.
//   2. A subscribe or read fails with an authentication-type error code
//      ([isAuthErrorName]), or `unknownError` carrying Android GATT status 137
//      (GATT_AUTH_FAIL).
//   3. A disconnect event during the attempt carries Android HCI reason 0x05
//      (AUTHENTICATION_FAILURE) or 0x06 (PIN_OR_KEY_MISSING), typically a
//      stale bond on the phone. The code is recorded whenever the event
//      arrives, also after an operation has already failed: on a link loss
//      the plugin first fails every pending operation with
//      `deviceDisconnected` and only then posts the disconnect event
//      (UniversalBlePlugin.kt, STATE_DISCONNECTED -> cleanUpConnection ->
//      failPendingOperations, then onConnectionChanged).
//   4. Fallback, so a silent cancel never loops for ever: three attempts in a
//      row in which the hub dropped us after the link was up and before
//      authenticating. A hub drop is decided when the attempt first fails and
//      is counted once: either the disconnect event came first, or an
//      operation failed with `deviceDisconnected` - in both cases while the
//      app had not itself asked to disconnect this attempt. The app's own
//      disconnect fails pending operations the same way and its event looks
//      alike, so only the app's own flag ([AttemptFacts.ownDisconnect], set
//      in _retryLater) tells them apart. Local timeouts, other discovery
//      errors and a missing service are not hub drops, and any attempt that
//      ends some other way breaks the run.
// Anything else is an ordinary failure. After three failures in a row that
// are not pairing failures, the screen shows "Hub not found" while retrying
// continues underneath.

/// What one connection attempt observed. Created fresh for every attempt.
@visibleForTesting
class AttemptFacts {
  /// The link came up (connect succeeded).
  bool linkUp = false;

  /// Both subscriptions succeeded, so the bond is good.
  bool authenticated = false;

  /// The pairing state stream reported "not paired" during this attempt.
  bool bondFailed = false;

  /// A protected operation failed with an authentication-type error.
  bool authError = false;

  /// Native (Android HCI) code of this attempt's disconnect event, if any.
  int? disconnectNativeCode;

  /// The hub dropped us after the link was up and before authentication.
  bool remoteDropBeforeAuth = false;

  /// The app itself asked to disconnect this attempt (its clean-up).
  bool ownDisconnect = false;
}

/// Owns the current attempt number and that attempt's [AttemptFacts]. Every
/// record call names its attempt; a call for any other attempt is ignored, so
/// a late event from an old attempt can never change the current facts.
@visibleForTesting
class AttemptTracker {
  int _id = 0;
  AttemptFacts _facts = AttemptFacts();

  int get id => _id;
  AttemptFacts get facts => _facts;

  /// Starts a new attempt with empty facts and returns its number.
  int next() {
    _id++;
    _facts = AttemptFacts();
    return _id;
  }

  bool isCurrent(int attempt) => attempt == _id;

  bool recordLinkUp(int attempt) => _set(attempt, (f) => f.linkUp = true);

  bool recordAuthenticated(int attempt) =>
      _set(attempt, (f) => f.authenticated = true);

  /// A failed operation. [deviceDisconnected] is true for the plugin's
  /// `deviceDisconnected` error, which it raises for every pending operation
  /// when the link goes down; before authentication, and unless the app had
  /// asked to disconnect, that is the hub dropping us.
  bool recordOpError(int attempt,
          {bool authError = false, bool deviceDisconnected = false}) =>
      _set(attempt, (f) {
        if (authError) f.authError = true;
        if (deviceDisconnected) _markDrop(f);
      });

  /// The app is about to disconnect this attempt itself.
  bool recordOwnDisconnect(int attempt) =>
      _set(attempt, (f) => f.ownDisconnect = true);

  /// The pairing state stream said "not paired". Ignored once authenticated.
  bool recordBondLost(int attempt) => _set(attempt, (f) {
        if (!f.authenticated) f.bondFailed = true;
      });

  /// A disconnect event. Its native code is always kept (the first non-zero
  /// one), whatever happened before; it is a hub drop unless the app asked
  /// for the disconnect.
  bool recordDisconnect(int attempt, int? nativeCode) => _set(attempt, (f) {
        if (nativeCode != null && nativeCode != 0) {
          f.disconnectNativeCode ??= nativeCode;
        }
        _markDrop(f);
      });

  static void _markDrop(AttemptFacts f) {
    if (f.linkUp && !f.authenticated && !f.ownDisconnect) {
      f.remoteDropBeforeAuth = true;
    }
  }

  bool _set(int attempt, void Function(AttemptFacts) change) {
    if (attempt != _id) return false;
    change(_facts);
    return true;
  }
}

@visibleForTesting
enum AttemptOutcome { pairingFailed, searching, hubNotFound }

/// Decides what a failed attempt means, counting failures across attempts.
@visibleForTesting
class RetryPolicy {
  static const int maxDropsBeforeAuth = 3;
  static const int maxQuietFailures = 3;
  static const Set<int> hciAuthReasons = {0x05, 0x06};

  int _dropsBeforeAuth = 0;
  int _failures = 0;

  /// True once enough ordinary failures in a row happened that the screen
  /// should say "Hub not found" instead of flipping Looking/Connecting.
  bool get quiet => _failures >= maxQuietFailures;

  void reset() {
    _dropsBeforeAuth = 0;
    _failures = 0;
  }

  /// A connection authenticated: the hub is reachable and the bond is good.
  void onAuthenticated() => reset();

  /// Whether [f] holds a direct pairing signal (1-3 in the file header).
  static bool pairingSignal(AttemptFacts f) {
    if (f.authenticated) return false;
    final code = f.disconnectNativeCode;
    return f.bondFailed ||
        f.authError ||
        (code != null && hciAuthReasons.contains(code));
  }

  /// Every failure signal of an attempt (operation error, disconnect event,
  /// bond lost) goes here, in the order it arrives. The first one decides the
  /// attempt and is the only one counted; [alreadyFailed] is true for later
  /// ones, which return null unless they turn the attempt into a pairing
  /// failure (for example the hub's 0x06 disconnect arriving after the
  /// subscribe already failed with `deviceDisconnected`).
  AttemptOutcome? onFailureSignal(AttemptFacts f,
      {required bool alreadyFailed}) {
    if (!alreadyFailed) return onAttemptFailed(f);
    if (pairingSignal(f)) {
      reset();
      return AttemptOutcome.pairingFailed;
    }
    return null;
  }

  /// Call once per failed attempt.
  AttemptOutcome onAttemptFailed(AttemptFacts f) {
    if (pairingSignal(f)) {
      reset();
      return AttemptOutcome.pairingFailed;
    }
    if (!f.authenticated && f.remoteDropBeforeAuth) {
      if (++_dropsBeforeAuth >= maxDropsBeforeAuth) {
        reset();
        return AttemptOutcome.pairingFailed;
      }
    } else {
      _dropsBeforeAuth = 0; // the run of hub disconnects is broken
    }
    _failures++;
    return quiet ? AttemptOutcome.hubNotFound : AttemptOutcome.searching;
  }
}

/// Whether a universal_ble error code (by enum name) on a protected GATT
/// operation means the operation needed a bond the phone does not have.
/// [details] is the exception's details; Android puts the raw GATT status
/// there, which is the only way to see 137 (GATT_AUTH_FAIL).
@visibleForTesting
bool isAuthErrorName(String codeName, {Object? details}) {
  const auth = {
    'insufficientAuthentication',
    'insufficientEncryption',
    'insufficientKeySize',
    'authenticationFailure',
    'protectionLevelNotMet',
    'notPaired',
    'pairingFailed',
    'pairingCancelled',
    'pairingTimeout',
  };
  if (auth.contains(codeName)) return true;
  return codeName == 'unknownError' && '$details'.trim() == '137';
}

/// Android blocks an app that starts more than 5 scans in 30 s. Given the
/// recent scan start times, how long to wait so at most 4 fall in any 30 s.
@visibleForTesting
Duration scanStartDelay(List<DateTime> recentStarts, DateTime now) {
  const window = Duration(seconds: 30);
  const maxStarts = 4;
  final inWindow =
      recentStarts.where((t) => now.difference(t) < window).toList()..sort();
  if (inWindow.length < maxStarts) return Duration.zero;
  final oldest = inWindow[inWindow.length - maxStarts];
  final wait = oldest.add(window).difference(now);
  return wait.isNegative ? Duration.zero : wait + const Duration(milliseconds: 200);
}

class BleHubLink implements HubLink {
  final StreamController<HubSnapshot> _controller =
      StreamController<HubSnapshot>.broadcast();
  HubSnapshot _current = const HubSnapshot(HubPhase.searching);

  bool _started = false;
  int _session = 0;
  final AttemptTracker _tracker = AttemptTracker();
  int get _attempt => _tracker.id;
  AttemptFacts get _facts => _tracker.facts;
  bool _adapterOn = false;
  bool _adapterKnown = false;
  Timer? _probeTimer;
  StreamSubscription<AvailabilityState>? _adapterSub;
  final RetryPolicy _policy = RetryPolicy();
  final List<DateTime> _scanStarts = [];

  // Per-attempt resources, all released by _abandonAttempt().
  StreamSubscription<BleDevice>? _scanSub;
  StreamSubscription<BleConnectionChange>? _connSub;
  StreamSubscription<bool>? _pairSub;
  StreamSubscription<Uint8List>? _stateSub;
  StreamSubscription<Uint8List>? _statusSub;
  Timer? _notFoundTimer;
  Timer? _retryTimer;
  Timer? _scanDelayTimer;
  String? _deviceId; // in memory only: never logged or stored
  bool _scanning = false;
  bool? _on;
  bool? _link;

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

  HubSnapshot get _lookingSnapshot => HubSnapshot(
      _policy.quiet ? HubPhase.hubNotFound : HubPhase.searching);

  // ---------------------------------------------------------------- public

  @override
  Future<void> start() async {
    if (_started) return;
    _started = true;
    final session = ++_session;
    try {
      await _run(session);
    } catch (_) {
      // Never a dead end: the fix button re-runs the whole start.
      if (session == _session) {
        _emit(const HubSnapshot(HubPhase.permissionDenied));
      }
    }
  }

  @override
  Future<void> stop() async {
    if (!_started) return;
    _started = false;
    _session++;
    _adapterOn = false;
    _adapterKnown = false;
    _probeTimer?.cancel();
    _probeTimer = null;
    _policy.reset();
    final adapterSub = _adapterSub;
    _adapterSub = null;
    // Emit before awaiting, so a quick resume's newer snapshot wins.
    _emit(const HubSnapshot(HubPhase.searching));
    final cleanup = _abandonAttempt();
    try {
      await adapterSub?.cancel();
    } catch (_) {}
    try {
      await cleanup.timeout(const Duration(seconds: 6));
    } catch (_) {}
  }

  @override
  Future<bool> setOn(bool on) async {
    final id = _deviceId;
    final attempt = _attempt;
    if (id == null ||
        !_facts.authenticated ||
        _current.phase != HubPhase.connected) {
      return false;
    }
    try {
      await UniversalBle.write(
        id,
        serviceUuid,
        stateUuid,
        Uint8List.fromList(encodeState(on)),
        withoutResponse: false,
        timeout: const Duration(seconds: 3),
      ).timeout(const Duration(seconds: 3));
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
          await _fixPermission();
        case HubPhase.bluetoothOff:
          await UniversalBle.enableBluetooth(
              timeout: const Duration(seconds: 60));
        case HubPhase.pairingFailed:
          _policy.reset();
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

  Future<void> _fixPermission() async {
    // Settings only if Android had already stopped asking *before* this tap;
    // otherwise ask, and stay on the fix button if the user denies again.
    final before = [for (final p in _permissions) await p.status];
    if (before.any((s) => s.isPermanentlyDenied)) {
      await openAppSettings();
      return;
    }
    if (!_started) return;
    // Ask again by running the whole start sequence afresh.
    await stop();
    await start();
  }

  Future<void> _run(int session) async {
    // Shows the system prompt only for permissions not yet granted (and not
    // when Android has stopped asking).
    final statuses = await _permissions.request();
    if (session != _session) return;
    if (!statuses.values.every((s) => s.isGranted)) {
      _emit(const HubSnapshot(HubPhase.permissionDenied));
      return;
    }
    await _adapterSub?.cancel();
    if (session != _session) return;
    _adapterOn = false;
    _adapterKnown = false;
    _adapterSub = UniversalBle.availabilityStream.listen(
      (s) => _onAdapter(session, s),
      onError: (Object _) {},
    );
    // The stream's first value comes from getBluetoothAvailabilityState(); if
    // that fails nothing arrives, so ask once more ourselves.
    await _probeAdapter(session);
  }

  Future<void> _probeAdapter(int session) async {
    try {
      final now = await UniversalBle.getBluetoothAvailabilityState();
      _onAdapter(session, now);
    } catch (_) {}
    if (session != _session || !_started || _adapterKnown) return;
    // Still nothing known: an ordinary failure (counts toward "Hub not
    // found"), then ask again in 2 s.
    final outcome = _policy.onAttemptFailed(AttemptFacts());
    _emit(HubSnapshot(outcome == AttemptOutcome.hubNotFound
        ? HubPhase.hubNotFound
        : HubPhase.searching));
    _probeTimer?.cancel();
    _probeTimer = Timer(const Duration(seconds: 2), () {
      _probeTimer = null;
      if (session == _session && !_adapterKnown) {
        unawaited(_probeAdapter(session));
      }
    });
  }

  void _onAdapter(int session, AvailabilityState s) {
    if (!_started || session != _session) return;
    if (s != AvailabilityState.unknown) _adapterKnown = true;
    switch (s) {
      case AvailabilityState.poweredOn:
        if (!_adapterOn) {
          _adapterOn = true;
          unawaited(_beginScan());
        }
      case AvailabilityState.poweredOff:
      case AvailabilityState.unsupported:
        _adapterOn = false;
        unawaited(_abandonAttempt());
        _emit(const HubSnapshot(HubPhase.bluetoothOff));
      case AvailabilityState.unauthorized:
        _adapterOn = false;
        unawaited(_abandonAttempt());
        _emit(const HubSnapshot(HubPhase.permissionDenied));
      case AvailabilityState.resetting: // turning on or off
      case AvailabilityState.unknown:
        break;
    }
  }

  /// Releases everything the current attempt holds and makes any of its
  /// pending callbacks stale. Bumps [_attempt] synchronously. Never throws.
  Future<void> _abandonAttempt() async {
    _tracker.next();
    for (final t in [_notFoundTimer, _retryTimer, _scanDelayTimer]) {
      t?.cancel();
    }
    _notFoundTimer = null;
    _retryTimer = null;
    _scanDelayTimer = null;
    final subs = [_scanSub, _connSub, _pairSub, _stateSub, _statusSub];
    _scanSub = null;
    _connSub = null;
    _pairSub = null;
    _stateSub = null;
    _statusSub = null;
    final id = _deviceId;
    _deviceId = null;
    final wasScanning = _scanning;
    _scanning = false;
    _on = null;
    _link = null;
    for (final sub in subs) {
      try {
        await sub?.cancel();
      } catch (_) {}
    }
    if (wasScanning) {
      try {
        await UniversalBle.stopScan();
      } catch (_) {}
    }
    if (id != null) {
      // Bypasses the command queue and cancels this device's queued commands.
      try {
        await UniversalBle.disconnect(id, timeout: const Duration(seconds: 5));
      } catch (_) {}
    }
  }

  // ------------------------------------------------------------- scanning

  Future<void> _beginScan() async {
    final cleanup = _abandonAttempt(); // bumps _attempt synchronously
    final attempt = _attempt;
    _emit(_lookingSnapshot);
    await cleanup;
    if (attempt != _attempt || !_started || !_adapterOn) return;

    // Armed now, so a throttled scan start does not leave "Looking" up longer.
    _notFoundTimer = Timer(const Duration(seconds: 10), () {
      if (attempt == _attempt && _current.phase == HubPhase.searching) {
        _emit(const HubSnapshot(HubPhase.hubNotFound));
      }
    });
    final now = DateTime.now();
    _scanStarts.removeWhere((t) => now.difference(t).inSeconds > 60);
    final delay = scanStartDelay(_scanStarts, now);
    if (delay > Duration.zero) {
      _scanDelayTimer = Timer(delay, () {
        if (attempt == _attempt) unawaited(_startScan(attempt));
      });
    } else {
      await _startScan(attempt);
    }
  }

  Future<void> _startScan(int attempt) async {
    _scanDelayTimer = null;
    _scanStarts.add(DateTime.now());
    _scanSub = UniversalBle.scanStream.listen(
      (device) {
        if (attempt != _attempt) return;
        unawaited(_onFound(attempt, device.deviceId));
      },
      onError: (Object _) => _onFailure(attempt),
    );
    try {
      _scanning = true;
      await UniversalBle.startScan(
        scanFilter: ScanFilter(withServices: [serviceUuid]),
      );
    } catch (_) {
      _scanning = false;
      _onFailure(attempt);
    }
  }

  Future<void> _onFound(int attempt, String deviceId) async {
    if (_deviceId != null) return; // already handling a result
    _deviceId = deviceId;
    _notFoundTimer?.cancel();
    _notFoundTimer = null;
    final scanSub = _scanSub;
    _scanSub = null;
    try {
      await scanSub?.cancel();
    } catch (_) {}
    if (_scanning) {
      _scanning = false;
      try {
        await UniversalBle.stopScan();
      } catch (_) {}
    }
    // A scan error may have started the retry meanwhile: then the retry wins
    // and this result is dropped (the next scan will find the hub again).
    if (attempt != _attempt || _retryTimer != null) return;
    await _connect(attempt, deviceId);
  }

  // ----------------------------------------------------------- connecting

  Future<void> _connect(int attempt, String id) async {
    if (!_policy.quiet) _emit(const HubSnapshot(HubPhase.connecting));
    try {
      // Listen before connecting, so the events of this attempt are caught.
      _pairSub = UniversalBle.pairingStateStream(id).listen(
        (paired) {
          if (paired || !_tracker.recordBondLost(attempt)) return;
          _onFailure(attempt);
        },
        onError: (Object _) {},
      );
      _connSub = UniversalBle.connectionChangeStream(id).listen((change) {
        if (change.isConnected) return;
        if (!_tracker.recordDisconnect(attempt, change.nativeErrorCode)) {
          return;
        }
        _onFailure(attempt);
      });

      await UniversalBle.connect(id, timeout: const Duration(seconds: 15));
      if (!_tracker.recordLinkUp(attempt)) return;

      final services = await UniversalBle.discoverServices(id,
          timeout: const Duration(seconds: 15));
      if (attempt != _attempt) return;
      final service = services
          .where((s) => BleUuidParser.compareStrings(s.uuid, serviceUuid))
          .firstOrNull;
      bool has(String uuid) =>
          service?.characteristics
              .any((c) => BleUuidParser.compareStrings(c.uuid, uuid)) ??
          false;
      if (!has(stateUuid) || !has(statusUuid)) {
        throw StateError('hub service or characteristics missing');
      }

      _statusSub = UniversalBle.characteristicValueStream(id, statusUuid,
              serviceId: serviceUuid)
          .listen((v) {
        if (attempt != _attempt) return;
        final link = decodeFlag(v);
        if (link == null) return;
        _link = link;
        if (_facts.authenticated) _emitConnected();
      });
      _stateSub = UniversalBle.characteristicValueStream(id, stateUuid,
              serviceId: serviceUuid)
          .listen((v) {
        if (attempt != _attempt) return;
        final on = decodeFlag(v);
        if (on == null) return;
        _on = on;
        if (_facts.authenticated) _emitConnected();
      });

      // The first protected operation: Android shows its pairing dialog here
      // if needed, so allow time for typing the code.
      await UniversalBle.subscribeNotifications(id, serviceUuid, statusUuid,
          timeout: const Duration(seconds: 60));
      if (attempt != _attempt) return;
      await UniversalBle.subscribeNotifications(id, serviceUuid, stateUuid,
          timeout: const Duration(seconds: 15));
      if (attempt != _attempt) return;

      _tracker.recordAuthenticated(attempt);
      _policy.onAuthenticated();
      final pairSub = _pairSub;
      _pairSub = null;
      unawaited(pairSub?.cancel().catchError((Object _) {}));
      _emitConnected();

      // Status first, so `on` is never shown without `link`.
      _applyRead(attempt, isStatus: true, await UniversalBle.read(
          id, serviceUuid, statusUuid,
          timeout: const Duration(seconds: 10)));
      if (attempt != _attempt) return;
      _applyRead(attempt, isStatus: false, await UniversalBle.read(
          id, serviceUuid, stateUuid,
          timeout: const Duration(seconds: 10)));
    } catch (e) {
      if (attempt != _attempt) return;
      if (e is UniversalBleException) {
        _tracker.recordOpError(attempt,
            authError: isAuthErrorName(e.code.name, details: e.details),
            deviceDisconnected:
                e.code == UniversalBleErrorCode.deviceDisconnected);
      }
      _onFailure(attempt);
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

  /// Called for every failure signal of the current attempt. The first one
  /// starts the 2 s wait; during the wait only a pairing signal still counts.
  void _onFailure(int attempt) {
    if (attempt != _attempt) return;
    final outcome = _policy.onFailureSignal(_facts,
        alreadyFailed: _retryTimer != null);
    if (outcome == null) return;
    if (outcome == AttemptOutcome.pairingFailed) {
      unawaited(_pairingFailed(attempt));
      return;
    }
    _retryLater(attempt, outcome: outcome);
  }

  /// Drops the link, shows "searching" (or "hub not found") and rescans after
  /// 2 s. The pairing watcher stays alive during the wait, because Android
  /// can report the failed bond after the disconnect.
  void _retryLater(int attempt,
      {AttemptOutcome outcome = AttemptOutcome.searching}) {
    if (attempt != _attempt || _retryTimer != null) return;
    _on = null;
    _link = null;
    _notFoundTimer?.cancel();
    _notFoundTimer = null;
    for (final sub in [_scanSub, _stateSub, _statusSub]) {
      unawaited(sub?.cancel().catchError((Object _) {}));
    }
    _scanSub = null;
    _stateSub = null;
    _statusSub = null;
    final id = _deviceId;
    if (id != null) {
      // Mark first: the plugin reports our own disconnect just like the hub's.
      _tracker.recordOwnDisconnect(attempt);
      unawaited(UniversalBle.disconnect(id, timeout: const Duration(seconds: 5))
          .catchError((Object _) {}));
    } else if (_scanning) {
      _scanning = false;
      unawaited(UniversalBle.stopScan().catchError((Object _) {}));
    }
    _emit(HubSnapshot(outcome == AttemptOutcome.hubNotFound
        ? HubPhase.hubNotFound
        : HubPhase.searching));
    _retryTimer = Timer(const Duration(seconds: 2), () {
      if (attempt != _attempt) return;
      _retryTimer = null;
      unawaited(_beginScan());
    });
  }

  Future<void> _pairingFailed(int attempt) async {
    if (attempt != _attempt) return;
    // Emit before awaiting the cleanup, so a later adapter change cannot be
    // overwritten by this.
    final cleanup = _abandonAttempt();
    _emit(const HubSnapshot(HubPhase.pairingFailed));
    await cleanup;
  }
}

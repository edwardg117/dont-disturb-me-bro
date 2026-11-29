import 'package:flutter_test/flutter_test.dart';
import 'package:dnd_sign/ble_hub_link.dart';

AttemptFacts facts({
  bool linkUp = false,
  bool authenticated = false,
  bool bondFailed = false,
  bool authError = false,
  int? disconnect,
}) =>
    AttemptFacts()
      ..linkUp = linkUp
      ..authenticated = authenticated
      ..bondFailed = bondFailed
      ..authError = authError
      ..disconnectNativeCode = disconnect;

void main() {
  group('RetryPolicy', () {
    test('direct pairing signals', () {
      for (final f in [
        facts(linkUp: true, bondFailed: true),
        facts(linkUp: true, authError: true),
        facts(linkUp: true, disconnect: 0x05),
        facts(disconnect: 0x06),
      ]) {
        expect(RetryPolicy().onAttemptFailed(f), AttemptOutcome.pairingFailed);
      }
    });

    test('ordinary disconnects are not pairing failures', () {
      final p = RetryPolicy();
      expect(p.onAttemptFailed(facts(linkUp: true, disconnect: 0x13)),
          AttemptOutcome.searching);
      expect(RetryPolicy().onAttemptFailed(facts(disconnect: 0x08)),
          AttemptOutcome.searching);
    });

    test('signals after authentication do not count', () {
      expect(
          RetryPolicy().onAttemptFailed(
              facts(linkUp: true, authenticated: true, disconnect: 0x05)),
          AttemptOutcome.searching);
    });

    test('three hub disconnects before auth in a row give pairingFailed', () {
      final p = RetryPolicy();
      AttemptFacts drop() => facts(linkUp: true, disconnect: 0x13)
        ..remoteDropBeforeAuth = true;
      expect(p.onAttemptFailed(drop()), AttemptOutcome.searching);
      expect(p.onAttemptFailed(drop()), AttemptOutcome.searching);
      expect(p.onAttemptFailed(drop()), AttemptOutcome.pairingFailed);
    });

    test('three discovery timeouts in a row give hubNotFound, not pairing',
        () {
      final p = RetryPolicy();
      // Link up, then a local timeout / GATT 133 / missing service: no
      // disconnect from the hub was observed.
      final outcomes = [
        for (var i = 0; i < 5; i++) p.onAttemptFailed(facts(linkUp: true))
      ];
      expect(outcomes, isNot(contains(AttemptOutcome.pairingFailed)));
      expect(outcomes.sublist(0, 2), everyElement(AttemptOutcome.searching));
      expect(outcomes.sublist(2), everyElement(AttemptOutcome.hubNotFound));
    });

    test('hub drop, timeout, hub drop is not a pairing failure', () {
      final p = RetryPolicy();
      AttemptFacts drop() =>
          facts(linkUp: true)..remoteDropBeforeAuth = true;
      expect(p.onAttemptFailed(drop()), AttemptOutcome.searching);
      expect(p.onAttemptFailed(facts(linkUp: true)), AttemptOutcome.searching);
      expect(p.onAttemptFailed(drop()), isNot(AttemptOutcome.pairingFailed));
      expect(p.onAttemptFailed(drop()), isNot(AttemptOutcome.pairingFailed));
    });

    test('three ordinary failures show hub not found until a connect', () {
      final p = RetryPolicy();
      expect(p.onAttemptFailed(facts()), AttemptOutcome.searching);
      expect(p.onAttemptFailed(facts()), AttemptOutcome.searching);
      expect(p.quiet, isFalse);
      expect(p.onAttemptFailed(facts()), AttemptOutcome.hubNotFound);
      expect(p.quiet, isTrue);
      expect(p.onAttemptFailed(facts()), AttemptOutcome.hubNotFound);
      p.onAuthenticated();
      expect(p.quiet, isFalse);
      expect(p.onAttemptFailed(facts()), AttemptOutcome.searching);
    });

    test('stale bond, then Try again with the hub off: no false pairing', () {
      final p = RetryPolicy();
      // Attempt 1: the phone's stale bond makes the hub drop the link with
      // PIN_OR_KEY_MISSING.
      expect(p.onAttemptFailed(facts(linkUp: true, disconnect: 0x06)),
          AttemptOutcome.pairingFailed);

      // The user forgets the device and taps Try again (policy reset by the
      // fix button), but the hub is off: each new attempt has its own, empty
      // facts, so attempt 1's reason cannot leak in.
      p.reset();
      expect(p.onAttemptFailed(facts()), AttemptOutcome.searching);
      expect(p.onAttemptFailed(facts()), AttemptOutcome.searching);
      expect(p.onAttemptFailed(facts()), AttemptOutcome.hubNotFound);
    });
  });

  group('AttemptTracker', () {
    test('each attempt starts with empty facts', () {
      final t = AttemptTracker();
      final a1 = t.next();
      t.recordLinkUp(a1);
      t.recordOwnDisconnect(a1);
      t.recordDisconnect(a1, 0x06);
      t.recordBondLost(a1);
      t.recordOpError(a1, authError: true, deviceDisconnected: true);
      expect(RetryPolicy.pairingSignal(t.facts), isTrue);

      final a2 = t.next();
      expect(a2, isNot(a1));
      final f = t.facts;
      expect(f.linkUp, isFalse);
      expect(f.bondFailed, isFalse);
      expect(f.authError, isFalse);
      expect(f.disconnectNativeCode, isNull);
      expect(f.remoteDropBeforeAuth, isFalse);
      expect(f.ownDisconnect, isFalse);
      expect(RetryPolicy.pairingSignal(f), isFalse);
    });

    test('late events from an old attempt are ignored', () {
      final t = AttemptTracker();
      final a1 = t.next();
      final a2 = t.next();
      expect(t.recordDisconnect(a1, 0x05), isFalse);
      expect(t.recordBondLost(a1), isFalse);
      expect(t.recordOpError(a1, authError: true), isFalse);
      expect(t.recordOwnDisconnect(a1), isFalse);
      expect(t.recordLinkUp(a1), isFalse);
      expect(t.isCurrent(a2), isTrue);
      expect(RetryPolicy.pairingSignal(t.facts), isFalse);
    });

    test('which disconnects are hub drops', () {
      final t = AttemptTracker();
      var a = t.next();
      t.recordDisconnect(a, 0x3e); // connect failed: link never up
      expect(t.facts.remoteDropBeforeAuth, isFalse);

      a = t.next();
      t.recordLinkUp(a);
      t.recordAuthenticated(a);
      t.recordDisconnect(a, 0x13); // after auth
      expect(t.facts.remoteDropBeforeAuth, isFalse);

      a = t.next();
      t.recordLinkUp(a);
      t.recordDisconnect(a, 0x13); // hub drop, event first
      expect(t.facts.remoteDropBeforeAuth, isTrue);

      a = t.next();
      t.recordLinkUp(a);
      t.recordOpError(a, deviceDisconnected: true); // hub drop, op first
      expect(t.facts.remoteDropBeforeAuth, isTrue);
    });

    test('our own clean-up is not a hub drop, but a code is still kept', () {
      final t = AttemptTracker();
      final a = t.next();
      t.recordLinkUp(a);
      // A local timeout: the app disconnects; the plugin then fails pending
      // operations with deviceDisconnected and posts the event, as for a hub
      // drop. Only our flag tells them apart.
      t.recordOwnDisconnect(a);
      t.recordOpError(a, deviceDisconnected: true);
      t.recordDisconnect(a, 0x16);
      expect(t.facts.remoteDropBeforeAuth, isFalse);
      expect(t.facts.disconnectNativeCode, 0x16);
    });

    test('the first non-zero disconnect code is kept', () {
      final t = AttemptTracker();
      final a = t.next();
      t.recordLinkUp(a);
      t.recordDisconnect(a, 0x06);
      t.recordDisconnect(a, null); // our synthetic clean-up event
      t.recordDisconnect(a, 0);
      expect(t.facts.disconnectNativeCode, 0x06);
    });

    test('stale bond then Try again with the hub off, through the tracker', () {
      final t = AttemptTracker();
      final p = RetryPolicy();
      var a = t.next();
      t.recordLinkUp(a);
      t.recordDisconnect(a, 0x06);
      expect(p.onAttemptFailed(t.facts), AttemptOutcome.pairingFailed);

      // Try again: scans that never find the hub; an old event arrives late.
      p.reset();
      final outcomes = <AttemptOutcome>[];
      for (var i = 0; i < 3; i++) {
        final old = a;
        a = t.next();
        t.recordDisconnect(old, 0x06);
        outcomes.add(p.onAttemptFailed(t.facts));
      }
      expect(outcomes, [
        AttemptOutcome.searching,
        AttemptOutcome.searching,
        AttemptOutcome.hubNotFound,
      ]);
    });
  });

  // The plugin's real order on a link loss: every pending operation fails
  // with deviceDisconnected first, then the disconnect event arrives. These
  // drive the tracker and RetryPolicy.onFailureSignal the way BleHubLink does
  // (each signal recorded, then judged; alreadyFailed once the first was
  // judged, and the app marks its own disconnect when it retries).
  group('plugin ordering', () {
    /// One attempt that dropped after link-up: returns the outcomes judged.
    List<AttemptOutcome?> attempt(
      AttemptTracker t,
      RetryPolicy p, {
      required List<void Function(int a)> signals,
    }) {
      final a = t.next();
      t.recordLinkUp(a);
      final outcomes = <AttemptOutcome?>[];
      var failed = false;
      for (final signal in signals) {
        signal(a);
        final o = p.onFailureSignal(t.facts, alreadyFailed: failed);
        outcomes.add(o);
        if (!failed) {
          failed = true;
          if (o != AttemptOutcome.pairingFailed) t.recordOwnDisconnect(a);
        }
        if (o == AttemptOutcome.pairingFailed) break;
      }
      return outcomes;
    }

    test('op error first, then the hub disconnect with 0x06: pairingFailed',
        () {
      final t = AttemptTracker();
      final p = RetryPolicy();
      final outcomes = attempt(t, p, signals: [
        (a) => t.recordOpError(a, deviceDisconnected: true),
        (a) => t.recordDisconnect(a, 0x06),
      ]);
      expect(outcomes, [AttemptOutcome.searching, AttemptOutcome.pairingFailed]);
    });

    test('op error then an ordinary hub disconnect, three times: '
        'pairingFailed by the fallback, each attempt counted once', () {
      final t = AttemptTracker();
      final p = RetryPolicy();
      final all = [
        for (var i = 0; i < 3; i++)
          attempt(t, p, signals: [
            (a) => t.recordOpError(a, deviceDisconnected: true),
            (a) => t.recordDisconnect(a, 0x13),
          ])
      ];
      expect(all[0], [AttemptOutcome.searching, null]);
      expect(all[1], [AttemptOutcome.searching, null]);
      expect(all[2], [AttemptOutcome.pairingFailed]);
    });

    test('local subscribe timeout then our own clean-up, three times: '
        'hubNotFound, never pairingFailed', () {
      final t = AttemptTracker();
      final p = RetryPolicy();
      final all = [
        for (var i = 0; i < 3; i++)
          attempt(t, p, signals: [
            (a) => t.recordOpError(a), // operationTimeout
            // After our disconnect: pending ops fail, then the event.
            (a) => t.recordOpError(a, deviceDisconnected: true),
            (a) => t.recordDisconnect(a, 0x16),
          ])
      ];
      expect(all.expand((o) => o), isNot(contains(AttemptOutcome.pairingFailed)));
      expect(all.map((o) => o.first), [
        AttemptOutcome.searching,
        AttemptOutcome.searching,
        AttemptOutcome.hubNotFound,
      ]);
    });
  });

  group('isAuthErrorName', () {
    test('auth codes', () {
      for (final n in [
        'insufficientAuthentication',
        'insufficientEncryption',
        'authenticationFailure',
        'pairingCancelled',
      ]) {
        expect(isAuthErrorName(n), isTrue, reason: n);
      }
    });

    test('GATT_AUTH_FAIL arrives as unknownError with status 137', () {
      expect(isAuthErrorName('unknownError', details: '137'), isTrue);
      expect(isAuthErrorName('unknownError', details: '133'), isFalse);
      expect(isAuthErrorName('unknownError'), isFalse);
    });

    test('ordinary errors', () {
      for (final n in [
        'deviceDisconnected',
        'operationTimeout',
        'operationCancelled',
        'connectionFailed',
        'failed',
      ]) {
        expect(isAuthErrorName(n), isFalse, reason: n);
      }
    });
  });

  group('scanStartDelay', () {
    final t0 = DateTime(2026, 11, 29, 12);

    test('no wait under four starts in 30 s', () {
      expect(scanStartDelay([], t0), Duration.zero);
      expect(
          scanStartDelay(
              [for (var i = 0; i < 3; i++) t0.add(Duration(seconds: i))],
              t0.add(const Duration(seconds: 3))),
          Duration.zero);
    });

    test('waits until the oldest of the last four is 30 s old', () {
      final starts = [for (var i = 0; i < 4; i++) t0.add(Duration(seconds: 2 * i))];
      final now = t0.add(const Duration(seconds: 7));
      final wait = scanStartDelay(starts, now);
      expect(wait, greaterThanOrEqualTo(const Duration(seconds: 23)));
      expect(wait, lessThan(const Duration(seconds: 24)));
    });

    test('old starts do not count', () {
      final starts = [for (var i = 0; i < 4; i++) t0.add(Duration(seconds: i))];
      expect(scanStartDelay(starts, t0.add(const Duration(seconds: 40))),
          Duration.zero);
    });
  });
}

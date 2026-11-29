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

    test('three link drops before auth give pairingFailed', () {
      final p = RetryPolicy();
      expect(p.onAttemptFailed(facts(linkUp: true)), AttemptOutcome.searching);
      expect(p.onAttemptFailed(facts(linkUp: true)), AttemptOutcome.searching);
      expect(p.onAttemptFailed(facts(linkUp: true)),
          AttemptOutcome.pairingFailed);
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

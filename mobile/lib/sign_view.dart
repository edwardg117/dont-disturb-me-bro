import 'hub_link.dart';

enum SignTone { on, off, warning, neutral }

class SignView {
  final String headline;
  final String status;
  final String? hint;
  final SignTone tone;
  final bool toggleEnabled;
  final String? fixLabel;

  const SignView({
    required this.headline,
    required this.status,
    this.hint,
    required this.tone,
    required this.toggleEnabled,
    this.fixLabel,
  });
}

const String _pending = '\u2026';

SignView signViewFor(HubSnapshot s) {
  switch (s.phase) {
    case HubPhase.connected:
      final on = s.on;
      if (on == null) {
        return const SignView(
            headline: _pending,
            status: 'Connected',
            tone: SignTone.neutral,
            toggleEnabled: false);
      }
      final headline = on ? 'DO NOT DISTURB' : 'Off';
      if (s.link == false) {
        return SignView(
            headline: headline,
            status: 'Sign unreachable',
            hint: 'Check the sign is plugged in.',
            tone: SignTone.warning,
            toggleEnabled: true);
      }
      return SignView(
          headline: headline,
          status: 'Connected',
          tone: on ? SignTone.on : SignTone.off,
          toggleEnabled: true);
    case HubPhase.searching:
      return const SignView(
          headline: _pending,
          status: 'Looking for the hub',
          tone: SignTone.neutral,
          toggleEnabled: false);
    case HubPhase.connecting:
      return const SignView(
          headline: _pending,
          status: 'Connecting',
          hint: 'Enter the 6-digit code from the card if asked.',
          tone: SignTone.neutral,
          toggleEnabled: false);
    case HubPhase.hubNotFound:
      return const SignView(
          headline: _pending,
          status: 'Hub not found',
          hint: 'Move closer to the button on your desk.',
          tone: SignTone.warning,
          toggleEnabled: false);
    case HubPhase.pairingFailed:
      return const SignView(
          headline: _pending,
          status: 'Pairing failed',
          hint: 'Try again. If it keeps failing, forget "DND Sign" in Bluetooth settings first.',
          tone: SignTone.warning,
          toggleEnabled: false,
          fixLabel: 'Try again');
    case HubPhase.bluetoothOff:
      return const SignView(
          headline: _pending,
          status: 'Bluetooth is off',
          tone: SignTone.warning,
          toggleEnabled: false,
          fixLabel: 'Turn on Bluetooth');
    case HubPhase.permissionDenied:
      return const SignView(
          headline: _pending,
          status: 'Bluetooth permission needed',
          tone: SignTone.warning,
          toggleEnabled: false,
          fixLabel: 'Allow');
  }
}

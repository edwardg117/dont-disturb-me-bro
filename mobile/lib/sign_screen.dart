import 'dart:async';
import 'dart:math' as math;

import 'package:material_ui/material_ui.dart';

import 'hub_link.dart';
import 'sign_view.dart';

class SignScreen extends StatefulWidget {
  const SignScreen({super.key, required this.link});

  final HubLink link;

  @override
  State<SignScreen> createState() => _SignScreenState();
}

class _SignScreenState extends State<SignScreen> {
  late HubSnapshot _snapshot;
  StreamSubscription<HubSnapshot>? _sub;
  Timer? _pendingTimer;
  bool _pending = false;

  @override
  void initState() {
    super.initState();
    _snapshot = widget.link.current;
    _sub = widget.link.snapshots.listen((s) {
      _pendingTimer?.cancel();
      setState(() {
        _snapshot = s;
        _pending = false;
      });
    });
  }

  @override
  void dispose() {
    _sub?.cancel();
    _pendingTimer?.cancel();
    super.dispose();
  }

  Future<void> _toggle() async {
    if (_pending) return;
    final target = !(_snapshot.on ?? false);
    setState(() => _pending = true);
    _pendingTimer?.cancel();
    _pendingTimer = Timer(const Duration(seconds: 3), () {
      if (mounted) setState(() => _pending = false);
    });
    final ok = await widget.link.setOn(target);
    if (!ok && mounted) {
      _pendingTimer?.cancel();
      setState(() => _pending = false);
      ScaffoldMessenger.of(context)
          .showSnackBar(const SnackBar(content: Text('Could not reach the hub')));
    }
  }

  @override
  Widget build(BuildContext context) {
    final view = signViewFor(_snapshot);
    final enabled = view.toggleEnabled && !_pending;
    final (Color fill, Color? ring) = switch (view.tone) {
      SignTone.on => (Colors.red.shade700, null),
      SignTone.off => (Colors.grey.shade600, null),
      SignTone.neutral => (Colors.grey.shade600, null),
      SignTone.warning => (Colors.grey.shade600, Colors.orange),
    };
    final size = MediaQuery.sizeOf(context);
    final diameter = math.min(size.width * 0.8, size.height * 0.45);

    return Scaffold(
      body: SafeArea(
        child: Center(
          child: SingleChildScrollView(
            padding: const EdgeInsets.all(24),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              children: [
                SizedBox(
                  width: diameter,
                  height: diameter,
                  child: Material(
                    color: enabled ? fill : fill.withValues(alpha: 0.6),
                    shape: CircleBorder(
                      side: ring == null
                          ? BorderSide.none
                          : BorderSide(color: ring, width: 8),
                    ),
                    child: InkWell(
                      key: const Key('toggle'),
                      customBorder: const CircleBorder(),
                      onTap: enabled ? _toggle : null,
                      child: Center(
                        child: Padding(
                          padding: const EdgeInsets.all(16),
                          child: Text(
                            view.headline,
                            key: const Key('headline'),
                            textAlign: TextAlign.center,
                            style: Theme.of(context)
                                .textTheme
                                .headlineLarge
                                ?.copyWith(
                                    color: Colors.white,
                                    fontWeight: FontWeight.bold),
                          ),
                        ),
                      ),
                    ),
                  ),
                ),
                const SizedBox(height: 32),
                Text(view.status,
                    key: const Key('status'),
                    textAlign: TextAlign.center,
                    style: Theme.of(context).textTheme.titleLarge),
                if (view.hint != null) ...[
                  const SizedBox(height: 8),
                  Text(view.hint!,
                      key: const Key('hint'),
                      textAlign: TextAlign.center,
                      style: Theme.of(context).textTheme.bodyMedium),
                ],
                if (view.fixLabel != null) ...[
                  const SizedBox(height: 16),
                  FilledButton(
                    key: const Key('fix'),
                    onPressed: () => widget.link.fixProblem(),
                    child: Text(view.fixLabel!),
                  ),
                ],
              ],
            ),
          ),
        ),
      ),
    );
  }
}

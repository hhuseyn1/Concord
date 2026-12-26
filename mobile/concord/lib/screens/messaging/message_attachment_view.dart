import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:url_launcher/url_launcher.dart';

import '../../api/api.dart';
import '../../l10n/app_localizations.dart';
import '../../providers/api_providers.dart';
import '../../providers/attachment_providers.dart';
import '../../theme/theme.dart';

const _imageExtensions = ['png', 'jpg', 'jpeg', 'webp', 'gif'];

String _filename(String url) {
  final withoutQuery = url.split('?').first;
  final segments = withoutQuery.split('/');
  return segments.isEmpty ? 'attachment' : segments.last;
}

String _extension(String url) {
  final name = _filename(url);
  final dot = name.lastIndexOf('.');
  return dot >= 0 ? name.substring(dot + 1).toLowerCase() : '';
}

bool _isGone(Object? error) => error is ApiException && (error.isNotFound || error.isForbidden);

class MessageAttachmentView extends ConsumerWidget {
  const MessageAttachmentView({super.key, required this.messageId, required this.url});

  final String messageId;
  final String? url;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final attachmentUrl = url;
    if (attachmentUrl == null || attachmentUrl.isEmpty) return const SizedBox.shrink();

    final colors = Theme.of(context).extension<ConcordColors>()!;
    final filename = _filename(attachmentUrl);
    final chip = _FileChip(filename: filename, colors: colors);

    if (!_imageExtensions.contains(_extension(attachmentUrl))) {
      return _tappable(context, ref, chip);
    }

    final link = ref.watch(attachmentLinkProvider(messageId));

    if (_isGone(link.error)) {
      return Padding(
        padding: const EdgeInsets.only(top: 6),
        child: _FileChip(filename: AppLocalizations.of(context).attachmentUnavailable, colors: colors),
      );
    }

    return _tappable(
      context,
      ref,
      link.hasValue
          ? ClipRRect(
              borderRadius: BorderRadius.circular(ConcordRadii.md),
              child: ConstrainedBox(
                constraints: const BoxConstraints(maxHeight: 260, maxWidth: 320),
                child: Image.network(
                  link.requireValue,
                  fit: BoxFit.cover,
                  errorBuilder: (context, error, stackTrace) => chip,
                ),
              ),
            )
          : chip,
    );
  }

  Widget _tappable(BuildContext context, WidgetRef ref, Widget child) {
    return Padding(
      padding: const EdgeInsets.only(top: 6),
      child: InkWell(
        borderRadius: BorderRadius.circular(ConcordRadii.md),
        onTap: () => _open(context, ref),
        child: child,
      ),
    );
  }

  Future<void> _open(BuildContext context, WidgetRef ref) async {
    final l10n = AppLocalizations.of(context);
    final messenger = ScaffoldMessenger.of(context);
    try {
      // Always a fresh link, because the one on screen may have expired.
      final link = await ref.read(filesServiceProvider).getAttachmentLink(messageId);
      await launchUrl(Uri.parse(link), mode: LaunchMode.externalApplication);
    } on ApiException catch (e) {
      messenger.showSnackBar(
        SnackBar(content: Text(_isGone(e) ? l10n.attachmentUnavailable : l10n.attachmentOpenFailed)),
      );
    }
  }
}

class _FileChip extends StatelessWidget {
  const _FileChip({required this.filename, required this.colors});

  final String filename;
  final ConcordColors colors;

  @override
  Widget build(BuildContext context) {
    final type = ConcordTypography.of(context);
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: ConcordSpacing.md, vertical: ConcordSpacing.sm),
      decoration: BoxDecoration(
        color: colors.surfaceSidebar,
        borderRadius: BorderRadius.circular(ConcordRadii.md),
        border: Border.all(color: colors.borderDefault),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          Icon(Icons.insert_drive_file_outlined, size: 16, color: colors.fgMuted),
          const SizedBox(width: ConcordSpacing.sm),
          Flexible(
            child: Text(
              filename,
              overflow: TextOverflow.ellipsis,
              style: TextStyle(fontSize: type.size(13), color: colors.fgDefault),
            ),
          ),
        ],
      ),
    );
  }
}

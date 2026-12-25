import 'dart:async';

import 'package:flutter_riverpod/flutter_riverpod.dart';

import 'api_providers.dart';

/// Links work for 10 minutes, so each one is reused for slightly less.
const _linkReuse = Duration(minutes: 9);

final attachmentLinkProvider = FutureProvider.autoDispose.family<String, String>((ref, messageId) async {
  final link = await ref.watch(filesServiceProvider).getAttachmentLink(messageId);
  final keepAlive = ref.keepAlive();
  final timer = Timer(_linkReuse, keepAlive.close);
  ref.onDispose(timer.cancel);
  return link;
});

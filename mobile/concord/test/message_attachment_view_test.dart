import 'package:concord/api/api.dart';
import 'package:concord/l10n/app_localizations.dart';
import 'package:concord/providers/attachment_providers.dart';
import 'package:concord/screens/messaging/message_attachment_view.dart';
import 'package:concord/theme/theme.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';

Future<List<String>> _pump(WidgetTester tester, String url, Future<String> Function() link) async {
  final requested = <String>[];
  await tester.pumpWidget(
    ProviderScope(
      overrides: [
        attachmentLinkProvider.overrideWith((ref, messageId) {
          requested.add(messageId);
          return link();
        }),
      ],
      child: MaterialApp(
        theme: ConcordTheme.light(),
        localizationsDelegates: AppLocalizations.localizationsDelegates,
        supportedLocales: AppLocalizations.supportedLocales,
        home: Scaffold(body: MessageAttachmentView(messageId: 'm1', url: url)),
      ),
    ),
  );
  await tester.pumpAndSettle();
  return requested;
}

void main() {
  for (final status in [403, 404]) {
    testWidgets('says the attachment is unavailable when the API answers $status', (tester) async {
      await _pump(tester, '/attachments/a.png', () async => throw ApiException(status, 'x'));
      expect(find.text('Attachment is no longer available'), findsOneWidget);
    });
  }

  testWidgets('loads an image through the link, not the stored address', (tester) async {
    final requested = await _pump(tester, '/attachments/a.png', () async => 'http://host/link');
    expect(requested, ['m1']);
    final image = tester.widget<Image>(find.byType(Image));
    expect((image.image as NetworkImage).url, 'http://host/link');
  });

  testWidgets('asks for no link until a file is opened', (tester) async {
    final requested = await _pump(tester, '/attachments/a.pdf', () async => 'http://host/link');
    expect(requested, isEmpty);
    expect(find.text('a.pdf'), findsOneWidget);
  });
}

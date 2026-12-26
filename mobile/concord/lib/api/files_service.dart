import 'dart:typed_data';

import 'api_client.dart';
import 'api_config.dart';
import 'models/file_upload_response.dart';
import 'models/json_utils.dart';

class FilesService {
  FilesService(this._client);

  final ApiClient _client;

  Future<FileUploadResponse> uploadAvatar({
    required Uint8List bytes,
    required String filename,
    String? contentType,
  }) async {
    final data = await _client.postMultipart(
      '/Files/Avatar',
      bytes: bytes,
      filename: filename,
      contentType: contentType,
    );
    return FileUploadResponse.fromJson(data as Map<String, dynamic>);
  }

  Future<FileUploadResponse> uploadServerIcon({
    required Uint8List bytes,
    required String filename,
    String? contentType,
  }) async {
    final data = await _client.postMultipart(
      '/Files/ServerIcon',
      bytes: bytes,
      filename: filename,
      contentType: contentType,
    );
    return FileUploadResponse.fromJson(data as Map<String, dynamic>);
  }

  Future<FileUploadResponse> uploadAttachment({
    required Uint8List bytes,
    required String filename,
    String? contentType,
  }) async {
    final data = await _client.postMultipart(
      '/Files/Attachment',
      bytes: bytes,
      filename: filename,
      contentType: contentType,
    );
    return FileUploadResponse.fromJson(data as Map<String, dynamic>);
  }

  /// Returns a link that opens the message's attachment for a few minutes.
  Future<String> getAttachmentLink(String messageId) async {
    final data = await _client.get('/Files/Attachment/$messageId/Link');
    return '${ApiConfig.baseUrl}${(data as Map<String, dynamic>).field('Url') as String}';
  }
}

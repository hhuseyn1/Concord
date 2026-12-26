import { getApiBaseUrl, request, uploadFile, uploadFileWithProgress } from './httpClient';

export async function uploadAvatar(file) {
  return uploadFile('Files/Avatar', file);
}

export async function uploadServerIcon(file) {
  return uploadFile('Files/ServerIcon', file);
}

export async function uploadAttachment(file) {
  return uploadFile('Files/Attachment', file);
}

export function uploadAttachmentWithProgress(file, onProgress) {
  return uploadFileWithProgress('Files/Attachment', file, onProgress);
}

export async function getAttachmentLink(messageId) {
  const { Url, ExpiresInSeconds } = await request(`Files/Attachment/${messageId}/Link`);
  return { url: `${getApiBaseUrl()}${Url}`, expiresAt: Date.now() + ExpiresInSeconds * 1000 };
}

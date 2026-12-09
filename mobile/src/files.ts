import type { AttachmentResponse, MessageAttachmentResponse } from '@contracts';
import * as DocumentPicker from 'expo-document-picker';
import { Directory, File, Paths } from 'expo-file-system';
import * as ImagePicker from 'expo-image-picker';
import * as Sharing from 'expo-sharing';
import type { ApiClient } from '@/api/client';
import { knockTwice, type LocalFile } from '@/api/knockTwice';

/** "2.4 MB" style sizes, in the device language's number format. */
export function formatSize(bytes: number): string {
  const units = ['B', 'KB', 'MB', 'GB'];
  let value = bytes;
  let unit = 0;
  while (value >= 1024 && unit < units.length - 1) {
    value /= 1024;
    unit++;
  }
  const digits = unit === 0 || value >= 10 ? 0 : 1;
  return `${value.toLocaleString(undefined, { maximumFractionDigits: digits, minimumFractionDigits: digits })} ${units[unit]}`;
}

/** A name that is safe as one path segment in the app's cache. */
export function safeFileName(name: string): string {
  const cleaned = name.replace(/[\\/:*?"<>|\u0000-\u001f]/g, '_').replace(/^\.+/, '').trim();
  return (cleaned || 'file').slice(-120);
}

export const isImage = (file: Pick<MessageAttachmentResponse, 'kind' | 'contentType'>) => file.kind === 'image' && file.contentType !== 'image/svg+xml';

export type UploadState = 'ready' | 'waiting' | 'failed';

/** Where an uploaded file stands: a scanned upload waits until the scan finishes. */
export function uploadState(status: AttachmentResponse['status']): UploadState {
  if (status === 'ready') return 'ready';
  if (status === 'pending_upload' || status === 'quarantined') return 'waiting';
  return 'failed';
}

/** Asks again until a scanned upload is ready or rejected (about a minute at most). */
export async function waitUntilReady(
  api: ApiClient,
  attachmentId: string,
  sleep: (ms: number) => Promise<void> = (ms) => new Promise((resolve) => setTimeout(resolve, ms)),
  attempts = 30,
): Promise<UploadState> {
  for (let i = 0; i < attempts; i++) {
    await sleep(2000);
    const state = uploadState((await knockTwice.attachment(api, attachmentId)).status);
    if (state !== 'waiting') return state;
  }
  return 'failed';
}

/** Photos from the device's picker (no permission prompt on Android 13 and later). */
export async function pickPhotos(): Promise<LocalFile[]> {
  const result = await ImagePicker.launchImageLibraryAsync({ mediaTypes: ['images', 'videos'], allowsMultipleSelection: true, quality: 1 });
  if (result.canceled) return [];
  return result.assets.map((asset, index) => ({
    uri: asset.uri,
    blob: new File(asset.uri),
    name: asset.fileName ?? `photo-${Date.now()}-${index}.${asset.type === 'video' ? 'mp4' : 'jpg'}`,
    type: asset.mimeType ?? (asset.type === 'video' ? 'video/mp4' : 'image/jpeg'),
    ...(asset.fileSize !== undefined ? { size: asset.fileSize } : {}),
  }));
}

/** Any file from the system's document picker. */
export async function pickDocuments(): Promise<LocalFile[]> {
  const result = await DocumentPicker.getDocumentAsync({ multiple: true, copyToCacheDirectory: true });
  if (result.canceled) return [];
  return result.assets.map((asset) => ({
    uri: asset.uri,
    blob: new File(asset.uri),
    name: asset.name,
    type: asset.mimeType ?? 'application/octet-stream',
    ...(asset.size !== undefined ? { size: asset.size } : {}),
  }));
}

/**
 * Downloads a file into the app's cache with the signed-in session, then hands it to the system
 * so the person can open it in another app or save it.
 */
export async function openAttachment(api: ApiClient, file: Pick<MessageAttachmentResponse, 'id' | 'fileName' | 'contentType'>, dialogTitle: string): Promise<void> {
  const folder = new Directory(Paths.cache, 'attachments', file.id);
  if (!folder.exists) folder.create({ intermediates: true });
  const local = new File(folder, safeFileName(file.fileName));
  if (!local.exists) {
    const bytes = await api.bytes(knockTwice.contentPath(file.id));
    local.create();
    try {
      await local.write(new Uint8Array(bytes));
    } catch (error) {
      local.delete();
      throw error;
    }
  }
  await Sharing.shareAsync(local.uri, { mimeType: file.contentType, dialogTitle });
}

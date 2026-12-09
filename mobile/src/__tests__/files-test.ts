import type { ApiClient } from '../api/client';
import { formatSize, isImage, safeFileName, uploadState, waitUntilReady } from '../files';

jest.mock('expo-document-picker', () => ({}));
jest.mock('expo-file-system', () => ({}));
jest.mock('expo-image-picker', () => ({}));
jest.mock('expo-sharing', () => ({}));

describe('files', () => {
  it('formats sizes', () => {
    expect(formatSize(512)).toBe('512 B');
    expect(formatSize(1536)).toBe('1.5 KB');
    expect(formatSize(25 * 1024 * 1024)).toBe('25 MB');
  });

  it('makes names safe for the cache', () => {
    expect(safeFileName('../../etc/passwd')).toBe('_.._etc_passwd');
    expect(safeFileName('a:b*c?.pdf')).toBe('a_b_c_.pdf');
    expect(safeFileName('...')).toBe('file');
  });

  it('shows images inline but not SVG', () => {
    expect(isImage({ kind: 'image', contentType: 'image/png' })).toBe(true);
    expect(isImage({ kind: 'image', contentType: 'image/svg+xml' })).toBe(false);
    expect(isImage({ kind: 'file', contentType: 'application/pdf' })).toBe(false);
  });

  it('maps upload statuses', () => {
    expect(uploadState('ready')).toBe('ready');
    expect(uploadState('quarantined')).toBe('waiting');
    expect(uploadState('rejected')).toBe('failed');
  });

  it('waits for a scanned upload', async () => {
    const statuses = ['quarantined', 'quarantined', 'ready'];
    const api = { get: jest.fn(async () => ({ status: statuses.shift() })) } as unknown as ApiClient;
    expect(await waitUntilReady(api, 'a1', async () => undefined)).toBe('ready');
    expect(api.get).toHaveBeenCalledTimes(3);
    const stuck = { get: jest.fn(async () => ({ status: 'quarantined' })) } as unknown as ApiClient;
    expect(await waitUntilReady(stuck, 'a1', async () => undefined, 3)).toBe('failed');
  });
});

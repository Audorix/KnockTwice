import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import { act, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n, { initI18n } from '../../i18n/i18n';
import { formatDuration, pickVoiceFormat, useVoiceNote, VoiceNoteNotReady } from './VoiceNote';

/** A stand-in for the browser recorder: start, then stop hands over one chunk. */
class FakeRecorder {
  static supported = new Set(['audio/webm;codecs=opus', 'audio/ogg;codecs=opus']);
  static isTypeSupported = (type: string) => FakeRecorder.supported.has(type);
  static last: FakeRecorder | null = null;
  state: 'inactive' | 'recording' = 'inactive';
  ondataavailable: ((event: { data: Blob }) => void) | null = null;
  onstop: (() => void) | null = null;
  constructor(
    public stream: MediaStream,
    public options: { mimeType: string },
  ) {
    FakeRecorder.last = this;
  }
  start() {
    this.state = 'recording';
  }
  stop() {
    this.state = 'inactive';
    this.ondataavailable?.({ data: new Blob(['voice'], { type: this.options.mimeType }) });
    this.onstop?.();
  }
}

const track = { stop: vi.fn() };
const getUserMedia = vi.fn();

function Harness({ onSend, allowed = ['weba', 'ogg', 'm4a'] }: { onSend: (file: File) => Promise<void>; allowed?: string[] }) {
  const voice = useVoiceNote({ allowedExtensions: allowed, maxFileSize: 1024, onSend });
  return (
    <div>
      {voice.panel}
      {voice.button}
    </div>
  );
}

describe('Voice notes (Phase 69)', () => {
  beforeAll(async () => {
    await initI18n();
    await i18n.changeLanguage('en');
  });
  beforeEach(() => {
    vi.stubGlobal('MediaRecorder', FakeRecorder);
    Object.defineProperty(navigator, 'mediaDevices', { configurable: true, value: { getUserMedia } });
    getUserMedia.mockResolvedValue({ getTracks: () => [track] });
    URL.createObjectURL = vi.fn(() => 'blob:voice');
    URL.revokeObjectURL = vi.fn();
    track.stop.mockClear();
  });
  afterEach(() => {
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  it('picks the first format the browser records and the server accepts', () => {
    expect(pickVoiceFormat(['weba', 'ogg'])?.extension).toBe('weba');
    expect(pickVoiceFormat(['ogg'])?.extension).toBe('ogg');
    expect(pickVoiceFormat(['mp3'])).toBeNull();
    expect(formatDuration(65)).toBe('1:05');
  });

  it('records, previews, and sends only after Send', async () => {
    const onSend = vi.fn(async (file: File) => {
      expect(file.name).toMatch(/^voice-note-\d{8}-\d{6}\.weba$/);
      expect(file.type).toBe('audio/webm');
    });
    const user = userEvent.setup();
    render(<Harness onSend={onSend} />);

    await user.click(screen.getByRole('button', { name: 'Record a voice note' }));
    expect(getUserMedia).toHaveBeenCalledWith({ audio: true });
    expect(FakeRecorder.last?.options.mimeType).toBe('audio/webm;codecs=opus');
    expect(screen.getByRole('status')).toHaveTextContent('Recording 0:00');
    expect(screen.queryByRole('button', { name: 'Record a voice note' })).not.toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Stop' }));
    expect(track.stop).toHaveBeenCalled();
    const player = screen.getByLabelText('Voice note preview');
    expect(player.tagName).toBe('AUDIO');
    expect(player).toHaveAttribute('src', 'blob:voice');
    expect(onSend).not.toHaveBeenCalled();

    await user.click(screen.getByRole('button', { name: 'Send voice note' }));
    expect(onSend).toHaveBeenCalledTimes(1);
    expect(screen.queryByLabelText('Voice note preview')).not.toBeInTheDocument();
    expect(URL.revokeObjectURL).toHaveBeenCalledWith('blob:voice');
    expect(screen.getByRole('button', { name: 'Record a voice note' })).toBeInTheDocument();
  });

  it('discards a preview and cancels a recording without sending', async () => {
    const onSend = vi.fn(async () => undefined);
    const user = userEvent.setup();
    render(<Harness onSend={onSend} />);

    await user.click(screen.getByRole('button', { name: 'Record a voice note' }));
    await user.click(screen.getByRole('button', { name: 'Cancel' }));
    expect(screen.queryByLabelText('Voice note preview')).not.toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Record a voice note' }));
    await user.click(screen.getByRole('button', { name: 'Stop' }));
    await user.click(screen.getByRole('button', { name: 'Discard' }));
    expect(screen.queryByLabelText('Voice note preview')).not.toBeInTheDocument();
    expect(onSend).not.toHaveBeenCalled();
  });

  it('keeps the preview when sending fails, and explains a blocked microphone', async () => {
    const onSend = vi.fn(async () => {
      throw new VoiceNoteNotReady('rejected');
    });
    const user = userEvent.setup();
    render(<Harness onSend={onSend} />);
    await user.click(screen.getByRole('button', { name: 'Record a voice note' }));
    await user.click(screen.getByRole('button', { name: 'Stop' }));
    await user.click(screen.getByRole('button', { name: 'Send voice note' }));
    expect(screen.getByRole('alert')).toHaveTextContent('it was not cleared by the file check');
    expect(screen.getByLabelText('Voice note preview')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Discard' }));

    getUserMedia.mockRejectedValueOnce(new DOMException('denied', 'NotAllowedError'));
    await user.click(screen.getByRole('button', { name: 'Record a voice note' }));
    expect(screen.getByRole('alert')).toHaveTextContent('The microphone is not available');
  });

  it('is hidden when the browser cannot record or the type is not allowed', () => {
    const { unmount } = render(<Harness onSend={async () => undefined} allowed={['pdf']} />);
    expect(screen.queryByRole('button', { name: 'Record a voice note' })).not.toBeInTheDocument();
    unmount();
    vi.stubGlobal('MediaRecorder', undefined);
    render(<Harness onSend={async () => undefined} />);
    expect(screen.queryByRole('button', { name: 'Record a voice note' })).not.toBeInTheDocument();
  });

  it('refuses a recording larger than the upload limit', async () => {
    const onSend = vi.fn(async () => undefined);
    const user = userEvent.setup();
    render(<Harness onSend={onSend} />);
    await user.click(screen.getByRole('button', { name: 'Record a voice note' }));
    const recorder = FakeRecorder.last!;
    act(() => {
      recorder.ondataavailable?.({ data: new Blob([new Uint8Array(2048)]) });
    });
    await user.click(screen.getByRole('button', { name: 'Stop' }));
    await user.click(screen.getByRole('button', { name: 'Send voice note' }));
    expect(screen.getByRole('alert')).toHaveTextContent('1 KB');
    expect(onSend).not.toHaveBeenCalled();
  });
});

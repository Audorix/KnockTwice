import { act, renderHook } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { listenForInstallPrompt, useInstallPrompt } from './installPrompt';

describe('Installing the app (Phase 63)', () => {
  it('keeps the browser install prompt until the person asks to install', async () => {
    listenForInstallPrompt();
    const { result } = renderHook(() => useInstallPrompt());
    expect(result.current.state).toBe('unavailable');

    const prompt = vi.fn(() => Promise.resolve());
    const event = Object.assign(new Event('beforeinstallprompt', { cancelable: true }), {
      prompt,
      userChoice: Promise.resolve({ outcome: 'accepted' as const }),
    });
    act(() => void window.dispatchEvent(event));
    expect(event.defaultPrevented).toBe(true);
    expect(result.current.state).toBe('available');

    let accepted = false;
    await act(async () => {
      accepted = await result.current.install();
    });
    expect(prompt).toHaveBeenCalledOnce();
    expect(accepted).toBe(true);
    expect(result.current.state).toBe('unavailable');
  });
});

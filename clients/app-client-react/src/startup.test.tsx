import { describe, it, expect, vi, afterEach } from 'vitest';
import { act, cleanup, fireEvent, render, screen } from '@testing-library/react';
import { PlatformContext } from './context';
import { StartupGate } from './startup';

afterEach(cleanup);

describe('StartupGate', () => {
  it('shows children when database is ok', async () => {
    const get = vi.fn(async () => ({ status: 'ok', database: 'ok' }));

    render(
      <PlatformContext.Provider value={{ api: { get } } as any}>
        <StartupGate>
          <p>app content</p>
        </StartupGate>
      </PlatformContext.Provider>
    );

    await act(async () => {});

    expect(screen.getByText('app content')).toBeTruthy();
  });

  it('shows try again when database is always unavailable', async () => {
    const get = vi.fn(async () => ({ status: 'ok', database: 'unavailable' }));

    render(
      <PlatformContext.Provider value={{ api: { get } } as any}>
        <StartupGate options={{ delaysMs: [1], timeoutMs: 20 }}>
          <p>app content</p>
        </StartupGate>
      </PlatformContext.Provider>
    );

    await screen.findByText('Try again');
    expect(screen.queryByText('app content')).toBeNull();
  });

  it('shows children after clicking try again when database becomes ok', async () => {
    let shouldSucceed = false;
    const get = vi.fn(async () => {
      if (shouldSucceed) {
        return { status: 'ok', database: 'ok' };
      }
      return { status: 'ok', database: 'unavailable' };
    });

    render(
      <PlatformContext.Provider value={{ api: { get } } as any}>
        <StartupGate options={{ delaysMs: [1], timeoutMs: 20 }}>
          <p>app content</p>
        </StartupGate>
      </PlatformContext.Provider>
    );

    await screen.findByText('Try again');

    await act(async () => {
      shouldSucceed = true;
      fireEvent.click(screen.getByText('Try again'));
    });

    expect(await screen.findByText('app content')).toBeTruthy();
  });
});

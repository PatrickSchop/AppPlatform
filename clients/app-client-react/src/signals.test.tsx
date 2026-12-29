import { describe, it, expect, vi } from 'vitest';
import { render } from '@testing-library/react';
import { PlatformContext } from './context';
import { useSignal } from './hooks';

describe('useSignal', () => {
  function setup() {
    const listeners = new Map<string, () => void>();
    const signals = {
      subscribe: vi.fn((topic: string, listener: () => void) => {
        listeners.set(topic, listener);
        return () => void listeners.delete(topic);
      }),
    };
    function Notes({ onChange }: { onChange: () => void }) {
      useSignal('notes', onChange);
      return null;
    }
    const ui = (onChange: () => void) => (
      <PlatformContext.Provider value={{ signals } as any}>
        <Notes onChange={onChange} />
      </PlatformContext.Provider>
    );
    return { listeners, signals, ui };
  }

  it('calls the latest callback without subscribing again, and unsubscribes on unmount', () => {
    const { listeners, signals, ui } = setup();
    const first = vi.fn();
    const second = vi.fn();
    const view = render(ui(first));
    view.rerender(ui(second));

    listeners.get('notes')!();

    expect(first).not.toHaveBeenCalled();
    expect(second).toHaveBeenCalledTimes(1);
    expect(signals.subscribe).toHaveBeenCalledTimes(1);

    view.unmount();
    expect(listeners.size).toBe(0);
  });
});

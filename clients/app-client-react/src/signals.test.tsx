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
    function Notes({ onChange, options }: { onChange: () => void; options?: any }) {
      useSignal('notes', onChange, options);
      return null;
    }
    const ui = (onChange: () => void, options?: any) => (
      <PlatformContext.Provider value={{ signals } as any}>
        <Notes onChange={onChange} options={options} />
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

  it('sends the headers of the last render without subscribing again', () => {
    const { signals, ui } = setup();
    const first = () => ({ 'X-Player-Token': 'a' });
    const second = () => ({ 'X-Player-Token': 'b' });
    const view = render(ui(() => {}, { headers: first }));
    view.rerender(ui(() => {}, { headers: second }));

    expect(signals.subscribe).toHaveBeenCalledTimes(1);
    const options = signals.subscribe.mock.calls[0][2];
    expect(options.headers()).toEqual({ 'X-Player-Token': 'b' });
  });

  it('sends no headers when there are no options', () => {
    const { signals, ui } = setup();
    render(ui(() => {}));

    expect(signals.subscribe).toHaveBeenCalledTimes(1);
    const options = signals.subscribe.mock.calls[0][2];
    expect(options?.headers?.() ?? {}).toEqual({});
  });
});

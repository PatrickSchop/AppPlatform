import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { describe, expect, it, vi } from 'vitest';
import { SIGNAL_CLIENT } from './injection-tokens';
import { onServerSignal } from './on-server-signal';

describe('onServerSignal', () => {
  it('subscribes with the component and unsubscribes when it is destroyed', () => {
    const listeners = new Map<string, () => void>();
    const client = {
      subscribe: (topic: string, listener: () => void) => {
        listeners.set(topic, listener);
        return () => void listeners.delete(topic);
      },
      hold: () => () => {},
    };
    const load = vi.fn();

    @Component({ selector: 'test-notes', standalone: true, template: '' })
    class NotesComponent {
      constructor() {
        onServerSignal('notes', load);
      }
    }

    TestBed.configureTestingModule({ providers: [{ provide: SIGNAL_CLIENT, useValue: client }] });
    const fixture = TestBed.createComponent(NotesComponent);

    listeners.get('notes')!();
    expect(load).toHaveBeenCalledTimes(1);

    fixture.destroy();
    expect(listeners.size).toBe(0);
  });
});

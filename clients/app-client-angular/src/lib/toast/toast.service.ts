import { Injectable, signal } from '@angular/core';

export type ToastType = 'info' | 'error' | 'warning';

export interface Toast {
  id: string;
  message: string;
  type: ToastType;
}

/** Short messages in the corner of the screen. Render them with <ps-toast /> once, in the root component. */
@Injectable({ providedIn: 'root' })
export class ToastService {
  private counter = 0;
  readonly toasts = signal<Toast[]>([]);

  /** Shows a message; it disappears after `durationMs` (default 5 s). */
  show(message: string, type: ToastType = 'info', durationMs = 5000): void {
    const id = `${Date.now()}-${++this.counter}`;
    this.toasts.update(list => [...list, { id, message, type }]);
    setTimeout(() => this.remove(id), durationMs);
  }

  remove(id: string): void {
    this.toasts.update(list => list.filter(t => t.id !== id));
  }
}

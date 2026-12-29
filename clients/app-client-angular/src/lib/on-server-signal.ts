import { DestroyRef, inject } from '@angular/core';
import { SIGNAL_CLIENT } from './injection-tokens';

/**
 * Calls the listener when the topic changed on the server: once shortly after subscribing, then after
 * every change, and when the user returns to the tab. Load your data in it. Call this in a constructor or
 * field initializer; the subscription ends with the component. The topic must be registered in the
 * back-end (AddSignalTopic).
 * Throws when the app has signals off (signals:enabled in the back-end).
 */
export function onServerSignal(topic: string, listener: () => void): void {
  const stop = inject(SIGNAL_CLIENT).subscribe(topic, listener);
  inject(DestroyRef).onDestroy(stop);
}

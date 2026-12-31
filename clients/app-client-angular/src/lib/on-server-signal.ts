import { DestroyRef, inject } from '@angular/core';
import type { SignalSubscribeOptions } from '@patrickschop/app-client';
import { SIGNAL_CLIENT } from './injection-tokens';

/**
 * Calls the listener when the topic changed on the server: once shortly after subscribing, then after
 * every change, and when the user returns to the tab. Load your data in it. Call this in a constructor or
 * field initializer; the subscription ends with the component. The topic must be registered in the
 * back-end (AddSignalTopic).
 * For a resource topic, options sends headers with every wait request, for example a player's token.
 * Throws when the app has signals off (signals:enabled in the back-end).
 */
export function onServerSignal(
  topic: string,
  listener: () => void,
  options?: SignalSubscribeOptions
): void {
  const stop = inject(SIGNAL_CLIENT).subscribe(topic, listener, options);
  inject(DestroyRef).onDestroy(stop);
}

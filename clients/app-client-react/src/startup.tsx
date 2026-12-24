import { ReactNode, JSX, useEffect, useMemo, useSyncExternalStore } from 'react';
import { DatabaseStatusStore, type DatabaseStatus, type WaitForDatabaseOptions } from '@patrickschop/app-client';
import { usePlatformContext } from './context';

export function useDatabaseStatus(options?: WaitForDatabaseOptions): { status: DatabaseStatus; retry: () => void } {
  const { api } = usePlatformContext();
  // One store per ApiClient; options are read once.
  const store = useMemo(() => new DatabaseStatusStore(api, options), [api]);
  useEffect(() => {
    void store.start();
  }, [store]);
  const status = useSyncExternalStore(
    listener => store.subscribe(listener),
    () => store.getStatus(),
    () => store.getStatus(),
  );
  return { status, retry: () => void store.retry() };
}

export interface StartupGateProps {
  children: ReactNode;
  message?: string;
  failedMessage?: string;
  options?: WaitForDatabaseOptions;
}

/** Renders its children once the database answers; until then a spinner, on failure a retry. */
export function StartupGate({
  children,
  message = 'The application is starting up.',
  failedMessage = 'The application did not start in time. Please try again.',
  options,
}: StartupGateProps): JSX.Element {
  const { status, retry } = useDatabaseStatus(options);
  if (status === 'ready') return <>{children}</>;
  if (status === 'failed') {
    return (
      <div className="ps-startup ps-startup-failed" role="alert">
        <p className="ps-startup-message">{failedMessage}</p>
        <button type="button" className="ps-startup-retry" onClick={retry}>Try again</button>
      </div>
    );
  }
  return (
    <div className="ps-startup" role="status">
      <div className="ps-startup-spinner" aria-hidden="true" />
      <p className="ps-startup-message ps-startup-message-delayed">{message}</p>
    </div>
  );
}

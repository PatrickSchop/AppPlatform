import {
  ReactNode,
  useState,
  useEffect,
  useRef,
  JSX,
} from 'react';
import { createPlatformClient } from '@patrickschop/app-client';
import { PlatformContext } from './context';
import { TenantProvider } from './tenancy';

type PlatformClient = Awaited<ReturnType<typeof createPlatformClient>>;

export interface PlatformProviderProps {
  configUrl?: string;
  children: ReactNode;
  fallback?: ReactNode;
  errorFallback?: (error: Error, retry: () => void) => ReactNode;
}

export function PlatformProvider({
  configUrl,
  children,
  fallback = null,
  errorFallback,
}: PlatformProviderProps): JSX.Element {
  const [client, setClient] = useState<PlatformClient | null>(null);
  const [error, setError] = useState<Error | null>(null);
  const initRef = useRef(false);

  const initialize = async () => {
    try {
      const platformClient = await createPlatformClient({ configUrl });
      setClient(platformClient);
      // The configured app title names the browser tab; index.html's <title> is only the fallback.
      if (platformClient.config.title && typeof document !== 'undefined') {
        document.title = platformClient.config.title;
      }
      setError(null);
    } catch (err) {
      setError(err instanceof Error ? err : new Error(String(err)));
    }
  };

  useEffect(() => {
    if (initRef.current) return;
    initRef.current = true;

    initialize();

    return () => {
      if (client) {
        client.tasks.stop();
      }
    };
  }, [client]);

  if (error && errorFallback) {
    return <>{errorFallback(error, initialize)}</>;
  }

  if (!client) {
    return <>{fallback}</>;
  }

  return (
    <PlatformContext.Provider value={client}>
      <TenantProvider session={client.tenant}>{children}</TenantProvider>
    </PlatformContext.Provider>
  );
}

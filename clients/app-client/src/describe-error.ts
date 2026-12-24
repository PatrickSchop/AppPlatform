export interface DescribeApiErrorOptions {
  /** User-facing text per error code, e.g. { last_admin: 'This would leave no administrator' }. */
  codeMessages?: Record<string, string>;
  /** How to name the API in generic messages. Default "The API". */
  apiName?: string;
}

/**
 * Turns anything a platform API call threw into one sentence for a user.
 * The platform's error contract is { "error": "<code>", "message"?: "<text>" }.
 *
 * Duck-typed on purpose (status + body), not `instanceof ApiError`: an app can end up with two copies
 * of this package, and instanceof fails across copies.
 */
export function describeApiError(error: unknown, options: DescribeApiErrorOptions = {}): string {
  const api = options.apiName ?? 'The API';

  if (isHttpError(error)) {
    const body = error.body as { error?: unknown; message?: unknown } | null | undefined;
    const code = typeof body?.error === 'string' ? body.error : null;
    if (code && options.codeMessages?.[code]) {
      return options.codeMessages[code];
    }
    if (typeof body?.message === 'string' && body.message.trim()) {
      return body.message;
    }
    return code
      ? `${api} returned HTTP ${error.status} (${code}).`
      : `${api} returned HTTP ${error.status}.`;
  }

  return `${api} could not be reached.`;
}

function isHttpError(error: unknown): error is { status: number; body: unknown } {
  return typeof error === 'object' && error !== null
    && typeof (error as { status?: unknown }).status === 'number'
    && 'body' in error;
}

import { describe, it, expect } from 'vitest';
import { ApiError } from './api-client';
import { describeApiError } from './describe-error';

describe('describeApiError', () => {
  it('uses codeMessages when code matches', () => {
    const error = new ApiError(409, { error: 'last_admin' });
    const result = describeApiError(error, { codeMessages: { last_admin: 'No admin left' } });
    expect(result).toBe('No admin left');
  });

  it('uses message from body when available', () => {
    const error = new ApiError(400, { error: 'x', message: 'Name is required' });
    const result = describeApiError(error);
    expect(result).toBe('Name is required');
  });

  it('falls back to generic message with code', () => {
    const error = new ApiError(500, { error: 'boom' });
    const result = describeApiError(error);
    expect(result).toBe('The API returned HTTP 500 (boom).');
  });

  it('handles text body without code', () => {
    const error = new ApiError(502, 'Bad gateway');
    const result = describeApiError(error);
    expect(result).toBe('The API returned HTTP 502.');
  });

  it('works with duck-typed plain object (not ApiError instance)', () => {
    const error = { status: 404, body: { error: 'not_found' } };
    const result = describeApiError(error);
    expect(result).toBe('The API returned HTTP 404 (not_found).');
  });

  it('handles non-HTTP errors', () => {
    const error = new TypeError('Failed to fetch');
    const result = describeApiError(error);
    expect(result).toBe('The API could not be reached.');
  });

  it('uses custom apiName in messages', () => {
    const error = new ApiError(400, { error: 'test' });
    const result = describeApiError(error, { apiName: 'The management API' });
    expect(result).toBe('The management API returned HTTP 400 (test).');
  });

  it('ApiError.code getter returns code or null', () => {
    const withCode = new ApiError(400, { error: 'x' });
    expect(withCode.code).toBe('x');

    const withoutCode = new ApiError(400, 'text');
    expect(withoutCode.code).toBeNull();
  });
});

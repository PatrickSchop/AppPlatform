import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { describe, expect, it } from 'vitest';
import { describeError, managementMessages } from './error-messages';

/** Codes that only deployers and apps get, never a user of this WebApp. */
const REGISTRY_API_CODES = ['caller_not_allowed', 'key_mismatch', 'invalid_manifest', 'tid_required', 'tenancy_downgrade'];

const source = readFileSync(resolve(process.cwd(), '../Api/ManagementErrors.cs'), 'utf8');
const codes = Array.from(source.matchAll(/public const string \w+ = "([a-z_]+)";/g), m => m[1]);

describe('describeError', () => {
  it('has a text for every code of the API, and no text for a code that does not exist', () => {
    expect(codes.length).toBeGreaterThan(15);
    const expected = codes.filter(code => !REGISTRY_API_CODES.includes(code));
    expect(Object.keys(managementMessages).sort()).toEqual(expected.sort());
  });

  it('uses the text of the code', () => {
    expect(describeError({ status: 409, body: { error: 'last_admin' } })).toBe('This would leave no administrator');
  });

  it('names the API and the status for an unknown code', () => {
    expect(describeError({ status: 500, body: { error: 'surprise' } }))
      .toBe('The management API returned HTTP 500 (surprise).');
  });

  it('says so when the API did not answer', () => {
    expect(describeError(new TypeError('Failed to fetch'))).toBe('The management API could not be reached.');
  });
});

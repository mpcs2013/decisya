import { describe, expect, it } from 'vitest';
import type { ApiFetchLike } from './bff';
import { fetchOwnRole, parseOwnRole } from './tenancy';

// R-W9 (tenancy) and M342-02 e: the role is 'owner' only for the exact string "Owner".

describe('parseOwnRole', () => {
  it('is owner for membership.role "Owner"', () => {
    expect(parseOwnRole({ tenant: { id: 'x' }, membership: { role: 'Owner' } })).toBe('owner');
  });

  it.each([
    ['Member', { membership: { role: 'Member' } }],
    ['a different case', { membership: { role: 'owner' } }],
    ['upper case', { membership: { role: 'OWNER' } }],
    ['a padded value', { membership: { role: 'Owner ' } }],
    ['another role string', { membership: { role: 'Admin' } }],
    ['a non-string role', { membership: { role: 1 } }],
    ['a missing role', { membership: {} }],
    ['a missing membership (a platform admin)', {}],
    ['a null membership', { membership: null }],
    ['a membership that is an array', { membership: ['Owner'] }],
    ['a role only at the top level', { role: 'Owner' }],
    ['a role only under tenant', { tenant: { role: 'Owner' } }],
    ['a null body', null],
    ['a string body', 'Owner'],
    ['an array body', [{ membership: { role: 'Owner' } }]],
  ])('is not-owner for %s', (_name, body) => {
    expect(parseOwnRole(body)).toBe('not-owner');
  });

  it('never exposes the tenant: the result is one of two strings', () => {
    const result = parseOwnRole({ tenant: { id: '11111111-1111-1111-1111-111111111111' }, membership: { role: 'Owner' } });
    expect(['owner', 'not-owner']).toContain(result);
    expect(typeof result).toBe('string');
  });
});

describe('fetchOwnRole', () => {
  function fetcher(respond: () => Response | Promise<Response>): { fake: ApiFetchLike; calls: unknown[][] } {
    const calls: unknown[][] = [];
    const fake: ApiFetchLike = (...args) => {
      calls.push(args);
      return Promise.resolve(respond());
    };
    return { fake, calls };
  }

  it('reads /api/tenancy/me with a timeout and no onForbidden', async () => {
    const { fake, calls } = fetcher(
      () => new Response(JSON.stringify({ membership: { role: 'Owner' } }), { status: 200 }),
    );
    expect(await fetchOwnRole(fake)).toBe('owner');
    expect(calls).toHaveLength(1);
    expect(calls[0]?.[0]).toBe('/api/tenancy/me');
    const init = calls[0]?.[1] as RequestInit;
    expect(init.method).toBe('GET');
    expect(init.signal).toBeInstanceOf(AbortSignal);
    expect(calls[0]?.[2]).toBeUndefined();
  });

  it('reads a member as not-owner', async () => {
    const { fake } = fetcher(() => new Response(JSON.stringify({ membership: { role: 'Member' } }), { status: 200 }));
    expect(await fetchOwnRole(fake)).toBe('not-owner');
  });

  it.each([401, 403, 404, 429, 500, 503])('treats status %i as not-owner', async (status) => {
    const { fake } = fetcher(() => new Response(JSON.stringify({ membership: { role: 'Owner' } }), { status }));
    expect(await fetchOwnRole(fake)).toBe('not-owner');
  });

  it('treats an unusable body, a network error and a timeout as not-owner', async () => {
    expect(await fetchOwnRole(fetcher(() => new Response('<html>', { status: 200 })).fake)).toBe('not-owner');
    expect(await fetchOwnRole(() => Promise.reject(new TypeError('network')))).toBe('not-owner');
    expect(await fetchOwnRole(() => Promise.reject(new DOMException('timed out', 'TimeoutError')))).toBe('not-owner');
  });
});

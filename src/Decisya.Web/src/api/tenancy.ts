// The caller's own role in the space (G2 D3, G1 Story 5). A display hint, never a control: the
// server's owner policy stays the control. The role value is kept in component state only.

import { apiFetch, type ApiFetchLike } from './bff';

export type OwnRole = 'owner' | 'not-owner';

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

/** 'owner' only for an object whose membership.role is exactly the string "Owner". */
export function parseOwnRole(body: unknown): OwnRole {
  if (!isRecord(body)) {
    return 'not-owner';
  }
  const membership = body.membership;
  if (!isRecord(membership)) {
    return 'not-owner';
  }
  return membership.role === 'Owner' ? 'owner' : 'not-owner';
}

const REQUEST_TIMEOUT_MS = 15_000;

/** GET /api/tenancy/me. Any answer other than 200 with the owner role is 'not-owner'. */
export async function fetchOwnRole(fetcher: ApiFetchLike = apiFetch): Promise<OwnRole> {
  try {
    // No onForbidden: the endpoint needs no entitlement, so a 403 here says nothing about the plan.
    const response = await fetcher('/api/tenancy/me', {
      method: 'GET',
      signal: AbortSignal.timeout(REQUEST_TIMEOUT_MS),
    });
    if (response.status !== 200) {
      return 'not-owner';
    }
    return parseOwnRole((await response.json()) as unknown);
  } catch {
    return 'not-owner';
  }
}

import { createHash } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { describe, expect, it } from 'vitest';
import { MAX_WIRE_MINOR, MIN_WIRE_MINOR } from '../money/minor-units';
import lock from './ledger-contract.lock.json';
import {
  HAS_TRANSACTIONS_CODE,
  LIMIT_REACHED_CODE,
  OPENING_BALANCE_UNCHANGED_CODE,
  OPENING_DATE_TOO_FAR_CODE,
  WIRE_ACCOUNT_KEYS,
  WIRE_ACCOUNT_LIST_KEYS,
  WIRE_CORRECT_KEYS,
  WIRE_CREATE_KEYS,
  WIRE_CREATE_REQUIRED_KEYS,
  WIRE_MONEY_KEYS,
  WIRE_RENAME_KEYS,
  WIRE_USAGE_KEYS,
} from './ledger';

// R-W7 (spa lane): the hand-kept client matches ledger.json, and the lock file holds the
// document's hash. The dotnet lane has its own check of the hash (SpaLedgerClientLockTests).

interface Schema {
  readonly properties?: Record<string, { readonly minimum?: number; readonly maximum?: number; readonly enum?: string[] }>;
  readonly required?: readonly string[];
}
interface Operation {
  readonly responses: Record<string, unknown>;
}
interface Document {
  readonly paths: Record<string, Record<string, Operation>>;
  readonly components: { readonly schemas: Record<string, Schema> };
}

const repoRoot = fileURLToPath(new URL('../../../../', import.meta.url));
const documentFile = `${repoRoot}${lock.source}`;
const documentText = readFileSync(documentFile, 'utf8');
const document = JSON.parse(documentText) as Document;

function schema(name: string): Schema {
  const found = document.components.schemas[name];
  expect(found, `schema ${name} exists`).toBeDefined();
  return found ?? {};
}

function sorted(values: readonly string[]): string[] {
  return [...values].sort();
}

describe('ledger.json and the client key lists', () => {
  it('is read, and not empty', () => {
    expect(documentText.length).toBeGreaterThan(1000);
    expect(Object.keys(document.paths).length).toBeGreaterThanOrEqual(4);
  });

  it.each([
    ['AccountDto', WIRE_ACCOUNT_KEYS, WIRE_ACCOUNT_KEYS],
    ['AccountListResponse', WIRE_ACCOUNT_LIST_KEYS, WIRE_ACCOUNT_LIST_KEYS],
    ['AccountUsageDto', WIRE_USAGE_KEYS, WIRE_USAGE_KEYS],
    ['MoneyDto', WIRE_MONEY_KEYS, WIRE_MONEY_KEYS],
    ['CreateAccountRequest', WIRE_CREATE_KEYS, WIRE_CREATE_REQUIRED_KEYS],
    ['RenameAccountRequest', WIRE_RENAME_KEYS, WIRE_RENAME_KEYS],
    ['CorrectOpeningBalanceRequest', WIRE_CORRECT_KEYS, WIRE_CORRECT_KEYS],
  ] as const)('%s has the members and required members the client uses', (name, members, required) => {
    const found = schema(name);
    expect(sorted(Object.keys(found.properties ?? {}))).toEqual(sorted(members));
    expect(sorted(found.required ?? [])).toEqual(sorted(required));
  });

  it('holds the wire range of an amount', () => {
    const amount = schema('MoneyDto').properties?.amountMinor;
    expect(BigInt(amount?.minimum ?? 0)).toBe(MIN_WIRE_MINOR);
    expect(BigInt(amount?.maximum ?? 0)).toBe(MAX_WIRE_MINOR);
  });

  it('names the limit refusal code the client reads', () => {
    expect(schema('ProblemDetails').properties?.code?.enum).toContain(LIMIT_REACHED_CODE);
    expect(schema('ProblemDetails').properties).toHaveProperty('limit');
  });

  it('names the three codes and the date limit member the client reads (#393)', () => {
    const codes = schema('ProblemDetails').properties?.code?.enum;
    expect(codes).toContain(OPENING_DATE_TOO_FAR_CODE);
    expect(codes).toContain(OPENING_BALANCE_UNCHANGED_CODE);
    expect(codes).toContain(HAS_TRANSACTIONS_CODE);
    expect(schema('ProblemDetails').properties).toHaveProperty('maxDaysAhead');
  });

  it('lists the day count as required, null or an integer', () => {
    const account = schema('AccountDto');
    expect(account.required).toContain('openingDateDaysAhead');
    expect(account.properties?.openingDateDaysAhead).toMatchObject({ type: ['null', 'integer'] });
  });

  it.each([
    ['/api/ledger/accounts', 'get', ['200', '403']],
    ['/api/ledger/accounts', 'post', ['201', '400', '403', '409']],
    ['/api/ledger/accounts/{accountId}/name', 'put', ['200', '400', '403', '404']],
    ['/api/ledger/accounts/{accountId}/opening-balance', 'put', ['200', '400', '403', '404', '409']],
    ['/api/ledger/accounts/{accountId}', 'delete', ['204', '403', '404', '409']],
  ] as const)('%s %s answers the statuses the client handles', (path, verb, statuses) => {
    const operation = document.paths[path]?.[verb];
    expect(operation, `${verb} ${path} exists`).toBeDefined();
    for (const status of statuses) {
      expect(Object.keys(operation?.responses ?? {}), `${verb} ${path}`).toContain(status);
    }
  });
});

describe('the lock file', () => {
  it('is schema version 1 and names the document', () => {
    expect(lock.version).toBe(1);
    expect(Object.keys(lock).sort()).toEqual(['sha256', 'source', 'version']);
    expect(lock.sha256).toMatch(/^[0-9a-f]{64}$/);
  });

  it('holds the SHA-256 of the document, UTF-8 bytes with CRLF read as LF', () => {
    const actual = createHash('sha256').update(documentText.replaceAll('\r\n', '\n'), 'utf8').digest('hex');
    expect(lock.sha256, `the document hashes to ${actual}; update the lock file`).toBe(actual);
  });
});

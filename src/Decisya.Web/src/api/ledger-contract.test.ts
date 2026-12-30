import { createHash } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { describe, expect, it } from 'vitest';
import { MAX_WIRE_MINOR, MIN_WIRE_MINOR } from '../money/minor-units';
import lock from './ledger-contract.lock.json';
import {
  CATEGORY_CODES,
  CONFIRM_DELETE_VALUE,
  CONFIRM_HEADER,
  CURSOR_PATTERN,
  DEFAULT_TRANSACTION_PAGE_SIZE,
  HAS_TRANSACTIONS_CODE,
  LIMIT_REACHED_CODE,
  OPENING_BALANCE_UNCHANGED_CODE,
  OPENING_DATE_TOO_FAR_CODE,
  STARTER_SET_ACCEPT_PATH,
  STARTER_SET_DECLINE_PATH,
  STARTER_SET_LANGUAGES,
  TRANSACTION_CODES,
  TRANSACTION_KINDS,
  TRANSACTION_PAGE_SIZES,
  WIRE_ACCEPT_STARTER_SET_KEYS,
  WIRE_ACCOUNT_KEYS,
  WIRE_ACCOUNT_LIST_KEYS,
  WIRE_STARTER_CATEGORY_KEYS,
  WIRE_STARTER_SET_LANGUAGE_KEYS,
  WIRE_BALANCE_ADJUSTMENT_KEYS,
  WIRE_CATEGORY_KEYS,
  WIRE_CATEGORY_LIST_KEYS,
  WIRE_CATEGORY_NAME_KEYS,
  WIRE_CATEGORY_USAGE_KEYS,
  WIRE_CORRECT_KEYS,
  WIRE_MOVE_SUBCATEGORY_KEYS,
  WIRE_SUBCATEGORY_KEYS,
  WIRE_CREATE_BALANCE_ADJUSTMENT_KEYS,
  WIRE_EDIT_BALANCE_ADJUSTMENT_KEYS,
  WIRE_CREATE_KEYS,
  WIRE_CREATE_REQUIRED_KEYS,
  WIRE_CREATE_TRANSACTION_KEYS,
  WIRE_CREATE_TRANSACTION_REQUIRED_KEYS,
  WIRE_DELETION_KEYS,
  WIRE_EDIT_TRANSACTION_KEYS,
  WIRE_MONEY_KEYS,
  WIRE_RENAME_KEYS,
  WIRE_TRANSACTION_ITEM_KEYS,
  WIRE_TRANSACTION_KEYS,
  WIRE_TRANSACTION_PAGE_KEYS,
  WIRE_USAGE_KEYS,
  SEARCH_CODES,
  TRANSACTION_SEARCH_PATH,
  WIRE_SEARCH_REQUEST_KEYS,
  WIRE_TRANSACTION_SEARCH_ITEM_KEYS,
  WIRE_TRANSACTION_SEARCH_PAGE_KEYS,
} from './ledger';

// R-W7 (spa lane): the hand-kept client matches ledger.json, and the lock file holds the
// document's hash. The dotnet lane has its own check of the hash (SpaLedgerClientLockTests).

interface Schema {
  readonly properties?: Record<
    string,
    {
      readonly minimum?: number;
      readonly maximum?: number;
      readonly enum?: string[];
      readonly type?: string | readonly string[];
      readonly $ref?: string;
    }
  >;
  readonly required?: readonly string[];
  readonly additionalProperties?: boolean;
  readonly if?: unknown;
  readonly then?: unknown;
  readonly else?: unknown;
}
interface Parameter {
  readonly name: string;
  readonly in: string;
  readonly required?: boolean;
  readonly schema?: {
    readonly enum?: readonly (string | number)[];
    readonly default?: number;
    readonly maxLength?: number;
    readonly pattern?: string;
  };
}
interface Operation {
  readonly responses: Record<string, unknown>;
  readonly parameters?: readonly Parameter[];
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

// R-W28 (#417): the transactions part of the client matches the same document.
describe('ledger.json and the transaction key lists (R-W28)', () => {
  it.each([
    ['TransactionDto', WIRE_TRANSACTION_KEYS, WIRE_TRANSACTION_KEYS],
    ['TransactionListItemDto', WIRE_TRANSACTION_ITEM_KEYS, WIRE_TRANSACTION_ITEM_KEYS],
    ['TransactionPageDto', WIRE_TRANSACTION_PAGE_KEYS, WIRE_TRANSACTION_PAGE_KEYS],
    ['TransactionDeletionDto', WIRE_DELETION_KEYS, WIRE_DELETION_KEYS],
    ['CreateTransactionRequest', WIRE_CREATE_TRANSACTION_KEYS, WIRE_CREATE_TRANSACTION_REQUIRED_KEYS],
    ['EditTransactionRequest', WIRE_EDIT_TRANSACTION_KEYS, WIRE_EDIT_TRANSACTION_KEYS],
    // #394 (R-W39): the set-balance write, the adjustment edit and the answer of the write.
    ['CreateBalanceAdjustmentRequest', WIRE_CREATE_BALANCE_ADJUSTMENT_KEYS, WIRE_CREATE_BALANCE_ADJUSTMENT_KEYS],
    ['EditBalanceAdjustmentRequest', WIRE_EDIT_BALANCE_ADJUSTMENT_KEYS, WIRE_EDIT_BALANCE_ADJUSTMENT_KEYS],
    ['BalanceAdjustmentDto', WIRE_BALANCE_ADJUSTMENT_KEYS, WIRE_BALANCE_ADJUSTMENT_KEYS],
  ] as const)('%s has the members and required members the client uses', (name, members, required) => {
    const found = schema(name);
    expect(sorted(Object.keys(found.properties ?? {}))).toEqual(sorted(members));
    expect(sorted(found.required ?? [])).toEqual(sorted(required));
  });

  it.each(['TransactionDto', 'TransactionListItemDto'])('%s: kind is the closed enum of the client, payee is nullable (R-W39)', (name) => {
    const found = schema(name);
    expect(found.properties?.kind?.enum).toEqual([...TRANSACTION_KINDS]);
    expect(found.required).toContain('kind');
    expect(found.properties?.payee?.type).toEqual(['null', 'string']);
    expect(found.required).toContain('payee');
    expect(found.properties?.note?.type).toEqual(['null', 'string']);
    // payee and note are null exactly for a balance adjustment; the conditional states it.
    expect(found.if).toBeDefined();
    expect(found.then).toBeDefined();
    expect(found.else).toBeDefined();
  });

  it.each(['CreateTransactionRequest', 'EditTransactionRequest'])(
    '%s keeps a required, non-nullable payee and has no kind (R-W39)',
    (name) => {
      const found = schema(name);
      expect(found.properties?.payee?.type).toBe('string');
      expect(found.required).toContain('payee');
      expect(found.properties).not.toHaveProperty('kind');
    },
  );

  it.each(['CreateBalanceAdjustmentRequest', 'EditBalanceAdjustmentRequest'])(
    '%s takes no payee, note or kind and no member beyond its schema (R-W39)',
    (name) => {
      const found = schema(name);
      for (const member of ['payee', 'note', 'kind']) {
        expect(found.properties, member).not.toHaveProperty(member);
      }
      expect(found.additionalProperties).toBe(false);
    },
  );

  it.each([
    ['/api/ledger/accounts/{accountId}/balance-adjustments', 'post', ['201', '400', '403', '404', '409']],
    ['/api/ledger/transactions/{transactionId}/balance-adjustment', 'put', ['200', '400', '403', '404', '409']],
  ] as const)('%s %s answers the statuses the client handles (R-W39)', (path, verb, statuses) => {
    const operation = document.paths[path]?.[verb];
    expect(operation, `${verb} ${path} exists`).toBeDefined();
    for (const status of statuses) {
      expect(Object.keys(operation?.responses ?? {}), `${verb} ${path}`).toContain(status);
    }
  });

  it('names every code the client branches on', () => {
    const codes = schema('ProblemDetails').properties?.code?.enum;
    for (const code of Object.values(TRANSACTION_CODES)) {
      expect(codes, code).toContain(code);
    }
  });

  it('holds the register query: the page-size enum, its default, the cursor pattern and length', () => {
    const operation = document.paths['/api/ledger/accounts/{accountId}/transactions']?.get;
    expect(operation, 'the register operation exists').toBeDefined();
    const pageSize = operation?.parameters?.find((parameter) => parameter.name === 'pageSize');
    expect(pageSize?.in).toBe('query');
    expect(pageSize?.schema?.enum).toEqual([...TRANSACTION_PAGE_SIZES]);
    expect(pageSize?.schema?.default).toBe(DEFAULT_TRANSACTION_PAGE_SIZE);
    const cursor = operation?.parameters?.find((parameter) => parameter.name === 'cursor');
    expect(cursor?.in).toBe('query');
    expect(cursor?.schema?.maxLength).toBe(96);
    expect(cursor?.schema?.pattern).toBe('^[A-Za-z0-9_-]+$');
    // The client's pattern is the contract's pattern with the same length bound.
    expect(CURSOR_PATTERN.source).toBe('^[A-Za-z0-9_-]{1,96}$');
  });

  it('requires the confirm header on a delete and names its only value', () => {
    const operation = document.paths['/api/ledger/transactions/{transactionId}']?.delete;
    const confirm = operation?.parameters?.find((parameter) => parameter.name === CONFIRM_HEADER);
    expect(confirm?.in).toBe('header');
    expect(confirm?.required).toBe(true);
    expect(confirm?.schema?.enum).toEqual([CONFIRM_DELETE_VALUE]);
  });

  it.each([
    ['/api/ledger/transactions', 'post', ['201', '400', '403', '404', '409']],
    ['/api/ledger/transactions/{transactionId}', 'get', ['200', '403', '404']],
    ['/api/ledger/transactions/{transactionId}', 'put', ['200', '400', '403', '404', '409']],
    ['/api/ledger/transactions/{transactionId}', 'delete', ['200', '400', '403', '404', '409']],
    ['/api/ledger/transactions/{transactionId}/undo', 'post', ['200', '403', '404', '409', '410']],
    ['/api/ledger/transactions/{transactionId}/undo-extension', 'post', ['200', '403', '404', '409', '410']],
    ['/api/ledger/accounts/{accountId}/transactions', 'get', ['200', '400', '403', '404']],
  ] as const)('%s %s answers the statuses the client handles', (path, verb, statuses) => {
    const operation = document.paths[path]?.[verb];
    expect(operation, `${verb} ${path} exists`).toBeDefined();
    for (const status of statuses) {
      expect(Object.keys(operation?.responses ?? {}), `${verb} ${path}`).toContain(status);
    }
  });
});

// #460 slice S1: the choice on a transaction, and the category schemas and operations.
describe('ledger.json and the category part (#460)', () => {
  it('names every category code the client branches on, and the limit member (#461, R-W46)', () => {
    const codes = schema('ProblemDetails').properties?.code?.enum;
    for (const code of Object.values(CATEGORY_CODES)) {
      expect(codes, code).toContain(code);
    }
    expect(schema('ProblemDetails').properties).toHaveProperty('limit');
  });

  it.each(['TransactionDto', 'TransactionListItemDto', 'CreateTransactionRequest', 'EditTransactionRequest'])(
    '%s: the choice is a nullable uuid',
    (name) => {
      const properties = schema(name).properties;
      for (const member of ['categoryId', 'subcategoryId']) {
        expect(properties?.[member], member).toMatchObject({ type: ['null', 'string'], format: 'uuid' });
      }
    },
  );

  it.each([
    ['CategoryNameRequest', WIRE_CATEGORY_NAME_KEYS],
    ['MoveSubcategoryRequest', WIRE_MOVE_SUBCATEGORY_KEYS],
    ['CategoryUsageDto', WIRE_CATEGORY_USAGE_KEYS],
    ['SubcategoryDto', WIRE_SUBCATEGORY_KEYS],
    ['CategoryDto', WIRE_CATEGORY_KEYS],
    ['CategoryListResponse', WIRE_CATEGORY_LIST_KEYS],
    ['AcceptStarterSetRequest', WIRE_ACCEPT_STARTER_SET_KEYS],
    ['StarterSetLanguageDto', WIRE_STARTER_SET_LANGUAGE_KEYS],
    ['StarterCategoryDto', WIRE_STARTER_CATEGORY_KEYS],
  ] as const)('%s has the members of the client type, all required', (name, members) => {
    const found = schema(name);
    expect(sorted(Object.keys(found.properties ?? {}))).toEqual(sorted(members));
    expect(sorted(found.required ?? [])).toEqual(sorted(members));
  });

  it.each(['AcceptStarterSetRequest', 'StarterSetLanguageDto'])(
    '%s: the language enum is the closed set of the client (#462, R-W49)',
    (name) => {
      expect(schema(name).properties?.language?.enum).toEqual([...STARTER_SET_LANGUAGES]);
    },
  );

  it('lists the starter set as required, null or an array (#462, R-W49)', () => {
    const list = schema('CategoryListResponse');
    expect(list.required).toContain('starterSet');
    expect(list.properties?.starterSet?.type).toEqual(['null', 'array']);
  });

  it.each([
    [STARTER_SET_ACCEPT_PATH, ['204', '400', '403', '409']],
    [STARTER_SET_DECLINE_PATH, ['204', '403', '409']],
  ] as const)('POST %s exists with exactly its statuses and no confirm header (#462, R-W49)', (path, statuses) => {
    const operation = document.paths[path]?.post;
    expect(operation, `post ${path} exists`).toBeDefined();
    expect(sorted(Object.keys(operation?.responses ?? {}))).toEqual(sorted(statuses));
    expect(operation?.parameters?.map((parameter) => parameter.name)).toEqual(['X-XSRF-TOKEN']);
  });

  it.each([
    ['/api/ledger/categories', 'get', ['200', '403']],
    ['/api/ledger/categories', 'post', ['201', '400', '403', '409']],
    ['/api/ledger/categories/{categoryId}', 'get', ['200', '403', '404']],
    ['/api/ledger/categories/{categoryId}', 'delete', ['204', '400', '403', '404']],
    ['/api/ledger/categories/{categoryId}/name', 'put', ['200', '400', '403', '404', '409']],
    ['/api/ledger/categories/{categoryId}/subcategories', 'post', ['201', '400', '403', '404', '409']],
    ['/api/ledger/subcategories/{subcategoryId}/name', 'put', ['200', '400', '403', '404', '409']],
    ['/api/ledger/subcategories/{subcategoryId}/category', 'put', ['200', '400', '403', '404', '409']],
    ['/api/ledger/subcategories/{subcategoryId}', 'delete', ['204', '400', '403', '404']],
  ] as const)('%s %s exists with its statuses', (path, verb, statuses) => {
    const operation = document.paths[path]?.[verb];
    expect(operation, `${verb} ${path} exists`).toBeDefined();
    expect(sorted(Object.keys(operation?.responses ?? {}))).toEqual(sorted(statuses));
  });

  it.each([
    '/api/ledger/categories/{categoryId}/favourite',
    '/api/ledger/subcategories/{subcategoryId}/favourite',
  ])('%s has exactly a bodiless put and delete with their statuses and no confirm header (#463, R-W51)', (path) => {
    const operations = document.paths[path] ?? {};
    expect(sorted(Object.keys(operations))).toEqual(['delete', 'put']);
    for (const verb of ['put', 'delete']) {
      const operation = operations[verb];
      expect(sorted(Object.keys(operation?.responses ?? {})), verb).toEqual(['204', '403', '404']);
      expect(operation, verb).not.toHaveProperty('requestBody');
      const headers = operation?.parameters?.filter((parameter) => parameter.in === 'header');
      expect(headers?.map((parameter) => parameter.name), verb).toEqual(['X-XSRF-TOKEN']);
    }
  });

  it.each(['SubcategoryDto', 'CategoryDto'])('%s: favourite is a required boolean (#463)', (name) => {
    expect(schema(name).properties?.favourite?.type).toBe('boolean');
    expect(schema(name).required).toContain('favourite');
  });

  it.each(['/api/ledger/categories/{categoryId}', '/api/ledger/subcategories/{subcategoryId}'])(
    'requires the confirm header on DELETE %s',
    (path) => {
      const confirm = document.paths[path]?.delete?.parameters?.find((parameter) => parameter.name === CONFIRM_HEADER);
      expect(confirm?.required).toBe(true);
      expect(confirm?.schema?.enum).toEqual([CONFIRM_DELETE_VALUE]);
    },
  );
});

// R-W54 (#477): the space's search.
describe('ledger.json and the transaction search (#477)', () => {
  it.each([
    ['TransactionSearchPageDto', WIRE_TRANSACTION_SEARCH_PAGE_KEYS],
    ['TransactionSearchItemDto', WIRE_TRANSACTION_SEARCH_ITEM_KEYS],
  ] as const)('%s has the members of the client type, all required', (name, members) => {
    const found = schema(name);
    expect(sorted(Object.keys(found.properties ?? {}))).toEqual(sorted(members));
    expect(sorted(found.required ?? [])).toEqual(sorted(members));
  });

  it('SearchTransactionsRequest has the members the client sends, none required', () => {
    const found = schema('SearchTransactionsRequest');
    expect(sorted(Object.keys(found.properties ?? {}))).toEqual(sorted(WIRE_SEARCH_REQUEST_KEYS));
    expect(found.required ?? []).toEqual([]);
    expect(found.additionalProperties).toBe(false);
    expect(found.properties?.pageSize?.enum).toEqual([...TRANSACTION_PAGE_SIZES]);
  });

  it('has exactly a post at the constant path, with its statuses and no query parameter', () => {
    const operations = document.paths[TRANSACTION_SEARCH_PATH] ?? {};
    expect(Object.keys(operations)).toEqual(['post']);
    expect(sorted(Object.keys(operations.post?.responses ?? {}))).toEqual(['200', '400', '403', '404']);
    expect(operations.post?.parameters?.map((parameter) => parameter.name)).toEqual(['X-XSRF-TOKEN']);
  });

  it('names the two codes the client branches on', () => {
    const codes = schema('ProblemDetails').properties?.code?.enum;
    for (const code of Object.values(SEARCH_CODES)) {
      expect(codes, code).toContain(code);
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

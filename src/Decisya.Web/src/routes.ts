import { FEATURE_KEYS, type FeatureKey } from './api/capabilities';

// The route table as plain data. Feature keys appear here only as route and menu declarations;
// no per-tenant, per-plan or per-user entitlement data lives in the bundle. No component is
// imported here, so Vitest can load this file.

/** Which element App.tsx renders for the route. */
export type RouteView = 'home' | 'not-built' | 'accounts' | 'transactions' | 'transaction-list' | 'categories';

export interface RouteDef {
  readonly path: string;
  /** Navigation label. */
  readonly label: string;
  /** The h1 of the page. */
  readonly heading: string;
  /** The gating feature key, or null for an ungated route. */
  readonly feature: FeatureKey | null;
  readonly view: RouteView;
  /** True when the primary navigation lists the route (#417 D1). */
  readonly navigation: boolean;
}

/** The address of one account's transactions page; the account id is its only state (#417 D1). */
export const TRANSACTIONS_ROUTE = '/accounts/:accountId/transactions';

/** The categories page: no parameter and no query, so no name or id ever reaches the address (#461 D1). */
export const CATEGORIES_PATH = '/categories';

export const routes: readonly RouteDef[] = [
  { path: '/', label: 'Home', heading: 'Decisya', feature: null, view: 'home', navigation: true },
  {
    path: '/accounts',
    label: 'Accounts',
    heading: 'Accounts',
    feature: FEATURE_KEYS.transactions,
    view: 'accounts',
    navigation: true,
  },
  {
    path: TRANSACTIONS_ROUTE,
    label: 'Transactions',
    heading: 'Transactions',
    feature: FEATURE_KEYS.transactions,
    view: 'transactions',
    navigation: false,
  },
  {
    path: '/transactions',
    label: 'Transactions',
    heading: 'Transactions',
    feature: FEATURE_KEYS.transactions,
    view: 'transaction-list',
    navigation: true,
  },
  {
    path: CATEGORIES_PATH,
    label: 'Categories',
    heading: 'Categories',
    feature: FEATURE_KEYS.transactions,
    view: 'categories',
    navigation: true,
  },
  {
    path: '/scenarios',
    label: 'Scenarios',
    heading: 'Scenarios',
    feature: FEATURE_KEYS.scenarios,
    view: 'not-built',
    navigation: true,
  },
];

export const NOT_FOUND_HEADING = 'Page not found';
export const DENIED_HEADING = 'Not available on your plan';

/** Only ids from a parsed account list reach this function. */
export function transactionsPathOf(accountId: string): string {
  return `/accounts/${encodeURIComponent(accountId)}/transactions`;
}

export function documentTitle(heading: string): string {
  return heading === 'Decisya' ? 'Decisya' : `${heading} – Decisya`;
}

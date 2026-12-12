import { FEATURE_KEYS, type FeatureKey } from './api/capabilities';

// The route table as plain data. Feature keys appear here only as route and menu declarations;
// no per-tenant, per-plan or per-user entitlement data lives in the bundle. No component is
// imported here, so Vitest can load this file.

/** Which element App.tsx renders for the route. */
export type RouteView = 'home' | 'not-built' | 'accounts';

export interface RouteDef {
  readonly path: string;
  /** Navigation label. */
  readonly label: string;
  /** The h1 of the page. */
  readonly heading: string;
  /** The gating feature key, or null for an ungated route. */
  readonly feature: FeatureKey | null;
  readonly view: RouteView;
}

export const routes: readonly RouteDef[] = [
  { path: '/', label: 'Home', heading: 'Decisya', feature: null, view: 'home' },
  {
    path: '/accounts',
    label: 'Accounts',
    heading: 'Accounts',
    feature: FEATURE_KEYS.transactions,
    view: 'accounts',
  },
  {
    path: '/transactions',
    label: 'Transactions',
    heading: 'Transactions',
    feature: FEATURE_KEYS.transactions,
    view: 'not-built',
  },
  {
    path: '/scenarios',
    label: 'Scenarios',
    heading: 'Scenarios',
    feature: FEATURE_KEYS.scenarios,
    view: 'not-built',
  },
];

export const NOT_FOUND_HEADING = 'Page not found';
export const DENIED_HEADING = 'Not available on your plan';

export function documentTitle(heading: string): string {
  return heading === 'Decisya' ? 'Decisya' : `${heading} – Decisya`;
}

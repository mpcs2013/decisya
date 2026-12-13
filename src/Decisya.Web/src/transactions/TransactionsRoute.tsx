import type { ReactElement } from 'react';
import { useParams } from 'react-router';
import { isCanonicalId } from '../api/ledger';
import { AccountNotFound, TransactionsPage } from './TransactionsPage';

export interface TransactionsRouteProps {
  /** The h1 text of the route. */
  readonly heading: string;
  /** A 403 on a ledger call: the shell re-fetches the capability manifest once (ADR-0008). */
  readonly onForbidden: () => void;
}

/**
 * The route element of /accounts/:accountId/transactions. It renders only inside the gate (the
 * session and the entitlement are checked before it mounts), so no ledger request is sent without
 * them. An id that is not a lower-case canonical UUID gets the not-found view with no request, and
 * the view never echoes the address. The page is keyed by the account id: a link to another account's
 * page is a fresh mount, with new state, the h1 focused and every timer cleared.
 */
export function TransactionsRoute(props: TransactionsRouteProps): ReactElement {
  const { heading, onForbidden } = props;
  const { accountId } = useParams();
  if (!isCanonicalId(accountId)) {
    return <AccountNotFound />;
  }
  return <TransactionsPage key={accountId} accountId={accountId} heading={heading} onForbidden={onForbidden} />;
}

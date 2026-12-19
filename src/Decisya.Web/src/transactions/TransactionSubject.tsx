import type { ReactElement } from 'react';
import { BALANCE_ADJUSTMENT_LABEL } from './messages';
import type { Subject } from './register-model';

/**
 * The one place a transaction's subject is rendered as JSX (#394 R-W35): an ordinary transaction
 * shows its payee as text inside bdi, and a balance adjustment shows the fixed words "Balance
 * adjustment" as a text node, never an icon or a colour alone. The kind decides, never the payee text.
 */
export function TransactionSubject(props: { subject: Subject }): ReactElement {
  const { subject } = props;
  if (subject.kind === 'balanceAdjustment') {
    return <>{BALANCE_ADJUSTMENT_LABEL}</>;
  }
  return <bdi>{subject.payee}</bdi>;
}

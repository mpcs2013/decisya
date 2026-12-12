import type { ReactElement } from 'react';
import { LIMIT_REACHED_SENTENCE, usageText } from './messages';

/** How much of the account limit is used, as text. Both numbers come from the server. */
export function LimitUse(props: { used: number; limit: number | null }): ReactElement {
  const { used, limit } = props;
  const reached = limit !== null && used >= limit;
  return (
    <>
      <p className="limit-use">{usageText(used, limit)}</p>
      {reached ? <p>{LIMIT_REACHED_SENTENCE}</p> : null}
    </>
  );
}

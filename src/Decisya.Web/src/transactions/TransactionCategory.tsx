import type { ReactElement } from 'react';
import type { TransactionLine } from '../api/ledger';
import { lineChoice, type CategoryListState } from './category-model';
import { CATEGORY_NOT_AVAILABLE, UNCATEGORISED } from './messages';

/**
 * The only place a line shows its category (#461 D6): two separate elements, each name in bdi.
 * Nothing for a balance adjustment.
 */
export function TransactionCategory(props: {
  line: TransactionLine;
  categories: CategoryListState;
}): ReactElement | null {
  const choice = lineChoice(props.line, props.categories);
  switch (choice.kind) {
    case 'none':
      return null;
    case 'uncategorised':
      return <p className="transaction-category">{UNCATEGORISED}</p>;
    case 'unavailable':
      return <p className="transaction-category">{CATEGORY_NOT_AVAILABLE}</p>;
    case 'chosen':
      return (
        <p className="transaction-category">
          <span className="category-name">
            <bdi>{choice.category}</bdi>
          </span>
          {choice.subcategory !== null ? (
            <span className="subcategory-name">
              <bdi>{choice.subcategory}</bdi>
            </span>
          ) : null}
        </p>
      );
  }
}

// Where focus goes after an outcome (#417 D5). The page sets one request; the component that owns
// the target element takes it, focuses it, and reports back so the page can clear it. A line that
// is not on the reloaded first page hands focus to the list heading, never to the body.

export type FocusTarget =
  /** The "Transactions" h2 of the list. */
  | { readonly kind: 'list-heading' }
  /** The Edit button of a line; the list heading when the line is not shown. */
  | { readonly kind: 'edit-button'; readonly id: string }
  /** The Delete button of a line; the list heading when the line is not shown. */
  | { readonly kind: 'delete-button'; readonly id: string }
  /** The line itself (a restored transaction); the list heading when it is not shown. */
  | { readonly kind: 'line'; readonly id: string }
  /** The first line that "Show more" added. */
  | { readonly kind: 'first-new-line'; readonly id: string }
  /** The add form's date field, for the next entry. */
  | { readonly kind: 'add-date' }
  /** The Undo button of a pending deletion. */
  | { readonly kind: 'undo-button'; readonly id: string }
  /** The page's "Set balance" control (#394): where focus returns after Cancel, Escape or method 2. */
  | { readonly kind: 'set-balance' };

export interface FocusRequest {
  /** A new number per request, so the same target can be asked for twice. */
  readonly seq: number;
  readonly target: FocusTarget;
}

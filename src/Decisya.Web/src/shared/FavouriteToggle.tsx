import type { ReactElement, ReactNode } from 'react';

export interface FavouriteToggleProps {
  /** What the last list read says; never the state a click asked for (#463). */
  readonly pressed: boolean;
  /** A write or its re-read is in flight: the toggle stays focusable and ignores activation. */
  readonly busy: boolean;
  readonly onToggle: () => void;
  /** The accessible name, shown to assistive technology only. Entry names go in bdi. */
  readonly children: ReactNode;
  readonly buttonRef?: (element: HTMLButtonElement | null) => void;
}

/**
 * The star toggle of one entry. It is never a submit button, so Enter and Space never send a form.
 * Pressed and not pressed differ in shape (a filled and an outlined star), not only in colour.
 */
export function FavouriteToggle(props: FavouriteToggleProps): ReactElement {
  const { pressed, busy, onToggle, children, buttonRef } = props;
  return (
    <button
      type="button"
      className="favourite-toggle"
      aria-pressed={pressed}
      aria-disabled={busy ? 'true' : undefined}
      ref={buttonRef}
      onClick={() => {
        if (!busy) {
          onToggle();
        }
      }}
    >
      <svg aria-hidden="true" focusable="false" viewBox="0 0 24 24" width="24" height="24">
        <path d="M12 2.5l2.9 6 6.6.9-4.8 4.6 1.2 6.5-5.9-3.1-5.9 3.1 1.2-6.5-4.8-4.6 6.6-.9z" />
      </svg>
      <span className="visually-hidden">{children}</span>
    </button>
  );
}

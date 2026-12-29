import { useId, useRef, useState, type ReactElement } from 'react';
import {
  acceptStarterSet,
  declineStarterSet,
  type AcceptStarterSetResult,
  type DeclineStarterSetResult,
  type LedgerDeps,
  type StarterSetLanguage,
  type StarterSetPreview,
} from '../api/ledger';
import {
  STARTER_ACCEPT,
  STARTER_DECLINE,
  STARTER_HEADING,
  STARTER_INTRO,
  STARTER_LANGUAGE_LEGEND,
  STARTER_ONCE,
} from './messages';
import { STARTER_LANGUAGES } from './starter-languages';

export type StarterSetAnswer = AcceptStarterSetResult | DeclineStarterSetResult;

export interface StarterSetOfferProps {
  /** The four name sets of the list answer: exactly what an accept would add. */
  readonly starterSet: StarterSetPreview;
  readonly deps: LedgerDeps;
  /** An answer is about to be sent. */
  readonly onSubmitStart: () => void;
  /** Every answer of the server; it settles when the page has read the list again. */
  readonly onOutcome: (answer: StarterSetAnswer) => Promise<void>;
}

/**
 * The one-time offer of the starter categories, for an owner of a space that never held one. The
 * chosen language is state of this component and nothing else: it is stored nowhere and sends
 * nothing until the accept.
 */
export function StarterSetOffer(props: StarterSetOfferProps): ReactElement {
  const { starterSet, deps, onSubmitStart, onOutcome } = props;
  const baseId = useId();
  const headingId = `${baseId}-heading`;
  const [language, setLanguage] = useState<StarterSetLanguage>('en');
  const inFlight = useRef(false);
  const [busy, setBusy] = useState(false);
  const chosen = STARTER_LANGUAGES.find((option) => option.code === language);
  const preview = starterSet.find((set) => set.language === language);

  /** One answer at a time: held until the list has been read again, so no second write can start. */
  async function answer(send: () => Promise<StarterSetAnswer>): Promise<void> {
    if (inFlight.current) {
      return;
    }
    inFlight.current = true;
    setBusy(true);
    onSubmitStart();
    try {
      await onOutcome(await send());
    } finally {
      inFlight.current = false;
      setBusy(false);
    }
  }

  return (
    <section className="starter-offer" aria-labelledby={headingId}>
      <h2 id={headingId}>{STARTER_HEADING}</h2>
      <p>{STARTER_INTRO}</p>
      <p>{STARTER_ONCE}</p>
      <fieldset className="choice">
        <legend>{STARTER_LANGUAGE_LEGEND}</legend>
        <div className="choice-options">
          {STARTER_LANGUAGES.map((option) => (
            <span className="choice-option" key={option.code}>
              <input
                id={`${baseId}-${option.code}`}
                type="radio"
                name={`${baseId}-language`}
                value={option.code}
                autoComplete="off"
                checked={language === option.code}
                onChange={() => {
                  setLanguage(option.code);
                }}
              />
              <label htmlFor={`${baseId}-${option.code}`}>
                <span lang={option.tag}>{option.label}</span>
              </label>
            </span>
          ))}
        </div>
      </fieldset>
      <div className="starter-preview" lang={chosen?.tag}>
        <ul>
          {preview?.categories.map((category) => (
            <li key={category.name}>
              <bdi>{category.name}</bdi>
              <ul>
                {category.subcategories.map((entry) => (
                  <li key={entry}>
                    <bdi>{entry}</bdi>
                  </li>
                ))}
              </ul>
            </li>
          ))}
        </ul>
      </div>
      <div className="actions">
        <button
          type="button"
          aria-disabled={busy ? 'true' : undefined}
          onClick={() => {
            void answer(() => acceptStarterSet(language, deps));
          }}
        >
          {STARTER_ACCEPT}
        </button>
        <button
          type="button"
          className="secondary"
          aria-disabled={busy ? 'true' : undefined}
          onClick={() => {
            void answer(() => declineStarterSet(deps));
          }}
        >
          {STARTER_DECLINE}
        </button>
      </div>
    </section>
  );
}

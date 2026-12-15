import { useEffect, useRef, type ReactElement } from 'react';
import { NavigationType, useNavigationType } from 'react-router';
import { documentTitle } from './routes';

/**
 * The page's h1: sets the document title and takes focus after a client-side navigation.
 * `subject` (#417 D1, T417-05) is shown in the h1 only, inside bdi: it never reaches the document
 * title and it never moves focus, so a name that arrives or changes later changes nothing else.
 */
export function PageHeading(props: {
  heading: string;
  subject?: string | null;
  focusOnMount?: boolean;
}): ReactElement {
  const { heading, subject = null, focusOnMount = false } = props;
  const ref = useRef<HTMLHeadingElement>(null);
  const navigationType = useNavigationType();

  useEffect(() => {
    document.title = documentTitle(heading);
    // After a client-side navigation the h1 takes focus. The denial page takes it on a forced
    // navigation (a full load) too.
    if (focusOnMount || navigationType !== NavigationType.Pop) {
      ref.current?.focus();
    }
  }, [heading, focusOnMount, navigationType]);

  return (
    <h1 ref={ref} tabIndex={-1}>
      {subject === null ? (
        heading
      ) : (
        <>
          {heading}: <bdi>{subject}</bdi>
        </>
      )}
    </h1>
  );
}

import type { ReactElement } from 'react';
import { useLocation } from 'react-router';
import { loginUrl } from '../api/bff';
import { SIGN_IN_LABEL } from './messages';

/**
 * One alert region: a fixed text, announced once, never moving focus. An ended session adds a
 * "Sign in" link (a link, never a form: the login is a full-page navigation). Moved from
 * src/accounts/ by #417 (D6).
 */
export function ProblemAlert(props: { text: string; signIn?: boolean }): ReactElement {
  const { text, signIn = false } = props;
  const location = useLocation();
  return (
    <p role="alert" className="alert">
      {text}
      {signIn ? (
        <>
          {' '}
          <a href={loginUrl(location.pathname, location.search)}>{SIGN_IN_LABEL}</a>
        </>
      ) : null}
    </p>
  );
}

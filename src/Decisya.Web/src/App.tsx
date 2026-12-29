import {
  useCallback,
  useEffect,
  useRef,
  useState,
  type MouseEvent,
  type ReactElement,
} from 'react';
import { flushSync } from 'react-dom';
import { Link, NavLink, Route, Routes, useLocation } from 'react-router';
import { AccountsPage } from './accounts/AccountsPage';
import { loginUrl, PLATFORM_ADMIN_ROLE, TOO_MANY_REQUESTS_MESSAGE } from './api/bff';
import {
  createManifestRefresher,
  isAllowed,
  loadManifest,
  type ManifestRefresher,
} from './api/capabilities';
import { CategoriesPage } from './categories/CategoriesPage';
import { LegalPage } from './legal/LegalPage';
import { findLegalPage, languageFromSearch } from './legal/pages';
import { PageHeading } from './PageHeading';
import { DENIED_HEADING, NOT_FOUND_HEADING, routes, type RouteDef } from './routes';
import { loadSession, performSignOut, type Session } from './session';
import { SiteFooter } from './SiteFooter';
import { TransactionsRoute } from './transactions/TransactionsRoute';

const NOT_BUILT = 'This feature is not built yet.';
// M-3 (#417): the space-wide list is EP-07; until then the placeholder points to the accounts page.
const SPACE_LIST_POINTER = 'Open an account on the Accounts page to see its transactions.';

function BackToHome(): ReactElement {
  return (
    <p>
      <Link to="/">Back to home</Link>
    </p>
  );
}

function SignedOut(): ReactElement {
  const location = useLocation();
  return (
    <>
      <PageHeading heading="Decisya" />
      <p>Sign in to continue.</p>
      <p>
        {/* A link, never a form: the login is a full-page navigation (form-action 'self'). */}
        <a className="button" href={loginUrl(location.pathname, location.search)}>
          Sign in
        </a>
      </p>
    </>
  );
}

function HomePage(props: { session: Session }): ReactElement {
  const { me } = props.session;
  if (!me.isAuthenticated) {
    return <SignedOut />;
  }
  return (
    <>
      <PageHeading heading="Decisya" />
      <p>You are signed in.</p>
      {me.roles.includes(PLATFORM_ADMIN_ROLE) ? <p>Admin tools are API-only for now.</p> : null}
    </>
  );
}

function DeniedPage(): ReactElement {
  // The same text for every cause: no plan, date or reason is named.
  return (
    <>
      <PageHeading heading={DENIED_HEADING} focusOnMount />
      <p>This page is not part of your current plan.</p>
      <BackToHome />
    </>
  );
}

function NotFoundPage(): ReactElement {
  return (
    <>
      <PageHeading heading={NOT_FOUND_HEADING} focusOnMount />
      <BackToHome />
    </>
  );
}

function GatedPage(props: {
  route: RouteDef;
  session: Session;
  onForbidden: () => void;
}): ReactElement {
  const { route, session, onForbidden } = props;
  if (!session.me.isAuthenticated) {
    return <SignedOut />;
  }
  if (!isAllowed(session.manifest, route.feature)) {
    return <DeniedPage />;
  }
  if (route.view === 'accounts') {
    return <AccountsPage heading={route.heading} onForbidden={onForbidden} />;
  }
  if (route.view === 'transactions') {
    return <TransactionsRoute heading={route.heading} onForbidden={onForbidden} />;
  }
  if (route.view === 'categories') {
    return <CategoriesPage heading={route.heading} onForbidden={onForbidden} />;
  }
  return (
    <>
      <PageHeading heading={route.heading} />
      <p>{route.path === '/transactions' ? SPACE_LIST_POINTER : NOT_BUILT}</p>
    </>
  );
}

export function App(): ReactElement {
  const [session, setSession] = useState<Session | null>(null);
  const [logoutFailed, setLogoutFailed] = useState(false);
  const alertRef = useRef<HTMLParagraphElement>(null);
  const mainRef = useRef<HTMLElement>(null);
  const signingOut = useRef(false);
  const loadId = useRef(0);
  const refresher = useRef<ManifestRefresher | null>(null);

  useEffect(() => {
    loadId.current += 1;
    const id = loadId.current;
    void loadSession().then((loaded) => {
      if (loadId.current === id) {
        setSession(loaded);
      }
    });
    return () => {
      loadId.current += 1;
    };
  }, []);

  // M342-03: the back-forward cache must not keep names, balances or the e-mail address. When
  // the page enters the cache, the session and every page's state are dropped synchronously (so
  // the snapshot is empty); when it comes back from the cache, the session is loaded again.
  useEffect(() => {
    function onPageHide(event: PageTransitionEvent): void {
      if (event.persisted) {
        loadId.current += 1;
        flushSync(() => {
          setSession(null);
        });
      }
    }
    function onPageShow(event: PageTransitionEvent): void {
      if (event.persisted) {
        loadId.current += 1;
        const id = loadId.current;
        setSession(null);
        void loadSession().then((loaded) => {
          if (loadId.current === id) {
            setSession(loaded);
          }
        });
      }
    }
    window.addEventListener('pagehide', onPageHide);
    window.addEventListener('pageshow', onPageShow);
    return () => {
      window.removeEventListener('pagehide', onPageHide);
      window.removeEventListener('pageshow', onPageShow);
    };
  }, []);

  // ADR-0008 amendment 1, point 4: a 403 on a gated /api call re-fetches the manifest once per
  // page load. A ready answer replaces the manifest; a key now denied turns the route into the
  // denial page on the next render.
  const handleForbidden = useCallback((): void => {
    refresher.current ??= createManifestRefresher(() => loadManifest());
    void refresher.current.onForbidden().then((result) => {
      if (result !== null && result.status === 'ready') {
        setSession((previous) =>
          previous === null
            ? previous
            : { ...previous, manifest: result.manifest, manifestStatus: 'ready' },
        );
      }
    });
  }, []);

  useEffect(() => {
    if (logoutFailed) {
      alertRef.current?.focus();
    }
  }, [logoutFailed]);

  async function signOut(): Promise<void> {
    if (signingOut.current) {
      return;
    }
    signingOut.current = true;
    setLogoutFailed(false);
    try {
      const outcome = await performSignOut();
      if (outcome.kind === 'navigate') {
        window.location.assign(outcome.uri);
        return;
      }
      if (outcome.kind === 'session') {
        setSession(outcome.session);
      }
      setLogoutFailed(outcome.showAlert);
    } finally {
      signingOut.current = false;
    }
  }

  function skipToMain(event: MouseEvent<HTMLAnchorElement>): void {
    event.preventDefault();
    mainRef.current?.focus();
  }

  const location = useLocation();
  // The legal pages do not wait for the session (G2 D6). The match uses the router's own matcher.
  const legalPage = findLegalPage(location.pathname);

  const signedIn = session?.me.isAuthenticated === true;
  const navigation = routes.filter(
    (route) =>
      route.navigation &&
      (route.feature === null ||
        (session !== null && signedIn && isAllowed(session.manifest, route.feature))),
  );

  return (
    <>
      <a className="skip-link" href="#main" onClick={skipToMain} lang="en">
        Skip to main content
      </a>
      <header className="site-header" lang="en">
        <p className="brand">Decisya</p>
        {session !== null && signedIn ? (
          <div className="identity">
            <span>{session.me.email ?? 'Signed in'}</span>
            {session.me.roles.includes(PLATFORM_ADMIN_ROLE) ? (
              <span className="badge">{PLATFORM_ADMIN_ROLE}</span>
            ) : null}
            <button
              type="button"
              onClick={() => {
                void signOut();
              }}
            >
              Sign out
            </button>
          </div>
        ) : null}
      </header>
      <nav aria-label="Primary" className="site-nav" lang="en">
        <ul>
          {navigation.map((route) => (
            <li key={route.path}>
              <NavLink to={route.path} end>
                {route.label}
              </NavLink>
            </li>
          ))}
        </ul>
      </nav>
      <main id="main" ref={mainRef} tabIndex={-1}>
        <div role="status" className="notice" lang="en">
          {session?.manifestStatus === 'failed'
            ? 'Some features could not be loaded. Reload the page to try again.'
            : session?.manifestStatus === 'rate-limited'
              ? TOO_MANY_REQUESTS_MESSAGE
              : null}
        </div>
        {logoutFailed && signedIn ? (
          <p role="alert" tabIndex={-1} ref={alertRef} className="alert" lang="en">
            Signing out failed. Please try again.
          </p>
        ) : null}
        {legalPage !== null ? (
          // Outside the session gate: only the notice above and the legal page (G2 D6, G3 M2).
          <LegalPage page={legalPage} />
        ) : session === null ? (
          <p>Loading</p>
        ) : session.manifestStatus === 'rate-limited' && !session.me.isAuthenticated ? (
          // /bff/me was limited: identity unknown, so neither the sign-in prompt nor any page.
          <PageHeading heading="Decisya" />
        ) : (
          <Routes>
            {routes.map((route) => (
              <Route
                key={route.path}
                path={route.path}
                element={
                  route.feature === null ? (
                    <HomePage session={session} />
                  ) : (
                    <GatedPage route={route} session={session} onForbidden={handleForbidden} />
                  )
                }
              />
            ))}
            <Route path="*" element={<NotFoundPage />} />
          </Routes>
        )}
      </main>
      <SiteFooter
        current={
          legalPage === null
            ? null
            : { page: legalPage.id, language: languageFromSearch(location.search) }
        }
      />
    </>
  );
}
